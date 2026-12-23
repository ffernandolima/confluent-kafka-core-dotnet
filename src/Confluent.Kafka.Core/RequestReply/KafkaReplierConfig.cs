using Confluent.Kafka.Core.RequestReply.Internal;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading;

namespace Confluent.Kafka.Core.RequestReply
{
    public sealed class KafkaReplierConfig : IKafkaReplierConfig
    {
        #region IKafkaReplierConfig Members

        public KafkaReplyHeaderNames HeaderNames { get; set; } = new();

        /// <summary>
        /// Wide enough to absorb an ordinary clock difference between requester and responder, and
        /// short enough to skip the backlog a responder finds after an outage.
        /// </summary>
        public TimeSpan? RequestExpiryTolerance { get; set; } = new TimeSpan(0, 0, 30);
        public Func<string, bool> ReplyTopicFilter { get; set; }
        public Func<Exception, string> ErrorFormatter { get; set; }
        public int MaxErrorLength { get; set; } = 1024;
        public TimeSpan ErrorReplyTimeout { get; set; } = new TimeSpan(0, 0, 5);

        #endregion IKafkaReplierConfig Members

        #region Public Methods

        public static IKafkaReplierConfigBuilder CreateBuilder(IConfiguration configuration = null)
            => new KafkaReplierConfigBuilder(configuration: configuration);

        #endregion Public Methods

        #region IValidatableObject Members

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            IKafkaReplierConfig replierConfig = validationContext?.ObjectInstance as KafkaReplierConfig ?? this;

            foreach (var validationResult in replierConfig.HeaderNames.Validate(nameof(replierConfig.HeaderNames)))
            {
                yield return validationResult;
            }

            if (replierConfig.RequestExpiryTolerance is not null &&
                (replierConfig.RequestExpiryTolerance.Value == Timeout.InfiniteTimeSpan ||
                 replierConfig.RequestExpiryTolerance.Value < TimeSpan.Zero))
            {
                yield return new ValidationResult(
                    $"{nameof(replierConfig.RequestExpiryTolerance)} must be finite and cannot be negative.",
                    [nameof(replierConfig.RequestExpiryTolerance)]);
            }

            if (replierConfig.MaxErrorLength <= 0)
            {
                yield return new ValidationResult(
                    $"{nameof(replierConfig.MaxErrorLength)} must be greater than zero.",
                    [nameof(replierConfig.MaxErrorLength)]);
            }

            if (replierConfig.ErrorReplyTimeout == Timeout.InfiniteTimeSpan || replierConfig.ErrorReplyTimeout <= TimeSpan.Zero)
            {
                yield return new ValidationResult(
                    $"{nameof(replierConfig.ErrorReplyTimeout)} must be finite and greater than zero.",
                    [nameof(replierConfig.ErrorReplyTimeout)]);
            }
        }

        #endregion IValidatableObject Members
    }
}
