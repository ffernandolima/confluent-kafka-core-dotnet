using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Producer;
using Moq;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Confluent.Kafka.Core.Tests.Core.Fakes
{
    /// <summary>
    /// Consumers and producers for tests that must not need a broker. Each mock carries a real
    /// configuration, because builders and workers validate and read it.
    /// </summary>
    internal static class KafkaMocks
    {
        public static Mock<IKafkaConsumer<TKey, TValue>> CreateConsumer<TKey, TValue>(Action<KafkaConsumerConfig> configureConsumer = null)
        {
            var consumerConfig = new KafkaConsumerConfig
            {
                BootstrapServers = "localhost:9092",
                GroupId = "test-group",
                EnableAutoCommit = false,
                EnableAutoOffsetStore = false,
                DefaultTimeout = TimeSpan.FromMilliseconds(100),
                EnableLogging = false,
                EnableDiagnostics = false
            };

            configureConsumer?.Invoke(consumerConfig);

            var mockOptions = new Mock<IKafkaConsumerOptions<TKey, TValue>>();

            mockOptions
                .SetupGet(options => options.ConsumerConfig)
                .Returns(consumerConfig);

            var mockConsumer = new Mock<IKafkaConsumer<TKey, TValue>>();

            mockConsumer
                .SetupGet(consumer => consumer.Options)
                .Returns(mockOptions.Object);

            mockConsumer
                .SetupGet(consumer => consumer.Subscription)
                .Returns([]);

            mockConsumer
                .SetupGet(consumer => consumer.Assignment)
                .Returns([]);

            // A real poll blocks for a while when there is nothing to read. An instant return would
            // turn a worker with no delays into a busy loop.
            mockConsumer
                .Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                .Returns(() =>
                {
                    Thread.Sleep(20);

                    return new List<ConsumeResult<TKey, TValue>>();
                });

            return mockConsumer;
        }

        public static Mock<IKafkaProducer<TKey, TValue>> CreateProducer<TKey, TValue>(Action<KafkaProducerConfig> configureProducer = null)
        {
            var producerConfig = new KafkaProducerConfig
            {
                BootstrapServers = "localhost:9092",
                EnableLogging = false,
                EnableDiagnostics = false
            };

            configureProducer?.Invoke(producerConfig);

            var mockOptions = new Mock<IKafkaProducerOptions<TKey, TValue>>();

            mockOptions
                .SetupGet(options => options.ProducerConfig)
                .Returns(producerConfig);

            var mockProducer = new Mock<IKafkaProducer<TKey, TValue>>();

            mockProducer
                .SetupGet(producer => producer.Options)
                .Returns(mockOptions.Object);

            return mockProducer;
        }
    }
}
