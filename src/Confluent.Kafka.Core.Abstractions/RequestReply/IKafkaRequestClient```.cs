using System;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Sends a request and waits for its reply.
    ///
    /// The wait is the feature, not a side effect: use this only where the caller genuinely cannot
    /// continue without the answer and can afford to block for it. If processing takes longer than the
    /// caller can wait, fire-and-forget plus a separate completion event is the right pattern instead.
    ///
    /// The client owns the producer and the reply consumer it was built with and disposes them. A call
    /// still waiting when the client is disposed fails with <see cref="ObjectDisposedException"/>.
    /// </summary>
    public interface IKafkaRequestClient<TKey, TValue, TReply> : IDisposable
    {
        /// <summary>
        /// Sends to the configured request topic and waits for the configured reply timeout.
        /// </summary>
        Task<TReply> SendAndReceiveAsync(Message<TKey, TValue> message, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends to the configured request topic. <paramref name="timeout"/> covers both the send and
        /// the wait for the reply, and must be finite and greater than zero.
        /// </summary>
        Task<TReply> SendAndReceiveAsync(Message<TKey, TValue> message, TimeSpan timeout, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends to <paramref name="topic"/> and waits for the configured reply timeout.
        /// </summary>
        Task<TReply> SendAndReceiveAsync(string topic, Message<TKey, TValue> message, CancellationToken cancellationToken = default);

        /// <summary>
        /// Sends to <paramref name="topic"/>. <paramref name="timeout"/> covers both the send and the
        /// wait for the reply, and must be finite and greater than zero. The message passed in is not
        /// modified: the protocol headers travel on a copy.
        /// </summary>
        /// <exception cref="TimeoutException">
        /// The request was not acknowledged, or no reply arrived, within <paramref name="timeout"/>.
        /// </exception>
        /// <exception cref="KafkaReplyException">The responder reported a failure.</exception>
        /// <exception cref="InvalidOperationException">
        /// The reply consumer was not ready within the configured ready timeout. The inner exception is
        /// the last error met while trying, and a later call succeeds once the consumer is ready.
        /// </exception>
        Task<TReply> SendAndReceiveAsync(string topic, Message<TKey, TValue> message, TimeSpan timeout, CancellationToken cancellationToken = default);

        /// <summary>
        /// Completes once the reply consumer has pinned its start position. Sending before this would risk
        /// a reply landing before the consumer knows where to read from. Every send awaits it, so calling
        /// this is only necessary to front-load the cost. The client keeps trying to become ready for as
        /// long as it lives; this call gives up after the configured ready timeout.
        /// </summary>
        Task WaitForReadyAsync(CancellationToken cancellationToken = default);
    }
}
