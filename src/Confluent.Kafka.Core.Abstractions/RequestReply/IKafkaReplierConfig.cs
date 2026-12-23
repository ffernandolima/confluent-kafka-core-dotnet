using System;
using System.ComponentModel.DataAnnotations;

namespace Confluent.Kafka.Core.RequestReply
{
    public interface IKafkaReplierConfig : IValidatableObject
    {
        /// <summary>
        /// The names of the protocol headers. They have to match the ones the requester uses.
        /// </summary>
        KafkaReplyHeaderNames HeaderNames { get; }

        /// <summary>
        /// How far past its expiry a request may be and still be answered. It absorbs the clock
        /// difference between requester and responder. <c>null</c> turns the expiry check off.
        /// </summary>
        TimeSpan? RequestExpiryTolerance { get; }

        /// <summary>
        /// Decides whether a reply may be produced to the topic a request names. The topic comes from
        /// the requester, so this is where a responder restricts it. <c>null</c> accepts every topic.
        /// </summary>
        Func<string, bool> ReplyTopicFilter { get; }

        /// <summary>
        /// Turns a failure into the text sent back to the caller. <c>null</c> sends the exception
        /// type and message, truncated.
        /// </summary>
        Func<Exception, string> ErrorFormatter { get; }
    }
}
