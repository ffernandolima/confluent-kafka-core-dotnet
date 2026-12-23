using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Idempotency.Redis;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.Retry.Polly;
using Confluent.Kafka.Core.Threading;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core
{
    public sealed class ValidationExceptionMessageTests
    {
        public static TheoryData<Func<IEnumerable<ValidationResult>, ValidationException>, string> Exceptions => new()
        {
            {
                results => new KafkaConsumerConfigException(results),
                "One or more errors have occurred while validating a 'KafkaConsumerConfig' instance."
            },
            {
                results => new KafkaProducerConfigException(results),
                "One or more errors have occurred while validating a 'KafkaProducerConfig' instance."
            },
            {
                results => new KafkaConsumerWorkerConfigException(results),
                "One or more errors have occurred while validating a 'KafkaConsumerWorkerConfig' instance."
            },
            {
                results => new KafkaRetryConsumerWorkerConfigException(results),
                "One or more errors have occurred while validating a 'KafkaRetryConsumerWorkerConfig' instance."
            },
            {
                results => new KafkaRequestClientConfigException(results),
                "One or more errors have occurred while validating a 'KafkaRequestClientConfig' instance."
            },
            {
                results => new KafkaReplierConfigException(results),
                "One or more errors have occurred while validating a 'KafkaReplierConfig' instance."
            },
            {
                results => new Confluent.Kafka.Core.Models.TopicPartitionException(results),
                "One or more errors have occurred while validating a 'TopicPartition' instance."
            },
            {
                results => new AsyncLockOptionsException(results),
                "One or more errors have occurred while validating an 'AsyncLockOptions' instance."
            },
            {
                results => new PollyRetryHandlerOptionsException(results),
                "One or more errors have occurred while validating a 'PollyRetryHandlerOptions' instance."
            },
            {
                results => new RedisIdempotencyHandlerOptionsException<string, string>(results),
                "One or more errors have occurred while validating a 'RedisIdempotencyHandlerOptions<string, string>' instance."
            }
        };

        [Theory]
        [MemberData(nameof(Exceptions))]
        public void Message_WithValidationResults_ListsEachResultOnItsOwnLine(
            Func<IEnumerable<ValidationResult>, ValidationException> createException,
            string expectedSentence)
        {
            // Arrange
            ValidationResult[] results =
            [
                new ValidationResult("First cannot be null.", ["First"]),
                new ValidationResult("Second cannot be negative.", ["Second"])
            ];

            // Act
            var exception = createException.Invoke(results);

            // Assert
            var expectedMessage = string.Join(
                Environment.NewLine,
                expectedSentence,
                "First cannot be null.",
                "Second cannot be negative.");

            Assert.Equal(expectedMessage, exception.Message);
        }

        [Theory]
        [MemberData(nameof(Exceptions))]
        public void Message_WithoutValidationResults_KeepsTheSentenceAlone(
            Func<IEnumerable<ValidationResult>, ValidationException> createException,
            string expectedSentence)
        {
            // Act
            var exceptionWithoutResults = createException.Invoke(null);
            var exceptionWithEmptyResults = createException.Invoke([]);

            // Assert
            Assert.Equal(expectedSentence, exceptionWithoutResults.Message);
            Assert.Equal(expectedSentence, exceptionWithEmptyResults.Message);
        }

        [Fact]
        public void Message_WithAResultThatHasNoText_SkipsThatResult()
        {
            // Arrange
            ValidationResult[] results =
            [
                new ValidationResult(null),
                new ValidationResult("GroupId cannot be null or whitespace.", ["GroupId"])
            ];

            // Act
            var exception = new KafkaConsumerConfigException(results);

            // Assert
            var expectedMessage = string.Join(
                Environment.NewLine,
                "One or more errors have occurred while validating a 'KafkaConsumerConfig' instance.",
                "GroupId cannot be null or whitespace.");

            Assert.Equal(expectedMessage, exception.Message);
            Assert.Equal(2, Assert.IsAssignableFrom<IReadOnlyCollection<ValidationResult>>(exception.Results).Count);
        }
    }
}
