using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Confluent.Kafka.Core.Tests.Extensions;
using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    using static KafkaRequestReplyFakes;

    /// <summary>
    /// The real request-reply worker and replier against a scripted request consumer and a recording
    /// reply producer. No broker is involved.
    /// </summary>
    public sealed class KafkaRequestReplyConsumerWorkerTests
    {
        private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

        private readonly RequestConsumer _requestConsumer = new();
        private readonly Mock<IKafkaProducer<byte[], string>> _mockReplyProducer = KafkaMocks.CreateProducer<byte[], string>();
        private readonly ConcurrentQueue<(Message<byte[], string> Reply, TimeSpan At)> _replies = new();
        private readonly ConcurrentQueue<string> _events = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private readonly Mock<ILogger> _mockLogger;
        private readonly Mock<ILoggerFactory> _mockLoggerFactory;

        // What the reply producer does with a reply. By default it acknowledges at once.
        private Func<Task<DeliveryResult<byte[], string>>> _produceReply = () => Task.FromResult(new DeliveryResult<byte[], string>());

        public KafkaRequestReplyConsumerWorkerTests()
        {
            _mockLogger = new Mock<ILogger>();

            _mockLogger
                .Setup(logger => logger.IsEnabled(It.IsAny<LogLevel>()))
                .Returns(true);

            _mockLoggerFactory = new Mock<ILoggerFactory>();

            _mockLoggerFactory
                .Setup(factory => factory.CreateLogger(It.IsAny<string>()))
                .Returns(_mockLogger.Object);

            _mockReplyProducer
                .Setup(producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Partition>(), It.IsAny<Message<byte[], string>>(), It.IsAny<CancellationToken>()))
                .Returns((string _, Partition _, Message<byte[], string> reply, CancellationToken _) =>
                {
                    _replies.Enqueue((reply, _clock.Elapsed));
                    _events.Enqueue("reply");

                    return _produceReply.Invoke();
                });
        }

        #region Stubs

        public sealed class DelegateReplyHandler(Func<ConsumeResult<string, string>, string> handle) : IKafkaReplyHandler<string, string, string>
        {
            public int Calls;

            public Task<string> HandleAsync(ConsumeResult<string, string> consumeResult, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref Calls);

                return Task.FromResult(handle.Invoke(consumeResult));
            }
        }

        #endregion Stubs

        /// <summary>
        /// A plain worker pauses between polls. A caller is waiting on this one, so the defaults differ.
        /// </summary>
        [Fact]
        public void Builder_SeedsDefaultsSuitedToACallerThatIsWaiting()
        {
            var builder = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>();

            Assert.Equal(TimeSpan.Zero, builder.WorkerConfig.EmptyTopicDelay);
            Assert.Equal(TimeSpan.Zero, builder.WorkerConfig.NotEmptyTopicDelay);
            Assert.Equal(TimeSpan.FromMilliseconds(10), builder.WorkerConfig.UnavailableProcessingSlotsDelay);
            Assert.True(builder.WorkerConfig.CommitFaultedMessages);
            Assert.Equal(1, builder.WorkerConfig.MaxDegreeOfParallelism);
        }

        [Fact]
        public void Builder_AppliesTheWorkerConfigurationOnTopOfTheDefaults()
        {
            var builder = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithWorkerConfiguration(worker => worker.WithMaxDegreeOfParallelism(4));

            Assert.Equal(4, builder.WorkerConfig.MaxDegreeOfParallelism);
            Assert.Equal(TimeSpan.Zero, builder.WorkerConfig.EmptyTopicDelay);
            Assert.True(builder.WorkerConfig.CommitFaultedMessages);
        }

        /// <summary>
        /// A request sent to the retry topic would run again later, for a caller that was already told
        /// it failed.
        /// </summary>
        [Fact]
        public void Build_RejectsTheRetryTopic()
        {
            var builder = CreateBuilder(new DelegateReplyHandler(_ => "answer"))
                .WithWorkerConfiguration(worker => worker.WithEnableRetryTopic(true));

            var exception = Assert.Throws<KafkaConsumerWorkerConfigException>(builder.Build);

            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(IKafkaConsumerWorkerConfig.EnableRetryTopic)));
        }

        /// <summary>
        /// The worker polls for the consumer's default timeout. At zero it would read nothing, and with
        /// no pause between polls it would spin.
        /// </summary>
        [Fact]
        public void Build_RejectsAConsumerThatWouldNotPoll()
        {
            var requestConsumer = new RequestConsumer(consumer => consumer.DefaultTimeout = TimeSpan.Zero);

            var builder = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithConsumer(requestConsumer.Mock.Object)
                .WithReplyHandler(new DelegateReplyHandler(_ => "answer"))
                .WithReplier(CreateReplier());

            var exception = Assert.Throws<KafkaConsumerWorkerConfigException>(builder.Build);

            Assert.Contains(exception.Results, result => result.MemberNames.Contains("DefaultTimeout"));
        }

        [Fact]
        public void Build_RequiresAConsumerAReplyHandlerAndAReplier()
        {
            var replyHandler = new DelegateReplyHandler(_ => "answer");

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithReplyHandler(replyHandler)
                .WithReplier(CreateReplier())
                .Build());

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithConsumer(_requestConsumer.Mock.Object)
                .WithReplier(CreateReplier())
                .Build());

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithConsumer(_requestConsumer.Mock.Object)
                .WithReplyHandler(replyHandler)
                .Build());

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithReplyHandler(replyHandler)
                .WithReplyHandler(replyHandler));
        }

        [Fact]
        public async Task ExecuteAsync_RepliesWithTheHandlersResult()
        {
            // Arrange
            var replyHandler = new DelegateReplyHandler(request => request.Message.Value.ToUpperInvariant());

            using var worker = CreateBuilder(replyHandler).Build();

            // Act
            var offset = await RunAsync(worker, async () =>
            {
                var requestOffset = _requestConsumer.Send("hello", CreateRequestHeaders(correlationId: "the-correlation-id"));

                await WaitUntilAsync(() => _replies.Count == 1 && _requestConsumer.IsCommitted(requestOffset));

                return requestOffset;
            });

            // Assert
            var (reply, _) = Assert.Single(_replies);

            Assert.Equal("HELLO", reply.Value);
            Assert.Equal("the-correlation-id", ToText(reply.Headers.GetLastBytes("X-Correlation-Id")));
            Assert.True(_requestConsumer.IsCommitted(offset));
        }

        [Fact]
        public async Task ExecuteAsync_ForAMessageThatDidNotAskForAReply_RunsTheHandlerAndRepliesNothing()
        {
            // Arrange
            var replyHandler = new DelegateReplyHandler(_ => "answer");

            using var worker = CreateBuilder(replyHandler).Build();

            // Act
            await RunAsync(worker, async () =>
            {
                var requestOffset = _requestConsumer.Send("fire-and-forget", []);

                await WaitUntilAsync(() => _requestConsumer.IsCommitted(requestOffset));

                return requestOffset;
            });

            // Assert
            Assert.Equal(1, replyHandler.Calls);
            Assert.Empty(_replies);
        }

        /// <summary>
        /// The caller is told first. Routing the failed request and running the error handler must not
        /// keep it waiting.
        /// </summary>
        [Fact]
        public async Task ExecuteAsync_WhenTheHandlerFails_RepliesWithTheErrorBeforeTheFailureIsHandled()
        {
            // Arrange
            var replyHandler = new DelegateReplyHandler(_ => throw new InvalidOperationException("Faulty reply handler."));

            var mockErrorHandler = new Mock<IConsumeResultErrorHandler<string, string>>();

            mockErrorHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<string, string>>(), It.IsAny<Exception>()))
                .Returns(() =>
                {
                    _events.Enqueue("error-handler");

                    return Task.CompletedTask;
                });

            using var worker = CreateBuilder(replyHandler)
                .WithConsumeResultErrorHandler(mockErrorHandler.Object)
                .Build();

            // Act
            var offset = await RunAsync(worker, async () =>
            {
                var requestOffset = _requestConsumer.Send("boom", CreateRequestHeaders());

                await WaitUntilAsync(() => _events.Count == 2);

                return requestOffset;
            });

            // Assert
            var (reply, _) = Assert.Single(_replies);

            Assert.Equal("InvalidOperationException: Faulty reply handler.", ToText(reply.Headers.GetLastBytes("X-Reply-Error")));
            Assert.Equal(new[] { "reply", "error-handler" }, _events.ToArray());

            // The caller has been told, so the request is not left for a redelivery.
            Assert.True(_requestConsumer.IsCommitted(offset));
        }

        /// <summary>
        /// The request itself was processed. Failing it because of the reply would send a handled
        /// request down the failure path and run its handler again on a retry.
        /// </summary>
        [Fact]
        public async Task ExecuteAsync_WhenTheReplyCannotBeProduced_KeepsTheRequestAsProcessed()
        {
            // Arrange
            _produceReply = () => Task.FromException<DeliveryResult<byte[], string>>(new KafkaException(ErrorCode.Local_UnknownTopic));

            var replyHandler = new DelegateReplyHandler(_ => "answer");

            using var worker = CreateBuilder(replyHandler).Build();

            // Act
            var offset = await RunAsync(worker, async () =>
            {
                var requestOffset = _requestConsumer.Send("hello", CreateRequestHeaders());

                await WaitUntilAsync(() => _requestConsumer.IsCommitted(requestOffset));

                // Long enough for an error reply to show up, were one to be attempted.
                await Task.Delay(300);

                return requestOffset;
            });

            // Assert
            Assert.True(_requestConsumer.IsCommitted(offset));
            Assert.Equal(1, replyHandler.Calls);
            Assert.Single(_replies);

            _mockLogger.VerifyLog(LogLevel.Error, Times.Once());
        }

        /// <summary>
        /// A request whose sender stopped waiting long ago, as in the backlog after an outage, is not
        /// worth running.
        /// </summary>
        [Fact]
        public async Task ExecuteAsync_SkipsARequestThatHasExpired()
        {
            // Arrange
            var replyHandler = new DelegateReplyHandler(request => request.Message.Value.ToUpperInvariant());

            using var worker = CreateBuilder(replyHandler).Build();

            var now = DateTimeOffset.UtcNow;

            // Act
            var (expiredOffset, liveOffset) = await RunAsync(worker, async () =>
            {
                var expired = _requestConsumer.Send("stale", CreateRequestHeaders(replyExpiresAt: ToUnixMilliseconds(now.AddHours(-1))));
                var live = _requestConsumer.Send("fresh", CreateRequestHeaders(replyExpiresAt: ToUnixMilliseconds(now.AddSeconds(5))));

                await WaitUntilAsync(() => _requestConsumer.IsCommitted(expired) && _requestConsumer.IsCommitted(live));

                return (expired, live);
            });

            // Assert
            Assert.True(_requestConsumer.IsCommitted(expiredOffset));
            Assert.True(_requestConsumer.IsCommitted(liveOffset));
            Assert.Equal(1, replyHandler.Calls);

            var (reply, _) = Assert.Single(_replies);

            Assert.Equal("FRESH", reply.Value);

            _mockLogger.VerifyLog(LogLevel.Warning, Times.Once());
        }

        /// <summary>
        /// With the plain worker's pauses a burst is answered at one request a second. The request-reply
        /// defaults must clear it well inside the five seconds a caller waits by default.
        /// </summary>
        [Fact]
        public async Task ExecuteAsync_AnswersABurstWellInsideTheDefaultReplyTimeout()
        {
            // Arrange
            const int BurstSize = 8;

            var replyHandler = new DelegateReplyHandler(_ => "answer");

            using var worker = CreateBuilder(replyHandler).Build();

            // Act
            var elapsed = await RunAsync(worker, async () =>
            {
                var stopwatch = Stopwatch.StartNew();

                for (var index = 0; index < BurstSize; index++)
                {
                    _requestConsumer.Send("burst", CreateRequestHeaders(correlationId: $"burst-{index}"));
                }

                await WaitUntilAsync(() => _replies.Count == BurstSize);

                return stopwatch.Elapsed;
            });

            // Assert
            Assert.Equal(BurstSize, _replies.Count);
            Assert.True(elapsed < TimeSpan.FromSeconds(3), $"The burst took {elapsed}.");
        }

        /// <summary>
        /// The worker runs without pauses between polls, so its loop never yields on its own. Whoever
        /// starts it, a hosted service for instance, must get control back at once all the same.
        /// </summary>
        [Fact]
        public async Task ExecuteAsync_ReturnsControlToItsCallerAtOnce()
        {
            // Arrange
            using var worker = CreateBuilder(new DelegateReplyHandler(_ => "answer")).Build();

            using var stoppingTokenSource = new CancellationTokenSource();

            await worker.StartAsync(stoppingTokenSource.Token);

            // Act - the outer task completes when ExecuteAsync has returned, not when the worker stops.
            var call = Task.Factory.StartNew(() => worker.ExecuteAsync(stoppingTokenSource.Token), TaskCreationOptions.LongRunning);

            var returned = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(3))) == call;

            stoppingTokenSource.Cancel();

            // Assert
            Assert.True(returned, "ExecuteAsync did not return control while the worker was running.");

            await await call;
        }

        [Fact]
        public void Dispose_DisposesTheReplierOnce()
        {
            // Arrange
            var mockReplier = new Mock<IKafkaReplier<string>>();

            var worker = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithConsumer(_requestConsumer.Mock.Object)
                .WithReplyHandler(new DelegateReplyHandler(_ => "answer"))
                .WithReplier(mockReplier.Object)
                .Build();

            // Act
            worker.Dispose();
            worker.Dispose();

            // Assert
            Assert.IsType<KafkaRequestReplyConsumerWorker<string, string, string>>(worker);

            mockReplier.Verify(replier => replier.Dispose(), Times.Once);

            _requestConsumer.Mock.Verify(consumer => consumer.Dispose(), Times.Once);
        }

        #region Helpers

        private IKafkaReplier<string> CreateReplier()
            => new KafkaReplierBuilder<string>()
                .WithProducer(_mockReplyProducer.Object)
                .Build();

        private IKafkaRequestReplyConsumerWorkerBuilder<string, string, string> CreateBuilder(IKafkaReplyHandler<string, string, string> replyHandler)
            => new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithLoggerFactory(_mockLoggerFactory.Object)
                .WithConsumer(_requestConsumer.Mock.Object)
                .WithReplyHandler(replyHandler)
                .WithReplier(CreateReplier());

        /// <summary>
        /// Runs the worker for as long as <paramref name="scenario"/> takes, then stops it.
        /// </summary>
        private static async Task<TResult> RunAsync<TResult>(IKafkaConsumerWorker<string, string> worker, Func<Task<TResult>> scenario)
        {
            using var stoppingTokenSource = new CancellationTokenSource();

            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            try
            {
                return await scenario.Invoke();
            }
            finally
            {
                stoppingTokenSource.Cancel();

                await execution;
            }
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var stopwatch = Stopwatch.StartNew();

            while (!condition.Invoke())
            {
                if (stopwatch.Elapsed > TestTimeout)
                {
                    throw new TimeoutException("The expected outcome did not happen in time.");
                }

                await Task.Delay(10);
            }
        }

        #endregion Helpers
    }
}
