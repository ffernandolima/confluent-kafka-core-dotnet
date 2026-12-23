using Confluent.Kafka.Core.Internal;
using Microsoft.Extensions.Configuration;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal sealed class KafkaRequestClientConfigBuilder :
        FunctionalBuilder<KafkaRequestClientConfig, IKafkaRequestClientConfig, KafkaRequestClientConfigBuilder>,
        IKafkaRequestClientConfigBuilder
    {
        public KafkaRequestClientConfigBuilder(IKafkaRequestClientConfig clientConfig = null, IConfiguration configuration = null)
            : base(clientConfig, configuration)
        { }

        public IKafkaRequestClientConfigBuilder FromConfiguration(string sectionKey)
        {
            AppendAction(config =>
            {
                if (!string.IsNullOrWhiteSpace(sectionKey))
                {
                    config = Bind(config, sectionKey);
                }
            });
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithRequestTopic(string requestTopic)
        {
            AppendAction(config => config.RequestTopic = requestTopic);
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithReplyTopic(string replyTopic)
        {
            AppendAction(config => config.ReplyTopic = replyTopic);
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithReplyPartition(int replyPartition)
        {
            AppendAction(config => config.ReplyPartition = replyPartition);
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithReplyTimeout(TimeSpan replyTimeout)
        {
            AppendAction(config => config.ReplyTimeout = replyTimeout);
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithReadyTimeout(TimeSpan readyTimeout)
        {
            AppendAction(config => config.ReadyTimeout = readyTimeout);
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithHeaderNames(KafkaReplyHeaderNames headerNames)
        {
            AppendAction(config => config.HeaderNames = headerNames);
            return this;
        }

        public IKafkaRequestClientConfigBuilder WithEnableLogging(bool enableLogging)
        {
            AppendAction(config => config.EnableLogging = enableLogging);
            return this;
        }

        public static IKafkaRequestClientConfig BuildConfig(
           IConfiguration configuration = null,
           IKafkaRequestClientConfig clientConfig = null,
           Action<IKafkaRequestClientConfigBuilder> configureClient = null)
        {
            using var builder = new KafkaRequestClientConfigBuilder(clientConfig, configuration);

            configureClient?.Invoke(builder);

            return builder.Build();
        }
    }
}
