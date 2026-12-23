using System;

namespace Confluent.Kafka.Core.Hosting
{
    public interface IKafkaConsumerWorkerConfigBuilder
    {
        IKafkaConsumerWorkerConfigBuilder FromConfiguration(string sectionKey);

        IKafkaConsumerWorkerConfigBuilder WithMaxDegreeOfParallelism(int maxDegreeOfParallelism);

        IKafkaConsumerWorkerConfigBuilder WithEnableLogging(bool enableLogging);

        IKafkaConsumerWorkerConfigBuilder WithEnableDiagnostics(bool enableDiagnostics);

        IKafkaConsumerWorkerConfigBuilder WithCommitFaultedMessages(bool commitFaultedMessages);

        IKafkaConsumerWorkerConfigBuilder WithEnableIdempotency(bool enableIdempotency);

        IKafkaConsumerWorkerConfigBuilder WithEnableRetryOnFailure(bool enableRetryOnFailure);

        IKafkaConsumerWorkerConfigBuilder WithEnableRetryTopic(bool enableRetryTopic);

        IKafkaConsumerWorkerConfigBuilder WithRetryTopicExceptionTypeFilters(string[] retryTopicExceptionTypeFilters);

        IKafkaConsumerWorkerConfigBuilder WithRetryTopicExceptionFilter(Func<Exception, bool> retryTopicExceptionFilter);

        IKafkaConsumerWorkerConfigBuilder WithEnableDeadLetterTopic(bool enableDeadLetterTopic);

        /// <summary>
        /// Processes one at a time the messages that share the key returned by the worker's message
        /// order guarantee key handler. The handler must be set when this is enabled.
        /// </summary>
        IKafkaConsumerWorkerConfigBuilder WithEnableMessageOrderGuarantee(bool enableMessageOrderGuarantee);

        IKafkaConsumerWorkerConfigBuilder WithEmptyTopicDelay(TimeSpan emptyTopicDelay);

        IKafkaConsumerWorkerConfigBuilder WithNotEmptyTopicDelay(TimeSpan notEmptyTopicDelay);

        IKafkaConsumerWorkerConfigBuilder WithUnavailableProcessingSlotsDelay(TimeSpan unavailableProcessingSlotsDelay);

        IKafkaConsumerWorkerConfigBuilder WithExceptionDelay(TimeSpan exceptionDelay);

        IKafkaConsumerWorkerConfigBuilder WithPendingProcessingDelay(TimeSpan pendingProcessingDelay);

        IKafkaConsumerWorkerConfig Build();
    }
}
