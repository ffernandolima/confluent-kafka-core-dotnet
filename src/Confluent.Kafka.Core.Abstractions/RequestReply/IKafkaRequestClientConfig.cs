using System;
using System.ComponentModel.DataAnnotations;

namespace Confluent.Kafka.Core.RequestReply
{
    public interface IKafkaRequestClientConfig : IValidatableObject
    {
        /// <summary>
        /// The topic requests are sent to when no topic is given per call.
        /// </summary>
        string RequestTopic { get; }

        /// <summary>
        /// The topic responders reply to. Shared across client instances; each instance reads only its own
        /// partition, which is what keeps this off the consumer group protocol entirely.
        /// </summary>
        string ReplyTopic { get; }

        /// <summary>
        /// The partition of <see cref="ReplyTopic"/> this instance assigns itself and advertises to
        /// responders. Instances sharing a partition still work: they read each other's replies and
        /// discard what is not theirs.
        /// </summary>
        int ReplyPartition { get; }

        /// <summary>
        /// How long a call waits, send included, when no timeout is given per call.
        /// </summary>
        TimeSpan ReplyTimeout { get; }

        /// <summary>
        /// How long a call waits for the reply consumer to pin its start position.
        /// </summary>
        TimeSpan ReadyTimeout { get; }

        /// <summary>
        /// The names of the protocol headers. They have to match the ones the responder uses.
        /// </summary>
        KafkaReplyHeaderNames HeaderNames { get; }

        /// <summary>
        /// Whether the client writes logs.
        /// </summary>
        bool EnableLogging { get; }
    }
}
