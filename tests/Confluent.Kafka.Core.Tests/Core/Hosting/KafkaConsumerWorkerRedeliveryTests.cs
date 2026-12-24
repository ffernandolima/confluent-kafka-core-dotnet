using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Internal;
using Confluent.Kafka.Core.Models;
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
    public sealed class KafkaConsumerWorkerRedeliveryTests
    {
        private const string Topic = "redelivery-test-topic";

        private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan WorkerDelay = TimeSpan.FromMilliseconds(20);

        #region Stubs

        private sealed class ExposedConsumerWorker(IKafkaConsumerWorkerOptions<Null, string> options) : KafkaConsumerWorker<Null, string>(options)
        {
            public ExecutionResult Execute(CancellationToken cancellationToken) => ExecuteInternal(cancellationToken);

            public Task HandleCompletedAsync() => HandleCompletedWorkItemsAsync();

            public TimeSpan GetDelayFor(ExecutionResult executionResult) => GetDelay(executionResult);
        }

        private sealed class ConsumeResultHandler(Func<ConsumeResult<Null, string>, Task> handle) : IConsumeResultHandler<Null, string>
        {
            public Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
                => handle.Invoke(consumeResult);
        }

        #endregion Stubs

        [Fact]
        public async Task ExecuteAsync_WhenAMessageFaults_SeeksBackToItAndDoesNotCommitIt()
        {
            // Arrange
            var mockConsumer = CreateConsumer(CreateConsumeResult(partition: 0, offset: 5));

            using var worker = CreateWorker(mockConsumer, FailingHandler());

            // Act
            await RunUntilAsync(worker, () => HasSought(mockConsumer));

            // Assert
            mockConsumer.Verify(
                consumer => consumer.Seek(It.Is<TopicPartitionOffset>(offset => offset.Partition == 0 && offset.Offset == 5)),
                Times.Once);

            mockConsumer.Verify(consumer => consumer.Commit(It.IsAny<ConsumeResult<Null, string>>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteAsync_WhenRedeliveryIsOff_DoesNotSeekBack()
        {
            // Arrange
            var handled = 0;

            var mockConsumer = CreateConsumer(CreateConsumeResult(partition: 0, offset: 5));

            var mockConsumeResultErrorHandler = new Mock<IConsumeResultErrorHandler<Null, string>>();

            mockConsumeResultErrorHandler
                .Setup(errorHandler => errorHandler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<Exception>()))
                .Callback(() => Interlocked.Increment(ref handled))
                .Returns(Task.CompletedTask);

            using var worker = CreateWorker(
                mockConsumer,
                FailingHandler(),
                workerConfig => workerConfig.RedeliverFaultedMessages = false,
                builder => builder.WithConsumeResultErrorHandler(mockConsumeResultErrorHandler.Object));

            // Act
            await RunUntilAsync(worker, () => Volatile.Read(ref handled) == 1);

            // Assert
            mockConsumer.Verify(consumer => consumer.Seek(It.IsAny<TopicPartitionOffset>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteAsync_WhenTheFaultedMessageReachesTheDeadLetterTopic_DoesNotSeekBack()
        {
            // Arrange
            var produced = 0;

            var mockConsumer = CreateConsumer(CreateConsumeResult(partition: 0, offset: 5));

            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

            mockDeadLetterProducer
                .Setup(producer => producer.ProduceAsync(
                    It.IsAny<string>(),
                    It.IsAny<Message<byte[], KafkaMetadataMessage>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    Interlocked.Increment(ref produced);

                    return Task.FromResult(new DeliveryResult<byte[], KafkaMetadataMessage>());
                });

            using var worker = CreateWorker(
                mockConsumer,
                FailingHandler(),
                workerConfig => workerConfig.EnableDeadLetterTopic = true,
                builder => builder.WithDeadLetterProducer(mockDeadLetterProducer.Object));

            // Act
            await RunUntilAsync(worker, () => Volatile.Read(ref produced) == 1);

            // Assert
            mockConsumer.Verify(consumer => consumer.Seek(It.IsAny<TopicPartitionOffset>()), Times.Never);
        }

        [Fact]
        public async Task ExecuteAsync_WhenTheDeadLetterMessageCannotBeProduced_SeeksBackToTheFaultedMessage()
        {
            // Arrange
            var mockConsumer = CreateConsumer(CreateConsumeResult(partition: 0, offset: 5));

            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

            mockDeadLetterProducer
                .Setup(producer => producer.ProduceAsync(
                    It.IsAny<string>(),
                    It.IsAny<Message<byte[], KafkaMetadataMessage>>(),
                    It.IsAny<CancellationToken>()))
                .ThrowsAsync(new KafkaException(ErrorCode.Local_MsgTimedOut));

            using var worker = CreateWorker(
                mockConsumer,
                FailingHandler(),
                workerConfig => workerConfig.EnableDeadLetterTopic = true,
                builder => builder.WithDeadLetterProducer(mockDeadLetterProducer.Object));

            // Act
            await RunUntilAsync(worker, () => HasSought(mockConsumer));

            // Assert
            mockConsumer.Verify(
                consumer => consumer.Seek(It.Is<TopicPartitionOffset>(offset => offset.Offset == 5)),
                Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_WhenAMessageFaults_DoesNotCommitTheLaterMessagesOfItsPartition()
        {
            // Arrange
            var committedPartitions = new List<int>();

            var mockConsumer = CreateConsumer(
                CreateConsumeResult(partition: 0, offset: 5),
                CreateConsumeResult(partition: 0, offset: 6),
                CreateConsumeResult(partition: 1, offset: 0));

            mockConsumer
                .Setup(consumer => consumer.Commit(It.IsAny<ConsumeResult<Null, string>>()))
                .Callback((ConsumeResult<Null, string> consumeResult) =>
                {
                    lock (committedPartitions)
                    {
                        committedPartitions.Add(consumeResult.Partition.Value);
                    }
                });

            var handler = new ConsumeResultHandler(
                consumeResult => consumeResult.Partition == 0 && consumeResult.Offset == 5
                    ? Task.FromException(new InvalidOperationException("Faulty processing."))
                    : Task.CompletedTask);

            using var worker = CreateWorker(
                mockConsumer,
                handler,
                workerConfig => workerConfig.MaxDegreeOfParallelism = 3);

            // Act
            await RunUntilAsync(worker, () =>
            {
                lock (committedPartitions)
                {
                    return committedPartitions.Count > 0 && HasSought(mockConsumer);
                }
            });

            // Assert
            Assert.Equal([1], committedPartitions);

            mockConsumer.Verify(
                consumer => consumer.Seek(It.Is<TopicPartitionOffset>(offset => offset.Partition == 0 && offset.Offset == 5)),
                Times.Once);
        }

        [Fact]
        public async Task ExecuteAsync_WhenTheSeekFails_CommitsTheLaterMessagesOfThePartition()
        {
            // Arrange
            var committed = 0;

            var mockConsumer = CreateConsumer(
                CreateConsumeResult(partition: 0, offset: 5),
                CreateConsumeResult(partition: 0, offset: 6));

            mockConsumer
                .Setup(consumer => consumer.Seek(It.IsAny<TopicPartitionOffset>()))
                .Throws(new KafkaException(ErrorCode.Local_UnknownPartition));

            mockConsumer
                .Setup(consumer => consumer.Commit(It.IsAny<ConsumeResult<Null, string>>()))
                .Callback(() => Interlocked.Increment(ref committed));

            var handler = new ConsumeResultHandler(
                consumeResult => consumeResult.Offset == 5
                    ? Task.FromException(new InvalidOperationException("Faulty processing."))
                    : Task.CompletedTask);

            using var worker = CreateWorker(
                mockConsumer,
                handler,
                workerConfig => workerConfig.MaxDegreeOfParallelism = 2);

            // Act
            await RunUntilAsync(worker, () => Volatile.Read(ref committed) == 1);

            // Assert
            mockConsumer.Verify(
                consumer => consumer.Commit(It.Is<ConsumeResult<Null, string>>(consumeResult => consumeResult.Offset == 6)),
                Times.Once);
        }

        [Fact]
        public async Task ExecuteInternal_AfterAMessageWasPutBack_WaitsTheRedeliveryDelayBeforeItFetches()
        {
            // Arrange
            var redeliveryDelay = TimeSpan.FromSeconds(7);

            var mockConsumer = CreateConsumer(CreateConsumeResult(partition: 0, offset: 5));

            using var worker = CreateWorker(
                mockConsumer,
                FailingHandler(),
                workerConfig => workerConfig.FaultedMessageRedeliveryDelay = redeliveryDelay);

            worker.Execute(CancellationToken.None);

            await WaitUntilAsync(() => worker.WorkItems.All(workItem => workItem.IsCompleted));

            await worker.HandleCompletedAsync();

            // Act
            var executionResult = worker.Execute(CancellationToken.None);

            var nextExecutionResult = worker.Execute(CancellationToken.None);

            // Assert
            Assert.Equal(ExecutionResult.FaultedMessageRedelivery, executionResult);
            Assert.Equal(redeliveryDelay, worker.GetDelayFor(executionResult));

            Assert.Equal(ExecutionResult.NoAvailableMessages, nextExecutionResult);

            mockConsumer.Verify(consumer => consumer.ConsumeBatch(It.IsAny<int>()), Times.Exactly(2));
        }

        #region Helpers

        private static ConsumeResultHandler FailingHandler()
            => new(_ => Task.FromException(new InvalidOperationException("Faulty processing.")));

        private static bool HasSought(Mock<IKafkaConsumer<Null, string>> mockConsumer)
            => mockConsumer.Invocations.Any(invocation => invocation.Method.Name == nameof(IKafkaConsumer<Null, string>.Seek));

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

        private static ExposedConsumerWorker CreateWorker(
            Mock<IKafkaConsumer<Null, string>> mockConsumer,
            IConsumeResultHandler<Null, string> handler,
            Action<KafkaConsumerWorkerConfig> configureWorker = null,
            Action<KafkaConsumerWorkerBuilder<Null, string>> configureBuilder = null)
        {
            var workerConfig = new KafkaConsumerWorkerConfig
            {
                EnableLogging = false,
                RedeliverFaultedMessages = true,
                FaultedMessageRedeliveryDelay = WorkerDelay,
                EmptyTopicDelay = WorkerDelay,
                NotEmptyTopicDelay = WorkerDelay,
                UnavailableProcessingSlotsDelay = WorkerDelay,
                PendingProcessingDelay = WorkerDelay
            };

            configureWorker?.Invoke(workerConfig);

            var builder = new KafkaConsumerWorkerBuilder<Null, string>(workerConfig);

            builder
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(handler);

            configureBuilder?.Invoke(builder);

            var worker = new ExposedConsumerWorker(builder.BuildOptions());

            return worker;
        }

        private static ConsumeResult<Null, string> CreateConsumeResult(int partition, long offset)
            => new()
            {
                Topic = Topic,
                Partition = partition,
                Offset = offset,
                Message = new Message<Null, string> { Value = "value", Headers = [] }
            };

        private static async Task RunUntilAsync(ExposedConsumerWorker worker, Func<bool> condition)
        {
            using var stoppingTokenSource = new CancellationTokenSource();

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            try
            {
                await WaitUntilAsync(condition);

                // One more turn of the loop, so what follows the awaited step has run as well.
                await Task.Delay(WorkerDelay + WorkerDelay + WorkerDelay);
            }
            finally
            {
                stoppingTokenSource.Cancel();

                await execution;
            }
        }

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
