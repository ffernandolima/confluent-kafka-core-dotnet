using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Handles a request and returns the value to reply with. Unlike <c>IConsumeResultHandler</c>, which
    /// returns nothing, the return value here is what the caller is waiting for.
    /// </summary>
    public interface IKafkaReplyHandler<TKey, TValue, TReply>
    {
        Task<TReply> HandleAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken);
    }
}
