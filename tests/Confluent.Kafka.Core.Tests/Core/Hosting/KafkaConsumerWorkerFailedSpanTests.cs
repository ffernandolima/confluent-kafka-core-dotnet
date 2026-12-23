using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Tests.Core.Diagnostics;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    /// <summary>
    /// A message whose processing fails must still close its process span, with an error status.
    /// Runs the real worker against a mocked consumer, so it needs no broker.
    /// </summary>
    public sealed class KafkaConsumerWorkerFailedSpanTests
    {
        private static readonly TimeSpan SpanTimeout = TimeSpan.FromSeconds(10);

        [Fact]
        public async Task ExecuteAsync_WhenProcessingFails_EndsTheProcessSpanWithAnErrorStatus()
        {
            // Arrange
            var topic = $"failed-span-test-topic-{Guid.NewGuid():N}";

            var stoppedActivities = new ConcurrentQueue<Activity>();

            using var listener = KafkaActivityListener.StartListening(stoppedActivities.Enqueue);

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
                                Topic = topic,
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
                .ThrowsAsync(new InvalidOperationException("Faulty processing."));

            using var worker = new KafkaConsumerWorkerBuilder<Null, string>(
                new KafkaConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20)
                })
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(mockConsumeResultHandler.Object)
                .Build();

            using var stoppingTokenSource = new CancellationTokenSource(SpanTimeout);

            // Act
            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            Activity processActivity = null;

            while (processActivity is null && !stoppingTokenSource.IsCancellationRequested)
            {
                processActivity = stoppedActivities.FirstOrDefault(activity =>
                    activity.Kind == ActivityKind.Consumer &&
                    activity.DisplayName.EndsWith(topic, StringComparison.Ordinal));

                await Task.Delay(20);
            }

            stoppingTokenSource.Cancel();

            await execution;

            // Assert
            Assert.NotNull(processActivity);
            Assert.Equal(ActivityStatusCode.Error, processActivity.Status);
        }
    }
}
