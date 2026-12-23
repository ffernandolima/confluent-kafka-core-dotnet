using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Builds a replier. Each <c>With*</c> method can be called once.
    /// </summary>
    public interface IKafkaReplierBuilder<TReply>
    {
        /// <summary>
        /// The configuration the replier settings can be read from.
        /// </summary>
        IConfiguration Configuration { get; }

        /// <summary>
        /// The factory the replier takes its logger from.
        /// </summary>
        ILoggerFactory LoggerFactory { get; }

        /// <summary>
        /// The provider used to resolve what was not given to the builder, such as the logger factory.
        /// </summary>
        IServiceProvider ServiceProvider { get; }

        /// <summary>
        /// The settings the replier is built with.
        /// </summary>
        IKafkaReplierConfig ReplierConfig { get; }

        /// <summary>
        /// The key the replier is registered under, when it is registered in a container.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithReplierKey(object replierKey);

        /// <summary>
        /// The configuration <see cref="IKafkaReplierConfigBuilder.FromConfiguration"/> reads from.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithConfiguration(IConfiguration configuration);

        /// <summary>
        /// The factory the replier takes its logger from. Without one, the service provider is asked.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithLoggerFactory(ILoggerFactory loggerFactory);

        /// <summary>
        /// The provider used to resolve what was not given to the builder.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithServiceProvider(IServiceProvider serviceProvider);

        /// <summary>
        /// The producer replies are sent with. The replier owns it from here on.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithProducer(IKafkaProducer<byte[], TReply> producer);

        /// <summary>
        /// Changes the replier settings. Settings left alone keep their defaults.
        /// </summary>
        IKafkaReplierBuilder<TReply> WithReplierConfiguration(Action<IKafkaReplierConfigBuilder> configureReplier);

        /// <summary>
        /// Validates the settings and returns the replier. A producer is required. Calling it again
        /// returns the same instance.
        /// </summary>
        IKafkaReplier<TReply> Build();
    }
}
