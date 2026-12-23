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
        /// <summary>
        /// The configuration the worker settings can be read from.
        /// </summary>
        IConfiguration Configuration { get; }

        /// <summary>
        /// The factory the worker takes its logger from.
        /// </summary>
        ILoggerFactory LoggerFactory { get; }

        /// <summary>
        /// The provider used to resolve what was not given to the builder, such as the logger factory.
        /// </summary>
        IServiceProvider ServiceProvider { get; }

        /// <summary>
        /// The settings the worker is built with.
        /// </summary>
        IKafkaConsumerWorkerConfig WorkerConfig { get; }

        /// <summary>
        /// The key the worker is registered under, when it is registered in a container.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithWorkerKey(object workerKey);

        /// <summary>
        /// The configuration <see cref="IKafkaConsumerWorkerConfigBuilder.FromConfiguration"/> reads from.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConfiguration(IConfiguration configuration);

        /// <summary>
        /// The factory the worker takes its logger from. Without one, the service provider is asked.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithLoggerFactory(ILoggerFactory loggerFactory);

        /// <summary>
        /// The provider used to resolve what was not given to the builder.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithServiceProvider(IServiceProvider serviceProvider);

        /// <summary>
        /// The consumer requests are read with. It must have auto commit and the automatic offset
        /// store turned off, and a default timeout greater than zero, which is how long the worker
        /// polls. The worker owns it from here on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumer(IKafkaConsumer<TKey, TValue> consumer);

        /// <summary>
        /// The handler that processes a request and returns the value to reply with.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplyHandler(IKafkaReplyHandler<TKey, TValue, TReply> replyHandler);

        /// <summary>
        /// The replier answers are sent with. The worker owns it from here on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplier(IKafkaReplier<TReply> replier);

        /// <summary>
        /// The handler that retries a failed request in place, before the error reply is sent. It is
        /// used when the worker setting <c>EnableRetryOnFailure</c> is on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithRetryHandler(IRetryHandler<TKey, TValue> retryHandler);

        /// <summary>
        /// The handler that recognises a request that was already processed. It is used when the worker
        /// setting <c>EnableIdempotency</c> is on. A request it suppresses gets no reply. The worker
        /// owns it from here on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithIdempotencyHandler(IIdempotencyHandler<TKey, TValue> idempotencyHandler);

        /// <summary>
        /// The producer a failed request is sent to the dead letter topic with. It is used when the
        /// worker setting <c>EnableDeadLetterTopic</c> is on. The worker owns it from here on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithDeadLetterProducer(IKafkaProducer<byte[], KafkaMetadataMessage> deadLetterProducer);

        /// <summary>
        /// A hook that runs when the worker starts and when it stops.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumerLifecycleWorker(IKafkaConsumerLifecycleWorker<TKey, TValue> consumerLifecycleWorker);

        /// <summary>
        /// A hook that receives a request whose processing failed, after the error reply was sent.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumeResultErrorHandler(IConsumeResultErrorHandler<TKey, TValue> consumeResultErrorHandler);

        /// <summary>
        /// Returns the key that requests are kept in order by. It is used when the worker setting
        /// <c>EnableMessageOrderGuarantee</c> is on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithMessageOrderGuaranteeKeyHandler(Func<ConsumeResult<TKey, TValue>, object> messageOrderGuaranteeKeyHandler);

        /// <summary>
        /// Changes the worker settings. They start from the request-reply defaults: no pause between
        /// polls, and a failed request is committed. The retry topic cannot be turned on.
        /// </summary>
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithWorkerConfiguration(Action<IKafkaConsumerWorkerConfigBuilder> configureWorker);

        /// <summary>
        /// Validates the settings and returns the worker. A consumer, a reply handler and a replier are
        /// required. Calling it again returns the same instance.
        /// </summary>
        IKafkaConsumerWorker<TKey, TValue> Build();
    }
}
