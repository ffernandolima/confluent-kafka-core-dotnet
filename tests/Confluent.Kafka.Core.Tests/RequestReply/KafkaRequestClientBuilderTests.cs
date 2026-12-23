using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.RequestReply;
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
        // Nothing listens here, so a client built against it never connects.
        private const string UnreachableBootstrapServers = "127.0.0.1:1";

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
                    .WithHeaderNames(new KafkaReplyHeaderNames { ReplyExpiresAt = null }))
                .Build());

            var memberNames = exception.Results.SelectMany(result => result.MemberNames).ToList();

            Assert.Contains(nameof(KafkaRequestClientConfig.ReplyTopic), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReplyPartition), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReplyTimeout), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.ReadyTimeout), memberNames);
            Assert.Contains(nameof(KafkaRequestClientConfig.HeaderNames), memberNames);
        }

        /// <summary>
        /// Replies are routed by an assigned partition and never committed. A consumer that commits,
        /// stores offsets, subscribes or is assigned on its own is refused, and because the check runs
        /// on the consumer as it was handed over, there is nothing left to override afterwards.
        /// </summary>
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

        /// <summary>
        /// The callback form builds the producer and the reply consumer in place, as the worker builder's
        /// callbacks do. Nothing connects, so no broker is needed.
        /// </summary>
        [Fact]
        public void Build_WithAProducerAndAReplyConsumerConfiguredInPlace_BuildsTheClient()
        {
            // Arrange
            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(producer => producer
                    .WithProducerConfiguration(producerConfig => producerConfig
                        .WithBootstrapServers(UnreachableBootstrapServers)
                        .WithEnableLogging(false)))
                .WithReplyConsumer(consumer => consumer
                    .WithConsumerConfiguration(consumerConfig => consumerConfig
                        .WithBootstrapServers(UnreachableBootstrapServers)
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

        /// <summary>
        /// A reply consumer configured in place is held to the same rules as one that is handed over.
        /// </summary>
        [Fact]
        public void Build_WithAReplyConsumerConfiguredInPlaceThatCommits_IsRejected()
        {
            // Arrange
            var builder = new KafkaRequestClientBuilder<string, string, string>()
                .WithProducer(KafkaMocks.CreateProducer<string, string>().Object)
                .WithReplyConsumer(consumer => consumer
                    .WithConsumerConfiguration(consumerConfig => consumerConfig
                        .WithBootstrapServers(UnreachableBootstrapServers)
                        .WithEnableAutoCommit(true)
                        .WithEnableLogging(false)))
                .WithClientConfiguration(client => client.WithReplyTopic(ReplyTopic));

            // Act & Assert
            var exception = Assert.Throws<KafkaConsumerConfigException>(builder.Build);

            Assert.Contains(exception.Results, result => result.MemberNames.Contains(nameof(KafkaConsumerConfig.EnableAutoCommit)));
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
            Assert.False(clientConfig.EnableLogging);

            // A name given in the section replaces its default, and the others keep theirs.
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
