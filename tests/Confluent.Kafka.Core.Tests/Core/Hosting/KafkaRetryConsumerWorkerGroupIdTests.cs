using Confluent.Kafka.Core.Encoding;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Retry.Internal;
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
    public sealed class KafkaRetryConsumerWorkerGroupIdTests
    {
        private const string SourceTopic = "source-topic";

        private static readonly TimeSpan ProductionTimeout = TimeSpan.FromSeconds(5);

        [Fact]
        public async Task ExecuteAsync_ForAMessageStampedWithAnotherGroupId_ProducesItToTheSourceTopic()
        {
            // Arrange
            var delivered = 0;

            var produced = 0;

            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>(consumer => consumer.GroupId = "retry-group");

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
                                Topic = $"{SourceTopic}{KafkaRetryConstants.RetryTopicSuffix}",
                                Partition = 0,
                                Offset = 0,
                                Message = new Message<byte[], KafkaMetadataMessage>
                                {
                                    Value = new KafkaMetadataMessage
                                    {
                                        Id = Guid.NewGuid(),
                                        SourceTopic = SourceTopic,
                                        SourceGroupId = "source-group",
                                        SourceValue = [1, 2, 3]
                                    },
                                    Headers = new Headers
                                    {
                                        {
                                            KafkaRetryConstants.RetryGroupIdKey,
                                            EncodingFactory.Instance.CreateDefault().GetBytes("source-group")
                                        }
                                    }
                                }
                            }
                        ];
                    }

                    Thread.Sleep(20);

                    return new List<ConsumeResult<byte[], KafkaMetadataMessage>>();
                });

            var mockSourceProducer = KafkaMocks.CreateProducer<byte[], byte[]>();

            mockSourceProducer
                .Setup(producer => producer.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<byte[], byte[]>>(), It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    Interlocked.Increment(ref produced);

                    return Task.FromResult(new DeliveryResult<byte[], byte[]>());
                });

            using var worker = new KafkaRetryConsumerWorkerBuilder(
                new KafkaRetryConsumerWorkerConfig
                {
                    EnableLogging = false,
                    EnableIdempotency = false,
                    RetryTopicDelay = TimeSpan.Zero,
                    EmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    NotEmptyTopicDelay = TimeSpan.FromMilliseconds(20),
                    PendingProcessingDelay = TimeSpan.FromMilliseconds(20)
                })
                .WithConsumer(mockConsumer.Object)
                .WithSourceProducer(mockSourceProducer.Object)
                .Build();

            using var stoppingTokenSource = new CancellationTokenSource();

            // Act
            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            var stopwatch = Stopwatch.StartNew();

            while (Volatile.Read(ref produced) == 0 && stopwatch.Elapsed < ProductionTimeout)
            {
                await Task.Delay(20);
            }

            stoppingTokenSource.Cancel();

            await execution;

            // Assert
            mockSourceProducer.Verify(
                producer => producer.ProduceAsync(SourceTopic, It.IsAny<Message<byte[], byte[]>>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }
    }
}
