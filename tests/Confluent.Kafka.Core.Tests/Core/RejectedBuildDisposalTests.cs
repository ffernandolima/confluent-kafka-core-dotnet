using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Idempotency;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core
{
    /// <summary>
    /// What a builder is given belongs to what it builds. When the build is rejected nothing would
    /// dispose those components, so the builder does.
    /// </summary>
    public sealed class RejectedBuildDisposalTests
    {
        #region Stubs

        private sealed class ReplyHandler : IKafkaReplyHandler<string, string, string>
        {
            public Task<string> HandleAsync(ConsumeResult<string, string> consumeResult, CancellationToken cancellationToken)
                => Task.FromResult("answer");
        }

        #endregion Stubs

        [Fact]
        public void ConsumerBuilder_WhenTheBuildIsRejected_DisposesTheDeadLetterProducer()
        {
            // Arrange
            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

            var builder = new KafkaConsumerBuilder<Null, string>(new KafkaConsumerConfig { EnableDeadLetterTopic = true })
                .WithDeadLetterProducer(mockDeadLetterProducer.Object);

            // Act
            Assert.Throws<KafkaConsumerConfigException>(() => builder.Build());

            // Assert
            mockDeadLetterProducer.Verify(producer => producer.Dispose(), Times.Once);
        }

        [Fact]
        public void WorkerBuilder_WhenTheBuildIsRejected_DisposesWhatItWasGiven()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>();
            var mockRetryProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();
            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();
            var mockIdempotencyHandler = new Mock<IIdempotencyHandler<Null, string>>();

            var builder = new KafkaConsumerWorkerBuilder<Null, string>(new KafkaConsumerWorkerConfig { MaxDegreeOfParallelism = 0 })
                .WithConsumer(mockConsumer.Object)
                .WithRetryProducer(mockRetryProducer.Object)
                .WithDeadLetterProducer(mockDeadLetterProducer.Object)
                .WithIdempotencyHandler(mockIdempotencyHandler.Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>());

            // Act
            Assert.Throws<KafkaConsumerWorkerConfigException>(builder.Build);

            // Assert
            mockConsumer.Verify(consumer => consumer.Dispose(), Times.Once);
            mockRetryProducer.Verify(producer => producer.Dispose(), Times.Once);
            mockDeadLetterProducer.Verify(producer => producer.Dispose(), Times.Once);
            mockIdempotencyHandler.Verify(idempotencyHandler => idempotencyHandler.Dispose(), Times.Once);
        }

        [Fact]
        public void WorkerBuilder_WhenTheBuildSucceeds_DisposesNothing()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>();

            var builder = new KafkaConsumerWorkerBuilder<Null, string>(new KafkaConsumerWorkerConfig { EnableLogging = false })
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>());

            // Act
            var worker = builder.Build();

            // Assert
            mockConsumer.Verify(consumer => consumer.Dispose(), Times.Never);

            worker.Dispose();
        }

        [Fact]
        public void RetryWorkerBuilder_WhenTheBuildIsRejected_DisposesWhatItWasGiven()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>();
            var mockSourceProducer = KafkaMocks.CreateProducer<byte[], byte[]>();
            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

            var builder = new KafkaRetryConsumerWorkerBuilder(new KafkaRetryConsumerWorkerConfig { RetryCount = -1 })
                .WithConsumer(mockConsumer.Object)
                .WithSourceProducer(mockSourceProducer.Object)
                .WithDeadLetterProducer(mockDeadLetterProducer.Object);

            // Act
            Assert.Throws<KafkaRetryConsumerWorkerConfigException>(builder.Build);

            // Assert
            mockConsumer.Verify(consumer => consumer.Dispose(), Times.Once);
            mockSourceProducer.Verify(producer => producer.Dispose(), Times.Once);
            mockDeadLetterProducer.Verify(producer => producer.Dispose(), Times.Once);
        }

        [Fact]
        public void RequestClientBuilder_WhenTheBuildIsRejected_DisposesTheProducerAndTheReplyConsumer()
        {
            // Arrange
            var mockProducer = KafkaMocks.CreateProducer<string, string>();
            var mockReplyConsumer = KafkaMocks.CreateConsumer<byte[], string>(consumerConfig => consumerConfig.EnableAutoCommit = true);

            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(mockProducer.Object)
                .WithReplyConsumer(mockReplyConsumer.Object)
                .WithClientConfiguration(client => client.WithReplyTopic("reply-topic"));

            // Act
            Assert.Throws<KafkaConsumerConfigException>(builder.Build);

            // Assert
            mockProducer.Verify(producer => producer.Dispose(), Times.Once);
            mockReplyConsumer.Verify(consumer => consumer.Dispose(), Times.Once);
        }

        [Fact]
        public void ReplierBuilder_WhenTheBuildIsRejected_DisposesTheProducer()
        {
            // Arrange
            var mockProducer = KafkaMocks.CreateProducer<byte[], string>();

            var builder = new KafkaReplierBuilder<string>()
                .WithProducer(mockProducer.Object)
                .WithReplierConfiguration(replier => replier.WithMaxErrorLength(0));

            // Act
            Assert.Throws<KafkaReplierConfigException>(builder.Build);

            // Assert
            mockProducer.Verify(producer => producer.Dispose(), Times.Once);
        }

        [Fact]
        public void RequestReplyWorkerBuilder_WhenTheBuildIsRejected_DisposesTheConsumerAndTheReplier()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<string, string>();
            var mockReplier = new Mock<IKafkaReplier<string>>();

            var builder = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>()
                .WithConsumer(mockConsumer.Object)
                .WithReplyHandler(new ReplyHandler())
                .WithReplier(mockReplier.Object)
                .WithWorkerConfiguration(worker => worker.WithEnableRetryTopic(true));

            // Act
            Assert.Throws<KafkaConsumerWorkerConfigException>(builder.Build);

            // Assert
            mockConsumer.Verify(consumer => consumer.Dispose(), Times.AtLeastOnce);
            mockReplier.Verify(replier => replier.Dispose(), Times.Once);
        }
    }
}
