using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal sealed class KafkaRequestClientOptions<TKey, TValue, TReply>
    {
        public Type ClientType { get; init; }
        public ILoggerFactory LoggerFactory { get; init; }
        public IKafkaRequestClientConfig ClientConfig { get; init; }
        public IKafkaProducer<TKey, TValue> Producer { get; init; }
        public IKafkaConsumer<byte[], TReply> ReplyConsumer { get; init; }
    }
}
