using Confluent.Kafka.Core.Hosting.Internal;
using Confluent.Kafka.Core.Threading.Internal;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class BackgroundWorkItemTests
    {
        [Fact]
        public async Task GetExceptionAsync_ForACancelledTask_ReturnsTheCancellation()
        {
            // Arrange
            var workItem = CreateWorkItem(Task.FromCanceled(new CancellationToken(canceled: true)));

            // Act
            var exception = await workItem.GetExceptionAsync();

            // Assert
            Assert.IsAssignableFrom<OperationCanceledException>(exception);
        }

        [Fact]
        public async Task GetExceptionAsync_ForAFaultedTask_ReturnsItsException()
        {
            // Arrange
            var failure = new InvalidOperationException("Faulty processing.");

            var workItem = CreateWorkItem(Task.FromException(failure));

            // Act
            var exception = await workItem.GetExceptionAsync();

            // Assert
            Assert.Same(failure, exception);
        }

        [Fact]
        public async Task GetExceptionAsync_ForACompletedTask_ReturnsNull()
        {
            // Arrange
            var workItem = CreateWorkItem(Task.CompletedTask);

            // Act
            var exception = await workItem.GetExceptionAsync();

            // Assert
            Assert.Null(exception);
        }

        #region Helpers

        private static BackgroundWorkItem<Null, string> CreateWorkItem(Task executingTask)
            => new(
                messageId: 1,
                new TaskActivity(executingTask),
                new ConsumeResult<Null, string>());

        #endregion Helpers
    }
}
