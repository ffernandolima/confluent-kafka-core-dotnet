using Confluent.Kafka.Core.DependencyInjection;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using System;
using System.Linq;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.DependencyInjection
{
    public sealed class KafkaDependencyInjectionTests
    {
        private const string Key = "the-key";

        /// <summary>
        /// The generic host starts what <c>GetServices&lt;IHostedService&gt;()</c> returns, and that
        /// call does not see keyed registrations. A worker registered with a key still has to start.
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData(Key)]
        public void AddKafkaConsumerWorker_RegistersAHostedServiceTheHostCanSee(string workerKey)
        {
            // Arrange
            var services = new ServiceCollection();

            services.AddKafkaConsumerWorker<Null, string>(
                (_, builder) => builder
                    .WithConsumer(KafkaMocks.CreateConsumer<Null, string>().Object)
                    .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>()),
                workerKey);

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var hostedServices = serviceProvider.GetServices<IHostedService>().ToList();

            // Assert
            var hostedService = Assert.Single(hostedServices);

            Assert.IsType<KafkaConsumerService<Null, string>>(hostedService);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(Key)]
        public void AddKafkaRetryConsumerWorker_RegistersAHostedServiceTheHostCanSee(string workerKey)
        {
            // Arrange
            var services = new ServiceCollection();

            services.AddKafkaRetryConsumerWorker(
                (_, builder) => builder
                    .WithConsumer(KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>().Object)
                    .WithSourceProducer(KafkaMocks.CreateProducer<byte[], byte[]>().Object),
                workerKey);

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var hostedServices = serviceProvider.GetServices<IHostedService>().ToList();

            // Assert
            var hostedService = Assert.Single(hostedServices);

            Assert.IsType<KafkaRetryConsumerService>(hostedService);
        }

        /// <summary>
        /// Registering the same keyed worker twice must not make the host run it twice.
        /// </summary>
        [Fact]
        public void AddKafkaConsumerWorker_CalledTwiceWithTheSameKey_RegistersOneHostedService()
        {
            // Arrange
            var services = new ServiceCollection();

            for (var attempt = 0; attempt < 2; attempt++)
            {
                services.AddKafkaConsumerWorker<Null, string>(
                    (_, builder) => builder
                        .WithConsumer(KafkaMocks.CreateConsumer<Null, string>().Object)
                        .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>()),
                    Key);
            }

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var hostedServices = serviceProvider.GetServices<IHostedService>().ToList();

            // Assert
            Assert.Single(hostedServices);
        }
    }
}
