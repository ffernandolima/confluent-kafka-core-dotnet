using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Consumer.Internal;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.RequestReply;
using Moq;
using System;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Consumer
{
    public sealed class KafkaConsumerDefaultConfigurationTests
    {
        [Fact]
        public void WithDefaultConsumerConfiguration_WhenTheConsumerWasNotConfigured_AppliesTheDefaults()
        {
            // Arrange
            IKafkaConsumerBuilder<string, string> consumerBuilder = new KafkaConsumerBuilder<string, string>();

            // Act
            consumerBuilder.WithDefaultConsumerConfiguration(ApplyDefaults);

            // Assert
            AssertDefaultsApplied(consumerBuilder);
        }

        [Fact]
        public void WithDefaultConsumerConfiguration_WhenTheConsumerWasConfigured_KeepsTheCallerConfiguration()
        {
            // Arrange
            IKafkaConsumerBuilder<string, string> consumerBuilder = new KafkaConsumerBuilder<string, string>();

            ConfigureAgainstTheDefaults(consumerBuilder);

            // Act
            consumerBuilder.WithDefaultConsumerConfiguration(ApplyDefaults);

            // Assert
            AssertCallerConfigurationKept(consumerBuilder);
        }

        [Fact]
        public void WithDefaultConsumerConfiguration_WhenTheDefaultsWereApplied_CountsAsTheConsumerConfiguration()
        {
            // Arrange
            IKafkaConsumerBuilder<string, string> consumerBuilder = new KafkaConsumerBuilder<string, string>();

            consumerBuilder.WithDefaultConsumerConfiguration(ApplyDefaults);

            // Act & Assert
            var exception = Assert.Throws<InvalidOperationException>(
                () => consumerBuilder.WithConsumerConfiguration(ApplyDefaults));

            Assert.Equal("Consumer may not be configured more than once.", exception.Message);
        }

        [Fact]
        public void WithDefaultConsumerConfiguration_WhenTheDefaultsFail_LetsTheFailureThrough()
        {
            // Arrange
            IKafkaConsumerBuilder<string, string> consumerBuilder = new KafkaConsumerBuilder<string, string>();

            // Act & Assert
            Assert.Throws<InvalidOperationException>(
                () => consumerBuilder.WithDefaultConsumerConfiguration(
                    _ => throw new InvalidOperationException("Consumer may not be configured more than once.")));
        }

        [Fact]
        public void WithDefaultConsumerConfiguration_WithABuilderOfAnotherType_Throws()
        {
            // Arrange
            var consumerBuilder = new Mock<IKafkaConsumerBuilder<string, string>>().Object;

            // Act & Assert
            Assert.Throws<InvalidCastException>(() => consumerBuilder.WithDefaultConsumerConfiguration(ApplyDefaults));
        }

        [Fact]
        public void ConsumerWorker_WithConsumer_WhenTheConsumerWasNotConfigured_AppliesTheDefaults()
        {
            // Arrange
            var workerBuilder = new KafkaConsumerWorkerBuilder<string, string>();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<string, string>(
                configureConsumer => workerBuilder.WithConsumer(configureConsumer));

            // Assert
            AssertDefaultsApplied(consumerBuilder);
        }

        [Fact]
        public void ConsumerWorker_WithConsumer_WhenTheConsumerWasConfigured_KeepsTheCallerConfiguration()
        {
            // Arrange
            var workerBuilder = new KafkaConsumerWorkerBuilder<string, string>();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<string, string>(
                configureConsumer => workerBuilder.WithConsumer(configureConsumer),
                ConfigureAgainstTheDefaults);

            // Assert
            AssertCallerConfigurationKept(consumerBuilder);
        }

        [Fact]
        public void RetryConsumerWorker_WithConsumer_WhenTheConsumerWasNotConfigured_AppliesTheDefaults()
        {
            // Arrange
            var workerBuilder = new KafkaRetryConsumerWorkerBuilder();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<byte[], KafkaMetadataMessage>(
                configureConsumer => workerBuilder.WithConsumer(configureConsumer));

            // Assert
            AssertDefaultsApplied(consumerBuilder);
        }

        [Fact]
        public void RetryConsumerWorker_WithConsumer_WhenTheConsumerWasConfigured_KeepsTheCallerConfiguration()
        {
            // Arrange
            var workerBuilder = new KafkaRetryConsumerWorkerBuilder();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<byte[], KafkaMetadataMessage>(
                configureConsumer => workerBuilder.WithConsumer(configureConsumer),
                ConfigureAgainstTheDefaults);

            // Assert
            AssertCallerConfigurationKept(consumerBuilder);
        }

        [Fact]
        public void RequestClient_WithReplyConsumer_WhenTheConsumerWasNotConfigured_AppliesTheDefaults()
        {
            // Arrange
            var clientBuilder = new KafkaRequestClientBuilder<string, string, string>();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<byte[], string>(
                configureConsumer => clientBuilder.WithReplyConsumer(configureConsumer));

            // Assert
            AssertDefaultsApplied(consumerBuilder);
        }

        [Fact]
        public void RequestClient_WithReplyConsumer_WhenTheConsumerWasConfigured_KeepsTheCallerConfiguration()
        {
            // Arrange
            var clientBuilder = new KafkaRequestClientBuilder<string, string, string>();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<byte[], string>(
                configureConsumer => clientBuilder.WithReplyConsumer(configureConsumer),
                ConfigureAgainstTheDefaults);

            // Assert
            AssertCallerConfigurationKept(consumerBuilder);
        }

        [Fact]
        public void RequestReplyConsumerWorker_WithConsumer_WhenTheConsumerWasNotConfigured_AppliesTheDefaults()
        {
            // Arrange
            var workerBuilder = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<string, string>(
                configureConsumer => workerBuilder.WithConsumer(configureConsumer));

            // Assert
            AssertDefaultsApplied(consumerBuilder);
        }

        [Fact]
        public void RequestReplyConsumerWorker_WithConsumer_WhenTheConsumerWasConfigured_KeepsTheCallerConfiguration()
        {
            // Arrange
            var workerBuilder = new KafkaRequestReplyConsumerWorkerBuilder<string, string, string>();

            // Act
            var consumerBuilder = CaptureConsumerBuilder<string, string>(
                configureConsumer => workerBuilder.WithConsumer(configureConsumer),
                ConfigureAgainstTheDefaults);

            // Assert
            AssertCallerConfigurationKept(consumerBuilder);
        }

        #region Helpers

        // No bootstrap servers are given, so the consumer fails its own validation right after it is
        // configured and before a client is created. The builder is captured on the way.
        private static IKafkaConsumerBuilder<TKey, TValue> CaptureConsumerBuilder<TKey, TValue>(
            Action<Action<IKafkaConsumerBuilder<TKey, TValue>>> withConsumer,
            Action<IKafkaConsumerBuilder<TKey, TValue>> configureConsumer = null)
        {
            IKafkaConsumerBuilder<TKey, TValue> capturedBuilder = null;

            Assert.Throws<KafkaConsumerConfigException>(() => withConsumer.Invoke(builder =>
            {
                capturedBuilder = builder;

                configureConsumer?.Invoke(builder);
            }));

            Assert.NotNull(capturedBuilder);

            return capturedBuilder;
        }

        private static void ApplyDefaults(IKafkaConsumerConfigBuilder builder)
        {
            builder.WithEnableAutoCommit(false);
            builder.WithCommitAfterConsuming(false);
            builder.WithEnableAutoOffsetStore(false);
        }

        private static void ConfigureAgainstTheDefaults<TKey, TValue>(IKafkaConsumerBuilder<TKey, TValue> consumerBuilder)
        {
            consumerBuilder.WithConsumerConfiguration(builder =>
            {
                builder.WithEnableAutoCommit(true);
                builder.WithCommitAfterConsuming(true);
                builder.WithEnableAutoOffsetStore(true);
            });
        }

        private static void AssertDefaultsApplied<TKey, TValue>(IKafkaConsumerBuilder<TKey, TValue> consumerBuilder)
        {
            Assert.False(consumerBuilder.ConsumerConfig.EnableAutoCommit);
            Assert.False(consumerBuilder.ConsumerConfig.CommitAfterConsuming);
            Assert.False(consumerBuilder.ConsumerConfig.EnableAutoOffsetStore);
        }

        private static void AssertCallerConfigurationKept<TKey, TValue>(IKafkaConsumerBuilder<TKey, TValue> consumerBuilder)
        {
            Assert.True(consumerBuilder.ConsumerConfig.EnableAutoCommit);
            Assert.True(consumerBuilder.ConsumerConfig.CommitAfterConsuming);
            Assert.True(consumerBuilder.ConsumerConfig.EnableAutoOffsetStore);
        }

        #endregion Helpers
    }
}
