using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public interface IKafkaReplierBuilder<TReply>
    {
        IConfiguration Configuration { get; }

        ILoggerFactory LoggerFactory { get; }

        IServiceProvider ServiceProvider { get; }

        IKafkaReplierConfig ReplierConfig { get; }

        IKafkaReplierBuilder<TReply> WithReplierKey(object replierKey);

        IKafkaReplierBuilder<TReply> WithConfiguration(IConfiguration configuration);

        IKafkaReplierBuilder<TReply> WithLoggerFactory(ILoggerFactory loggerFactory);

        IKafkaReplierBuilder<TReply> WithServiceProvider(IServiceProvider serviceProvider);

        /// <summary>
        /// The producer replies are sent with. The replier owns it from here on.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithProducer(IKafkaProducer<byte[], TReply> producer);

        IKafkaReplierBuilder<TReply> WithReplierConfiguration(Action<IKafkaReplierConfigBuilder> configureReplier);

        IKafkaReplier<TReply> Build();
    }
}
