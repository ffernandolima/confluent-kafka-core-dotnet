using Confluent.Kafka.Core.RequestReply;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class KafkaRequestClientServiceCollectionExtensions
    {
        /// <summary>
        /// Registers a request client. It owns its own reply consume loop and does not require a host,
        /// so it works in a console application as well as under the generic host.
        /// </summary>
        public static IServiceCollection AddKafkaRequestClient<TKey, TValue, TReply>(
            this IServiceCollection services,
            Action<IServiceProvider, IKafkaRequestClientBuilder<TKey, TValue, TReply>> configureClient,
            object clientKey = null)
        {
            if (services is null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (configureClient is null)
            {
                throw new ArgumentNullException(nameof(configureClient));
            }

            services.TryAddKeyedSingleton(clientKey, (serviceProvider, _) =>
            {
                var builder = KafkaRequestClientBuilder<TKey, TValue, TReply>.Configure(
                    serviceProvider,
                    serviceProvider.GetService<IConfiguration>(),
                    serviceProvider.GetService<ILoggerFactory>(),
                    configureClient,
                    clientKey);

                return builder;
            });

            services.TryAddKeyedSingleton(clientKey, (serviceProvider, _) =>
            {
                var builder = serviceProvider.GetRequiredKeyedService<IKafkaRequestClientBuilder<TKey, TValue, TReply>>(clientKey);

                var client = builder.Build();

                return client;
            });

            return services;
        }
    }
}
