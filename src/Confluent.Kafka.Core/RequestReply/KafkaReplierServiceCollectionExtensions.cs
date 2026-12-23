using Confluent.Kafka.Core.RequestReply;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class KafkaReplierServiceCollectionExtensions
    {
        /// <summary>
        /// Registers a replier, for a request-reply worker or for a consumer loop of your own.
        /// </summary>
        public static IServiceCollection AddKafkaReplier<TReply>(
            this IServiceCollection services,
            Action<IServiceProvider, IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey = null)
        {
            if (services is null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (configureReplier is null)
            {
                throw new ArgumentNullException(nameof(configureReplier));
            }

            services.TryAddKeyedSingleton(replierKey, (serviceProvider, _) =>
            {
                var builder = KafkaReplierBuilder<TReply>.Configure(
                    serviceProvider,
                    serviceProvider.GetService<IConfiguration>(),
                    serviceProvider.GetService<ILoggerFactory>(),
                    configureReplier,
                    replierKey);

                return builder;
            });

            services.TryAddKeyedSingleton(replierKey, (serviceProvider, _) =>
            {
                var builder = serviceProvider.GetRequiredKeyedService<IKafkaReplierBuilder<TReply>>(replierKey);

                var replier = builder.Build();

                return replier;
            });

            return services;
        }
    }
}
