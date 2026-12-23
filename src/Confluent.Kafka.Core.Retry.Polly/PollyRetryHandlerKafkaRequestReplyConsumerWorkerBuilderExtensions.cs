using Confluent.Kafka.Core.Retry.Polly;
using Confluent.Kafka.Core.Retry.Polly.Internal;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public static class PollyRetryHandlerKafkaRequestReplyConsumerWorkerBuilderExtensions
    {
        public static IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithPollyRetryHandler<TKey, TValue, TReply>(
            this IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> builder,
            Action<IPollyRetryHandlerOptionsBuilder> configureOptions = null,
            object handlerKey = null)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var retryHandler = PollyRetryHandlerFactory.Instance.GetOrCreateRetryHandler<TKey, TValue>(
                builder.ServiceProvider,
                builder.Configuration,
                builder.LoggerFactory,
                configureOptions,
                handlerKey);

            builder.WithRetryHandler(retryHandler);

            return builder;
        }
    }
}
