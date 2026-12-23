using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal static class KafkaReplyHeaderNamesExtensions
    {
        /// <summary>
        /// Shared by the client and the replier configurations, which both carry a set of header names.
        /// </summary>
        public static IEnumerable<ValidationResult> Validate(this KafkaReplyHeaderNames headerNames, string memberName)
        {
            if (headerNames is null)
            {
                yield return new ValidationResult(
                    $"{memberName} cannot be null.",
                    [memberName]);

                yield break;
            }

            var names = new (string Name, string Value)[]
            {
                (nameof(headerNames.CorrelationId), headerNames.CorrelationId),
                (nameof(headerNames.ReplyTopic), headerNames.ReplyTopic),
                (nameof(headerNames.ReplyPartition), headerNames.ReplyPartition),
                (nameof(headerNames.ReplyError), headerNames.ReplyError),
                (nameof(headerNames.ReplyExpiresAt), headerNames.ReplyExpiresAt)
            };

            foreach (var (name, value) in names)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    yield return new ValidationResult(
                        $"{memberName}.{name} cannot be null or whitespace.",
                        [memberName]);
                }
            }
        }
    }
}
