using Confluent.Kafka.Core.Consumer;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Consumer
{
    public sealed class KafkaConsumerConfigTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void Validate_WithADefaultBatchSizeOfZeroOrLess_ReportsTheBatchSize(int defaultBatchSize)
        {
            // Arrange
            var consumerConfig = CreateValidConfig();

            consumerConfig.DefaultBatchSize = defaultBatchSize;

            // Act
            var results = consumerConfig.Validate(new ValidationContext(consumerConfig)).ToList();

            // Assert
            var result = Assert.Single(results);

            Assert.Equal($"{nameof(KafkaConsumerConfig.DefaultBatchSize)} cannot be less than or equal to zero.", result.ErrorMessage);
            Assert.Equal(nameof(KafkaConsumerConfig.DefaultBatchSize), Assert.Single(result.MemberNames));
        }

        [Fact]
        public void Validate_WithADefaultBatchSizeOfOne_ReportsNothing()
        {
            // Arrange
            var consumerConfig = CreateValidConfig();

            consumerConfig.DefaultBatchSize = 1;

            // Act
            var results = consumerConfig.Validate(new ValidationContext(consumerConfig)).ToList();

            // Assert
            Assert.Empty(results);
        }

        [Fact]
        public void Build_WithADefaultBatchSizeOfZero_ThrowsWithTheRuleInTheMessage()
        {
            // Arrange
            var consumerConfig = CreateValidConfig();

            consumerConfig.DefaultBatchSize = 0;

            var consumerBuilder = new KafkaConsumerBuilder<Null, string>(consumerConfig);

            // Act
            var exception = Assert.Throws<KafkaConsumerConfigException>(consumerBuilder.Build);

            // Assert
            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(KafkaConsumerConfig.DefaultBatchSize)));
            Assert.Contains($"{nameof(KafkaConsumerConfig.DefaultBatchSize)} cannot be less than or equal to zero.", exception.Message);
        }

        #region Helpers

        private static KafkaConsumerConfig CreateValidConfig()
        {
            var consumerConfig = new KafkaConsumerConfig
            {
                BootstrapServers = "localhost:9092",
                GroupId = "test-group"
            };

            return consumerConfig;
        }

        #endregion Helpers
    }
}
