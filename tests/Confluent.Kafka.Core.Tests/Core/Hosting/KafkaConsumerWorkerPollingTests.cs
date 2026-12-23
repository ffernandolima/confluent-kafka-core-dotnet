using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Internal;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    public sealed class KafkaConsumerWorkerPollingTests
    {
        private const string Topic = "polling-test-topic";

        private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);
        private static readonly TopicPartition AssignedPartition = new(Topic, 0);

        private readonly Mock<IKafkaConsumer<Null, string>> _mockConsumer = KafkaMocks.CreateConsumer<Null, string>();
        private readonly Queue<ConsumeResult<Null, string>> _batch = new();
        private readonly BlockingConsumeResultHandler _handler = new();

        public KafkaConsumerWorkerPollingTests()
        {
            _mockConsumer
                .SetupGet(consumer => consumer.Assignment)
                .Returns([AssignedPartition]);

            _mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Returns(() =>
                {
                    lock (_batch)
                    {
                        return _batch.Count > 0 ? [_batch.Dequeue()] : [];
                    }
                });
        }

        #region Stubs

        private sealed class ExposedConsumerWorker(IKafkaConsumerWorkerOptions<Null, string> options) : KafkaConsumerWorker<Null, string>(options)
        {
            public ExecutionResult Execute(CancellationToken cancellationToken) => ExecuteInternal(cancellationToken);
        }

        private sealed class BlockingConsumeResultHandler : IConsumeResultHandler<Null, string>
        {
            private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly List<long> _startedOffsets = [];

            public IReadOnlyList<long> StartedOffsets
            {
                get
                {
                    lock (_startedOffsets)
                    {
                        return [.. _startedOffsets];
                    }
                }
            }

            public void Release() => _release.TrySetResult(true);

            public async Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
            {
                lock (_startedOffsets)
                {
                    _startedOffsets.Add(consumeResult.Offset.Value);
                }

                await _release.Task;
            }
        }

        #endregion Stubs

        [Fact]
        public async Task ExecuteInternal_WhenNoSlotIsAvailable_PausesTheAssignmentAndStillPollsTheConsumer()
        {
            // Arrange
            Enqueue(offset: 0);

            using var worker = CreateWorker();

            worker.Execute(CancellationToken.None);

            await WaitUntilAsync(() => worker.AsyncLock.CurrentCount == 0);

            // Act
            var executionResult = worker.Execute(CancellationToken.None);

            // Assert
            Assert.Equal(ExecutionResult.NoAvailableSlots, executionResult);

            _mockConsumer.Verify(
                consumer => consumer.Pause(It.Is<IEnumerable<TopicPartition>>(partitions => partitions.Single() == AssignedPartition)),
                Times.Once);

            _mockConsumer.Verify(consumer => consumer.Consume(TimeSpan.Zero), Times.Once);

            _mockConsumer.Verify(consumer => consumer.ConsumeBatch(It.IsAny<int>()), Times.Once);

            _handler.Release();
        }

        [Fact]
        public async Task ExecuteInternal_WhenASlotIsAvailableAgain_ResumesTheAssignmentBeforeConsuming()
        {
            // Arrange
            Enqueue(offset: 0);

            using var worker = CreateWorker();

            worker.Execute(CancellationToken.None);

            await WaitUntilAsync(() => worker.AsyncLock.CurrentCount == 0);

            worker.Execute(CancellationToken.None);

            _handler.Release();

            await WaitUntilAsync(() => worker.AsyncLock.CurrentCount == 1);

            // Act
            worker.Execute(CancellationToken.None);

            worker.Execute(CancellationToken.None);

            // Assert
            _mockConsumer.Verify(
                consumer => consumer.Resume(It.Is<IEnumerable<TopicPartition>>(partitions => partitions.Single() == AssignedPartition)),
                Times.Once);

            _mockConsumer.Verify(consumer => consumer.ConsumeBatch(It.IsAny<int>()), Times.Exactly(3));
        }

        [Fact]
        public void ExecuteInternal_WhenFetchingWasNotPaused_DoesNotResume()
        {
            // Arrange
            using var worker = CreateWorker();

            // Act
            worker.Execute(CancellationToken.None);

            // Assert
            _mockConsumer.Verify(consumer => consumer.Resume(It.IsAny<IEnumerable<TopicPartition>>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteInternal_WhenThePausedPollDeliversAMessage_DispatchesIt()
        {
            // Arrange
            Enqueue(offset: 0);

            _mockConsumer
                .SetupSequence(consumer => consumer.Consume(TimeSpan.Zero))
                .Returns(CreateConsumeResult(offset: 1));

            using var worker = CreateWorker();

            worker.Execute(CancellationToken.None);

            await WaitUntilAsync(() => worker.AsyncLock.CurrentCount == 0);

            // Act
            worker.Execute(CancellationToken.None);

            _handler.Release();

            await WaitUntilAsync(() => _handler.StartedOffsets.Count == 2);

            // Assert
            Assert.Equal([0L, 1L], _handler.StartedOffsets);
        }

        [Fact]
        public async Task ExecuteInternal_WhenThePausedPollFails_KeepsTheFailureForTheLoop()
        {
            // Arrange
            Enqueue(offset: 0);

            _mockConsumer
                .Setup(consumer => consumer.Consume(TimeSpan.Zero))
                .Throws(new KafkaException(ErrorCode.Local_Fail));

            using var worker = CreateWorker();

            worker.Execute(CancellationToken.None);

            await WaitUntilAsync(() => worker.AsyncLock.CurrentCount == 0);

            // Act
            var executionResult = worker.Execute(CancellationToken.None);

            // Assert
            Assert.Equal(ExecutionResult.NoAvailableSlots, executionResult);

            Assert.IsType<KafkaException>(Assert.Single(worker.Exceptions));

            _handler.Release();
        }

        [Fact]
        public async Task ExecuteAsync_WhileAMessageIsStillProcessedAfterTheStop_KeepsPollingTheConsumer()
        {
            // Arrange
            Enqueue(offset: 0);

            using var worker = CreateWorker();

            using var stoppingTokenSource = new CancellationTokenSource();

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            await WaitUntilAsync(() => _handler.StartedOffsets.Count == 1);

            // Act
            stoppingTokenSource.Cancel();

            await WaitUntilAsync(() => _mockConsumer.Invocations.Count(invocation =>
                invocation.Method.Name == nameof(IKafkaConsumer<Null, string>.Consume)) >= 2);

            _handler.Release();

            await execution;

            // Assert
            _mockConsumer.Verify(consumer => consumer.Consume(TimeSpan.Zero), Times.AtLeast(2));

            _mockConsumer.Verify(consumer => consumer.Commit(It.Is<ConsumeResult<Null, string>>(consumeResult => consumeResult.Offset == 0)), Times.Once);
        }

        #region Helpers

        private ExposedConsumerWorker CreateWorker()
        {
            var builder = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    UnavailableProcessingSlotsDelay = TimeSpan.FromMilliseconds(20),
                    PendingProcessingDelay = TimeSpan.FromMilliseconds(20)
                });

            builder
                .WithConsumer(_mockConsumer.Object)
                .WithConsumeResultHandler(_handler);

            var worker = new ExposedConsumerWorker(builder.BuildOptions());

            return worker;
        }

        private void Enqueue(long offset)
        {
            lock (_batch)
            {
                _batch.Enqueue(CreateConsumeResult(offset));
            }
        }

        private static ConsumeResult<Null, string> CreateConsumeResult(long offset)
            => new()
            {
                Topic = Topic,
                Partition = 0,
                Offset = offset,
                Message = new Message<Null, string> { Value = "value", Headers = [] }
            };

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            var stopwatch = Stopwatch.StartNew();

            while (!condition.Invoke())
            {
                Assert.True(stopwatch.Elapsed < WaitTimeout, "The condition was not met in time.");

                await Task.Delay(10);
            }
        }

        #endregion Helpers
    }
}
