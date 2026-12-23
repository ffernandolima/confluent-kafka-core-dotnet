using Confluent.Kafka.Core.Producer;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal sealed class KafkaReplierOptions<TReply>
    {
        public Type ReplierType { get; init; }
        public IKafkaReplierConfig ReplierConfig { get; init; }
        public IKafkaProducer<byte[], TReply> Producer { get; init; }
    }
}
