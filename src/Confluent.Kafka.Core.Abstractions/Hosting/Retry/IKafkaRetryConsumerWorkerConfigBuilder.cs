using System;

namespace Confluent.Kafka.Core.Hosting.Retry
{
    public interface IKafkaRetryConsumerWorkerConfigBuilder
    {
        IKafkaRetryConsumerWorkerConfigBuilder FromConfiguration(string sectionKey);

        IKafkaRetryConsumerWorkerConfigBuilder WithMaxDegreeOfParallelism(int maxDegreeOfParallelism);

        IKafkaRetryConsumerWorkerConfigBuilder WithEnableLogging(bool enableLogging);

        IKafkaRetryConsumerWorkerConfigBuilder WithEnableDiagnostics(bool enableDiagnostics);

        IKafkaRetryConsumerWorkerConfigBuilder WithCommitFaultedMessages(bool commitFaultedMessages);

        /// <summary>
        /// Reads a faulted message again when it did not reach the dead letter topic. The partition
        /// does not move past the message until it is processed.
        /// </summary>
        IKafkaRetryConsumerWorkerConfigBuilder WithRedeliverFaultedMessages(bool redeliverFaultedMessages);

        IKafkaRetryConsumerWorkerConfigBuilder WithEnableIdempotency(bool enableIdempotency);

        IKafkaRetryConsumerWorkerConfigBuilder WithEnableRetryOnFailure(bool enableRetryOnFailure);

        IKafkaRetryConsumerWorkerConfigBuilder WithEnableDeadLetterTopic(bool enableDeadLetterTopic);

        IKafkaRetryConsumerWorkerConfigBuilder WithRetryCount(int retryCount);

        IKafkaRetryConsumerWorkerConfigBuilder WithEmptyTopicDelay(TimeSpan emptyTopicDelay);

        IKafkaRetryConsumerWorkerConfigBuilder WithNotEmptyTopicDelay(TimeSpan notEmptyTopicDelay);

        IKafkaRetryConsumerWorkerConfigBuilder WithUnavailableProcessingSlotsDelay(TimeSpan unavailableProcessingSlotsDelay);

        IKafkaRetryConsumerWorkerConfigBuilder WithExceptionDelay(TimeSpan exceptionDelay);

        IKafkaRetryConsumerWorkerConfigBuilder WithPendingProcessingDelay(TimeSpan pendingProcessingDelay);

        /// <summary>
        /// Sets how long the worker waits before it fetches again after it put a faulted message back.
        /// </summary>
        IKafkaRetryConsumerWorkerConfigBuilder WithFaultedMessageRedeliveryDelay(TimeSpan faultedMessageRedeliveryDelay);

        IKafkaRetryConsumerWorkerConfigBuilder WithRetryTopicDelay(TimeSpan retryTopicDelay);

        IKafkaRetryConsumerWorkerConfig Build();
    }
}
