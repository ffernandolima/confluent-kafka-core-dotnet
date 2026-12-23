using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public interface IKafkaRequestClientBuilder<TKey, TValue, TReply>
    {
        IConfiguration Configuration { get; }

        ILoggerFactory LoggerFactory { get; }

        IServiceProvider ServiceProvider { get; }

        IKafkaRequestClientConfig ClientConfig { get; }

        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithClientKey(object clientKey);

        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithConfiguration(IConfiguration configuration);

        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithLoggerFactory(ILoggerFactory loggerFactory);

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

        IKafkaRequestClientBuilder<TKey, TValue, TReply> WithClientConfiguration(Action<IKafkaRequestClientConfigBuilder> configureClient);

        IKafkaRequestClient<TKey, TValue, TReply> Build();
    }
}
