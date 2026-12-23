using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Idempotency;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class KafkaConsumerWorkerIdempotencyTests
    {
        private const string MessageValue = "value";

        private static readonly TimeSpan HandlingTimeout = TimeSpan.FromSeconds(5);

        private readonly Mock<IKafkaConsumer<Null, string>> _mockConsumer = KafkaMocks.CreateConsumer<Null, string>();
        private readonly Mock<IConsumeResultHandler<Null, string>> _mockConsumeResultHandler = new();
        private readonly Mock<IConsumeResultErrorHandler<Null, string>> _mockConsumeResultErrorHandler = new();
        private readonly Mock<IReleasableIdempotencyHandler<Null, string>> _mockIdempotencyHandler = new();

        private int _delivered;
        private int _handled;

        public KafkaConsumerWorkerIdempotencyTests()
        {
            _mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Returns(() =>
                {
                    if (Interlocked.Exchange(ref _delivered, 1) == 0)
                    {
                        return
                        [
                            new ConsumeResult<Null, string>
                            {
                                Topic = "idempotency-test-topic",
                                Partition = 0,
                                Offset = 0,
                                Message = new Message<Null, string> { Value = MessageValue, Headers = [] }
                            }
                        ];
                    }

                    Thread.Sleep(20);

                    return new List<ConsumeResult<Null, string>>();
                });

            _mockConsumer
                .Setup(consumer => consumer.Commit(It.IsAny<ConsumeResult<Null, string>>()))
                .Callback(() => Interlocked.Exchange(ref _handled, 1));

            _mockConsumeResultErrorHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<Exception>()))
                .Returns(() =>
                {
                    Interlocked.Exchange(ref _handled, 1);

                    return Task.CompletedTask;
                });

            _mockIdempotencyHandler
                .Setup(handler => handler.TryHandleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
        }

        [Fact]
        public async Task ExecuteAsync_WhenProcessingFails_ReleasesTheMessageOnce()
        {
            // Arrange
            var failure = new InvalidOperationException("Faulty processing.");

            _mockConsumeResultHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(failure);

            // Act
            await RunUntilHandledAsync();

            // Assert
            _mockIdempotencyHandler.Verify(handler => handler.ReleaseAsync(MessageValue, It.IsAny<CancellationToken>()), Times.Once);

            _mockConsumeResultErrorHandler.Verify(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), failure), Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_WhenProcessingIsCancelled_ReleasesTheMessageOnce()
        {
            // Arrange
            _mockConsumeResultHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException("Cancelled processing."));

            // Act
            await RunUntilHandledAsync();

            // Assert
            _mockIdempotencyHandler.Verify(handler => handler.ReleaseAsync(MessageValue, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_WhenProcessingSucceeds_DoesNotReleaseTheMessage()
        {
            // Act
            await RunUntilHandledAsync();

            // Assert
            _mockConsumeResultHandler.Verify(
                handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<CancellationToken>()),
                Times.Once);

            _mockIdempotencyHandler.Verify(handler => handler.ReleaseAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteAsync_ForADuplicate_RunsNoHandlerAndReleasesNothing()
        {
            // Arrange
            _mockIdempotencyHandler
                .Setup(handler => handler.TryHandleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);

            // Act
            await RunUntilHandledAsync();

            // Assert
            _mockConsumeResultHandler.Verify(
                handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<CancellationToken>()),
                Times.Never);

            _mockIdempotencyHandler.Verify(handler => handler.ReleaseAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteAsync_WhenTheReleaseFails_StillHandsTheProcessingFailureToTheErrorHandler()
        {
            // Arrange
            var failure = new InvalidOperationException("Faulty processing.");

            _mockConsumeResultHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(failure);

            _mockIdempotencyHandler
                .Setup(handler => handler.ReleaseAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException("Faulty release."));

            // Act
            await RunUntilHandledAsync();

            // Assert
            _mockConsumeResultErrorHandler.Verify(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), failure), Times.Once);
        }

        #region Helpers

        private async Task RunUntilHandledAsync()
        {
            using var worker = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EnableDiagnostics = false,
                    EnableIdempotency = true,
                    EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    PendingProcessingDelay = TimeSpan.FromMilliseconds(20)
                })
                .WithConsumer(_mockConsumer.Object)
                .WithIdempotencyHandler(_mockIdempotencyHandler.Object)
                .WithConsumeResultHandler(_mockConsumeResultHandler.Object)
                .WithConsumeResultErrorHandler(_mockConsumeResultErrorHandler.Object)
                .Build();

            using var stoppingTokenSource = new CancellationTokenSource();

            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            var stopwatch = Stopwatch.StartNew();

            while (Volatile.Read(ref _handled) == 0 && stopwatch.Elapsed < HandlingTimeout)
            {
                await Task.Delay(20);
            }

            stoppingTokenSource.Cancel();

            await execution;
        }

        #endregion Helpers
    }
}
