using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Internal;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Retry.Internal;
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
    public sealed class KafkaConsumerWorkerStopTests
    {
        private const string Topic = "stop-test-topic";

        private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

        #region Stubs

        private sealed class ConsumeResultHandler(Func<ConsumeResult<Null, string>, CancellationToken, Task> handle) : IConsumeResultHandler<Null, string>
        {
            private int _startedCount;

            public int StartedCount => Volatile.Read(ref _startedCount);

            public async Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref _startedCount);

                await handle.Invoke(consumeResult, cancellationToken);
            }
        }

        #endregion Stubs

        [Fact]
        public async Task ExecuteAsync_WhenTheStopCancelsProcessing_LeavesTheMessageUnprocessed()
        {
            // Arrange
            var mockConsumer = CreateConsumer(CreateConsumeResult(partition: 0, offset: 0));

            var handler = new ConsumeResultHandler(
                (_, cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken));

            var mockConsumeResultErrorHandler = new Mock<IConsumeResultErrorHandler<Null, string>>();

            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

            using var worker = new KafkaConsumerWorkerBuilder<Null, string>(
                CreateWorkerConfig(workerConfig =>
                {
                    workerConfig.CommitFaultedMessages = true;
                    workerConfig.EnableDeadLetterTopic = true;
                }))
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(handler)
                .WithConsumeResultErrorHandler(mockConsumeResultErrorHandler.Object)
                .WithDeadLetterProducer(mockDeadLetterProducer.Object)
                .Build();

            using var stoppingTokenSource = new CancellationTokenSource();

            // Act
            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            await WaitUntilAsync(() => handler.StartedCount == 1);

            stoppingTokenSource.Cancel();

            await execution;

            // Assert
            mockConsumer.Verify(consumer => consumer.Commit(It.IsAny<ConsumeResult<Null, string>>()), Times.Never);

            mockDeadLetterProducer.Verify(
                producer => producer.ProduceAsync(
                    It.IsAny<string>(),
                    It.IsAny<Message<byte[], KafkaMetadataMessage>>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);

            mockConsumeResultErrorHandler.Verify(
                errorHandler => errorHandler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<Exception>()),
                Times.Never);
        }

        [Fact]
        public async Task ExecuteAsync_WhenTheStopCancelsAMessage_DoesNotCommitALaterMessageOfItsPartition()
        {
            // Arrange
            var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var mockConsumer = CreateConsumer(
                CreateConsumeResult(partition: 0, offset: 0),
                CreateConsumeResult(partition: 0, offset: 1),
                CreateConsumeResult(partition: 1, offset: 0));

            // The first message of partition 0 reacts to the stop. The other two run to their end.
            var handler = new ConsumeResultHandler(
                (consumeResult, cancellationToken) => consumeResult.Partition == 0 && consumeResult.Offset == 0
                    ? Task.Delay(Timeout.Infinite, cancellationToken)
                    : release.Task);

            using var worker = new KafkaConsumerWorkerBuilder<Null, string>(
                CreateWorkerConfig(workerConfig => workerConfig.MaxDegreeOfParallelism = 3))
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(handler)
                .Build();

            using var stoppingTokenSource = new CancellationTokenSource();

            // Act
            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            await WaitUntilAsync(() => handler.StartedCount == 3);

            stoppingTokenSource.Cancel();

            release.SetResult(true);

            await execution;

            // Assert
            mockConsumer.Verify(
                consumer => consumer.Commit(It.Is<ConsumeResult<Null, string>>(consumeResult => consumeResult.Partition == 0)),
                Times.Never);

            mockConsumer.Verify(
                consumer => consumer.Commit(It.Is<ConsumeResult<Null, string>>(consumeResult => consumeResult.Partition == 1)),
                Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_WhenTheStopCancelsTheRetryDelay_DoesNotProduceToTheSourceTopic()
        {
            // Arrange
            var delivered = 0;

            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>();

            mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Returns(() =>
                {
                    if (Interlocked.Exchange(ref delivered, 1) == 0)
                    {
                        return
                        [
                            new ConsumeResult<byte[], KafkaMetadataMessage>
                            {
                                Topic = $"{Topic}{KafkaRetryConstants.RetryTopicSuffix}",
                                Partition = 0,
                                Offset = 0,
                                Message = new Message<byte[], KafkaMetadataMessage>
                                {
                                    Timestamp = new Timestamp(DateTime.UtcNow),
                                    Value = new KafkaMetadataMessage
                                    {
                                        Id = Guid.NewGuid(),
                                        SourceTopic = Topic,
                                        SourceValue = [1, 2, 3]
                                    },
                                    Headers = []
                                }
                            }
                        ];
                    }

                    Thread.Sleep(20);

                    return new List<ConsumeResult<byte[], KafkaMetadataMessage>>();
                });

            var mockSourceProducer = KafkaMocks.CreateProducer<byte[], byte[]>();

            using var worker = new KafkaRetryConsumerWorkerBuilder(
                new KafkaRetryConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EnableIdempotency = false,
                    CommitFaultedMessages = true,
                    RetryTopicDelay = TimeSpan.FromMinutes(1),
                    EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    PendingProcessingDelay = TimeSpan.FromMilliseconds(20)
                })
                .WithConsumer(mockConsumer.Object)
                .WithSourceProducer(mockSourceProducer.Object)
                .Build();

            var workerImplementation = (KafkaConsumerWorker<byte[], KafkaMetadataMessage>)worker;

            using var stoppingTokenSource = new CancellationTokenSource();

            // Act
            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            await WaitUntilAsync(() => workerImplementation.AsyncLock.CurrentCount == 0);

            stoppingTokenSource.Cancel();

            await execution;

            // Assert
            mockSourceProducer.Verify(
                producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<byte[], byte[]>>(), It.IsAny<CancellationToken>()),
                Times.Never);

            mockConsumer.Verify(consumer => consumer.Commit(It.IsAny<ConsumeResult<byte[], KafkaMetadataMessage>>()), Times.Never);
        }

        #region Helpers

        private static Mock<IKafkaConsumer<Null, string>> CreateConsumer(params ConsumeResult<Null, string>[] consumeResults)
        {
            var delivered = 0;

            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>();

            mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Returns(() =>
                {
                    if (Interlocked.Exchange(ref delivered, 1) == 0)
                    {
                        return consumeResults;
                    }

                    Thread.Sleep(20);

                    return new List<ConsumeResult<Null, string>>();
                });

            return mockConsumer;
        }

        private static KafkaConsumerWorkerConfig CreateWorkerConfig(Action<KafkaConsumerWorkerConfig> configureWorker = null)
        {
            var workerConfig = new KafkaConsumerWorkerConfig
            {
                EnableLogging = false,
                EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                UnavailableProcessingSlotsDelay = TimeSpan.FromMilliseconds(20),
                PendingProcessingDelay = TimeSpan.FromMilliseconds(20)
            };

            configureWorker?.Invoke(workerConfig);

            return workerConfig;
        }

        private static ConsumeResult<Null, string> CreateConsumeResult(int partition, long offset)
            => new()
            {
                Topic = Topic,
                Partition = partition,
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
