using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Producer.Internal;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public static class KafkaReplierBuilderExtensions
    {
        public static IKafkaReplierBuilder<TReply> WithProducer<TReply>(
            this IKafkaReplierBuilder<TReply> replierBuilder,
            Action<IKafkaProducerBuilder<byte[], TReply>> configureProducer = null,
            object producerKey = null)
        {
            if (replierBuilder is null)
            {
                throw new ArgumentNullException(nameof(replierBuilder));
            }

            var producer = KafkaProducerFactory.Instance.GetOrCreateProducer(
                replierBuilder.ServiceProvider,
                replierBuilder.Configuration,
                replierBuilder.LoggerFactory,
                configureProducer,
                producerKey);

            replierBuilder.WithProducer(producer);

            return replierBuilder;
        }
    }
}
