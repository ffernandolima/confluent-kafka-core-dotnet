using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Serialization.JsonCore.Internal;
using Confluent.Kafka.Core.Tests.Core.Diagnostics;
using Confluent.Kafka.Core.Tests.Core.Fixtures;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    public sealed class KafkaRequestReplyTests : IClassFixture<KafkaRequestReplyTests.TopicFixture>
    {
        private const string BootstrapServers = "localhost:9092";
        private const string RequestTopic = "request-reply-request-topic";
        private const string ReplyTopic = "request-reply-reply-topic";

        private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan RoundTripTimeout = TimeSpan.FromSeconds(20);

        /// <summary>
        /// Each test uses its own reply partition so they cannot see each other's replies, which needs more
        /// than the single partition the fixture creates by default.
        /// </summary>
        private const int PartitionCount = 12;

        public sealed class TopicFixture : KafkaTopicFixture
        {
            public TopicFixture()
                : base(BootstrapServers, [RequestTopic, ReplyTopic], numPartitions: PartitionCount)
            { }
        }

        #region Stubs

        public sealed class UpperCaseReplyHandler : IKafkaReplyHandler<Null, string, string>
        {
            public Task<string> HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
                => Task.FromResult(consumeResult.Message.Value.ToUpperInvariant());
        }

        public sealed class FaultyReplyHandler : IKafkaReplyHandler<Null, string, string>
        {
            public Task<string> HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
                => throw new InvalidOperationException("Faulty reply handler.");
        }

        #endregion Stubs

        /// <summary>
        /// The whole exchange: a client sends and blocks, a worker answers, the caller gets the result.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_ReturnsTheHandlersResult()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var worker = CreateReplyWorker(new UpperCaseReplyHandler());
            using var client = CreateClient(replyPartition: 0);

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // Act
            var reply = await client.SendAndReceiveAsync(
                new Message<Null, string> { Value = "hello" }, RoundTripTimeout);

            // Assert
            Assert.Equal("HELLO", reply);

            workerCts.Cancel();
            await workerTask;
        }

        /// <summary>
        /// The test that proves nobody is forced into the worker: the responder here is a bare consumer
        /// loop calling the replier by hand. If this reads as anything other than simple, the primitive is
        /// the wrong shape.
        /// </summary>
        [Fact]
        public async Task Replier_AnswersFromABareConsumerLoop_WithNoWorker()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var replier = CreateReplier();
            using var consumer = CreateRequestConsumer();
            using var client = CreateClient(replyPartition: 1);

            using var cts = new CancellationTokenSource(RoundTripTimeout);

            var responder = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    var request = consumer.Consume(TimeSpan.FromMilliseconds(200));

                    // The topic is shared with the other tests, so it also holds messages that never
                    // asked for a reply. Those are skipped, as any responder has to.
                    if (request?.Message is null || !replier.CanReply(request.Message.Headers))
                    {
                        continue;
                    }

                    await replier.ReplyAsync(request.Message.Headers, $"echo:{request.Message.Value}");
                }
            }, cts.Token);

            // Act
            var reply = await client.SendAndReceiveAsync(
                new Message<Null, string> { Value = "bare" }, RoundTripTimeout);

            // Assert
            Assert.Equal("echo:bare", reply);

            cts.Cancel();
            await Task.WhenAny(responder, Task.Delay(ShortTimeout));
        }

        /// <summary>
        /// A handler that throws must surface to the caller as an exception, not as a timeout. This is the
        /// single strongest reason the failure reply is produced by the worker rather than in the pipeline.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_OnHandlerFailure_ThrowsInsteadOfTimingOut()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var worker = CreateReplyWorker(new FaultyReplyHandler());
            using var client = CreateClient(replyPartition: 2);

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // Act & Assert
            var exception = await Assert.ThrowsAsync<KafkaReplyException>(
                () => client.SendAndReceiveAsync(new Message<Null, string> { Value = "boom" }, RoundTripTimeout));

            Assert.Contains("Faulty reply handler.", exception.ReplyError);

            workerCts.Cancel();
            await workerTask;
        }

        /// <summary>
        /// The timeout must fire, and the pending entry must be gone afterwards. The leak check matters as
        /// much as the timeout: an entry outliving its request is unbounded.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_WithNoResponder_TimesOutAndLeavesNothingPending()
        {
            await EnsureTopicsReadyAsync();

            // Arrange - no worker, so nothing ever answers.
            using var client = CreateClient(replyPartition: 3);

            // Act & Assert
            await Assert.ThrowsAsync<TimeoutException>(
                () => client.SendAndReceiveAsync(new Message<Null, string> { Value = "unanswered" }, ShortTimeout));

            Assert.Equal(0, GetPendingRequestCount(client));
        }

        /// <summary>
        /// Cancelling must also clear the entry, and must surface as cancellation rather than as a timeout.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_WhenCancelled_LeavesNothingPending()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var client = CreateClient(replyPartition: 4);

            await client.WaitForReadyAsync();

            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            // Act & Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => client.SendAndReceiveAsync(
                    new Message<Null, string> { Value = "cancelled" }, RoundTripTimeout, cts.Token));

            Assert.Equal(0, GetPendingRequestCount(client));
        }

        /// <summary>
        /// Two clients on the same reply partition read each other's replies. Each must complete only its
        /// own - this is the instances-exceed-partitions case, and it has to be correct, not merely tolerable.
        /// </summary>
        [Fact]
        public async Task TwoClientsSharingAReplyPartition_EachCompleteOnlyTheirOwnRequest()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var worker = CreateReplyWorker(new UpperCaseReplyHandler());
            using var first = CreateClient(replyPartition: 5);
            using var second = CreateClient(replyPartition: 5);

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // Act
            var firstReply = first.SendAndReceiveAsync(new Message<Null, string> { Value = "first" }, RoundTripTimeout);
            var secondReply = second.SendAndReceiveAsync(new Message<Null, string> { Value = "second" }, RoundTripTimeout);

            await Task.WhenAll(firstReply, secondReply);

            // Assert
            Assert.Equal("FIRST", await firstReply);
            Assert.Equal("SECOND", await secondReply);

            Assert.Equal(0, GetPendingRequestCount(first));
            Assert.Equal(0, GetPendingRequestCount(second));

            workerCts.Cancel();
            await workerTask;
        }

        /// <summary>
        /// Sending the instant the client is constructed. A reply landing before the consumer knows where
        /// to read from should be structurally impossible here, because the position is pinned before the
        /// first send is allowed.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_ImmediatelyAfterConstruction_StillReceivesTheReply()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var worker = CreateReplyWorker(new UpperCaseReplyHandler());

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // Act - constructed and used in the same breath, with no warm-up.
            using var client = CreateClient(replyPartition: 6);

            var reply = await client.SendAndReceiveAsync(
                new Message<Null, string> { Value = "immediate" }, RoundTripTimeout);

            // Assert
            Assert.Equal("IMMEDIATE", reply);

            workerCts.Cancel();
            await workerTask;
        }

        /// <summary>
        /// The routing decision rests on this: assigning a partition and never committing must not register
        /// a consumer group. The property is silently lost the moment anything enables auto-commit, which is
        /// why the client builder refuses a reply consumer that commits.
        /// </summary>
        [Fact]
        public async Task RequestClient_DoesNotRegisterAConsumerGroup()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            using var worker = CreateReplyWorker(new UpperCaseReplyHandler());
            using var client = CreateClient(replyPartition: 7);

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // A real round trip is required. Merely constructing the client proves nothing: with no
            // messages consumed there is no position to commit, so this passes even with auto-commit on.
            var reply = await client.SendAndReceiveAsync(
                new Message<Null, string> { Value = "grouped" }, RoundTripTimeout);

            Assert.Equal("GROUPED", reply);

            // Longer than librdkafka's default auto.commit.interval.ms, so a commit would have landed.
            await Task.Delay(TimeSpan.FromSeconds(7));

            // Act
            var groups = await ListConsumerGroupsAsync();

            workerCts.Cancel();
            await workerTask;

            // Assert
            Assert.DoesNotContain(groups, group => group.StartsWith("request-reply-", StringComparison.Ordinal));
        }

        /// <summary>
        /// The wire keys are the contract with a responder that is not this library, so they are asserted
        /// literally rather than through the properties that produce them.
        /// </summary>
        [Fact]
        public void HeaderNames_MatchTheDocumentedWireKeys()
        {
            var headerNames = new KafkaReplyHeaderNames();

            Assert.Equal("X-Correlation-Id", headerNames.CorrelationId);
            Assert.Equal("X-Reply-Topic", headerNames.ReplyTopic);
            Assert.Equal("X-Reply-Partition", headerNames.ReplyPartition);
            Assert.Equal("X-Reply-Error", headerNames.ReplyError);
            Assert.Equal("X-Reply-Expires-At", headerNames.ReplyExpiresAt);
        }

        /// <summary>
        /// Custom header names have to reach the message as it actually travels, and replace the defaults
        /// rather than sit next to them.
        /// </summary>
        [Fact]
        public async Task CustomHeaderNames_AppearOnTheWire()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            var headerNames = new KafkaReplyHeaderNames
            {
                CorrelationId = "custom-correlation-id",
                ReplyTopic = "custom-reply-topic",
                ReplyPartition = "custom-reply-partition",
                ReplyError = "custom-reply-error",
                ReplyExpiresAt = "custom-reply-expires-at"
            };

            using var client = CreateClient(replyPartition: 8, headerNames);

            // Act - nothing answers, so this times out; the request is on the topic either way.
            await Assert.ThrowsAsync<TimeoutException>(
                () => client.SendAndReceiveAsync(new Message<Null, string> { Value = "custom" }, ShortTimeout));

            // Assert
            var request = await ReadRequestAsync(
                headers => headers.Any(header => header.Key == "custom-correlation-id"));

            Assert.NotNull(request);

            var keys = request.Message.Headers.Select(header => header.Key).ToList();

            Assert.Contains("custom-correlation-id", keys);
            Assert.Contains("custom-reply-topic", keys);
            Assert.Contains("custom-reply-partition", keys);
            Assert.Contains("custom-reply-expires-at", keys);

            Assert.DoesNotContain("X-Correlation-Id", keys);
        }

        /// <summary>
        /// A request and its reply belong to one trace. The request carries its trace context in its
        /// headers, and the replier hands that context on to the reply.
        /// </summary>
        [Fact]
        public async Task RequestAndReply_ShareOneTrace()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            var activities = new List<Activity>();

            using var listener = KafkaActivityListener.StartListening(activity =>
            {
                lock (activities)
                {
                    activities.Add(activity);
                }
            });

            using var worker = CreateReplyWorker(new UpperCaseReplyHandler());
            using var client = CreateClient(replyPartition: 9);

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // Act
            var reply = await client.SendAndReceiveAsync(
                new Message<Null, string> { Value = "traced" }, RoundTripTimeout);

            workerCts.Cancel();
            await workerTask;

            // Assert
            Assert.Equal("TRACED", reply);

            AssertRequestAndReplyShareATrace(activities);
        }

        /// <summary>
        /// The failure path is where a trace matters most, and the error reply is produced outside the
        /// processing of the request. It still has to land in the request's trace.
        /// </summary>
        [Fact]
        public async Task RequestAndErrorReply_ShareOneTrace()
        {
            await EnsureTopicsReadyAsync();

            // Arrange
            var activities = new List<Activity>();

            using var listener = KafkaActivityListener.StartListening(activity =>
            {
                lock (activities)
                {
                    activities.Add(activity);
                }
            });

            using var worker = CreateReplyWorker(new FaultyReplyHandler());
            using var client = CreateClient(replyPartition: 10);

            using var workerCts = new CancellationTokenSource(RoundTripTimeout);
            var workerTask = RunWorkerAsync(worker, workerCts.Token);

            // Act
            await Assert.ThrowsAsync<KafkaReplyException>(
                () => client.SendAndReceiveAsync(new Message<Null, string> { Value = "traced-failure" }, RoundTripTimeout));

            workerCts.Cancel();
            await workerTask;

            // Assert
            AssertRequestAndReplyShareATrace(activities);
        }

        #region Helpers

        /// <summary>
        /// Stated as "some request trace also contains the reply and the processing", rather than by
        /// picking single activities: a worker in the same run can contribute spans of its own for the
        /// requests of earlier tests, and those belong to a different trace by definition.
        /// </summary>
        private static void AssertRequestAndReplyShareATrace(List<Activity> activities)
        {
            List<Activity> captured;

            lock (activities)
            {
                captured = [.. activities];
            }

            var requestTraceIds = captured
                .Where(activity => activity.Kind == ActivityKind.Producer &&
                                   activity.DisplayName.EndsWith(RequestTopic, StringComparison.Ordinal))
                .Select(activity => activity.TraceId)
                .ToList();

            Assert.NotEmpty(requestTraceIds);

            var replyTraceIds = captured
                .Where(activity => activity.Kind == ActivityKind.Producer &&
                                   activity.DisplayName.EndsWith(ReplyTopic, StringComparison.Ordinal))
                .Select(activity => activity.TraceId)
                .ToHashSet();

            var processTraceIds = captured
                .Where(activity => activity.Kind == ActivityKind.Consumer &&
                                   activity.DisplayName.StartsWith("process", StringComparison.Ordinal))
                .Select(activity => activity.TraceId)
                .ToHashSet();

            Assert.Contains(requestTraceIds, traceId => replyTraceIds.Contains(traceId));
            Assert.Contains(requestTraceIds, traceId => processTraceIds.Contains(traceId));
        }

        private static async Task<ConsumeResult<Null, string>> ReadRequestAsync(Func<Headers, bool> predicate)
        {
            using var consumer = CreateRequestConsumer();

            var deadline = DateTime.UtcNow.Add(RoundTripTimeout);

            while (DateTime.UtcNow < deadline)
            {
                var result = consumer.Consume(TimeSpan.FromMilliseconds(200));

                if (result?.Message?.Headers is not null && predicate.Invoke(result.Message.Headers))
                {
                    return result;
                }

                await Task.Yield();
            }

            return null;
        }

        private static int GetPendingRequestCount(IKafkaRequestClient<Null, string, string> client)
            => ((KafkaRequestClient<Null, string, string>)client).PendingRequestCount;

        private static readonly SemaphoreSlim TopicReadyGate = new(1, 1);
        private static bool _topicsReady;

        /// <summary>
        /// A freshly created topic has no partition leader for a moment, and producing to it fails until it
        /// does. Waiting for leaders is the difference between a deterministic suite and a flaky one.
        /// </summary>
        private static async Task EnsureTopicsReadyAsync()
        {
            if (_topicsReady)
            {
                return;
            }

            await TopicReadyGate.WaitAsync();

            try
            {
                if (_topicsReady)
                {
                    return;
                }

                using var adminClient = new AdminClientBuilder(
                    new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();

                var deadline = DateTime.UtcNow.AddSeconds(60);

                while (DateTime.UtcNow < deadline)
                {
                    var metadata = adminClient.GetMetadata(TimeSpan.FromSeconds(10));

                    var topics = metadata.Topics
                        .Where(topic => topic.Topic == RequestTopic || topic.Topic == ReplyTopic)
                        .ToList();

                    var ready = topics.Count == 2 &&
                                topics.All(topic =>
                                    topic.Error.Code == ErrorCode.NoError &&
                                    topic.Partitions.Count == PartitionCount &&
                                    topic.Partitions.All(partition => partition.Leader >= 0));

                    if (ready)
                    {
                        _topicsReady = true;
                        return;
                    }

                    await Task.Delay(250);
                }

                throw new InvalidOperationException("The request and reply topics did not become ready in time.");
            }
            finally
            {
                TopicReadyGate.Release();
            }
        }

        private static async Task<IReadOnlyCollection<string>> ListConsumerGroupsAsync()
        {
            using var adminClient = new AdminClientBuilder(
                new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();

            var groups = await adminClient.ListConsumerGroupsAsync();

            return groups.Valid.Select(group => group.GroupId).ToList();
        }

        private static IKafkaRequestClient<Null, string, string> CreateClient(int replyPartition, KafkaReplyHeaderNames headerNames = null)
        {
            var producer = new KafkaProducerBuilder<Null, string>(
                new KafkaProducerConfig
                {
                    BootstrapServers = BootstrapServers,
                    EnableLogging = false
                })
                .WithValueSerializer(CreateSerializer<string>())
                .Build();

            var replyConsumer = new KafkaConsumerBuilder<byte[], string>(
                new KafkaConsumerConfig
                {
                    BootstrapServers = BootstrapServers,

                    // Required by the client library, but never registered on the broker: the consumer
                    // is only ever assigned and never commits.
                    GroupId = $"request-reply-{Guid.NewGuid():N}",

                    // Both are required by the request client. Committing is what registers a group.
                    EnableAutoCommit = false,
                    EnableAutoOffsetStore = false,
                    EnableLogging = false
                })
                .WithValueDeserializer(CreateSerializer<string>())
                .Build();

            var client = new KafkaRequestClientBuilder<Null, string, string>()
                .WithProducer(producer)
                .WithReplyConsumer(replyConsumer)
                .WithClientConfiguration(clientConfig => clientConfig
                    .WithRequestTopic(RequestTopic)
                    .WithReplyTopic(ReplyTopic)
                    .WithReplyPartition(replyPartition)
                    .WithHeaderNames(headerNames ?? new KafkaReplyHeaderNames())
                    .WithEnableLogging(false))
                .Build();

            return client;
        }

        private static IKafkaReplier<string> CreateReplier()
        {
            var producer = new KafkaProducerBuilder<byte[], string>(
                new KafkaProducerConfig
                {
                    BootstrapServers = BootstrapServers,
                    EnableLogging = false
                })
                .WithValueSerializer(CreateSerializer<string>())
                .Build();

            var replier = new KafkaReplierBuilder<string>()
                .WithProducer(producer)
                .Build();

            return replier;
        }

        private static IKafkaConsumerWorker<Null, string> CreateReplyWorker(
            IKafkaReplyHandler<Null, string, string> replyHandler)
        {
            var worker = new KafkaRequestReplyConsumerWorkerBuilder<Null, string, string>()
                .WithLoggerFactory(NullLoggerFactory.Instance)
                .WithConsumer(CreateRequestConsumer())
                .WithReplyHandler(replyHandler)
                .WithReplier(CreateReplier())
                .Build();

            return worker;
        }

        private static IKafkaConsumer<Null, string> CreateRequestConsumer()
        {
            var consumer = new KafkaConsumerBuilder<Null, string>(
                new KafkaConsumerConfig
                {
                    BootstrapServers = BootstrapServers,
                    GroupId = $"request-consumer-{Guid.NewGuid():N}",

                    // Earliest, not Latest: the responder and the request race each other to start, and a
                    // responder that begins at the end silently misses the request it was created for.
                    AutoOffsetReset = AutoOffsetReset.Earliest,
                    EnableAutoCommit = false,
                    EnableAutoOffsetStore = false,
                    // All partitions: requests are produced without a key, so they land anywhere.
                    PartitionAssignments = Enumerable
                        .Range(0, PartitionCount)
                        .Select(partition => new TopicPartition(RequestTopic, new Partition(partition))),

                    // How long the worker polls for. It must be above zero, and for a responder it is
                    // kept short: it is the longest a lone request waits for a batch to fill.
                    DefaultTimeout = TimeSpan.FromMilliseconds(100),
                    EnableLogging = false
                })
                .WithLoggerFactory(NullLoggerFactory.Instance)
                .WithValueDeserializer(CreateSerializer<string>())
                .Build();

            return consumer;
        }

        private static async Task RunWorkerAsync(IKafkaConsumerWorker<Null, string> worker, CancellationToken cancellationToken)
        {
            await worker.StartAsync(cancellationToken);

            try
            {
                await worker.ExecuteAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Expected when the test cancels the worker.
            }
        }

        private static JsonCoreSerializer<T> CreateSerializer<T>()
            => new(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        #endregion Helpers
    }
}
