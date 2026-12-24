using Confluent.Kafka.Core.Hosting.Retry;
using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class KafkaRetryConsumerWorkerConfigTests
    {
        public static TheoryData<string, Action<KafkaRetryConsumerWorkerConfig, TimeSpan>> Delays => new()
        {
            { nameof(KafkaRetryConsumerWorkerConfig.EmptyTopicDelay), (config, delay) => config.EmptyTopicDelay = delay },
            { nameof(KafkaRetryConsumerWorkerConfig.NotEmptyTopicDelay), (config, delay) => config.NotEmptyTopicDelay = delay },
            { nameof(KafkaRetryConsumerWorkerConfig.UnavailableProcessingSlotsDelay), (config, delay) => config.UnavailableProcessingSlotsDelay = delay },
            { nameof(KafkaRetryConsumerWorkerConfig.ExceptionDelay), (config, delay) => config.ExceptionDelay = delay },
            { nameof(KafkaRetryConsumerWorkerConfig.PendingProcessingDelay), (config, delay) => config.PendingProcessingDelay = delay },
            { nameof(KafkaRetryConsumerWorkerConfig.FaultedMessageRedeliveryDelay), (config, delay) => config.FaultedMessageRedeliveryDelay = delay },
            { nameof(KafkaRetryConsumerWorkerConfig.RetryTopicDelay), (config, delay) => config.RetryTopicDelay = delay }
        };

        [Theory]
        [MemberData(nameof(Delays))]
        public void Validate_WithANegativeDelay_ReportsTheDelay(string delayName, Action<KafkaRetryConsumerWorkerConfig, TimeSpan> setDelay)
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig();

            setDelay.Invoke(workerConfig, TimeSpan.FromSeconds(-5));

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            var result = Assert.Single(results);

            Assert.Equal($"{delayName} cannot be negative.", result.ErrorMessage);
            Assert.Equal(delayName, Assert.Single(result.MemberNames));
        }

        [Theory]
        [MemberData(nameof(Delays))]
        public void Validate_WithAnInfiniteDelay_ReportsTheDelayAsInfinite(string delayName, Action<KafkaRetryConsumerWorkerConfig, TimeSpan> setDelay)
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig();

            setDelay.Invoke(workerConfig, Timeout.InfiniteTimeSpan);

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            var result = Assert.Single(results);

            Assert.Equal($"{delayName} cannot be infinite.", result.ErrorMessage);
            Assert.Equal(delayName, Assert.Single(result.MemberNames));
        }

        [Theory]
        [MemberData(nameof(Delays))]
        public void Validate_WithADelayOfZero_ReportsNothing(string delayName, Action<KafkaRetryConsumerWorkerConfig, TimeSpan> setDelay)
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig();

            setDelay.Invoke(workerConfig, TimeSpan.Zero);

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            Assert.DoesNotContain(results, result => result.MemberNames.Contains(delayName));
        }

        [Fact]
        public void Validate_WithRedeliveryAndCommitOfFaultedMessages_ReportsBoth()
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig
            {
                CommitFaultedMessages = true,
                RedeliverFaultedMessages = true
            };

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            var result = Assert.Single(results);

            Assert.Equal(
                $"{nameof(KafkaRetryConsumerWorkerConfig.RedeliverFaultedMessages)} cannot be enabled together with {nameof(KafkaRetryConsumerWorkerConfig.CommitFaultedMessages)}.",
                result.ErrorMessage);

            Assert.Equal(
                [nameof(KafkaRetryConsumerWorkerConfig.RedeliverFaultedMessages), nameof(KafkaRetryConsumerWorkerConfig.CommitFaultedMessages)],
                result.MemberNames);
        }

        [Fact]
        public void Validate_WithRedeliveryOfFaultedMessagesAlone_ReportsNothing()
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig { RedeliverFaultedMessages = true };

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            Assert.Empty(results);
        }

        [Fact]
        public void Validate_WithANegativeRetryCount_ReportsTheRetryCount()
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig { RetryCount = -1 };

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            var result = Assert.Single(results);

            Assert.Equal($"{nameof(KafkaRetryConsumerWorkerConfig.RetryCount)} cannot be less than zero.", result.ErrorMessage);
            Assert.Equal(nameof(KafkaRetryConsumerWorkerConfig.RetryCount), Assert.Single(result.MemberNames));
        }

        [Fact]
        public void Validate_WithARetryCountOfZero_ReportsNothing()
        {
            // Arrange
            var workerConfig = new KafkaRetryConsumerWorkerConfig { RetryCount = 0 };

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            Assert.Empty(results);
        }

        [Fact]
        public void Build_WithANegativeRetryCount_ThrowsWithTheRuleInTheMessage()
        {
            // Arrange
            var workerBuilder = new KafkaRetryConsumerWorkerBuilder(
                new KafkaRetryConsumerWorkerConfig
                {
                    RetryCount = -1
                });

            // Act
            var exception = Assert.Throws<KafkaRetryConsumerWorkerConfigException>(workerBuilder.Build);

            // Assert
            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(KafkaRetryConsumerWorkerConfig.RetryCount)));
            Assert.Contains($"{nameof(KafkaRetryConsumerWorkerConfig.RetryCount)} cannot be less than zero.", exception.Message);
        }
    }
}
