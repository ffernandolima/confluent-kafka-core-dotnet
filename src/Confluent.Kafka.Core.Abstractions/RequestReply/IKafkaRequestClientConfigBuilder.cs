using System;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Sets the request client settings. A later call overrides an earlier one for the same setting.
    /// </summary>
    public interface IKafkaRequestClientConfigBuilder
    {
        /// <summary>
        /// Reads the settings from a configuration section, such as <c>Kafka:RequestClient</c>.
        /// Settings the section leaves out keep their current values.
        /// </summary>
        IKafkaRequestClientConfigBuilder FromConfiguration(string sectionKey);

        /// <summary>
        /// The topic requests are sent to when no topic is given per call.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithRequestTopic(string requestTopic);

        /// <summary>
        /// The topic responders reply to. Required.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReplyTopic(string replyTopic);

        /// <summary>
        /// The partition of the reply topic this instance reads. The default is 0. Give each instance
        /// its own partition where possible.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReplyPartition(int replyPartition);

        /// <summary>
        /// How long a call waits, send included, when no timeout is given per call. The default is
        /// 5 seconds.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReplyTimeout(TimeSpan replyTimeout);

        /// <summary>
        /// How long a call waits for the reply consumer to pin its start position. The default is
        /// 30 seconds.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReadyTimeout(TimeSpan readyTimeout);

        /// <summary>
        /// How long one attempt to read the end of the reply partition may take. The default is
        /// 5 seconds.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReadyAttemptTimeout(TimeSpan readyAttemptTimeout);

        /// <summary>
        /// The pause after a failed attempt to pin the start position, doubled after each failure.
        /// The default is 200 milliseconds.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReadyRetryDelay(TimeSpan readyRetryDelay);

        /// <summary>
        /// The longest pause between two attempts to pin the start position. The default is 5 seconds.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithReadyRetryMaxDelay(TimeSpan readyRetryMaxDelay);

        /// <summary>
        /// The pause after an unexpected error while reading replies. The default is 1 second.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithExceptionDelay(TimeSpan exceptionDelay);

        /// <summary>
        /// How long <c>Dispose</c> waits for the loop that reads replies to end. The default is
        /// 10 seconds. It has to be longer than the ready attempt timeout.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithShutdownTimeout(TimeSpan shutdownTimeout);

        /// <summary>
        /// The names of the protocol headers. They have to match the ones the responder uses.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithHeaderNames(KafkaReplyHeaderNames headerNames);

        /// <summary>
        /// Whether the client writes logs. The default is <c>true</c>.
        /// </summary>
        IKafkaRequestClientConfigBuilder WithEnableLogging(bool enableLogging);

        /// <summary>
        /// Returns the settings. They are validated when the client is built.
        /// </summary>
        IKafkaRequestClientConfig Build();
    }
}
