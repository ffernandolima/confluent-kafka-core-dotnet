using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Internal;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Tests.Core.Diagnostics;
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
    public sealed class KafkaConsumerWorkerFailureHandlingTests
    {
        private const string Topic = "failure-handling-test-topic";

        private static readonly TimeSpan HandlingTimeout = TimeSpan.FromSeconds(5);

        #region Stubs

        private sealed class ExposedConsumerWorker(IKafkaConsumerWorkerOptions<Null, string> options) : KafkaConsumerWorker<Null, string>(options)
        {
            public ExecutionResult Execute(CancellationToken cancellationToken) => ExecuteInternal(cancellationToken);
        }

        #endregion Stubs

        [Fact]
        public async Task ExecuteAsync_WhenProcessingIsCancelledWhileASpanIsRecorded_HandlesTheMessageAsFailed()
        {
            // Arrange
            using var listener = KafkaActivityListener.StartListening(_ => { });

            var delivered = 0;

            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>();

            mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Returns(() =>
                {
                    if (Interlocked.Exchange(ref delivered, 1) == 0)
                    {
                        return
                        [
                            new ConsumeResult<Null, string>
                            {
                                Topic = Topic,
                                Partition = 0,
                                Offset = 0,
                                Message = new Message<Null, string> { Value = "value", Headers = [] }
                            }
                        ];
                    }

                    Thread.Sleep(20);

                    return new List<ConsumeResult<Null, string>>();
                });

            var mockConsumeResultHandler = new Mock<IConsumeResultHandler<Null, string>>();

            mockConsumeResultHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException("Cancelled processing."));

            var handledExceptions = new List<Exception>();

            var mockConsumeResultErrorHandler = new Mock<IConsumeResultErrorHandler<Null, string>>();

            mockConsumeResultErrorHandler
                .Setup(handler => handler.HandleAsync(It.IsAny<ConsumeResult<Null, string>>(), It.IsAny<Exception>()))
                .Returns((ConsumeResult<Null, string> _, Exception exception) =>
                {
                    lock (handledExceptions)
                    {
                        handledExceptions.Add(exception);
                    }

                    return Task.CompletedTask;
                });

            var mockDeadLetterProducer = KafkaMocks.CreateProducer<byte[], KafkaMetadataMessage>();

            using var worker = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EnableDeadLetterTopic = true,
                    EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    PendingProcessingDelay = TimeSpan.FromMilliseconds(20)
                })
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(mockConsumeResultHandler.Object)
                .WithConsumeResultErrorHandler(mockConsumeResultErrorHandler.Object)
                .WithDeadLetterProducer(mockDeadLetterProducer.Object)
                .Build();

            using var stoppingTokenSource = new CancellationTokenSource();

            // Act
            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            var stopwatch = Stopwatch.StartNew();

            while (stopwatch.Elapsed < HandlingTimeout)
            {
                lock (handledExceptions)
                {
                    if (handledExceptions.Count > 0)
                    {
                        break;
                    }
                }

                await Task.Delay(20);
            }

            stoppingTokenSource.Cancel();

            await execution;

            // Assert
            Assert.IsAssignableFrom<OperationCanceledException>(Assert.Single(handledExceptions));

            mockDeadLetterProducer.Verify(
                producer => producer.ProduceAsync(
                    $"{Topic}.DeadLetter",
                    It.IsAny<Message<byte[], KafkaMetadataMessage>>(),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public void ExecuteInternal_WhenTheConsumerRejectsTheBatchSize_ReportsNoAvailableSlots()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>();

            mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Throws(new ArgumentException("batchSize cannot be less than or equal to zero.", "batchSize"));

            var builder = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig { EnableLogging = false });

            builder
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>());

            using var worker = new ExposedConsumerWorker(builder.BuildOptions());

            // Act
            var executionResult = worker.Execute(CancellationToken.None);

            // Assert
            Assert.Equal(ExecutionResult.NoAvailableSlots, executionResult);
        }
    }
}
