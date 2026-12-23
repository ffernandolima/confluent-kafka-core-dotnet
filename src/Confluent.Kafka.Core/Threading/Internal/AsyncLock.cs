using Confluent.Kafka.Core.Internal;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.Threading.Internal
{
    /// <remarks>Based on: https://devblogs.microsoft.com/pfxteam/building-async-coordination-primitives-part-6-asynclock/</remarks>
    internal sealed class AsyncLock : IDisposable
    {
        private static readonly Type DefaultLockType = typeof(AsyncLock);

        private readonly AsyncLockOptions _options;
        private readonly AsyncSemaphore _semaphore;
        private readonly Dictionary<object, AsyncKeyedSemaphore> _keyedSemaphores = new(AsyncLockKeyComparer.Instance);

        public int CurrentCount => _semaphore.CurrentCount;

        public int KeyCount
        {
            get
            {
                lock (_keyedSemaphores)
                {
                    return _keyedSemaphores.Count;
                }
            }
        }

        public AsyncLock(AsyncLockOptions options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            options.ValidateAndThrow<AsyncLockOptionsException>();

            _semaphore = new AsyncSemaphore(options.MaxDegreeOfParallelism, options.MaxDegreeOfParallelism);
            _options = options;
        }

        public async Task<IDisposable> LockAsync(AsyncLockContext context, CancellationToken cancellationToken)
        {
            CheckDisposed();

            object key;

            if (!_options.HandleLockByKey || (key = _options.LockKeyHandler!.Invoke(context)) is null)
            {
                var releaser = await LockAsync(_semaphore, cancellationToken).ConfigureAwait(false);

                return releaser;
            }
            else
            {
                var keyedSemaphore = AcquireKeyedSemaphore(key);

                try
                {
                    await keyedSemaphore.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    ReleaseKeyedSemaphore(key, keyedSemaphore);

                    throw;
                }

                var releaser = new AsyncKeyedLockReleaser(this, key, keyedSemaphore);

                return releaser;
            }
        }

        private async Task<IDisposable> LockAsync(IAsyncSemaphore semaphore, CancellationToken cancellationToken)
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

            var releaser = new AsyncLockReleaser(semaphore);

            return releaser;
        }

        private AsyncKeyedSemaphore AcquireKeyedSemaphore(object key)
        {
            // The lookup and the count change under one lock, as the removal does, so a waiter that
            // arrives while the last holder leaves either keeps the entry or creates a new one.
            lock (_keyedSemaphores)
            {
                if (!_keyedSemaphores.TryGetValue(key, out var keyedSemaphore))
                {
                    keyedSemaphore = new AsyncKeyedSemaphore(_semaphore);

                    _keyedSemaphores.Add(key, keyedSemaphore);
                }

                keyedSemaphore.ReferenceCount++;

                return keyedSemaphore;
            }
        }

        private void ReleaseKeyedSemaphore(object key, AsyncKeyedSemaphore keyedSemaphore)
        {
            lock (_keyedSemaphores)
            {
                if (--keyedSemaphore.ReferenceCount > 0)
                {
                    return;
                }

                if (_keyedSemaphores.TryGetValue(key, out var currentKeyedSemaphore) &&
                    ReferenceEquals(currentKeyedSemaphore, keyedSemaphore))
                {
                    _keyedSemaphores.Remove(key);
                }
            }

            keyedSemaphore.DisposeKeySemaphore();
        }

        private void CheckDisposed()
        {
            if (!_disposed)
            {
                return;
            }

            throw new ObjectDisposedException(DefaultLockType.ExtractTypeName());
        }

        private sealed class AsyncKeyedSemaphore
        {
            private readonly AsyncSemaphore _keySemaphore = new(1, 1);

            public IAsyncSemaphore Semaphore { get; }

            // The holder plus the waiters of the key. Read and written under the lock of the owning dictionary.
            public int ReferenceCount { get; set; }

            public AsyncKeyedSemaphore(AsyncSemaphore semaphore)
            {
                Semaphore = AsyncLinkedSemaphore.CreateLinkedSemaphore(semaphore, _keySemaphore);
            }

            // Disposing the linked semaphore would also dispose the one shared by every key.
            public void DisposeKeySemaphore() => _keySemaphore.Dispose();
        }

        private struct AsyncLockReleaser : IDisposable
        {
            private readonly IAsyncSemaphore _semaphore;

            public AsyncLockReleaser(IAsyncSemaphore semaphore)
            {
                _semaphore = semaphore ?? throw new ArgumentNullException(nameof(semaphore));
            }

            #region IDisposable Members

            private bool _disposed;

            public void Dispose()
            {
                if (!_disposed)
                {
                    _semaphore?.Release();

                    _disposed = true;
                }
            }

            #endregion IDisposable Members
        }

        private struct AsyncKeyedLockReleaser : IDisposable
        {
            private readonly AsyncLock _asyncLock;
            private readonly object _key;
            private readonly AsyncKeyedSemaphore _keyedSemaphore;

            public AsyncKeyedLockReleaser(AsyncLock asyncLock, object key, AsyncKeyedSemaphore keyedSemaphore)
            {
                _asyncLock = asyncLock ?? throw new ArgumentNullException(nameof(asyncLock));
                _key = key ?? throw new ArgumentNullException(nameof(key));
                _keyedSemaphore = keyedSemaphore ?? throw new ArgumentNullException(nameof(keyedSemaphore));
            }

            #region IDisposable Members

            private bool _disposed;

            public void Dispose()
            {
                if (!_disposed)
                {
                    _disposed = true;

                    try
                    {
                        _keyedSemaphore.Semaphore.Release();
                    }
                    finally
                    {
                        _asyncLock.ReleaseKeyedSemaphore(_key, _keyedSemaphore);
                    }
                }
            }

            #endregion IDisposable Members
        }

        #region IDisposable Members

        private bool _disposed;

        private void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _semaphore?.Dispose();

                    lock (_keyedSemaphores)
                    {
                        foreach (var keyedSemaphore in _keyedSemaphores.Values)
                        {
                            keyedSemaphore.Semaphore.Dispose();
                        }

                        _keyedSemaphores.Clear();
                    }
                }

                _disposed = true;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        #endregion IDisposable Members
    }
}
