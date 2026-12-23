using Confluent.Kafka.Core.Threading.Internal;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Core.Threading
{
    public sealed class AsyncLockTests
    {
        [Fact]
        public async Task LockAsync_ShouldAcquireLock()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 1,
                HandleLockByKey = false
            };

            var asyncLock = new AsyncLock(options);

            var context = AsyncLockContext.Empty;
            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(1, asyncLock.CurrentCount);

            using var releaser = await asyncLock.LockAsync(context, token);

            Assert.Equal(0, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_ShouldNotAcquireLock()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 1,
                HandleLockByKey = false
            };

            var asyncLock = new AsyncLock(options);

            var context1 = AsyncLockContext.Empty;
            var context2 = AsyncLockContext.Empty;
            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(1, asyncLock.CurrentCount);

            using var releaser1 = await asyncLock.LockAsync(context1, token);

            Assert.Equal(0, asyncLock.CurrentCount);

            var releaser2 = asyncLock.LockAsync(context2, token);

            Assert.False(releaser2.IsCompleted);

            Assert.Equal(0, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_ShouldReleaseLock_WhenDisposed()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 1,
                HandleLockByKey = false
            };

            var asyncLock = new AsyncLock(options);

            var context = AsyncLockContext.Empty;
            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(1, asyncLock.CurrentCount);

            using (var releaser = await asyncLock.LockAsync(context, token))
            {
                Assert.Equal(0, asyncLock.CurrentCount);
            }

            Assert.Equal(1, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_ShouldAllowParallelLocks_UpToMaxDegreeOfParallelism()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = false
            };

            var asyncLock = new AsyncLock(options);

            var context1 = AsyncLockContext.Empty;
            var context2 = AsyncLockContext.Empty;
            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(2, asyncLock.CurrentCount);

            using var releaser1 = asyncLock.LockAsync(context1, token);
            using var releaser2 = asyncLock.LockAsync(context2, token);

            await Task.WhenAll(releaser1, releaser2);

            Assert.Equal(0, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_HandleLocksByDifferentKeys_ShouldAcquireLock()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var context1 = new AsyncLockContext { ["key"] = "lock1" };
            var context2 = new AsyncLockContext { ["key"] = "lock2" };

            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(2, asyncLock.CurrentCount);

            using var releaser1 = await asyncLock.LockAsync(context1, token);

            Assert.Equal(1, asyncLock.CurrentCount);

            using var releaser2 = await asyncLock.LockAsync(context2, token);

            Assert.Equal(0, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_HandleLocksBySameKeys_ShouldNotAcquireLock()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var context1 = new AsyncLockContext { ["key"] = "lock" };
            var context2 = new AsyncLockContext { ["key"] = "lock" };

            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(2, asyncLock.CurrentCount);

            Task releaser2;

            using (var releaser1 = await asyncLock.LockAsync(context1, token))
            {
                Assert.Equal(1, asyncLock.CurrentCount);

                releaser2 = asyncLock.LockAsync(context2, token);

                Assert.False(releaser2.IsCompleted);

                Assert.Equal(0, asyncLock.CurrentCount);
            }

            await releaser2;

            Assert.True(releaser2.IsCompleted);

            Assert.Equal(1, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_ShouldThrowTaskCanceledException_WhenCancellationRequested()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 1,
                HandleLockByKey = false
            };

            var asyncLock = new AsyncLock(options);

            var context = AsyncLockContext.Empty;
            var cts = new CancellationTokenSource();
            cts.Cancel();

            // Act & Assert
            await Assert.ThrowsAsync<TaskCanceledException>(
                async () => await asyncLock.LockAsync(context, cts.Token));
        }

        [Fact]
        public async Task LockAsync_ShouldThrowObjectDisposedException_WhenDisposed()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 1,
                HandleLockByKey = false
            };

            var asyncLock = new AsyncLock(options);

            var context = AsyncLockContext.Empty;
            var token = CancellationToken.None;

            // Act
            asyncLock.Dispose();

            // Assert
            await Assert.ThrowsAsync<ObjectDisposedException>(
                async () => await asyncLock.LockAsync(context, token));
        }

        [Fact]
        public async Task LockAsync_HandleLocksByEqualByteArrayKeys_ShouldNotAcquireLock()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var context1 = new AsyncLockContext { ["key"] = new byte[] { 1, 2, 3 } };
            var context2 = new AsyncLockContext { ["key"] = new byte[] { 1, 2, 3 } };

            var token = CancellationToken.None;

            // Act & Assert
            Task releaser2;

            using (var releaser1 = await asyncLock.LockAsync(context1, token))
            {
                releaser2 = asyncLock.LockAsync(context2, token);

                Assert.False(releaser2.IsCompleted);

                Assert.Equal(1, asyncLock.KeyCount);
            }

            await releaser2;

            Assert.True(releaser2.IsCompleted);
        }

        [Fact]
        public async Task LockAsync_HandleLocksByDifferentByteArrayKeys_ShouldAcquireLock()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var context1 = new AsyncLockContext { ["key"] = new byte[] { 1, 2, 3 } };
            var context2 = new AsyncLockContext { ["key"] = new byte[] { 1, 2, 4 } };

            var token = CancellationToken.None;

            // Act & Assert
            using var releaser1 = await asyncLock.LockAsync(context1, token);
            using var releaser2 = await asyncLock.LockAsync(context2, token);

            Assert.Equal(0, asyncLock.CurrentCount);

            Assert.Equal(2, asyncLock.KeyCount);
        }

        [Fact]
        public async Task LockAsync_HandleLocksByKey_ShouldForgetTheKey_WhenNoOneHoldsOrWaitsOnIt()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var context1 = new AsyncLockContext { ["key"] = "lock" };
            var context2 = new AsyncLockContext { ["key"] = "lock" };

            var token = CancellationToken.None;

            // Act & Assert
            Assert.Equal(0, asyncLock.KeyCount);

            Task<IDisposable> releaser2;

            using (var releaser1 = await asyncLock.LockAsync(context1, token))
            {
                releaser2 = asyncLock.LockAsync(context2, token);

                Assert.Equal(1, asyncLock.KeyCount);
            }

            Assert.Equal(1, asyncLock.KeyCount);

            (await releaser2).Dispose();

            Assert.Equal(0, asyncLock.KeyCount);

            Assert.Equal(2, asyncLock.CurrentCount);
        }

        [Fact]
        public async Task LockAsync_HandleLocksBySameKeys_ShouldReleaseTheGrantedSlot_WhenTheWaitIsCancelled()
        {
            // Arrange
            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 2,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var context1 = new AsyncLockContext { ["key"] = "lock" };
            var context2 = new AsyncLockContext { ["key"] = "lock" };

            using var cts = new CancellationTokenSource();

            // Act & Assert
            using (var releaser1 = await asyncLock.LockAsync(context1, CancellationToken.None))
            {
                var releaser2 = asyncLock.LockAsync(context2, cts.Token);

                Assert.Equal(0, asyncLock.CurrentCount);

                cts.Cancel();

                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await releaser2);

                Assert.Equal(1, asyncLock.CurrentCount);

                Assert.Equal(1, asyncLock.KeyCount);
            }

            Assert.Equal(2, asyncLock.CurrentCount);

            Assert.Equal(0, asyncLock.KeyCount);
        }

        [Fact]
        public async Task LockAsync_HandleLocksByKey_ShouldKeepOneHolderPerKey_WhenKeysComeAndGoConcurrently()
        {
            // Arrange
            const int DistinctKeys = 4;
            const int Workers = 16;
            const int LocksPerWorker = 200;

            var options = new AsyncLockOptions
            {
                MaxDegreeOfParallelism = 8,
                HandleLockByKey = true,
                LockKeyHandler = context => context.Items["key"]
            };

            var asyncLock = new AsyncLock(options);

            var holders = new int[DistinctKeys];

            var overlaps = 0;

            // Act
            var workers = Enumerable.Range(0, Workers).Select(worker => Task.Run(async () =>
            {
                for (var index = 0; index < LocksPerWorker; index++)
                {
                    var key = (worker + index) % DistinctKeys;

                    var context = new AsyncLockContext { ["key"] = new byte[] { (byte)key } };

                    using var releaser = await asyncLock.LockAsync(context, CancellationToken.None);

                    if (Interlocked.Increment(ref holders[key]) != 1)
                    {
                        Interlocked.Increment(ref overlaps);
                    }

                    await Task.Yield();

                    Interlocked.Decrement(ref holders[key]);
                }
            }));

            await Task.WhenAll(workers);

            // Assert
            Assert.Equal(0, overlaps);

            Assert.Equal(0, asyncLock.KeyCount);

            Assert.Equal(8, asyncLock.CurrentCount);
        }
    }
}
