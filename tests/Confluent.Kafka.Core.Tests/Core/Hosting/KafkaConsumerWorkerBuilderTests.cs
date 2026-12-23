using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Serialization.JsonCore.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Confluent.Kafka.Core.Tests.Extensions;
using Microsoft.Extensions.Logging;
using Moq;
using System;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class KafkaConsumerWorkerBuilderTests
    {
        private readonly Mock<ILogger> _mockLogger;
        private readonly Mock<ILoggerFactory> _mockLoggerFactory;

        public KafkaConsumerWorkerBuilderTests()
        {
            _mockLogger = new Mock<ILogger>();

            _mockLogger
                .Setup(logger => logger.IsEnabled(LogLevel.Warning))
                .Returns(true);

            _mockLoggerFactory = new Mock<ILoggerFactory>();

            _mockLoggerFactory
                .Setup(factory => factory.CreateLogger(It.IsAny<string>()))
                .Returns(_mockLogger.Object);
        }

        #region Stubs

        public sealed class Order
        {
            public int Id { get; set; }
        }

        #endregion Stubs

        [Fact]
        public void Build_RejectsAConsumerThatWouldNotPoll()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>(consumer => consumer.DefaultTimeout = TimeSpan.Zero);

            var builder = new KafkaConsumerWorkerBuilder<Null, string>()
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>());

            // Act
            var exception = Assert.Throws<KafkaConsumerWorkerConfigException>(builder.Build);

            // Assert
            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(IKafkaConsumerConfig.DefaultTimeout)));
        }

        [Theory]
        [InlineData("Unknown.Namespace.UnknownException", 1)]
        [InlineData("System.InvalidOperationException", 0)]
        public void Build_WarnsOnceAboutRetryTopicExceptionTypeFiltersThatDoNotResolve(string exceptionTypeFilter, int expectedWarnings)
        {
            // Arrange
            var builder = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig
                {
                    EnableRetryTopic = true,
                    RetryTopicExceptionTypeFilters = [exceptionTypeFilter]
                })
                .WithLoggerFactory(_mockLoggerFactory.Object)
                .WithConsumer(KafkaMocks.CreateConsumer<Null, string>().Object)
                .WithRetryProducer(KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>().Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>());

            // Act
            using var worker = builder.Build();

            // Assert
            _mockLogger.VerifyLog(LogLevel.Warning, Times.Exactly(expectedWarnings));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void Build_RejectsADeserializerNoSerializerCanBeDerivedFrom_WhenTheFailedMessageHasToBeProducedAgain(
            bool enableRetryTopic,
            bool enableDeadLetterTopic)
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, Order>();

            Mock.Get(mockConsumer.Object.Options)
                .SetupGet(options => options.ValueDeserializer)
                .Returns(Mock.Of<IDeserializer<Order>>());

            var builder = CreateBuilder(mockConsumer.Object, enableRetryTopic, enableDeadLetterTopic);

            // Act
            var exception = Assert.Throws<KafkaConsumerWorkerConfigException>(builder.Build);

            // Assert
            var result = Assert.Single(exception.Results);

            Assert.Equal([nameof(IKafkaConsumerOptions<Null, Order>.ValueDeserializer)], result.MemberNames);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void Build_AcceptsADeserializerThatIsAlsoASerializer_WhenTheFailedMessageHasToBeProducedAgain(
            bool enableRetryTopic,
            bool enableDeadLetterTopic)
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, Order>();

            Mock.Get(mockConsumer.Object.Options)
                .SetupGet(options => options.ValueDeserializer)
                .Returns(new JsonCoreSerializer<Order>(new JsonSerializerOptions()));

            var builder = CreateBuilder(mockConsumer.Object, enableRetryTopic, enableDeadLetterTopic);

            // Act
            using var worker = builder.Build();

            // Assert
            Assert.NotNull(worker);
        }

        [Fact]
        public void Build_AcceptsADeserializerNoSerializerCanBeDerivedFrom_WhenNoFailedMessageIsProducedAgain()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, Order>();

            Mock.Get(mockConsumer.Object.Options)
                .SetupGet(options => options.ValueDeserializer)
                .Returns(Mock.Of<IDeserializer<Order>>());

            var builder = CreateBuilder(mockConsumer.Object, enableRetryTopic: false, enableDeadLetterTopic: false);

            // Act
            using var worker = builder.Build();

            // Assert
            Assert.NotNull(worker);
        }

        #region Helpers

        private static IKafkaConsumerWorkerBuilder<Null, Order> CreateBuilder(
            IKafkaConsumer<Null, Order> consumer,
            bool enableRetryTopic,
            bool enableDeadLetterTopic)
        {
            var builder = new KafkaConsumerWorkerBuilder<Null, Order>(
                new KafkaConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EnableRetryTopic = enableRetryTopic,
                    EnableDeadLetterTopic = enableDeadLetterTopic
                })
                .WithConsumer(consumer)
                .WithRetryProducer(KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>().Object)
                .WithDeadLetterProducer(KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>().Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, Order>>());

            return builder;
        }

        #endregion Helpers
    }
}
