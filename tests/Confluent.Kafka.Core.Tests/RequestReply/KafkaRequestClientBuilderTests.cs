using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Conversion.Internal;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    using static KafkaRequestReplyFakes;

    public sealed class KafkaRequestClientBuilderTests
    {
        // A real client is pointed at the broker: one that is created against an address where nothing
        // listens and disposed at once can crash the native library on Linux.
        private const string BootstrapServers = "localhost:9092";

        [Fact]
        public void Build_WithAProducerAndAReplyConsumer_BuildsTheClientOnce()
        {
            // Arrange
            var builder = CreateBuilder();

            // Act
            using var client = builder.Build();

            // Assert
            Assert.NotNull(client);
            Assert.Same(client, builder.Build());
        }

        [Fact]
        public void Build_RequiresAProducerAndAReplyConsumer()
        {
            Assert.Throws<InvalidOperationException>(() => new KafkaRequestClientBuilder<string, string, string>()
                .WithReplyConsumer(new ReplyConsumer().Mock.Object)
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic))
                .Build());

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic))
                .Build());
        }

        [Fact]
        public void Build_ValidatesTheClientConfiguration()
        {
            var exception = Assert.Throws<KafkaRequestClientConfigException>(() => new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                .WithReplyConsumer(new ReplyConsumer().Mock.Object)
                .WithClientConfiguration(client => client
                    .WithReplyPartition(-1)
                    .WithReplyTimeout(TimeSpan.Zero)
                    .WithReadyTimeout(TimeSpan.Zero)
                    .WithReadyAttemptTimeout(TimeSpan.Zero)
                    .WithReadyRetryDelay(TimeSpan.FromSeconds(-1))
                    .WithReadyRetryMaxDelay(TimeSpan.FromSeconds(-2))
                    .WithExceptionDelay(TimeSpan.FromSeconds(-1))
                    .WithShutdownTimeout(TimeSpan.Zero)
                    .WithHeaderNames(new KafkaReplyHeaderNames { ReplyExpiresAt = null }))
                .Build());

            var memberNames = exception.Results.SelectMany(result => result.MemberNames).ToList();

            Assert.Contains(nameof(KafkaRequestClientConfig.ReplyTopic), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReplyPartition), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReplyTimeout), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReadyTimeout), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReadyAttemptTimeout), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReadyRetryDelay), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReadyRetryMaxDelay), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ExceptionDelay), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ShutdownTimeout), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.HeaderNames), memberNames);
        }

        [Fact]
        public void Build_RejectsAReplyConsumerThatCommitsSubscribesOrIsAssigned()
        {
            var exception = Assert.Throws<KafkaConsumerConfigException>(() => CreateBuilder(consumer =>
            {
                consumer.EnableAutoCommit = true;
                consumer.EnableAutoOffsetStore = true;
                consumer.CommitAfterConsuming = true;
                consumer.TopicSubscriptions = [ReplyTopic];
                consumer.PartitionAssignments = [new TopicPartition(ReplyTopic, 0)];
            })
            .Build());

            var memberNames = exception.Results.SelectMany(result => result.MemberNames).ToList();

            Assert.Contains(nameof(KafkaConsumerConfig.EnableAutoCommit), memberNames);
            Assert.Contains(nameof(KafkaConsumerConfig.EnableAutoOffsetStore), memberNames);
            Assert.Contains(nameof(KafkaConsumerConfig.CommitAfterConsuming), memberNames);
            Assert.Contains(nameof(KafkaConsumerConfig.TopicSubscriptions), memberNames);
            Assert.Contains(nameof(KafkaConsumerConfig.PartitionAssignments), memberNames);
        }

        [Fact]
        public void Build_RejectsAReplyConsumerThatIsAlreadySubscribed()
        {
            // Arrange
            var replyConsumer = new ReplyConsumer();

            replyConsumer.Mock
                .SetupGet(consumer => consumer.Subscription)
                .Returns([ReplyTopic]);

            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                .WithReplyConsumer(replyConsumer.Mock.Object)
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic));

            // Act & Assert
            Assert.Throws<InvalidOperationException>(builder.Build);
        }

        [Fact]
        public void Build_WithAProducerAndAReplyConsumerConfiguredInPlace_BuildsTheClient()
        {
            // Arrange
            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(producer => producer
                    .WithProducerConfiguration(producerConfig => producerConfig
                        .WithBootstrapServers(BootstrapServers)
                        .WithEnableLogging(false)))
                .WithReplyConsumer(consumer => consumer
                    .WithConsumerConfiguration(consumerConfig => consumerConfig
                        .WithBootstrapServers(BootstrapServers)
                        .WithEnableAutoCommit(false)
                        .WithEnableAutoOffsetStore(false)
                        .WithEnableLogging(false)))
                .WithClientConfiguration(client => client
                    .WithReplyTopic(ReplyTopic)
                    .WithEnableLogging(false));

            // Act
            using var client = builder.Build();

            // Assert
            Assert.NotNull(client);
        }

        [Fact]
        public void Build_WithAReplyConsumerConfiguredInPlaceThatCommits_IsRejected()
        {
            // Arrange
            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                .WithReplyConsumer(consumer => consumer
                    .WithConsumerConfiguration(consumerConfig => consumerConfig
                        .WithBootstrapServers(BootstrapServers)
                        .WithEnableAutoCommit(true)
                        .WithEnableLogging(false)))
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic));

            // Act & Assert
            try
            {
                var exception = Assert.Throws<KafkaConsumerConfigException>(builder.Build);

                Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(KafkaConsumerConfig.EnableAutoCommit)));
            }
            finally
            {
                // The builder rejected the consumer it had built in place, so nothing else disposes it.
                var options = ((IOptionsConverter<KafkaRequestClientOptions<string, string, string>>)builder).ToOptions();

                options.ReplyConsumer.Dispose();
            }
        }

        [Fact]
        public void With_CalledTwice_Throws()
        {
            var producer = KafkaMocks.CreateProducer<string, string>().Object;
            var replyConsumer = new ReplyConsumer().Mock.Object;

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(producer)
                .WithProducer(producer));

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestClientBuilder<string, string, string>()
                .WithReplyConsumer(replyConsumer)
                .WithReplyConsumer(replyConsumer));

            Assert.Throws<InvalidOperationException>(() => new KafkaRequestClientBuilder<string, string, string>()
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic))
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic)));
        }

        [Fact]
        public void WithClientConfiguration_BindsTheConfigurationSection()
        {
            // Arrange
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Kafka:RequestClient:RequestTopic"] = "orders",
                    ["Kafka:RequestClient:ReplyTopic"] = "orders.reply",
                    ["Kafka:RequestClient:ReplyPartition"] = "4",
                    ["Kafka:RequestClient:ReplyTimeout"] = "00:00:02",
                    ["Kafka:RequestClient:ReadyTimeout"] = "00:00:10",
                    ["Kafka:RequestClient:ReadyAttemptTimeout"] = "00:00:03",
                    ["Kafka:RequestClient:ReadyRetryDelay"] = "00:00:00.5",
                    ["Kafka:RequestClient:ReadyRetryMaxDelay"] = "00:00:08",
                    ["Kafka:RequestClient:ExceptionDelay"] = "00:00:02",
                    ["Kafka:RequestClient:ShutdownTimeout"] = "00:00:20",
                    ["Kafka:RequestClient:EnableLogging"] = "false",
                    ["Kafka:RequestClient:HeaderNames:CorrelationId"] = "x-custom-correlation-id"
                })
                .Build();

            // Act
            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithConfiguration(configuration)
                .WithClientConfiguration(client => client.FromConfiguration("Kafka:RequestClient"));

            // Assert
            var clientConfig = builder.ClientConfig;

            Assert.Equal("orders", clientConfig.RequestTopic);
            Assert.Equal("orders.reply", clientConfig.ReplyTopic);
            Assert.Equal(4, clientConfig.ReplyPartition);
            Assert.Equal(TimeSpan.FromSeconds(2), clientConfig.ReplyTimeout);
            Assert.Equal(TimeSpan.FromSeconds(10), clientConfig.ReadyTimeout);
            Assert.Equal(TimeSpan.FromSeconds(3), clientConfig.ReadyAttemptTimeout);
            Assert.Equal(TimeSpan.FromMilliseconds(500), clientConfig.ReadyRetryDelay);
            Assert.Equal(TimeSpan.FromSeconds(8), clientConfig.ReadyRetryMaxDelay);
            Assert.Equal(TimeSpan.FromSeconds(2), clientConfig.ExceptionDelay);
            Assert.Equal(TimeSpan.FromSeconds(20), clientConfig.ShutdownTimeout);
            Assert.False(clientConfig.EnableLogging);

            Assert.Equal("x-custom-correlation-id", clientConfig.HeaderNames.CorrelationId);
            Assert.Equal("X-Reply-Topic", clientConfig.HeaderNames.ReplyTopic);
        }

        [Fact]
        public void WithClientConfiguration_WithoutHeaderNamesInTheSection_KeepsTheDefaults()
        {
            // Arrange
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["RequestClient:ReplyTopic"] = "orders.reply"
                })
                .Build();

            // Act
            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithConfiguration(configuration)
                .WithClientConfiguration(client => client
                    .FromConfiguration("RequestClient")
                    .WithReplyPartition(2));

            // Assert
            var clientConfig = builder.ClientConfig;

            Assert.Equal("orders.reply", clientConfig.ReplyTopic);
            Assert.Equal(2, clientConfig.ReplyPartition);
            Assert.Equal(TimeSpan.FromSeconds(5), clientConfig.ReplyTimeout);
            Assert.Equal(TimeSpan.FromSeconds(5), clientConfig.ReadyAttemptTimeout);
            Assert.Equal(TimeSpan.FromMilliseconds(200), clientConfig.ReadyRetryDelay);
            Assert.Equal(TimeSpan.FromSeconds(5), clientConfig.ReadyRetryMaxDelay);
            Assert.Equal(TimeSpan.FromSeconds(1), clientConfig.ExceptionDelay);
            Assert.Equal(TimeSpan.FromSeconds(10), clientConfig.ShutdownTimeout);
            Assert.Equal("X-Correlation-Id", clientConfig.HeaderNames.CorrelationId);
            Assert.Equal("X-Reply-Expires-At", clientConfig.HeaderNames.ReplyExpiresAt);
        }

        [Fact]
        public void ReplierConfiguration_BindsTheConfigurationSection()
        {
            // Arrange
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Replier:RequestExpiryTolerance"] = "00:01:00",
                    ["Replier:MaxErrorLength"] = "256",
                    ["Replier:ErrorReplyTimeout"] = "00:00:02",
                    ["Replier:HeaderNames:ReplyError"] = "x-custom-reply-error"
                })
                .Build();

            // Act
            var builder = new KafkaReplierBuilder<string>()
                .WithConfiguration(configuration)
                .WithReplierConfiguration(replier => replier.FromConfiguration("Replier"));

            // Assert
            var replierConfig = builder.ReplierConfig;

            Assert.Equal(TimeSpan.FromMinutes(1), replierConfig.RequestExpiryTolerance);
            Assert.Equal(256, replierConfig.MaxErrorLength);
            Assert.Equal(TimeSpan.FromSeconds(2), replierConfig.ErrorReplyTimeout);
            Assert.Equal("x-custom-reply-error", replierConfig.HeaderNames.ReplyError);
            Assert.Equal("X-Correlation-Id", replierConfig.HeaderNames.CorrelationId);
        }

        #region Helpers

        private static IKafkaRequestClientBuilder<string, string, string> CreateBuilder(Action<KafkaConsumerConfig> configureReplyConsumer = null)
        {
            var replyConsumer = new ReplyConsumer();

            configureReplyConsumer?.Invoke((KafkaConsumerConfig)replyConsumer.Mock.Object.Options.ConsumerConfig);

            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                .WithReplyConsumer(replyConsumer.Mock.Object)
                .WithClientConfiguration(client => client
                    .WithRequestTopic(RequestTopic)
                    .WithReplyTopic(ReplyTopic)
                    .WithEnableLogging(false));

            return builder;
        }

        #endregion Helpers
    }
}
