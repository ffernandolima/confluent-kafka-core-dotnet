using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace Confluent.Kafka.Core.Internal
{
    internal static class ValidationResultExtensions
    {
        public static string ToExceptionMessage(this IEnumerable<ValidationResult> results, string message)
        {
            var errorMessages = results?
                .Where(result => !string.IsNullOrWhiteSpace(result?.ErrorMessage))
                .Select(result => result.ErrorMessage) ?? [];

            var exceptionMessage = string.Join(Environment.NewLine, new[] { message }.Concat(errorMessages));

            return exceptionMessage;
        }
    }
}
