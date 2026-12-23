using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    using static KafkaRequestReplyFakes;

    /// <summary>
    /// The request client against a scripted producer and reply consumer. No broker is involved, so
    /// the cases a broker cannot stage on demand (a slow acknowledgement, a consumer that cannot pin,
    /// a reply that cannot be read) are covered here.
    /// </summary>
    public sealed class KafkaRequestClientTests
    {
        private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

        private readonly ReplyConsumer _replyConsumer = new();
        private readonly Mock<IKafkaProducer<string, string>> _mockProducer = KafkaMocks.CreateProducer<string, string>();
        private readonly ConcurrentQueue<(string Topic, Message<string, string> Request)> _requests = new();

        // What the producer does with a request. By default it acknowledges at once.
        private Func<string, Message<string, string>, CancellationToken, Task<DeliveryResult<string, string>>> _produce =
            (_, _, _) => Task.FromResult(new DeliveryResult<string, string>());

        public KafkaRequestClientTests()
        {
            _mockProducer
                .Setup(producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<string, string>>(), It.IsAny<CancellationToken>()))
                .Returns((string topic, Message<string, string> request, CancellationToken cancellationToken) =>
                {
                    _requests.Enqueue((topic, request));

                    return _produce.Invoke(topic, request, cancellationToken);
                });
        }

        [Fact]
        public async Task SendAndReceiveAsync_ReturnsTheReply()
        {
            // Arrange
            AnswerEveryRequestWith("PONG");

            using var client = CreateClient();

            // Act
            var reply = await client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" });

            // Assert
            Assert.Equal("PONG", reply);
            Assert.Equal(0, client.PendingRequestCount);

            var (topic, _) = Assert.Single(_requests);

            Assert.Equal(RequestTopic, topic);
        }

        [Fact]
        public async Task SendAndReceiveAsync_WhenTheResponderReportsAFailure_ThrowsKafkaReplyException()
        {
            // Arrange
            _produce = (_, request, _) =>
            {
                var replyHeaders = new Headers
                {
                    { "X-Correlation-Id", request.Headers.GetLastBytes("X-Correlation-Id") },
                    { "X-Reply-Error", ToBytes("InvalidOperationException: boom") }
                };

                _replyConsumer.Reply(replyHeaders, value: null);

                return Task.FromResult(new DeliveryResult<string, string>());
            };

            using var client = CreateClient();

            // Act & Assert
            var exception = await Assert.ThrowsAsync<KafkaReplyException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }));

            Assert.Equal("InvalidOperationException: boom", exception.ReplyError);
            Assert.Equal(0, client.PendingRequestCount);
        }

        /// <summary>
        /// Clients sharing a reply partition read each other's replies. A reply for somebody else must
        /// be dropped without disturbing the request that is waiting.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_IgnoresRepliesItDidNotAskFor()
        {
            // Arrange
            _produce = (_, request, _) =>
            {
                _replyConsumer.Reply(new Headers { { "X-Correlation-Id", ToBytes("somebody-else") } }, "NOT MINE");
                _replyConsumer.Reply(new Headers(), "NO CORRELATION ID");
                _replyConsumer.Reply(new Headers { { "X-Correlation-Id", request.Headers.GetLastBytes("X-Correlation-Id") } }, "MINE");

                return Task.FromResult(new DeliveryResult<string, string>());
            };

            using var client = CreateClient();

            // Act
            var reply = await client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" });

            // Assert
            Assert.Equal("MINE", reply);
        }

        /// <summary>
        /// One caller giving up while the client is still starting must not affect anybody else.
        /// </summary>
        [Fact]
        public async Task WaitForReadyAsync_WhenACallerCancelsDuringStartUp_LeavesTheClientUsable()
        {
            // Arrange
            AnswerEveryRequestWith("PONG");

            _replyConsumer.QueryWatermarkOffsets = () =>
            {
                Thread.Sleep(500);

                return new WatermarkOffsets(new Offset(0), new Offset(0));
            };

            using var client = CreateClient();

            using var impatientCaller = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

            // Act
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.WaitForReadyAsync(impatientCaller.Token));

            await client.WaitForReadyAsync();

            var reply = await client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" });

            // Assert
            Assert.Equal("PONG", reply);
        }

        /// <summary>
        /// A broker that is not reachable yet is reported with its own error, and the client recovers
        /// by itself once it is.
        /// </summary>
        [Fact]
        public async Task WaitForReadyAsync_WhenTheConsumerCannotPinItsPosition_ReportsTheErrorAndRecoversLater()
        {
            // Arrange
            AnswerEveryRequestWith("PONG");

            var brokerIsReachable = false;

            _replyConsumer.QueryWatermarkOffsets = () => Volatile.Read(ref brokerIsReachable)
                ? new WatermarkOffsets(new Offset(0), new Offset(0))
                : throw new KafkaException(ErrorCode.Local_AllBrokersDown);

            using var client = CreateClient(config => config.ReadyTimeout = TimeSpan.FromMilliseconds(300));

            // Act & Assert
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.WaitForReadyAsync());

            var kafkaException = Assert.IsType<KafkaException>(exception.InnerException);

            Assert.Equal(ErrorCode.Local_AllBrokersDown, kafkaException.Error.Code);

            Volatile.Write(ref brokerIsReachable, true);

            var stopwatch = Stopwatch.StartNew();

            string reply = null;

            while (reply is null && stopwatch.Elapsed < TestTimeout)
            {
                try
                {
                    reply = await client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" });
                }
                catch (InvalidOperationException)
                {
                    // Still inside the pause between two attempts.
                }
            }

            Assert.Equal("PONG", reply);
        }

        /// <summary>
        /// The timeout covers the send. A broker that is slow to acknowledge must not stretch the call.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_WhenTheBrokerIsSlowToAcknowledge_TimesOutOnTime()
        {
            // Arrange
            _produce = async (_, _, cancellationToken) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);

                return new DeliveryResult<string, string>();
            };

            using var client = CreateClient();

            await client.WaitForReadyAsync();

            var stopwatch = Stopwatch.StartNew();

            // Act
            var exception = await Assert.ThrowsAsync<TimeoutException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TimeSpan.FromMilliseconds(300)));

            // Assert
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"The call took {stopwatch.Elapsed}.");
            Assert.Contains("was not acknowledged", exception.Message);
            Assert.Equal(0, client.PendingRequestCount);
        }

        [Fact]
        public async Task SendAndReceiveAsync_WithNoReply_TimesOutAndLeavesNothingPending()
        {
            // Arrange
            using var client = CreateClient();

            // Act
            var exception = await Assert.ThrowsAsync<TimeoutException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TimeSpan.FromMilliseconds(300)));

            // Assert
            Assert.Contains("No reply", exception.Message);
            Assert.Equal(0, client.PendingRequestCount);
        }

        [Fact]
        public async Task SendAndReceiveAsync_WhenCancelled_ThrowsAsCancelledAndLeavesNothingPending()
        {
            // Arrange
            using var client = CreateClient();

            using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

            // Act & Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TestTimeout, caller.Token));

            Assert.Equal(0, client.PendingRequestCount);
        }

        /// <summary>
        /// A wait that cannot happen is refused before the request goes out.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-5000)]
        public async Task SendAndReceiveAsync_WithAnInvalidTimeout_ThrowsBeforeSending(int timeoutMilliseconds)
        {
            // Arrange
            using var client = CreateClient();

            // Act & Assert
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TimeSpan.FromMilliseconds(timeoutMilliseconds)));

            Assert.Empty(_requests);
        }

        /// <summary>
        /// A reply that arrived but cannot be read still names its request, so its caller is told now
        /// and not when the timeout runs out.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_WhenTheReplyCannotBeDeserialized_FailsItsCallerAtOnce()
        {
            // Arrange
            _produce = (_, request, _) =>
            {
                var unreadableReply = new ConsumeResult<byte[], byte[]>
                {
                    Topic = ReplyTopic,
                    Partition = 3,
                    Offset = 0,
                    Message = new Message<byte[], byte[]>
                    {
                        Value = [0xFF],
                        Headers = new Headers { { "X-Correlation-Id", request.Headers.GetLastBytes("X-Correlation-Id") } }
                    }
                };

                _replyConsumer.Fail(new ConsumeException(unreadableReply, new Error(ErrorCode.Local_ValueDeserialization)));

                return Task.FromResult(new DeliveryResult<string, string>());
            };

            using var client = CreateClient();

            var stopwatch = Stopwatch.StartNew();

            // Act
            var exception = await Assert.ThrowsAsync<ConsumeException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TestTimeout));

            // Assert
            Assert.Equal(ErrorCode.Local_ValueDeserialization, exception.Error.Code);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"The call took {stopwatch.Elapsed}.");
            Assert.Equal(0, client.PendingRequestCount);
        }

        /// <summary>
        /// An unexpected error while reading replies is followed by a pause, so a persistent one cannot
        /// spin, and the client carries on afterwards.
        /// </summary>
        [Fact]
        public async Task SendAndReceiveAsync_AfterAnUnexpectedConsumeError_PausesAndCarriesOn()
        {
            // Arrange
            AnswerEveryRequestWith("PONG");

            _replyConsumer.Fail(new InvalidOperationException("Unexpected."));

            using var client = CreateClient();

            var stopwatch = Stopwatch.StartNew();

            // Act
            var reply = await client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TestTimeout);

            // Assert
            Assert.Equal("PONG", reply);
            Assert.True(stopwatch.Elapsed > TimeSpan.FromMilliseconds(700), $"The reply arrived after only {stopwatch.Elapsed}.");
        }

        [Fact]
        public async Task SendAndReceiveAsync_SendsACopyAndLeavesTheCallersMessageUntouched()
        {
            // Arrange
            AnswerEveryRequestWith("PONG");

            using var client = CreateClient(config => config.ReplyPartition = 7);

            var message = new Message<string, string>
            {
                Key = "key",
                Value = "ping",
                Headers = new Headers { { "X-Custom", ToBytes("custom") } }
            };

            var sentAt = DateTimeOffset.UtcNow;

            // Act
            await client.SendAndReceiveAsync(message, TimeSpan.FromSeconds(4));

            // Assert
            var header = Assert.Single(message.Headers);

            Assert.Equal("X-Custom", header.Key);

            var (_, request) = Assert.Single(_requests);

            Assert.NotSame(message, request);
            Assert.Equal("key", request.Key);
            Assert.Equal("ping", request.Value);
            Assert.Equal("custom", ToText(request.Headers.GetLastBytes("X-Custom")));
            Assert.Equal(32, ToText(request.Headers.GetLastBytes("X-Correlation-Id")).Length);
            Assert.Equal(ReplyTopic, ToText(request.Headers.GetLastBytes("X-Reply-Topic")));
            Assert.Equal("7", ToText(request.Headers.GetLastBytes("X-Reply-Partition")));

            var expiresAt = DateTimeOffset.FromUnixTimeMilliseconds(
                long.Parse(ToText(request.Headers.GetLastBytes("X-Reply-Expires-At")), CultureInfo.InvariantCulture));

            // Send time plus the timeout of the call, give or take the time the test itself took.
            Assert.InRange(expiresAt, sentAt.AddSeconds(3.9), sentAt.AddSeconds(6));
        }

        [Fact]
        public async Task SendAndReceiveAsync_WithNoRequestTopic_ThrowsUnlessATopicIsGiven()
        {
            // Arrange
            AnswerEveryRequestWith("PONG");

            using var client = CreateClient(config => config.RequestTopic = null);

            // Act & Assert
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }));

            var reply = await client.SendAndReceiveAsync("another-topic", new Message<string, string> { Value = "ping" });

            Assert.Equal("PONG", reply);
            Assert.Equal("another-topic", Assert.Single(_requests).Topic);
        }

        [Fact]
        public async Task Dispose_WithARequestPending_FailsItAsDisposed()
        {
            // Arrange
            var client = CreateClient();

            var pending = client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }, TestTimeout);

            while (client.PendingRequestCount == 0 || _requests.IsEmpty)
            {
                await Task.Delay(10);
            }

            // Act
            client.Dispose();

            // Assert
            await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);
        }

        [Fact]
        public async Task Dispose_CalledTwice_ReleasesWhatTheClientOwnsOnce()
        {
            // Arrange
            var client = CreateClient();

            await client.WaitForReadyAsync();

            // Act
            client.Dispose();
            client.Dispose();

            // Assert
            _replyConsumer.Mock.Verify(consumer => consumer.Dispose(), Times.Once);
            _replyConsumer.Mock.Verify(consumer => consumer.Close(), Times.Never);
            _mockProducer.Verify(producer => producer.Dispose(), Times.Once);

            await Assert.ThrowsAsync<ObjectDisposedException>(
                () => client.SendAndReceiveAsync(new Message<string, string> { Value = "ping" }));

            await Assert.ThrowsAsync<ObjectDisposedException>(() => client.WaitForReadyAsync());
        }

        /// <summary>
        /// Disposing while the consumer is still trying to pin its position must not wait for a pin
        /// that may never come.
        /// </summary>
        [Fact]
        public void Dispose_WhileTheConsumerIsStillPinning_ReturnsPromptly()
        {
            // Arrange
            _replyConsumer.QueryWatermarkOffsets = () => throw new KafkaException(ErrorCode.Local_AllBrokersDown);

            var client = CreateClient();

            Thread.Sleep(300);

            var stopwatch = Stopwatch.StartNew();

            // Act
            client.Dispose();

            // Assert
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Dispose took {stopwatch.Elapsed}.");

            _replyConsumer.Mock.Verify(consumer => consumer.Dispose(), Times.Once);
        }

        #region Helpers

        /// <summary>
        /// Makes the scripted exchange answer each request as soon as it is produced.
        /// </summary>
        private void AnswerEveryRequestWith(string reply)
        {
            _produce = (_, request, _) =>
            {
                _replyConsumer.Reply(
                    new Headers { { "X-Correlation-Id", request.Headers.GetLastBytes("X-Correlation-Id") } },
                    reply);

                return Task.FromResult(new DeliveryResult<string, string>());
            };
        }

        private KafkaRequestClient<string, string, string> CreateClient(Action<KafkaRequestClientConfig> configureClient = null)
        {
            var clientConfig = new KafkaRequestClientConfig
            {
                RequestTopic = RequestTopic,
                ReplyTopic = ReplyTopic,
                ReplyPartition = 3,
                EnableLogging = false
            };

            configureClient?.Invoke(clientConfig);

            var client = new KafkaRequestClient<string, string, string>(
                new KafkaRequestClientOptions<string, string, string>
                {
                    ClientType = typeof(KafkaRequestClient<string, string, string>),
                    ClientConfig = clientConfig,
                    Producer = _mockProducer.Object,
                    ReplyConsumer = _replyConsumer.Mock.Object
                });

            return client;
        }

        #endregion Helpers
    }
}
