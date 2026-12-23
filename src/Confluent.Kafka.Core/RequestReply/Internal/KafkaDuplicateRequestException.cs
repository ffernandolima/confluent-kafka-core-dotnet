using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    /// <summary>
    /// Replied to the caller of a request that the idempotency check suppressed as a duplicate.
    /// </summary>
    internal sealed class KafkaDuplicateRequestException : Exception
    {
        public KafkaDuplicateRequestException()
            : base("The request was already received and is not processed again.")
        { }
    }
}
