using System;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Thrown to the caller when the responder reported a failure instead of an answer, so that a
    /// server-side error surfaces as an exception rather than as a timeout.
    /// </summary>
    public sealed class KafkaReplyException : Exception
    {
        /// <summary>
        /// The failure as the responder described it. It crossed a process boundary as text, so it is a
        /// description rather than a rehydrated exception.
        /// </summary>
        public string ReplyError { get; }

        /// <summary>
        /// Creates the exception from the failure text a reply carried.
        /// </summary>
        public KafkaReplyException(string replyError)
            : base($"The request was answered with a failure: {replyError}")
        {
            ReplyError = replyError;
        }
    }
}
