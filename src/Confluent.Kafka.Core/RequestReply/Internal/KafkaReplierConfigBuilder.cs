using Confluent.Kafka.Core.Internal;
using Microsoft.Extensions.Configuration;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal sealed class KafkaReplierConfigBuilder :
        FunctionalBuilder<KafkaReplierConfig, IKafkaReplierConfig, KafkaReplierConfigBuilder>,
        IKafkaReplierConfigBuilder
    {
        public KafkaReplierConfigBuilder(IKafkaReplierConfig replierConfig = null, IConfiguration configuration = null)
            : base(replierConfig, configuration)
        { }

        public IKafkaReplierConfigBuilder FromConfiguration(string sectionKey)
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

        public IKafkaReplierConfigBuilder WithHeaderNames(KafkaReplyHeaderNames headerNames)
        {
            AppendAction(config => config.HeaderNames = headerNames);
            return this;
        }

        public IKafkaReplierConfigBuilder WithRequestExpiryTolerance(TimeSpan? requestExpiryTolerance)
        {
            AppendAction(config => config.RequestExpiryTolerance = requestExpiryTolerance);
            return this;
        }

        public IKafkaReplierConfigBuilder WithReplyTopicFilter(Func<string, bool> replyTopicFilter)
        {
            AppendAction(config => config.ReplyTopicFilter = replyTopicFilter);
            return this;
        }

        public IKafkaReplierConfigBuilder WithErrorFormatter(Func<Exception, string> errorFormatter)
        {
            AppendAction(config => config.ErrorFormatter = errorFormatter);
            return this;
        }

        public IKafkaReplierConfigBuilder WithMaxErrorLength(int maxErrorLength)
        {
            AppendAction(config => config.MaxErrorLength = maxErrorLength);
            return this;
        }

        public IKafkaReplierConfigBuilder WithErrorReplyTimeout(TimeSpan errorReplyTimeout)
        {
            AppendAction(config => config.ErrorReplyTimeout = errorReplyTimeout);
            return this;
        }

        public static IKafkaReplierConfig BuildConfig(
           IConfiguration configuration = null,
           IKafkaReplierConfig replierConfig = null,
           Action<IKafkaReplierConfigBuilder> configureReplier = null)
        {
            using var builder = new KafkaReplierConfigBuilder(replierConfig, configuration);

            configureReplier?.Invoke(builder);

            return builder.Build();
        }
    }
}
