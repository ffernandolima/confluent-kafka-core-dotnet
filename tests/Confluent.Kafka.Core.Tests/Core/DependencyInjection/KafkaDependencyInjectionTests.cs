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

        /// <summary>
        /// Every method of the fluent builder takes a key, and each one has to hand that key, and
        /// nothing else, to the registration it wraps.
        /// </summary>
        [Fact]
        public void KafkaBuilder_PassesTheGivenKeyToEveryRegistration()
        {
            var registrations = new (string Name, Action<IKafkaBuilder> Register)[]
            {
                ("AddKafkaConsumer",
                    builder => builder.AddKafkaConsumer<Null, string>((_, _) => { }, Key)),

                ("AddKafkaConsumerHandlerFactory with options",
                    builder => builder.AddKafkaConsumerHandlerFactory<Null, string>((_, _) => { }, Key)),

                ("AddKafkaConsumerHandlerFactory with a factory",
                    builder => builder.AddKafkaConsumerHandlerFactory<Null, string>(_ => null, Key)),

                ("AddKafkaConsumerWorker",
                    builder => builder.AddKafkaConsumerWorker<Null, string>((_, _) => { }, Key)),

                ("AddKafkaRetryConsumerWorker",
                    builder => builder.AddKafkaRetryConsumerWorker((_, _) => { }, Key)),

                ("AddKafkaProducer",
                    builder => builder.AddKafkaProducer<Null, string>((_, _) => { }, Key)),

                ("AddKafkaProducerHandlerFactory with options",
                    builder => builder.AddKafkaProducerHandlerFactory<Null, string>((_, _) => { }, Key)),

                ("AddKafkaProducerHandlerFactory with a factory",
                    builder => builder.AddKafkaProducerHandlerFactory<Null, string>(_ => null, Key)),

                ("AddKafkaRequestClient",
                    builder => builder.AddKafkaRequestClient<Null, string, string>((_, _) => { }, Key)),

                ("AddKafkaReplier",
                    builder => builder.AddKafkaReplier<string>((_, _) => { }, Key)),

                ("AddKafkaRequestReplyConsumerWorker",
                    builder => builder.AddKafkaRequestReplyConsumerWorker<Null, string, string>((_, _) => { }, Key))
            };

            foreach (var (name, register) in registrations)
            {
                // Arrange
                var services = new ServiceCollection();

                // Act
                services.AddKafka(register);

                // Assert
                var keyedDescriptors = services.Where(descriptor => descriptor.IsKeyedService).ToList();

                Assert.True(keyedDescriptors.Count > 0, $"{name} registered nothing under a key.");

                Assert.All(keyedDescriptors, descriptor => Assert.True(
                    Equals(Key, descriptor.ServiceKey),
                    $"{name} registered {descriptor.ServiceType} under '{descriptor.ServiceKey}' instead of '{Key}'."));
            }
        }
    }
}
