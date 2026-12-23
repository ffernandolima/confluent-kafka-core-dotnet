using Confluent.Kafka.Core.Idempotency.Redis;
using Confluent.Kafka.Core.Idempotency.Redis.Internal;
using Moq;
using StackExchange.Redis;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Idempotency
{
    public sealed class RedisIdempotencyHandlerMockedDatabaseTests
    {
        private const string SortedSetKey = "Idempotency:GroupIds:test-group:Consumers:test-consumer";

        private static readonly TimeSpan ExpirationTimeout = TimeSpan.FromSeconds(5);

        private readonly Mock<IDatabase> _mockDatabase = new();
        private readonly Mock<IConnectionMultiplexer> _mockMultiplexer = new();

        public RedisIdempotencyHandlerMockedDatabaseTests()
        {
            _mockMultiplexer
                .Setup(multiplexer => multiplexer.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
                .Returns(_mockDatabase.Object);
        }

        [Fact]
        public async Task StartAsync_WhenAnExpirationPassFails_KeepsExpiring()
        {
            // Arrange
            var passes = 0;

            _mockDatabase
                .Setup(database => database.SortedSetRemoveRangeByScore(
                    It.IsAny<RedisKey>(),
                    It.IsAny<double>(),
                    It.IsAny<double>(),
                    It.IsAny<Exclude>(),
                    It.IsAny<CommandFlags>()))
                .Returns(() =>
                {
                    if (Interlocked.Increment(ref passes) == 1)
                    {
                        throw new RedisException("Faulty expiration pass.");
                    }

                    return 0;
                });

            using var handler = CreateHandler();

            // Act
            await handler.StartAsync();

            var stopwatch = Stopwatch.StartNew();

            while (Volatile.Read(ref passes) < 3 && stopwatch.Elapsed < ExpirationTimeout)
            {
                await Task.Delay(20);
            }

            // Assert
            Assert.True(Volatile.Read(ref passes) >= 3, $"The expiration ran {passes} time(s).");
        }

        [Fact]
        public async Task ReleaseAsync_RemovesTheMessageIdFromTheSortedSet()
        {
            // Arrange
            using var handler = CreateHandler();

            // Act
            await handler.ReleaseAsync("the-message-id");

            // Assert
            _mockDatabase.Verify(
                database => database.SortedSetRemoveAsync(
                    It.Is<RedisKey>(key => key == SortedSetKey),
                    It.Is<RedisValue>(member => member == "the-message-id"),
                    It.IsAny<CommandFlags>()),
                Times.Once);
        }

        [Fact]
        public async Task ReleaseAsync_ForAMessageWithoutAnId_RemovesNothing()
        {
            // Arrange
            using var handler = CreateHandler();

            // Act
            await handler.ReleaseAsync(" ");

            // Assert
            _mockDatabase.Verify(
                database => database.SortedSetRemoveAsync(
                    It.IsAny<RedisKey>(),
                    It.IsAny<RedisValue>(),
                    It.IsAny<CommandFlags>()),
                Times.Never);
        }

        #region Helpers

        private RedisIdempotencyHandler<Null, string> CreateHandler()
            => new(
                loggerFactory: null,
                _mockMultiplexer.Object,
                new RedisIdempotencyHandlerOptions<Null, string>
                {
                    GroupId = "test-group",
                    ConsumerName = "test-consumer",
                    MessageIdHandler = value => value,
                    ExpirationInterval = TimeSpan.FromSeconds(3),
                    ExpirationDelay = TimeSpan.FromMilliseconds(20),
                    EnableLogging = false
                });

        #endregion Helpers
    }
}
