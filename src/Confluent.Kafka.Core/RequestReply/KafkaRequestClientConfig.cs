using Confluent.Kafka.Core.RequestReply.Internal;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading;

namespace Confluent.Kafka.Core.RequestReply
{
    public sealed class KafkaRequestClientConfig : IKafkaRequestClientConfig
    {
        #region IKafkaRequestClientConfig Members

        public string RequestTopic { get; set; }
        public string ReplyTopic { get; set; }
        public int ReplyPartition { get; set; }

        /// <summary>
        /// The value is the specification of the intended use: short operations where the caller can
        /// afford to block.
        /// </summary>
        public TimeSpan ReplyTimeout { get; set; } = new TimeSpan(0, 0, 5);
        public TimeSpan ReadyTimeout { get; set; } = new TimeSpan(0, 0, 30);
        public KafkaReplyHeaderNames HeaderNames { get; set; } = new();
        public bool EnableLogging { get; set; } = true;

        #endregion IKafkaRequestClientConfig Members

        #region Public Methods

        public static IKafkaRequestClientConfigBuilder CreateBuilder(IConfiguration configuration = null)
            => new KafkaRequestClientConfigBuilder(configuration: configuration);

        #endregion Public Methods

        #region IValidatableObject Members

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            IKafkaRequestClientConfig clientConfig = validationContext?.ObjectInstance as KafkaRequestClientConfig ?? this;

            if (string.IsNullOrWhiteSpace(clientConfig.ReplyTopic))
            {
                yield return new ValidationResult(
                    $"{nameof(clientConfig.ReplyTopic)} cannot be null or whitespace.",
                    [nameof(clientConfig.ReplyTopic)]);
            }

            if (clientConfig.ReplyPartition < 0)
            {
                yield return new ValidationResult(
                    $"{nameof(clientConfig.ReplyPartition)} cannot be negative.",
                    [nameof(clientConfig.ReplyPartition)]);
            }

            if (clientConfig.ReplyTimeout == Timeout.InfiniteTimeSpan || clientConfig.ReplyTimeout <= TimeSpan.Zero)
            {
                yield return new ValidationResult(
                    $"{nameof(clientConfig.ReplyTimeout)} must be finite and greater than zero.",
                    [nameof(clientConfig.ReplyTimeout)]);
            }

            if (clientConfig.ReadyTimeout == Timeout.InfiniteTimeSpan || clientConfig.ReadyTimeout <= TimeSpan.Zero)
            {
                yield return new ValidationResult(
                    $"{nameof(clientConfig.ReadyTimeout)} must be finite and greater than zero.",
                    [nameof(clientConfig.ReadyTimeout)]);
            }

            foreach (var validationResult in clientConfig.HeaderNames.Validate(nameof(clientConfig.HeaderNames)))
            {
                yield return validationResult;
            }
        }

        #endregion IValidatableObject Members
    }
}
