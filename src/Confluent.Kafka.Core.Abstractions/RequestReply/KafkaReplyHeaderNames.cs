namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// The names of the headers that carry the request-reply protocol. The requester and the responder
    /// must agree on them. Defaults follow the library's existing X-Retry-Count and X-Retry-Group-Id
    /// convention.
    /// </summary>
    public sealed class KafkaReplyHeaderNames
    {
        /// <summary>
        /// Ties a reply to its request. The responder echoes its bytes untouched.
        /// </summary>
        public string CorrelationId { get; set; } = "X-Correlation-Id";

        /// <summary>
        /// The topic the requester reads replies from.
        /// </summary>
        public string ReplyTopic { get; set; } = "X-Reply-Topic";

        /// <summary>
        /// The partition of the reply topic the requester is assigned to, as text.
        /// </summary>
        public string ReplyPartition { get; set; } = "X-Reply-Partition";

        /// <summary>
        /// Present on a reply that reports a failure, so the caller throws instead of waiting out its
        /// timeout.
        /// </summary>
        public string ReplyError { get; set; } = "X-Reply-Error";

        /// <summary>
        /// The moment the requester stops waiting, as Unix milliseconds in UTC. A responder may skip
        /// a request that is already past it.
        /// </summary>
        public string ReplyExpiresAt { get; set; } = "X-Reply-Expires-At";
    }
}
