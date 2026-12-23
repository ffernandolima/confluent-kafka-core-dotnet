using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Idempotency;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Retry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Builds a worker that answers requests. It offers what the plain worker builder offers, except
    /// the retry topic: a request retried later would run again for a caller that already got its
    /// failure.
    /// </summary>
    public interface IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>
    {
        IConfiguration Configuration { get; }

        ILoggerFactory LoggerFactory { get; }

        IServiceProvider ServiceProvider { get; }

        IKafkaConsumerWorkerConfig WorkerConfig { get; }

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithWorkerKey(object workerKey);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConfiguration(IConfiguration configuration);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithLoggerFactory(ILoggerFactory loggerFactory);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithServiceProvider(IServiceProvider serviceProvider);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumer(IKafkaConsumer<TKey, TValue> consumer);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplyHandler(IKafkaReplyHandler<TKey, TValue, TReply> replyHandler);

        /// <summary>
        /// The replier answers are sent with. The worker owns it from here on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplier(IKafkaReplier<TReply> replier);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithRetryHandler(IRetryHandler<TKey, TValue> retryHandler);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithIdempotencyHandler(IIdempotencyHandler<TKey, TValue> idempotencyHandler);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithDeadLetterProducer(IKafkaProducer<byte[], KafkaMetadataMessage> deadLetterProducer);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumerLifecycleWorker(IKafkaConsumerLifecycleWorker<TKey, TValue> consumerLifecycleWorker);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumeResultErrorHandler(IConsumeResultErrorHandler<TKey, TValue> consumeResultErrorHandler);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithMessageOrderGuaranteeKeyHandler(Func<ConsumeResult<TKey, TValue>, object> messageOrderGuaranteeKeyHandler);

        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithWorkerConfiguration(Action<IKafkaConsumerWorkerConfigBuilder> configureWorker);

        IKafkaConsumerWorker<TKey, TValue> Build();
    }
}
