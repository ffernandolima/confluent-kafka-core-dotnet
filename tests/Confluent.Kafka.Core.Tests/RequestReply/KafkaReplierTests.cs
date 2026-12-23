using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    using static KafkaRequestReplyFakes;

    public sealed class KafkaReplierTests
    {
        private readonly Mock<IKafkaProducer<byte[], string>> _mockProducer = KafkaMocks.CreateProducer<byte[], string>();
        private readonly List<(string Topic, Partition? Partition, Message<byte[], string> Reply)> _replies = [];

        public KafkaReplierTests()
        {
            _mockProducer
                .Setup(producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Partition>(), It.IsAny<Message<byte[], string>>(), It.IsAny<CancellationToken>()))
                .Returns((string topic, Partition partition, Message<byte[], string> reply, CancellationToken _) =>
                {
                    _replies.Add((topic, partition, reply));

                    return Task.FromResult(new DeliveryResult<byte[], string>());
                });

            _mockProducer
                .Setup(producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<byte[], string>>(), It.IsAny<CancellationToken>()))
                .Returns((string topic, Message<byte[], string> reply, CancellationToken _) =>
                {
                    _replies.Add((topic, null, reply));

                    return Task.FromResult(new DeliveryResult<byte[], string>());
                });
        }

        [Fact]
        public async Task ReplyAsync_ProducesToTheTopicAndPartitionTheRequestNames()
        {
            // Arrange
            using var replier = CreateReplier();

            // Act
            await replier.ReplyAsync(CreateRequestHeaders(replyTopic: "orders.reply", replyPartition: "5"), "answer");

            // Assert
            var (topic, partition, reply) = Assert.Single(_replies);

            Assert.Equal("orders.reply", topic);
            Assert.Equal(new Partition(5), partition);
            Assert.Equal("answer", reply.Value);
            Assert.False(reply.Headers.TryGetLastBytes("X-Reply-Error", out _));
        }

        [Fact]
        public async Task ReplyAsync_EchoesTheCorrelationIdByteForByte()
        {
            // Arrange
            var correlationId = Guid.Parse("9f86d081-884c-7d65-9a2f-eaa0c55ad015").ToByteArray();

            var requestHeaders = new Headers
            {
                { "X-Correlation-Id", correlationId },
                { "X-Reply-Topic", ToBytes(ReplyTopic) }
            };

            using var replier = CreateReplier();

            // Act
            await replier.ReplyAsync(requestHeaders, "answer");

            // Assert
            var (_, _, reply) = Assert.Single(_replies);

            Assert.Equal(correlationId, reply.Headers.GetLastBytes("X-Correlation-Id"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("not-a-number")]
        [InlineData("-1")]
        public async Task ReplyAsync_WithoutAUsablePartition_LeavesThePartitionToTheProducer(string replyPartition)
        {
            // Arrange
            using var replier = CreateReplier();

            // Act
            await replier.ReplyAsync(CreateRequestHeaders(replyPartition: replyPartition), "answer");

            // Assert
            var (topic, partition, _) = Assert.Single(_replies);

            Assert.Equal(ReplyTopic, topic);
            Assert.Null(partition);
        }

        [Fact]
        public void CanReply_IsFalseForARequestThatDidNotAskForAReply()
        {
            using var replier = CreateReplier();

            Assert.False(replier.CanReply(null));
            Assert.False(replier.CanReply([]));
            Assert.False(replier.CanReply(CreateRequestHeaders(replyTopic: null)));
            Assert.False(replier.CanReply(CreateRequestHeaders(replyTopic: " ")));
            Assert.False(replier.CanReply(CreateRequestHeaders(correlationId: null)));

            Assert.True(replier.CanReply(CreateRequestHeaders()));
        }

        [Fact]
        public async Task ReplyAsync_ToARequestThatCannotBeRepliedTo_Throws()
        {
            using var replier = CreateReplier();

            await Assert.ThrowsAsync<ArgumentNullException>(() => replier.ReplyAsync(null, "answer"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => replier.ReplyAsync(CreateRequestHeaders(correlationId: null), "answer"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => replier.ReplyAsync(CreateRequestHeaders(replyTopic: null), "answer"));

            Assert.Empty(_replies);
        }

        [Fact]
        public async Task ReplyTopicFilter_RejectsTopicsItDoesNotAccept()
        {
            // Arrange
            using var replier = CreateReplier(config => config.ReplyTopicFilter = topic => topic.EndsWith(".reply", StringComparison.Ordinal));

            var accepted = CreateRequestHeaders(replyTopic: "orders.reply");
            var rejected = CreateRequestHeaders(replyTopic: "payments");

            // Act & Assert
            Assert.True(replier.CanReply(accepted));
            Assert.False(replier.CanReply(rejected));

            await Assert.ThrowsAsync<InvalidOperationException>(() => replier.ReplyAsync(rejected, "answer"));

            Assert.Empty(_replies);
        }

        [Fact]
        public async Task ReplyErrorAsync_SendsTheExceptionTypeAndMessageByDefault()
        {
            // Arrange
            using var replier = CreateReplier();

            // Act
            await replier.ReplyErrorAsync(CreateRequestHeaders(), new InvalidOperationException("boom"));

            // Assert
            var (_, _, reply) = Assert.Single(_replies);

            Assert.Null(reply.Value);
            Assert.Equal("InvalidOperationException: boom", ToText(reply.Headers.GetLastBytes("X-Reply-Error")));
        }

        [Fact]
        public async Task ReplyErrorAsync_TruncatesALongDefaultMessage()
        {
            // Arrange
            using var replier = CreateReplier();

            // Act
            await replier.ReplyErrorAsync(CreateRequestHeaders(), new InvalidOperationException(new string('x', 5000)));

            // Assert
            var (_, _, reply) = Assert.Single(_replies);

            Assert.Equal(1024, ToText(reply.Headers.GetLastBytes("X-Reply-Error")).Length);
        }

        [Fact]
        public async Task ReplyErrorAsync_WithAnErrorFormatter_SendsItsOutput()
        {
            // Arrange
            using var replier = CreateReplier(config => config.ErrorFormatter = _ => "Order could not be placed.");

            // Act
            await replier.ReplyErrorAsync(CreateRequestHeaders(), new InvalidOperationException("internal detail"));

            // Assert
            var (_, _, reply) = Assert.Single(_replies);

            Assert.Equal("Order could not be placed.", ToText(reply.Headers.GetLastBytes("X-Reply-Error")));
        }

        [Fact]
        public async Task ReplyErrorAsync_CutsAnyErrorTextAtTheConfiguredLength()
        {
            // Arrange
            using var replier = CreateReplier(config =>
            {
                config.ErrorFormatter = _ => new string('y', 3000);
                config.MaxErrorLength = 2000;
            });

            // Act
            await replier.ReplyErrorAsync(CreateRequestHeaders(), new InvalidOperationException("internal detail"));

            // Assert
            var (_, _, reply) = Assert.Single(_replies);

            Assert.Equal(2000, ToText(reply.Headers.GetLastBytes("X-Reply-Error")).Length);
        }

        [Fact]
        public async Task ReplyErrorAsync_WhenTheReplyCannotBeProduced_GivesUpAfterTheErrorReplyTimeout()
        {
            // Arrange
            _mockProducer
                .Setup(producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Partition>(), It.IsAny<Message<byte[], string>>(), It.IsAny<CancellationToken>()))
                .Returns(async (string _, Partition _, Message<byte[], string> _, CancellationToken cancellationToken) =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

                    return new DeliveryResult<byte[], string>();
                });

            using var replier = CreateReplier(config => config.ErrorReplyTimeout = TimeSpan.FromMilliseconds(200));

            // Act & Assert
            var replyTask = replier.ReplyErrorAsync(CreateRequestHeaders(), new InvalidOperationException("boom"));

            var completedTask = await Task.WhenAny(replyTask, Task.Delay(TimeSpan.FromSeconds(10)));

            Assert.Same(replyTask, completedTask);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => replyTask);
        }

        [Fact]
        public async Task ReplyAsync_CopiesTheTraceContextOfTheRequest()
        {
            // Arrange
            const string traceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

            var requestHeaders = CreateRequestHeaders();

            requestHeaders.Add("traceparent", ToBytes(traceParent));

            using var replier = CreateReplier();

            // Act
            await replier.ReplyAsync(requestHeaders, "answer");

            // Assert
            var (_, _, reply) = Assert.Single(_replies);

            Assert.Equal(traceParent, ToText(reply.Headers.GetLastBytes("traceparent")));
        }

        [Fact]
        public void IsExpired_IsFalseWhenTheRequestCarriesNoUsableExpiry()
        {
            using var replier = CreateReplier();

            Assert.False(replier.IsExpired(null));
            Assert.False(replier.IsExpired(CreateRequestHeaders()));
            Assert.False(replier.IsExpired(CreateRequestHeaders(replyExpiresAt: "not-a-number")));
            Assert.False(replier.IsExpired(CreateRequestHeaders(replyExpiresAt: "-1")));
        }

        [Fact]
        public void IsExpired_ComparesTheExpiryAgainstTheTolerance()
        {
            using var replier = CreateReplier(config => config.RequestExpiryTolerance = TimeSpan.FromSeconds(30));

            var now = DateTimeOffset.UtcNow;

            Assert.False(replier.IsExpired(CreateRequestHeaders(replyExpiresAt: ToUnixMilliseconds(now.AddSeconds(5)))));
            Assert.False(replier.IsExpired(CreateRequestHeaders(replyExpiresAt: ToUnixMilliseconds(now.AddSeconds(-10)))));

            Assert.True(replier.IsExpired(CreateRequestHeaders(replyExpiresAt: ToUnixMilliseconds(now.AddSeconds(-60)))));
        }

        [Fact]
        public void IsExpired_IsAlwaysFalseWhenTheToleranceIsTurnedOff()
        {
            using var replier = CreateReplier(config => config.RequestExpiryTolerance = null);

            var longAgo = ToUnixMilliseconds(DateTimeOffset.UtcNow.AddHours(-1));

            Assert.False(replier.IsExpired(CreateRequestHeaders(replyExpiresAt: longAgo)));
        }

        [Fact]
        public async Task Dispose_DisposesTheProducerOnce()
        {
            // Arrange
            var replier = CreateReplier();

            // Act
            replier.Dispose();
            replier.Dispose();

            // Assert
            _mockProducer.Verify(producer => producer.Dispose(), Times.Once);

            Assert.Throws<ObjectDisposedException>(() => replier.CanReply(CreateRequestHeaders()));

            await Assert.ThrowsAsync<ObjectDisposedException>(() => replier.ReplyAsync(CreateRequestHeaders(), "answer"));
        }

        [Fact]
        public void Build_ValidatesWhatTheBuilderWasGiven()
        {
            Assert.Throws<InvalidOperationException>(() => new KafkaReplierBuilder<string>().Build());

            Assert.Throws<KafkaReplierConfigException>(() => new KafkaReplierBuilder<string>()
                .WithProducer(_mockProducer.Object)
                .WithReplierConfiguration(config => config.WithRequestExpiryTolerance(TimeSpan.FromSeconds(-1)))
                .Build());

            Assert.Throws<KafkaReplierConfigException>(() => new KafkaReplierBuilder<string>()
                .WithProducer(_mockProducer.Object)
                .WithReplierConfiguration(config => config.WithHeaderNames(new KafkaReplyHeaderNames { CorrelationId = " " }))
                .Build());

            Assert.Throws<KafkaReplierConfigException>(() => new KafkaReplierBuilder<string>()
                .WithProducer(_mockProducer.Object)
                .WithReplierConfiguration(config => config.WithMaxErrorLength(0))
                .Build());

            Assert.Throws<KafkaReplierConfigException>(() => new KafkaReplierBuilder<string>()
                .WithProducer(_mockProducer.Object)
                .WithReplierConfiguration(config => config.WithErrorReplyTimeout(TimeSpan.Zero))
                .Build());

            Assert.Throws<InvalidOperationException>(() => new KafkaReplierBuilder<string>()
                .WithProducer(_mockProducer.Object)
                .WithProducer(_mockProducer.Object));

            using var replier = new KafkaReplierBuilder<string>()
                .WithProducer(_mockProducer.Object)
                .Build();

            Assert.True(replier.CanReply(CreateRequestHeaders()));
        }

        #region Helpers

        private KafkaReplier<string> CreateReplier(Action<KafkaReplierConfig> configureReplier = null)
        {
            var replierConfig = new KafkaReplierConfig();

            configureReplier?.Invoke(replierConfig);

            var replier = new KafkaReplier<string>(
                new KafkaReplierOptions<string>
                {
                    ReplierType = typeof(KafkaReplier<string>),
                    ReplierConfig = replierConfig,
                    Producer = _mockProducer.Object
                });

            return replier;
        }

        #endregion Helpers
    }
}
