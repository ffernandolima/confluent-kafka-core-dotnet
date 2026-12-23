using Confluent.Kafka.Core.Retry;
using System;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Retry
{
    public sealed class RetrySpecificationTests
    {
        [Fact]
        public void Create_WithATypeNameThatDoesNotResolve_ListsItAsUnresolved()
        {
            // Arrange
            string[] exceptionTypeFilters = ["System.InvalidOperationException", "Unknown.Namespace.UnknownException"];

            // Act
            var retrySpecification = RetrySpecification.Create(exceptionFilter: null, exceptionTypeFilters);

            // Assert
            Assert.Equal(["Unknown.Namespace.UnknownException"], retrySpecification.UnresolvedExceptionTypeFilters);
        }

        [Fact]
        public void Create_WithoutTypeFilters_ListsNothingAsUnresolved()
        {
            // Act
            var retrySpecification = RetrySpecification.Create(exceptionFilter: null, exceptionTypeFilters: null);

            // Assert
            Assert.Empty(retrySpecification.UnresolvedExceptionTypeFilters);
        }

        [Fact]
        public void IsSatisfiedBy_ForAListedType_IsFalse()
        {
            // Arrange
            var retrySpecification = RetrySpecification.Create(exceptionFilter: null, ["System.InvalidOperationException"]);

            // Act
            var isSatisfied = retrySpecification.IsSatisfiedBy(new InvalidOperationException());

            // Assert
            Assert.False(isSatisfied);
        }

        [Fact]
        public void IsSatisfiedBy_ForATypeDerivedFromAListedType_IsTrue()
        {
            // Arrange
            var retrySpecification = RetrySpecification.Create(exceptionFilter: null, ["System.InvalidOperationException"]);

            // Act
            var isSatisfied = retrySpecification.IsSatisfiedBy(new ObjectDisposedException("name"));

            // Assert
            Assert.True(isSatisfied);
        }

        [Fact]
        public void IsSatisfiedBy_ForATypeThatIsNotListed_FollowsTheExceptionFilter()
        {
            // Arrange
            var retrySpecification = RetrySpecification.Create(
                exception => exception is TimeoutException,
                ["System.InvalidOperationException", "Unknown.Namespace.UnknownException"]);

            // Act
            var isSatisfiedByAMatch = retrySpecification.IsSatisfiedBy(new TimeoutException());
            var isSatisfiedByAMismatch = retrySpecification.IsSatisfiedBy(new ArgumentException());

            // Assert
            Assert.True(isSatisfiedByAMatch);
            Assert.False(isSatisfiedByAMismatch);
        }

        [Fact]
        public void IsSatisfiedBy_ForNoException_IsFalse()
        {
            // Arrange
            var retrySpecification = RetrySpecification.Create(exceptionFilter: null, exceptionTypeFilters: null);

            // Act
            var isSatisfied = retrySpecification.IsSatisfiedBy(null);

            // Assert
            Assert.False(isSatisfied);
        }
    }
}
