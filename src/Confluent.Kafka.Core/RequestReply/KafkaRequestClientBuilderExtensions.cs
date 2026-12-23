using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Consumer.Internal;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Producer.Internal;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public static class KafkaRequestClientBuilderExtensions
    {
        public static IKafkaRequestClientBuilder<TKey, TValue, TReply> WithProducer<TKey, TValue, TReply>(
            this IKafkaRequestClientBuilder<TKey, TValue, TReply> clientBuilder,
            Action<IKafkaProducerBuilder<TKey, TValue>> configureProducer = null,
            object producerKey = null)
        {
            if (clientBuilder is null)
            {
                throw new ArgumentNullException(nameof(clientBuilder));
            }

            var producer = KafkaProducerFactory.Instance.GetOrCreateProducer(
                clientBuilder.ServiceProvider,
                clientBuilder.Configuration,
                clientBuilder.LoggerFactory,
                configureProducer,
                producerKey);

            clientBuilder.WithProducer(producer);

            return clientBuilder;
        }

        /// <summary>
        /// Builds the reply consumer with the settings the client relies on: it never commits and never
        /// stores offsets. The client assigns it the reply partition itself, so the consumer is left
        /// without a subscription or an assignment.
        /// </summary>
        public static IKafkaRequestClientBuilder<TKey, TValue, TReply> WithReplyConsumer<TKey, TValue, TReply>(
            this IKafkaRequestClientBuilder<TKey, TValue, TReply> clientBuilder,
            Action<IKafkaConsumerBuilder<byte[], TReply>> configureConsumer = null,
            object consumerKey = null)
        {
            if (clientBuilder is null)
            {
                throw new ArgumentNullException(nameof(clientBuilder));
            }

            var replyConsumer = KafkaConsumerFactory.Instance.GetOrCreateConsumer<byte[], TReply>(
                clientBuilder.ServiceProvider,
                clientBuilder.Configuration,
                clientBuilder.LoggerFactory,
                builder =>
                {
                    configureConsumer?.Invoke(builder);

                    try
                    {
                        builder.WithConsumerConfiguration(builder =>
                        {
                            builder.WithEnableAutoCommit(false);
                            builder.WithCommitAfterConsuming(false);
                            builder.WithEnableAutoOffsetStore(false);
                        });
                    }
                    catch (Exception ex)
                    {
                        if (ex is not InvalidOperationException ioex || ioex.Message != "Consumer may not be configured more than once.")
                        {
                            throw;
                        }
                    }
                },
                consumerKey);

            clientBuilder.WithReplyConsumer(replyConsumer);

            return clientBuilder;
        }
    }
}
