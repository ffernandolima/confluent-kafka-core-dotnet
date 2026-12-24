using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Encoding;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Tests.Core.Fixtures;
using Confluent.Kafka.Core.Tests.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Hosting
{
    using System.Text;

    public sealed class KafkaConsumerWorkerFlowTests : IClassFixture<KafkaConsumerWorkerFlowTests.TopicFixture>, IDisposable
    {
        private const string BootstrapServers = "localhost:9092";

        // The lowest values a broker accepts by default: group.min.session.timeout.ms is 6 seconds, and
        // max.poll.interval.ms cannot be below the session timeout.
        private const int SessionTimeoutMs = 6000;
        private const int MaxPollIntervalMs = 6000;

        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan WorkerDelay = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan FailureDelay = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan CommittedTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan ExecutionDeadline = TimeSpan.FromSeconds(40);

        private readonly Encoding _encoding;
        private readonly IKafkaProducer<Null, byte[]> _producer;

        public KafkaConsumerWorkerFlowTests()
        {
            _encoding = EncodingFactory.Instance.CreateDefault();

            _producer = new KafkaProducerBuilder<Null, byte[]>(
                new KafkaProducerConfig
                {
                    BootstrapServers = BootstrapServers,
                    DefaultTimeout = DefaultTimeout,
                    EnableLogging = false
                })
                .Build();
        }

        public void Dispose()
        {
            _producer?.Dispose();
        }

        #region Stubs

        public sealed class TopicFixture : KafkaTopicFixture
        {
            public TopicFixture()
                : base(
                    BootstrapServers,
                    Enum.GetValues<KafkaTopic>()
                        .Select(value => value.GetDescription()))
            { }
        }

        public enum KafkaTopic
        {
            [Description("slow-processing-test-topic")]
            SlowProcessingTestTopic,

            [Description("redelivery-test-topic")]
            RedeliveryTestTopic,

            [Description("parallel-redelivery-test-topic")]
            ParallelRedeliveryTestTopic
        }

        private sealed class RecordingConsumeResultHandler(Func<string, Task> handle) : IConsumeResultHandler<Null, string>
        {
            private readonly List<string> _handledValues = [];

            public IReadOnlyList<string> HandledValues
            {
                get
                {
                    lock (_handledValues)
                    {
                        return [.. _handledValues];
                    }
                }
            }

            public async Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
            {
                lock (_handledValues)
                {
                    _handledValues.Add(consumeResult.Message.Value);
                }

                await handle.Invoke(consumeResult.Message.Value);
            }
        }

        #endregion Stubs

        [Fact]
        public async Task ExecuteAsync_WhenProcessingOutlastsTheMaxPollInterval_KeepsTheConsumerInItsGroup()
        {
            // Arrange
            var topic = KafkaTopic.SlowProcessingTestTopic.GetDescription();

            var processingTime = TimeSpan.FromMilliseconds(MaxPollIntervalMs * 1.5);

            var handler = new RecordingConsumeResultHandler(
                value => value == "value-0" ? Task.Delay(processingTime) : Task.CompletedTask);

            var consumer = CreateConsumer(topic, groupId: $"slow-processing-test-group-{Guid.NewGuid():N}");

            using var worker = CreateWorker(consumer, handler);

            await ProduceAsync(topic, "value-0", "value-1", "value-2");

            // Act
            await ExecuteUntilCommittedAsync(worker, consumer, topic, committedOffset: 3);

            // Assert
            Assert.Equal(["value-0", "value-1", "value-2"], handler.HandledValues);

            Assert.Equal(3, GetCommittedOffset(consumer, topic));
        }

        [Fact]
        public async Task ExecuteAsync_WithRedelivery_ReadsAFaultedMessageAgainBeforeItMovesOn()
        {
            // Arrange
            var topic = KafkaTopic.RedeliveryTestTopic.GetDescription();

            var failed = 0;

            // The first attempt outlasts the loop delay, so the partition is paused when the worker seeks back.
            var handler = new RecordingConsumeResultHandler(
                async value =>
                {
                    if (value == "value-0" && Interlocked.Exchange(ref failed, 1) == 0)
                    {
                        await Task.Delay(FailureDelay);

                        throw new InvalidOperationException("Faulty processing.");
                    }
                });

            var consumer = CreateConsumer(topic, groupId: $"redelivery-test-group-{Guid.NewGuid():N}");

            using var worker = CreateWorker(
                consumer,
                handler,
                workerConfig => workerConfig.RedeliverFaultedMessages = true);

            await ProduceAsync(topic, "value-0", "value-1", "value-2");

            // Act
            await ExecuteUntilCommittedAsync(worker, consumer, topic, committedOffset: 3);

            // Assert
            Assert.Equal(["value-0", "value-0", "value-1", "value-2"], handler.HandledValues);

            Assert.Equal(3, GetCommittedOffset(consumer, topic));
        }

        [Fact]
        public async Task ExecuteAsync_WithRedeliveryAndParallelProcessing_DoesNotCommitPastTheFaultedMessage()
        {
            // Arrange
            var topic = KafkaTopic.ParallelRedeliveryTestTopic.GetDescription();

            var failed = 0;

            var committedOffsetAtTheFailure = -1L;

            IKafkaConsumer<Null, string> consumer = null;

            var handler = new RecordingConsumeResultHandler(
                async value =>
                {
                    if (value == "value-0" && Interlocked.Exchange(ref failed, 1) == 0)
                    {
                        // Long enough for the later messages to complete before this one fails.
                        await Task.Delay(FailureDelay);

                        throw new InvalidOperationException("Faulty processing.");
                    }

                    if (value == "value-0")
                    {
                        Interlocked.Exchange(ref committedOffsetAtTheFailure, GetCommittedOffset(consumer, topic));
                    }
                });

            consumer = CreateConsumer(topic, groupId: $"parallel-redelivery-test-group-{Guid.NewGuid():N}");

            using var worker = CreateWorker(
                consumer,
                handler,
                workerConfig =>
                {
                    workerConfig.MaxDegreeOfParallelism = 3;
                    workerConfig.RedeliverFaultedMessages = true;
                });

            await ProduceAsync(topic, "value-0", "value-1", "value-2");

            // Act
            await ExecuteUntilCommittedAsync(worker, consumer, topic, committedOffset: 3);

            // Assert
            var handledValues = handler.HandledValues;

            Assert.Equal(2, handledValues.Count(value => value == "value-0"));
            Assert.Contains("value-1", handledValues);
            Assert.Contains("value-2", handledValues);

            Assert.Equal(0, Interlocked.Read(ref committedOffsetAtTheFailure));

            Assert.Equal(3, GetCommittedOffset(consumer, topic));
        }

        #region Helpers

        private static IKafkaConsumerWorker<Null, string> CreateWorker(
            IKafkaConsumer<Null, string> consumer,
            IConsumeResultHandler<Null, string> handler,
            Action<KafkaConsumerWorkerConfig> configureWorker = null)
        {
            var workerConfig = new KafkaConsumerWorkerConfig
            {
                EnableLogging = false,
                EmptyTopicDelay = WorkerDelay,
                NotEmptyTopicDelay = WorkerDelay,
                UnavailableProcessingSlotsDelay = WorkerDelay,
                PendingProcessingDelay = WorkerDelay,
                FaultedMessageRedeliveryDelay = WorkerDelay
            };

            configureWorker?.Invoke(workerConfig);

            var worker = new KafkaConsumerWorkerBuilder<Null, string>(workerConfig)
                .WithConsumer(consumer)
                .WithConsumeResultHandler(handler)
                .Build();

            return worker;
        }

        private static async Task ExecuteUntilCommittedAsync(
            IKafkaConsumerWorker<Null, string> worker,
            IKafkaConsumer<Null, string> consumer,
            string topic,
            long committedOffset)
        {
            using var stoppingTokenSource = new CancellationTokenSource();

            await worker.StartAsync(stoppingTokenSource.Token);

            var execution = Task.Run(() => worker.ExecuteAsync(stoppingTokenSource.Token));

            var stopwatch = Stopwatch.StartNew();

            while (stopwatch.Elapsed < ExecutionDeadline &&
                   GetCommittedOffset(consumer, topic) < committedOffset)
            {
                await Task.Delay(WorkerDelay);
            }

            stoppingTokenSource.Cancel();

            await execution;
        }

        private static IKafkaConsumer<Null, string> CreateConsumer(string topic, string groupId)
        {
            var consumer = new KafkaConsumerBuilder<Null, string>(
                new KafkaConsumerConfig
                {
                    BootstrapServers = BootstrapServers,
                    GroupId = groupId,
                    AutoOffsetReset = AutoOffsetReset.Earliest,
                    EnableAutoCommit = false,
                    EnableAutoOffsetStore = false,
                    SessionTimeoutMs = SessionTimeoutMs,
                    MaxPollIntervalMs = MaxPollIntervalMs,
                    TopicSubscriptions = [topic],
                    DefaultTimeout = DefaultTimeout,
                    EnableLogging = false
                })
                .Build();

            return consumer;
        }

        private static long GetCommittedOffset(IKafkaConsumer<Null, string> consumer, string topic)
        {
            var committedOffset = consumer
                .Committed([new TopicPartition(topic, new Partition(0))], CommittedTimeout)
                .Single()
                .Offset;

            return committedOffset.IsSpecial ? 0 : committedOffset.Value;
        }

        private async Task ProduceAsync(string topic, params string[] values)
        {
            foreach (var value in values)
            {
                await _producer.ProduceAsync(
                    topic,
                    new Message<Null, byte[]>
                    {
                        Value = _encoding.GetBytes(value)
                    });
            }

            Assert.Equal(0, _producer.Flush(FlushTimeout));
        }

        #endregion Helpers
    }
}
