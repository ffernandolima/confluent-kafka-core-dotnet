using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Builds a request client. Each <c>With*</c> method can be called once.
    /// </summary>
    public interface IKafkaRequestClientBuilder<TKey, TValue, TReply>
    {
        /// <summary>
        /// The configuration the client settings can be read from.
        /// </summary>
        IConfiguration Configuration { get; }

        /// <summary>
        /// The factory the client takes its logger from.
        /// </summary>
        ILoggerFactory LoggerFactory { get; }

        /// <summary>
        /// The provider used to resolve what was not given to the builder, such as the logger factory.
        /// </summary>
        IServiceProvider ServiceProvider { get; }

        /// <summary>
        /// The settings the client is built with.
        /// </summary>
        IKafkaRequestClientConfig ClientConfig { get; }

        /// <summary>
        /// The key the client is registered under, when it is registered in a container.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithClientKey(object clientKey);

        /// <summary>
        /// The configuration <see cref="IKafkaRequestClientConfigBuilder.FromConfiguration"/> reads from.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithConfiguration(IConfiguration configuration);

        /// <summary>
        /// The factory the client takes its logger from. Without one, the service provider is asked.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithLoggerFactory(ILoggerFactory loggerFactory);

        /// <summary>
        /// The provider used to resolve what was not given to the builder.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithServiceProvider(IServiceProvider serviceProvider);

        /// <summary>
        /// The producer requests are sent with. The client owns it from here on.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithProducer(IKafkaProducer<TKey, TValue> producer);

        /// <summary>
        /// The consumer replies are read with. It must not commit, store offsets, subscribe or be
        /// assigned: the client assigns it the reply partition itself. The client owns it from here on.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithReplyConsumer(IKafkaConsumer<byte[], TReply> replyConsumer);

        /// <summary>
        /// Changes the client settings. The reply topic is required; the rest keep their defaults.
        /// </summary>
        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithClientConfiguration(Action<IKafkaRequestClientConfigBuilder> configureClient);

        /// <summary>
        /// Validates the settings and the reply consumer, and returns the client, which starts reading
        /// replies at once. A producer and a reply consumer are required. Calling it again returns the
        /// same instance.
        /// </summary>
        IKafkaRequestClient<TKey, TValue, TReply> Build();
    }
}
