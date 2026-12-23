using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.Idempotency
{
    /// <summary>
    /// An idempotency handler that can forget a message it has recorded. A worker calls it when the
    /// processing of a recorded message fails, so the message is not skipped when it is delivered again.
    /// </summary>
    public interface IReleasableIdempotencyHandler<TKey, TValue> : IIdempotencyHandler<TKey, TValue>
    {
        /// <summary>
        /// Forgets the message, so that the next <c>TryHandleAsync</c> for it returns true.
        /// </summary>
        Task ReleaseAsync(TValue messageValue, CancellationToken cancellationToken = default);
    }
}
