using Confluent.Kafka.Core.Hosting;
using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class KafkaConsumerWorkerConfigTests
    {
        public static TheoryData<string, Action<KafkaConsumerWorkerConfig, TimeSpan>> Delays => new()
        {
            { nameof(KafkaConsumerWorkerConfig.EmptyTopicDelay), (config, delay) => config.EmptyTopicDelay = delay },
            { nameof(KafkaConsumerWorkerConfig.NotEmptyTopicDelay), (config, delay) => config.NotEmptyTopicDelay = delay },
            { nameof(KafkaConsumerWorkerConfig.UnavailableProcessingSlotsDelay), (config, delay) => config.UnavailableProcessingSlotsDelay = delay },
            { nameof(KafkaConsumerWorkerConfig.ExceptionDelay), (config, delay) => config.ExceptionDelay = delay },
            { nameof(KafkaConsumerWorkerConfig.PendingProcessingDelay), (config, delay) => config.PendingProcessingDelay = delay },
            { nameof(KafkaConsumerWorkerConfig.FaultedMessageRedeliveryDelay), (config, delay) => config.FaultedMessageRedeliveryDelay = delay }
        };

        [Theory]
        [MemberData(nameof(Delays))]
        public void Validate_WithANegativeDelay_ReportsTheDelay(string delayName, Action<KafkaConsumerWorkerConfig, TimeSpan> setDelay)
        {
            // Arrange
            var workerConfig = new KafkaConsumerWorkerConfig();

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
        public void Validate_WithAnInfiniteDelay_ReportsTheDelayAsInfinite(string delayName, Action<KafkaConsumerWorkerConfig, TimeSpan> setDelay)
        {
            // Arrange
            var workerConfig = new KafkaConsumerWorkerConfig();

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
        public void Validate_WithADelayOfZero_ReportsNothing(string delayName, Action<KafkaConsumerWorkerConfig, TimeSpan> setDelay)
        {
            // Arrange
            var workerConfig = new KafkaConsumerWorkerConfig();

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
            var workerConfig = new KafkaConsumerWorkerConfig
            {
                CommitFaultedMessages = true,
                RedeliverFaultedMessages = true
            };

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            var result = Assert.Single(results);

            Assert.Equal(
                $"{nameof(KafkaConsumerWorkerConfig.RedeliverFaultedMessages)} cannot be enabled together with {nameof(KafkaConsumerWorkerConfig.CommitFaultedMessages)}.",
                result.ErrorMessage);

            Assert.Equal(
                [nameof(KafkaConsumerWorkerConfig.RedeliverFaultedMessages), nameof(KafkaConsumerWorkerConfig.CommitFaultedMessages)],
                result.MemberNames);
        }

        [Fact]
        public void Validate_WithRedeliveryOfFaultedMessagesAlone_ReportsNothing()
        {
            // Arrange
            var workerConfig = new KafkaConsumerWorkerConfig { RedeliverFaultedMessages = true };

            // Act
            var results = workerConfig.Validate(new ValidationContext(workerConfig)).ToList();

            // Assert
            Assert.Empty(results);
        }

        [Fact]
        public void Build_WithANegativeDelay_ThrowsWithTheRuleInTheMessage()
        {
            // Arrange
            var workerBuilder = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig
                {
                    ExceptionDelay = TimeSpan.FromSeconds(-1)
                });

            // Act
            var exception = Assert.Throws<KafkaConsumerWorkerConfigException>(workerBuilder.Build);

            // Assert
            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(KafkaConsumerWorkerConfig.ExceptionDelay)));
            Assert.Contains($"{nameof(KafkaConsumerWorkerConfig.ExceptionDelay)} cannot be negative.", exception.Message);
        }
    }
}
