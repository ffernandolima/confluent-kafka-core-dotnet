using System;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Produces a reply for a request that asked for one. This is the whole mechanic, deliberately usable
    /// on its own: anyone consuming with <c>IKafkaConsumer</c> in their own loop can call it directly, at
    /// whatever point they know the answer. The worker integration is convenience layered on top.
    /// The replier owns the producer it was built with and disposes it.
    /// </summary>
    public interface IKafkaReplier<TReply> : IDisposable
    {
        /// <summary>
        /// Whether the request carries the headers needed to reply, and names a reply topic this
        /// replier accepts. Requests that never asked for a reply are ordinary fire-and-forget
        /// messages and must not be replied to.
        /// </summary>
        bool CanReply(Headers requestHeaders);

        /// <summary>
        /// Whether the requester has already stopped waiting, judged by the expiry the request carries
        /// and the configured tolerance. A request without that header never expires.
        /// </summary>
        bool IsExpired(Headers requestHeaders);

        /// <summary>
        /// Produces <paramref name="reply"/> to the topic named by the request, echoing its correlation id.
        /// </summary>
        Task ReplyAsync(Headers requestHeaders, TReply reply, CancellationToken cancellationToken = default);

        /// <summary>
        /// Produces a failure reply so the caller throws rather than waiting out its timeout. It gives
        /// up after the configured error reply timeout.
        /// </summary>
        Task ReplyErrorAsync(Headers requestHeaders, Exception exception, CancellationToken cancellationToken = default);
    }
}
