using Confluent.Kafka.Core.Internal;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Confluent.Kafka.Core.RequestReply
{
    public sealed class KafkaRequestClientConfigException : ValidationException
    {
        private const string ExceptionMessage = $"One or more errors have occurred while validating a '{nameof(KafkaRequestClientConfig)}' instance.";

        public IEnumerable<ValidationResult> Results { get; }

        public KafkaRequestClientConfigException(IEnumerable<ValidationResult> results)
            : base(results.ToExceptionMessage(ExceptionMessage))
        {
            Results = results ?? [];
        }
    }
}
