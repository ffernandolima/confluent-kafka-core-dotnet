using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal sealed class KafkaReplierFactory : IKafkaReplierFactory
    {
        private static readonly Lazy<KafkaReplierFactory> Factory = new(
            () => new KafkaReplierFactory(), isThreadSafe: true);

        public static KafkaReplierFactory Instance => Factory.Value;

        private KafkaReplierFactory()
        { }

        public IKafkaReplier<TReply> GetOrCreateReplier<TReply>(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey)
        {
            var replier = serviceProvider?.GetKeyedService<IKafkaReplier<TReply>>(replierKey) ??
                CreateReplier<TReply>(
                    serviceProvider,
                    configuration,
                    loggerFactory,
                    (_, builder) => configureReplier?.Invoke(builder),
                    replierKey);

            return replier;
        }

        public IKafkaReplier<TReply> CreateReplier<TReply>(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey)
        {
            var replier = KafkaReplierBuilder<TReply>.Build(
                serviceProvider,
                configuration ?? serviceProvider?.GetService<IConfiguration>(),
                loggerFactory ?? serviceProvider?.GetService<ILoggerFactory>(),
                configureReplier,
                replierKey);

            return replier;
        }
    }
}
