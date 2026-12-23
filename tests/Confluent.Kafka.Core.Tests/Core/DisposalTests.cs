using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Idempotency.Redis;
using Confluent.Kafka.Core.Idempotency.Redis.Internal;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Confluent.Kafka.Core.Tests.Extensions;
using Microsoft.Extensions.Logging;
using Moq;
using StackExchange.Redis;
using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core
{
    /// <summary>
    /// Every disposable the library hands out follows one rule set: a second Dispose does nothing and
    /// members throw <see cref="ObjectDisposedException"/> afterwards. The consumer adds Close, which
    /// has to behave as the official consumer's does. None of this needs a broker.
    /// </summary>
    public sealed class DisposalTests
    {
        // Nothing listens here, so the clients are created and disposed without ever connecting.
        private const string UnreachableBootstrapServers = "127.0.0.1:1";

        [Fact]
        public void Consumer_DisposedTwice_DoesNotThrow()
        {
            var consumer = CreateConsumer();

            consumer.Dispose();
            consumer.Dispose();

            Assert.Throws<ObjectDisposedException>(() => consumer.Subscription);
        }

        /// <summary>
        /// The official idiom: Close inside a using block, which then calls Dispose.
        /// </summary>
        [Fact]
        public void Consumer_ClosedAndThenDisposed_DoesNotThrow()
        {
            var consumer = CreateConsumer();

            consumer.Close();
            consumer.Dispose();

            Assert.Throws<ObjectDisposedException>(() => consumer.Subscription);
        }

        [Fact]
        public void Consumer_ClosedTwice_ThrowsObjectDisposedException()
        {
            var consumer = CreateConsumer();

            consumer.Close();

            Assert.Throws<ObjectDisposedException>(consumer.Close);
        }

        /// <summary>
        /// Closing can fail, for instance when a rebalance handler throws. Dispose still has to release
        /// the handle, and must not raise.
        /// </summary>
        [Fact]
        public void Consumer_DisposedWhenTheCloseFails_ReleasesTheHandleWithoutThrowing()
        {
            // Arrange
            var mockLogger = new Mock<ILogger>();

            mockLogger
                .Setup(logger => logger.IsEnabled(LogLevel.Error))
                .Returns(true);

            var mockLoggerFactory = new Mock<ILoggerFactory>();

            mockLoggerFactory
                .Setup(factory => factory.CreateLogger(It.IsAny<string>()))
                .Returns(mockLogger.Object);

            var consumer = CreateConsumer(mockLoggerFactory.Object);

            var mockUnderlyingConsumer = ReplaceUnderlyingConsumer(consumer);

            mockUnderlyingConsumer
                .Setup(underlyingConsumer => underlyingConsumer.Close())
                .Throws(new KafkaException(ErrorCode.Local_Fail));

            // Act
            var exception = Record.Exception(consumer.Dispose);

            consumer.Dispose();

            // Assert
            Assert.Null(exception);

            mockUnderlyingConsumer.Verify(underlyingConsumer => underlyingConsumer.Close(), Times.Once);
            mockUnderlyingConsumer.Verify(underlyingConsumer => underlyingConsumer.Dispose(), Times.Once);

            mockLogger.VerifyLog(LogLevel.Error, Times.AtLeastOnce());
        }

        /// <summary>
        /// An explicit Close reports its failure, as the official one does, and leaves the consumer
        /// in a state where Dispose can still clean up.
        /// </summary>
        [Fact]
        public void Consumer_WhenAnExplicitCloseFails_ThrowsAndCanStillBeDisposed()
        {
            // Arrange
            var consumer = CreateConsumer();

            var mockUnderlyingConsumer = ReplaceUnderlyingConsumer(consumer);

            mockUnderlyingConsumer
                .Setup(underlyingConsumer => underlyingConsumer.Close())
                .Throws(new KafkaException(ErrorCode.Local_Fail));

            // Act & Assert
            Assert.Throws<KafkaException>(consumer.Close);

            var exception = Record.Exception(consumer.Dispose);

            Assert.Null(exception);

            mockUnderlyingConsumer.Verify(underlyingConsumer => underlyingConsumer.Dispose(), Times.Once);
        }

        [Fact]
        public void Producer_DisposedTwice_DoesNotThrow()
        {
            var producer = new KafkaProducerBuilder<Null, string>(
                new KafkaProducerConfig
                {
                    BootstrapServers = UnreachableBootstrapServers,
                    EnableLogging = false,
                    EnableDiagnostics = false
                })
                .Build();

            producer.Dispose();
            producer.Dispose();

            Assert.Throws<ObjectDisposedException>(() => producer.Name);
        }

        [Fact]
        public async Task ConsumerWorker_DisposedTwice_DisposesItsConsumerOnce()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<Null, string>();

            var worker = new KafkaConsumerWorkerBuilder<Null, string>()
                .WithConsumer(mockConsumer.Object)
                .WithConsumeResultHandler(Mock.Of<IConsumeResultHandler<Null, string>>())
                .Build();

            // Act
            worker.Dispose();
            worker.Dispose();

            // Assert
            mockConsumer.Verify(consumer => consumer.Dispose(), Times.Once);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => worker.StartAsync(CancellationToken.None));
        }

        [Fact]
        public async Task RetryConsumerWorker_DisposedTwice_DisposesWhatItOwnsOnce()
        {
            // Arrange
            var mockConsumer = KafkaMocks.CreateConsumer<byte[], KafkaMetadataMessage>();
            var mockSourceProducer = KafkaMocks.CreateProducer<byte[], byte[]>();

            var worker = new KafkaRetryConsumerWorkerBuilder()
                .WithConsumer(mockConsumer.Object)
                .WithSourceProducer(mockSourceProducer.Object)
                .Build();

            // Act
            worker.Dispose();
            worker.Dispose();

            // Assert
            mockConsumer.Verify(consumer => consumer.Dispose(), Times.Once);
            mockSourceProducer.Verify(producer => producer.Dispose(), Times.Once);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => worker.StartAsync(CancellationToken.None));
        }

        [Fact]
        public async Task ConsumerService_DisposedTwice_DisposesItsWorkerOnce()
        {
            // Arrange
            var mockWorker = new Mock<IKafkaConsumerWorker<Null, string>>();

            var service = new KafkaConsumerService<Null, string>(mockWorker.Object);

            // Act
            service.Dispose();
            service.Dispose();

            // Assert
            mockWorker.Verify(worker => worker.Dispose(), Times.Once);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.StartAsync(CancellationToken.None));
        }

        [Fact]
        public async Task RetryConsumerService_DisposedTwice_DisposesItsWorkerOnce()
        {
            // Arrange
            var mockWorker = new Mock<IKafkaRetryConsumerWorker>();

            var service = new KafkaRetryConsumerService(mockWorker.Object);

            // Act
            service.Dispose();
            service.Dispose();

            // Assert
            mockWorker.Verify(worker => worker.Dispose(), Times.Once);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.StartAsync(CancellationToken.None));
        }

        [Fact]
        public async Task RedisIdempotencyHandler_DisposedTwice_DisposesItsConnectionOnce()
        {
            // Arrange
            var mockMultiplexer = new Mock<IConnectionMultiplexer>();

            var handler = new RedisIdempotencyHandler<Null, string>(
                loggerFactory: null,
                mockMultiplexer.Object,
                new RedisIdempotencyHandlerOptions<Null, string>
                {
                    GroupId = "test-group",
                    ConsumerName = "test-consumer",
                    MessageIdHandler = value => value,
                    ExpirationInterval = TimeSpan.FromSeconds(3),
                    ExpirationDelay = TimeSpan.FromMilliseconds(100),
                    EnableLogging = false
                });

            // Act
            handler.Dispose();
            handler.Dispose();

            // Assert
            mockMultiplexer.Verify(multiplexer => multiplexer.Dispose(), Times.Once);

            await Assert.ThrowsAsync<ObjectDisposedException>(() => handler.TryHandleAsync("value"));
        }

        #region Helpers

        private static IKafkaConsumer<Null, string> CreateConsumer(ILoggerFactory loggerFactory = null)
        {
            var consumer = new KafkaConsumerBuilder<Null, string>(
                new KafkaConsumerConfig
                {
                    BootstrapServers = UnreachableBootstrapServers,
                    GroupId = $"disposal-test-group-{Guid.NewGuid():N}",
                    EnableAutoCommit = false,
                    EnableLogging = loggerFactory is not null,
                    EnableDiagnostics = false
                })
                .WithLoggerFactory(loggerFactory)
                .Build();

            return consumer;
        }

        /// <summary>
        /// Swaps the real underlying consumer for a mock, so a failing Close can be staged. The real
        /// one is released first.
        /// </summary>
        private static Mock<IConsumer<Null, string>> ReplaceUnderlyingConsumer(IKafkaConsumer<Null, string> consumer)
        {
            var underlyingConsumerField = consumer.GetType().GetField("_consumer", BindingFlags.Instance | BindingFlags.NonPublic);

            var underlyingConsumer = (IConsumer<Null, string>)underlyingConsumerField.GetValue(consumer);

            underlyingConsumer.Dispose();

            var mockUnderlyingConsumer = new Mock<IConsumer<Null, string>>();

            underlyingConsumerField.SetValue(consumer, mockUnderlyingConsumer.Object);

            return mockUnderlyingConsumer;
        }

        #endregion Helpers
    }
}
