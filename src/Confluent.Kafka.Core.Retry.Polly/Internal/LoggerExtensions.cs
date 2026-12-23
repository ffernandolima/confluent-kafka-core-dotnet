using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.Retry.Polly.Internal
{
    internal static partial class LoggerExtensions
    {
        [LoggerMessage(
            Level = LogLevel.Debug,
            Message = "The execution will not be retried as the configured filters have ruled out the possibility of retry.")]
        public static partial void LogExecutionNotRetriable(this ILogger logger);

        [LoggerMessage(
            Level = LogLevel.Warning,
            Message = "The exception type filter(s) '{ExceptionTypeFilters}' could not be resolved to a type and will be ignored. " +
                      "A type from outside the core library has to be given by its assembly-qualified name.")]
        public static partial void LogExceptionTypeFiltersUnresolved(this ILogger logger, string exceptionTypeFilters);

        [LoggerMessage(
            Level = LogLevel.Error,
            Message = "An exception has occurred during the retry attempt {RetryAttempt}.")]
        public static partial void LogRetryExecutionFailure(this ILogger logger, Exception exception, int retryAttempt);
    }
}
