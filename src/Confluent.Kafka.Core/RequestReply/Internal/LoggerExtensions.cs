using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal static partial class LoggerExtensions
    {
        [LoggerMessage(
            Level = LogLevel.Error,
            Message = "An exception has occurred while producing the reply for the message #{MessageId}.")]
        public static partial void LogReplyProductionFailure(this ILogger logger, Exception exception, object messageId);

        [LoggerMessage(
            Level = LogLevel.Warning,
            Message = "The request #{MessageId} has expired and has been skipped: its sender is no longer waiting for the reply.")]
        public static partial void LogExpiredRequestSkipped(this ILogger logger, object messageId);

        [LoggerMessage(
            Level = LogLevel.Debug,
            Message = "A reply carrying the correlation id '{CorrelationId}' does not belong to this client and has been discarded.")]
        public static partial void LogUnknownCorrelationId(this ILogger logger, string correlationId);

        [LoggerMessage(
            Level = LogLevel.Debug,
            Message = "A reply without a correlation id has been discarded.")]
        public static partial void LogReplyWithoutCorrelationId(this ILogger logger);

        [LoggerMessage(
            Level = LogLevel.Error,
            Message = "An exception has occurred while consuming replies from the topic '{ReplyTopic}'.")]
        public static partial void LogReplyConsumptionFailure(this ILogger logger, Exception exception, string replyTopic);

        [LoggerMessage(
            Level = LogLevel.Warning,
            Message = "The reply consumer could not pin its position on the topic '{ReplyTopic}' and partition [{ReplyPartition}]. Trying again in {RetryDelay}.")]
        public static partial void LogReplyPositionPinFailure(this ILogger logger, Exception exception, string replyTopic, int replyPartition, TimeSpan retryDelay);

        [LoggerMessage(
            Level = LogLevel.Error,
            Message = "An exception has occurred while disposing the reply consumer of the topic '{ReplyTopic}'.")]
        public static partial void LogReplyConsumerDisposalFailure(this ILogger logger, Exception exception, string replyTopic);
    }
}
