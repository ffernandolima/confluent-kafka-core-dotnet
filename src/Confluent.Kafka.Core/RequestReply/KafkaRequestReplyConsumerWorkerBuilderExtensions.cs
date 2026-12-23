using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Consumer.Internal;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Producer.Internal;
using Confluent.Kafka.Core.RequestReply.Internal;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public static class KafkaRequestReplyConsumerWorkerBuilderExtensions
    {
        public static IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumer<TKey, TValue, TReply>(
            this IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> workerBuilder,
            Action<IKafkaConsumerBuilder<TKey, TValue>> configureConsumer = null,
            object consumerKey = null)
        {
            if (workerBuilder is null)
            {
                throw new ArgumentNullException(nameof(workerBuilder));
            }

            var consumer = KafkaConsumerFactory.Instance.GetOrCreateConsumer<TKey, TValue>(
                workerBuilder.ServiceProvider,
                workerBuilder.Configuration,
                workerBuilder.LoggerFactory,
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

            workerBuilder.WithConsumer(consumer);

            return workerBuilder;
        }

        public static IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplier<TKey, TValue, TReply>(
            this IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> workerBuilder,
            Action<IKafkaReplierBuilder<TReply>> configureReplier = null,
            object replierKey = null)
        {
            if (workerBuilder is null)
            {
                throw new ArgumentNullException(nameof(workerBuilder));
            }

            var replier = KafkaReplierFactory.Instance.GetOrCreateReplier(
                workerBuilder.ServiceProvider,
                workerBuilder.Configuration,
                workerBuilder.LoggerFactory,
                configureReplier,
                replierKey);

            workerBuilder.WithReplier(replier);

            return workerBuilder;
        }

        public static IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithDeadLetterProducer<TKey, TValue, TReply>(
            this IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> workerBuilder,
            Action<IKafkaProducerBuilder<byte[], KafkaMetadataMessage>> configureProducer = null,
            object producerKey = null)
        {
            if (workerBuilder is null)
            {
                throw new ArgumentNullException(nameof(workerBuilder));
            }

            var deadLetterProducer = KafkaProducerFactory.Instance.GetOrCreateProducer(
                workerBuilder.ServiceProvider,
                workerBuilder.Configuration,
                workerBuilder.LoggerFactory,
                configureProducer,
                producerKey);

            workerBuilder.WithDeadLetterProducer(deadLetterProducer);

            return workerBuilder;
        }
    }
}
