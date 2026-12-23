using System;

namespace Confluent.Kafka.Core.RequestReply
{
    public interface IKafkaReplierConfigBuilder
    {
        IKafkaReplierConfigBuilder FromConfiguration(string sectionKey);

        IKafkaReplierConfigBuilder WithHeaderNames(KafkaReplyHeaderNames headerNames);

        IKafkaReplierConfigBuilder WithRequestExpiryTolerance(TimeSpan? requestExpiryTolerance);

        IKafkaReplierConfigBuilder WithReplyTopicFilter(Func<string, bool> replyTopicFilter);

        IKafkaReplierConfigBuilder WithErrorFormatter(Func<Exception, string> errorFormatter);

        IKafkaReplierConfig Build();
    }
}
