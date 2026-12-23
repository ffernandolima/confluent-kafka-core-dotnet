using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public interface IKafkaRequestClientConfigBuilder
    {
        IKafkaRequestClientConfigBuilder FromConfiguration(string sectionKey);

        IKafkaRequestClientConfigBuilder WithRequestTopic(string requestTopic);

        IKafkaRequestClientConfigBuilder WithReplyTopic(string replyTopic);

        IKafkaRequestClientConfigBuilder WithReplyPartition(int replyPartition);

        IKafkaRequestClientConfigBuilder WithReplyTimeout(TimeSpan replyTimeout);

        IKafkaRequestClientConfigBuilder WithReadyTimeout(TimeSpan readyTimeout);

        IKafkaRequestClientConfigBuilder WithHeaderNames(KafkaReplyHeaderNames headerNames);

        IKafkaRequestClientConfigBuilder WithEnableLogging(bool enableLogging);

        IKafkaRequestClientConfig Build();
    }
}
