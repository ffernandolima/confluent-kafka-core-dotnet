using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Serialization.JsonCore.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class KafkaRetryConsumerWorkerBuilderTests
    {
        [Fact]
        public void Build_RejectsAConsumerThatWouldNotPoll()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>(consumer => consumer.DefaultTimeout = TimeSpan.Zero);

            var builder = new KafkaRetryConsumerWorkerBuilder()
                .WithConsumer(mockConsumer.Object)
                .WithSourceProducer(KafkaMocks.CreateProducer<byte[], byte[]>().Object);

            // Act
            var exception = Assert.Throws<KafkaRetryConsumerWorkerConfigException>(builder.Build);

            // Assert
            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(IKafkaConsumerConfig.DefaultTimeout)));
        }

        [Fact]
        public void Build_RejectsADeserializerNoSerializerCanBeDerivedFrom_WhenTheDeadLetterTopicIsEnabled()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>();

            Mock.Get(mockConsumer.Object.Options)
                .SetupGet(options => options.ValueDeserializer)
                .Returns(Mock.Of<IDeserializer<KafkaMetadataMessage>>());

            var builder = CreateBuilder(mockConsumer.Object, enableDeadLetterTopic: true);

            // Act
            var exception = Assert.Throws<KafkaRetryConsumerWorkerConfigException>(builder.Build);

            // Assert
            var result = Assert.Single(exception.Results);

            Assert.Equal([nameof(IKafkaConsumerOptions<byte[], KafkaMetadataMessage>.ValueDeserializer)], result.MemberNames);
        }

        [Fact]
        public void Build_AcceptsADeserializerThatIsAlsoASerializer_WhenTheDeadLetterTopicIsEnabled()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>();

            Mock.Get(mockConsumer.Object.Options)
                .SetupGet(options => options.ValueDeserializer)
                .Returns(new JsonCoreSerializer<KafkaMetadataMessage>(new JsonSerializerOptions()));

            var builder = CreateBuilder(mockConsumer.Object, enableDeadLetterTopic: true);

            // Act
            using var worker = builder.Build();

            // Assert
            Assert.NotNull(worker);
        }

        [Fact]
        public void Build_AcceptsADeserializerNoSerializerCanBeDerivedFrom_WhenTheDeadLetterTopicIsDisabled()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>();

            Mock.Get(mockConsumer.Object.Options)
                .SetupGet(options => options.ValueDeserializer)
                .Returns(Mock.Of<IDeserializer<KafkaMetadataMessage>>());

            var builder = CreateBuilder(mockConsumer.Object, enableDeadLetterTopic: false);

            // Act
            using var worker = builder.Build();

            // Assert
            Assert.NotNull(worker);
        }

        #region Helpers

        private static IKafkaRetryConsumerWorkerBuilder CreateBuilder(
            IKafkaConsumer<byte[], KafkaMetadataMessage> consumer,
            bool enableDeadLetterTopic)
        {
            var builder = new KafkaRetryConsumerWorkerBuilder(
                new KafkaRetryConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EnableDeadLetterTopic = enableDeadLetterTopic
                })
                .WithConsumer(consumer)
                .WithSourceProducer(KafkaMocks.CreateProducer<byte[], byte[]>().Object)
                .WithDeadLetterProducer(KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>().Object);

            return builder;
        }

        #endregion Helpers
    }
}
