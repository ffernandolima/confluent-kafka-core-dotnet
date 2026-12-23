using Confluent.Kafka.Core.Specifications;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Confluent.Kafka.Core.Retry
{
    public sealed class RetrySpecification : ExpressionSpecification<Exception>
    {
        /// <summary>
        /// The exception type filters that could not be resolved to a type. They exclude nothing from retry.
        /// </summary>
        public IReadOnlyCollection<string> UnresolvedExceptionTypeFilters { get; }

        private RetrySpecification(Func<Exception, bool> exceptionFilter, Type[] exceptionTypeFilters, string[] unresolvedExceptionTypeFilters)
            : base(
                  exception =>
                    exceptionFilter.Invoke(exception) && !exceptionTypeFilters.Contains(exception.GetType()))
        {
            UnresolvedExceptionTypeFilters = unresolvedExceptionTypeFilters;
        }

        public static RetrySpecification Create(Func<Exception, bool> exceptionFilter, string[] exceptionTypeFilters)
        {
            var resolvedExceptionTypeFilters = new List<Type>();

            var unresolvedExceptionTypeFilters = new List<string>();

            foreach (var typeName in exceptionTypeFilters ?? [])
            {
                var type = Type.GetType(typeName, throwOnError: false, ignoreCase: true);

                if (type is null)
                {
                    unresolvedExceptionTypeFilters.Add(typeName);
                }
                else
                {
                    resolvedExceptionTypeFilters.Add(type);
                }
            }

            var retrySpecification = new RetrySpecification(
                exceptionFilter is null
                    ? exception => true
                    : exceptionFilter,
                resolvedExceptionTypeFilters.ToArray(),
                unresolvedExceptionTypeFilters.ToArray());

            return retrySpecification;
        }

        protected override bool Evaluate(Exception source)
        {
            if (source is null)
            {
                return false;
            }

            return base.Evaluate(source);
        }
    }
}
