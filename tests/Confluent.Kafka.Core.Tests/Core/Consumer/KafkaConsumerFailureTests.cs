using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Consumer.Internal;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Retry.Polly;
using Confluent.Kafka.Core.Retry.Polly.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Consumer
{
    public sealed class KafkaConsumerFailureTests
    {
        private const string Topic = "failure-test-topic";

        private static readonly TimeSpan BatchTimeout = TimeSpan.FromMilliseconds(200);

        private readonly Mock<IConsumer<Null, string>> _mockUnderlyingConsumer = new();
        private readonly Mock<IKafkaProducer<byte[], KafkaMetadataMessage>> _mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

        #region Stubs

        // Hands the consumer a mocked client, so no librdkafka handle is created.
        private sealed class StubConsumerBuilder<TKey, TValue>(IKafkaConsumerConfig consumerConfig, IConsumer<TKey, TValue> underlyingConsumer) :
            KafkaConsumerBuilder<TKey, TValue>(consumerConfig),
            IConsumerBuilder<TKey, TValue>
        {
            IConsumer<TKey, TValue> IConsumerBuilder<TKey, TValue>.Build() => underlyingConsumer;
        }

        #endregion Stubs

        [Fact]
        public void ConsumeBatch_WhenALaterConsumeFails_ReturnsWhatWasReadAndThrowsOnTheNextCall()
        {
            // Arrange
            var consumeResult = CreateConsumeResult(offset: 0);

            _mockUnderlyingConsumer
                .SetupSequence(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Returns(consumeResult)
                .Throws(new KafkaException(ErrorCode.Local_Fail));

            using var consumer = CreateConsumer();

            // Act
            var consumeResults = consumer.ConsumeBatch(batchSize: 10, BatchTimeout);

            var exception = Record.Exception(() => consumer.ConsumeBatch(batchSize: 10, BatchTimeout));

            var consumeResultsAfterTheFailure = consumer.ConsumeBatch(batchSize: 10, BatchTimeout);

            // Assert
            Assert.Same(consumeResult, Assert.Single(consumeResults));

            Assert.Equal(ErrorCode.Local_Fail, Assert.IsType<KafkaException>(exception).Error.Code);

            Assert.Empty(consumeResultsAfterTheFailure);
        }

        [Fact]
        public void ConsumeBatch_WhenTheFailureIsKept_ThrowsItBeforeConsuming()
        {
            // Arrange
            _mockUnderlyingConsumer
                .SetupSequence(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Returns(CreateConsumeResult(offset: 0))
                .Throws(new KafkaException(ErrorCode.Local_Fail));

            using var consumer = CreateConsumer();

            consumer.ConsumeBatch(batchSize: 10, BatchTimeout);

            // Act
            Assert.Throws<KafkaException>(() => consumer.ConsumeBatch(batchSize: 10, BatchTimeout));

            // Assert
            _mockUnderlyingConsumer.Verify(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()), Times.Exactly(2));
        }

        [Fact]
        public void ConsumeBatch_WhenTheFirstConsumeFails_ThrowsAtOnce()
        {
            // Arrange
            var consumeResult = CreateConsumeResult(offset: 0);

            _mockUnderlyingConsumer
                .SetupSequence(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Throws(new KafkaException(ErrorCode.Local_Fail))
                .Returns(consumeResult);

            using var consumer = CreateConsumer();

            // Act
            var exception = Record.Exception(() => consumer.ConsumeBatch(batchSize: 1, BatchTimeout));

            var consumeResults = consumer.ConsumeBatch(batchSize: 1, BatchTimeout);

            // Assert
            Assert.IsType<KafkaException>(exception);

            Assert.Same(consumeResult, Assert.Single(consumeResults));
        }

        [Fact]
        public void Consume_WhenTheDeadLetterMessageIsProduced_CommitsPastTheRecord()
        {
            // Arrange
            _mockUnderlyingConsumer
                .Setup(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Throws(CreateConsumeException(ErrorCode.Local_ValueDeserialization, offset: 7));

            using var consumer = CreateConsumer(
                consumerConfig => consumerConfig.EnableDeadLetterTopic = true,
                builder => builder.WithDeadLetterProducer(_mockDeadLetterProducer.Object));

            // Act
            Assert.Throws<ConsumeException>(() => consumer.Consume(millisecondsTimeout: 100));

            // Assert
            _mockUnderlyingConsumer.Verify(
                underlyingConsumer => underlyingConsumer.Commit(
                    It.Is<IEnumerable<TopicPartitionOffset>>(offsets => offsets.Single().Offset == 8)),
                Times.Once);
        }

        [Fact]
        public void Consume_WhenTheDeadLetterMessageCannotBeProduced_DoesNotCommitPastTheRecord()
        {
            // Arrange
            _mockDeadLetterProducer
                .Setup(producer => producer.Produce(
                    It.IsAny<string>(),
                    It.IsAny<Message<byte[], KafkaMetadataMessage>>(),
                    It.IsAny<Action<DeliveryReport<byte[], KafkaMetadataMessage>>>()))
                .Throws(new KafkaException(ErrorCode.Local_QueueFull));

            _mockUnderlyingConsumer
                .Setup(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Throws(CreateConsumeException(ErrorCode.Local_ValueDeserialization, offset: 7));

            using var consumer = CreateConsumer(
                consumerConfig => consumerConfig.EnableDeadLetterTopic = true,
                builder => builder.WithDeadLetterProducer(_mockDeadLetterProducer.Object));

            // Act
            Assert.Throws<ConsumeException>(() => consumer.Consume(millisecondsTimeout: 100));

            // Assert
            _mockUnderlyingConsumer.Verify(
                underlyingConsumer => underlyingConsumer.Commit(It.IsAny<IEnumerable<TopicPartitionOffset>>()),
                Times.Never);
        }

        [Fact]
        public void Consume_WhenARecordFailsToDeserialize_SendsItToTheDeadLetterTopicInsteadOfReadingTheNextOne()
        {
            // Arrange
            var nextConsumeResult = CreateConsumeResult(offset: 8);

            _mockUnderlyingConsumer
                .SetupSequence(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Throws(CreateConsumeException(ErrorCode.Local_ValueDeserialization, offset: 7))
                .Returns(nextConsumeResult);

            using var consumer = CreateConsumer(
                consumerConfig =>
                {
                    consumerConfig.EnableRetryOnFailure = true;
                    consumerConfig.EnableDeadLetterTopic = true;
                },
                builder => builder
                    .WithRetryHandler(CreateRetryHandler())
                    .WithDeadLetterProducer(_mockDeadLetterProducer.Object));

            // Act
            var exception = Assert.Throws<ConsumeException>(() => consumer.Consume(millisecondsTimeout: 100));

            var consumeResult = consumer.Consume(millisecondsTimeout: 100);

            // Assert
            Assert.Equal(7, exception.ConsumerRecord.Offset.Value);

            Assert.Same(nextConsumeResult, consumeResult);

            _mockDeadLetterProducer.Verify(
                producer => producer.Produce(
                    $"{Topic}.DeadLetter",
                    It.Is<Message<byte[], KafkaMetadataMessage>>(message => message.Value.SourceOffset == 7),
                    It.IsAny<Action<DeliveryReport<byte[], KafkaMetadataMessage>>>()),
                Times.Once);
        }

        [Fact]
        public void Consume_WhenTheFailureIsNotADeserializationOne_ConsumesAgain()
        {
            // Arrange
            var consumeResult = CreateConsumeResult(offset: 7);

            _mockUnderlyingConsumer
                .SetupSequence(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Throws(CreateConsumeException(ErrorCode.Local_Transport, offset: Offset.Unset))
                .Returns(consumeResult);

            using var consumer = CreateConsumer(
                consumerConfig => consumerConfig.EnableRetryOnFailure = true,
                builder => builder.WithRetryHandler(CreateRetryHandler()));

            // Act
            var retriedConsumeResult = consumer.Consume(millisecondsTimeout: 100);

            // Assert
            Assert.Same(consumeResult, retriedConsumeResult);

            _mockUnderlyingConsumer.Verify(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()), Times.Exactly(2));
        }

        [Fact]
        public void Consume_WhenAnInterceptorThrows_DoesNotReadTheNextRecord()
        {
            // Arrange
            _mockUnderlyingConsumer
                .SetupSequence(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()))
                .Returns(CreateConsumeResult(offset: 7))
                .Returns(CreateConsumeResult(offset: 8));

            var mockInterceptor = new Mock<IKafkaConsumerInterceptor<Null, string>>();

            mockInterceptor
                .Setup(interceptor => interceptor.OnConsume(It.IsAny<IKafkaConsumerInterceptorContext<Null, string>>()))
                .Throws(new InvalidOperationException("Interception failed."));

            using var consumer = CreateConsumer(
                consumerConfig =>
                {
                    consumerConfig.EnableRetryOnFailure = true;
                    consumerConfig.EnableInterceptorExceptionPropagation = true;
                },
                builder => builder
                    .WithRetryHandler(CreateRetryHandler())
                    .WithInterceptor(mockInterceptor.Object));

            // Act
            Assert.Throws<InvalidOperationException>(() => consumer.Consume(millisecondsTimeout: 100));

            // Assert
            _mockUnderlyingConsumer.Verify(underlyingConsumer => underlyingConsumer.Consume(It.IsAny<int>()), Times.Once);
        }

        #region Helpers

        private IKafkaConsumer<Null, string> CreateConsumer(
            Action<KafkaConsumerConfig> configureConsumer = null,
            Action<IKafkaConsumerBuilder<Null, string>> configureBuilder = null)
        {
            var consumerConfig = new KafkaConsumerConfig
            {
                BootstrapServers = "localhost:9092",
                GroupId = "test-group",
                EnableAutoCommit = false,
                EnableLogging = false,
                EnableDiagnostics = false
            };

            configureConsumer?.Invoke(consumerConfig);

            var builder = new StubConsumerBuilder<Null, string>(consumerConfig, _mockUnderlyingConsumer.Object);

            configureBuilder?.Invoke(builder);

            var consumer = builder.Build();

            return consumer;
        }

        private static PollyRetryHandler<Null, string> CreateRetryHandler()
            => new(
                loggerFactory: null,
                new PollyRetryHandlerOptions
                {
                    RetryCount = 1,
                    EnableLogging = false
                });

        private static ConsumeResult<Null, string> CreateConsumeResult(long offset)
            => new()
            {
                Topic = Topic,
                Partition = 0,
                Offset = offset,
                Message = new Message<Null, string> { Value = "value", Headers = [] }
            };

        private static ConsumeException CreateConsumeException(ErrorCode errorCode, long offset)
            => new(
                new ConsumeResult<byte[], byte[]>
                {
                    Topic = Topic,
                    Partition = 0,
                    Offset = offset,
                    Message = new Message<byte[], byte[]> { Value = [1, 2, 3], Headers = [] }
                },
                new Error(errorCode));

        #endregion Helpers
    }
}
