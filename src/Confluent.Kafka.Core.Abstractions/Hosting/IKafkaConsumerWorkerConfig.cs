using Confluent.Kafka.Core.Retry;
using System;
using System.ComponentModel.DataAnnotations;

namespace Confluent.Kafka.Core.Hosting
{
    public interface IKafkaConsumerWorkerConfig : IValidatableObject
    {
        int MaxDegreeOfParallelism { get; }

        bool EnableLogging { get; }

        bool EnableDiagnostics { get; }

        bool CommitFaultedMessages { get; }

        /// <summary>
        /// Whether a faulted message that reached neither the retry topic nor the dead letter topic is
        /// read again: the worker seeks its partition back to it, so the partition does not move
        /// past the message until it is processed. It cannot be enabled together with
        /// <see cref="CommitFaultedMessages"/>.
        /// </summary>
        bool RedeliverFaultedMessages { get; }

        bool EnableIdempotency { get; }

        bool EnableRetryOnFailure { get; }

        bool EnableRetryTopic { get; }

        string[] RetryTopicExceptionTypeFilters { get; }

        Func<Exception, bool> RetryTopicExceptionFilter { get; }

        RetrySpecification RetryTopicSpecification { get; }

        bool EnableDeadLetterTopic { get; }

        bool EnableMessageOrderGuarantee { get; }

        TimeSpan EmptyTopicDelay { get; }

        TimeSpan NotEmptyTopicDelay { get; }

        TimeSpan UnavailableProcessingSlotsDelay { get; }

        TimeSpan ExceptionDelay { get; }

        TimeSpan PendingProcessingDelay { get; }

        /// <summary>
        /// How long the worker waits before it fetches again after it put a faulted message back.
        /// It applies when <see cref="RedeliverFaultedMessages"/> is enabled.
        /// </summary>
        TimeSpan FaultedMessageRedeliveryDelay { get; }
    }
}
