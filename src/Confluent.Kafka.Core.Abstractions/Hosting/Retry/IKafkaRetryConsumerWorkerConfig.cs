using System;
using System.ComponentModel.DataAnnotations;

namespace Confluent.Kafka.Core.Hosting.Retry
{
    public interface IKafkaRetryConsumerWorkerConfig : IValidatableObject
    {
        int MaxDegreeOfParallelism { get; }

        bool EnableLogging { get; }

        bool EnableDiagnostics { get; }

        bool CommitFaultedMessages { get; }

        /// <summary>
        /// Whether a faulted message that did not reach the dead letter topic is read again: the
        /// worker seeks its partition back to it, so the partition does not move past the message
        /// until it is processed. It cannot be enabled together with <see cref="CommitFaultedMessages"/>.
        /// </summary>
        bool RedeliverFaultedMessages { get; }

        bool EnableIdempotency { get; }

        bool EnableRetryOnFailure { get; }

        bool EnableDeadLetterTopic { get; }

        int RetryCount { get; }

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

        TimeSpan RetryTopicDelay { get; }
    }
}
