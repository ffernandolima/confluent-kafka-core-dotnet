using System;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Sets the replier settings. A later call overrides an earlier one for the same setting.
    /// </summary>
    public interface IKafkaReplierConfigBuilder
    {
        /// <summary>
        /// Reads the settings from a configuration section, such as <c>Kafka:Replier</c>. Settings the
        /// section leaves out keep their current values. The two delegates cannot come from a section.
        /// </summary>
        IKafkaReplierConfigBuilder FromConfiguration(string sectionKey);

        /// <summary>
        /// The names of the protocol headers. They have to match the ones the requester uses.
        /// </summary>
        IKafkaReplierConfigBuilder WithHeaderNames(KafkaReplyHeaderNames headerNames);

        /// <summary>
        /// How far past its expiry a request may be and still be answered. The default is 30 seconds.
        /// <c>null</c> turns the expiry check off.
        /// </summary>
        IKafkaReplierConfigBuilder WithRequestExpiryTolerance(TimeSpan? requestExpiryTolerance);

        /// <summary>
        /// Decides whether a reply may be produced to the topic a request names. Without one, every
        /// topic is accepted.
        /// </summary>
        IKafkaReplierConfigBuilder WithReplyTopicFilter(Func<string, bool> replyTopicFilter);

        /// <summary>
        /// Turns a failure into the text sent back to the caller. Without one, the exception type and
        /// message are sent.
        /// </summary>
        IKafkaReplierConfigBuilder WithErrorFormatter(Func<Exception, string> errorFormatter);

        /// <summary>
        /// The longest failure text sent back to the caller, in characters. The default is 1024.
        /// </summary>
        IKafkaReplierConfigBuilder WithMaxErrorLength(int maxErrorLength);

        /// <summary>
        /// How long producing a failure reply may take. The default is 5 seconds.
        /// </summary>
        IKafkaReplierConfigBuilder WithErrorReplyTimeout(TimeSpan errorReplyTimeout);

        /// <summary>
        /// Returns the settings. They are validated when the replier is built.
        /// </summary>
        IKafkaReplierConfig Build();
    }
}
