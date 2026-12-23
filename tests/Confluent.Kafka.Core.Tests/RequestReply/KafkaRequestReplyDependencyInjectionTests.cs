using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using System.Linq;
using Xunit;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    using static KafkaRequestReplyFakes;

    public sealed class KafkaRequestReplyDependencyInjectionTests
    {
        private const string Key = "the-key";

        [Theory]
        [InlineData(null)]
        [InlineData(Key)]
        public void AddKafkaRequestClient_RegistersTheBuilderAndTheClient(string clientKey)
        {
            // Arrange
            var services = new ServiceCollection();

            services.AddKafkaRequestClient<string, string, string>(
                (_, builder) => builder
                    .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                    .WithReplyConsumer(new ReplyConsumer().Mock.Object)
                    .WithClientConfiguration(client => client
                        .WithReplyTopic(ReplyTopic)
                        .WithEnableLogging(false)),
                clientKey);

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var builder = serviceProvider.GetRequiredKeyedService<IKafkaRequestClientBuilder<string, string, string>>(clientKey);
            var client = serviceProvider.GetRequiredKeyedService<IKafkaRequestClient<string, string, string>>(clientKey);

            // Assert
            Assert.IsType<KafkaRequestClient<string, string, string>>(client);
            Assert.Same(client, builder.Build());
            Assert.Same(client, serviceProvider.GetRequiredKeyedService<IKafkaRequestClient<string, string, string>>(clientKey));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(Key)]
        public void AddKafkaReplier_RegistersTheBuilderAndTheReplier(string replierKey)
        {
            // Arrange
            var services = new ServiceCollection();

            services.AddKafkaReplier<string>(
                (_, builder) => builder.WithProducer(KafkaMocks.CreateProducer<byte[], string>().Object),
                replierKey);

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var builder = serviceProvider.GetRequiredKeyedService<IKafkaReplierBuilder<string>>(replierKey);
            var replier = serviceProvider.GetRequiredKeyedService<IKafkaReplier<string>>(replierKey);

            // Assert
            Assert.IsType<KafkaReplier<string>>(replier);
            Assert.Same(replier, builder.Build());
        }

        [Fact]
        public void AddKafkaRequestReplyConsumerWorker_WithAReplierFromTheContainer_UsesTheRegisteredReplier()
        {
            // Arrange
            var services = new ServiceCollection();

            services.AddKafkaReplier<string>(
                (_, builder) => builder.WithProducer(KafkaMocks.CreateProducer<byte[], string>().Object),
                Key);

            services.AddKafkaRequestReplyConsumerWorker<string, string, string>(
                (_, builder) => builder
                    .WithConsumer(new RequestConsumer().Mock.Object)
                    .WithReplyHandler(Mock.Of<IKafkaReplyHandler<string, string, string>>())
                    .WithReplier(replierKey: Key));

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var worker = serviceProvider.GetRequiredService<IKafkaConsumerWorker<string, string>>();

            // Assert
            Assert.IsType<KafkaRequestReplyConsumerWorker<string, string, string>>(worker);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(Key)]
        public void AddKafkaRequestReplyConsumerWorker_RegistersTheWorkerAndAHostedServiceTheHostCanSee(string workerKey)
        {
            // Arrange
            var services = new ServiceCollection();

            services.AddKafkaRequestReplyConsumerWorker<string, string, string>(
                (_, builder) => builder
                    .WithConsumer(new RequestConsumer().Mock.Object)
                    .WithReplyHandler(Mock.Of<IKafkaReplyHandler<string, string, string>>())
                    .WithReplier(Mock.Of<IKafkaReplier<string>>()),
                workerKey);

            using var serviceProvider = services.BuildServiceProvider();

            // Act
            var worker = serviceProvider.GetRequiredKeyedService<IKafkaConsumerWorker<string, string>>(workerKey);
            var hostedServices = serviceProvider.GetServices<IHostedService>().ToList();

            // Assert
            Assert.IsType<KafkaRequestReplyConsumerWorker<string, string, string>>(worker);

            var hostedService = Assert.Single(hostedServices);

            Assert.IsType<KafkaConsumerService<string, string>>(hostedService);
        }
    }
}
