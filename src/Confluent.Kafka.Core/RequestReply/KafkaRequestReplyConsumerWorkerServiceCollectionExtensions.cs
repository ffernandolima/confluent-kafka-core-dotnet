using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.RequestReply;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;

namespace Microsoft.Extensions.DependencyInjection
{
    public static class KafkaRequestReplyConsumerWorkerServiceCollectionExtensions
    {
        /// <summary>
        /// Registers a worker that answers requests, and the hosted service that runs it. Success
        /// replies are produced from the processing pipeline; a failure reply is produced once the
        /// blocking retries are exhausted, so the caller sees an exception rather than waiting out
        /// its timeout.
        /// </summary>
        public static IServiceCollection AddKafkaRequestReplyConsumerWorker<TKey, TValue, TReply>(
            this IServiceCollection services,
            Action<IServiceProvider, IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>> configureWorker,
            object workerKey = null)
        {
            if (services is null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (configureWorker is null)
            {
                throw new ArgumentNullException(nameof(configureWorker));
            }

            var workerAlreadyRegistered = services.Any(descriptor =>
                descriptor.IsKeyedService &&
                descriptor.ServiceType == typeof(IKafkaConsumerWorker<TKey, TValue>) &&
                Equals(descriptor.ServiceKey, workerKey));

            services.TryAddKeyedSingleton(workerKey, (serviceProvider, _) =>
            {
                var builder = KafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>.Configure(
                    serviceProvider,
                    serviceProvider.GetService<IConfiguration>(),
                    serviceProvider.GetService<ILoggerFactory>(),
                    configureWorker,
                    workerKey);

                return builder;
            });

            services.TryAddKeyedSingleton(workerKey, (serviceProvider, _) =>
            {
                var builder = serviceProvider.GetRequiredKeyedService<IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>>(workerKey);

                var consumerWorker = builder.Build();

                return consumerWorker;
            });

            if (workerKey is null)
            {
                services.TryAddEnumerable(
                    ServiceDescriptor.Singleton<IHostedService, KafkaConsumerService<TKey, TValue>>(
                        serviceProvider =>
                        {
                            var consumerWorker = serviceProvider.GetRequiredService<IKafkaConsumerWorker<TKey, TValue>>();

                            var consumerService = new KafkaConsumerService<TKey, TValue>(consumerWorker);

                            return consumerService;
                        }));
            }
            else if (!workerAlreadyRegistered)
            {
                // The host only starts hosted services registered without a key, so the service is
                // registered that way and resolves its keyed worker itself. It is added once per
                // key: a repeated call must not make the host run the same worker twice.
                services.AddSingleton<IHostedService>(
                    serviceProvider =>
                    {
                        var consumerWorker = serviceProvider.GetRequiredKeyedService<IKafkaConsumerWorker<TKey, TValue>>(workerKey);

                        var consumerService = new KafkaConsumerService<TKey, TValue>(consumerWorker);

                        return consumerService;
                    });
            }

            return services;
        }
    }
}
