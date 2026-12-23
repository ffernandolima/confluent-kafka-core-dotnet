using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Conversion.Internal;
using Confluent.Kafka.Core.Encoding;
using Confluent.Kafka.Core.Internal;
using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    using System.Text;

    internal sealed class KafkaRequestClient<TKey, TValue, TReply> : IKafkaRequestClient<TKey, TValue, TReply>
    {
        // How long one attempt to read the end of the reply partition may take.
        private static readonly TimeSpan WatermarkQueryTimeout = TimeSpan.FromSeconds(5);

        // The pause after a failed attempt to pin the start position. It doubles up to the maximum.
        private static readonly TimeSpan InitialPinBackoff = TimeSpan.FromMilliseconds(200);
        private static readonly TimeSpan MaxPinBackoff = TimeSpan.FromSeconds(5);

        // The pause after an unexpected error while reading replies, so a persistent one cannot spin.
        private static readonly TimeSpan ConsumeErrorBackoff = TimeSpan.FromSeconds(1);

        // How long Dispose waits for the reply loop. It has to outlast WatermarkQueryTimeout,
        // the longest call in the loop that cannot be interrupted.
        private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(10);

        private readonly ILogger _logger;
        private readonly Encoding _encoding;
        private readonly IKafkaRequestClientConfig _config;
        private readonly IKafkaProducer<TKey, TValue> _producer;
        private readonly IKafkaConsumer<byte[], TReply> _replyConsumer;
        private readonly KafkaRequestClientOptions<TKey, TValue, TReply> _options;

        private readonly ConcurrentDictionary<string, TaskCompletionSource<TReply>> _pendingRequests = new(StringComparer.Ordinal);
        private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _stoppingTokenSource = new();
        private readonly Task _replyLoop;

        private volatile Exception _lastPinException;

        /// <summary>
        /// Exposed for tests: a pending entry outliving its request is an unbounded leak, so it is
        /// asserted on rather than assumed.
        /// </summary>
        internal int PendingRequestCount => _pendingRequests.Count;

        public KafkaRequestClient(IKafkaRequestClientBuilder<TKey, TValue, TReply> builder)
            : this(
                  builder?.ToOptions<KafkaRequestClientOptions<TKey, TValue, TReply>>())
        { }

        public KafkaRequestClient(KafkaRequestClientOptions<TKey, TValue, TReply> options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            _logger = options.LoggerFactory.CreateLogger(options.ClientConfig!.EnableLogging, options.ClientType);
            _encoding = EncodingFactory.Instance.CreateDefault();
            _config = options.ClientConfig;
            _producer = options.Producer;
            _replyConsumer = options.ReplyConsumer;
            _options = options;

            // The loop blocks on the consumer for as long as the client lives, so it gets a thread of its own.
            _replyLoop = Task.Factory.StartNew(
                () => ConsumeReplies(_stoppingTokenSource.Token),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        public Task<TReply> SendAndReceiveAsync(Message<TKey, TValue> message, CancellationToken cancellationToken = default)
            => SendAndReceiveAsync(GetRequestTopic(), message, _config.ReplyTimeout, cancellationToken);

        public Task<TReply> SendAndReceiveAsync(Message<TKey, TValue> message, TimeSpan timeout, CancellationToken cancellationToken = default)
            => SendAndReceiveAsync(GetRequestTopic(), message, timeout, cancellationToken);

        public Task<TReply> SendAndReceiveAsync(string topic, Message<TKey, TValue> message, CancellationToken cancellationToken = default)
            => SendAndReceiveAsync(topic, message, _config.ReplyTimeout, cancellationToken);

        public async Task<TReply> SendAndReceiveAsync(
            string topic,
            Message<TKey, TValue> message,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            CheckDisposed();

            if (string.IsNullOrWhiteSpace(topic))
            {
                throw new ArgumentException($"{nameof(topic)} cannot be null or whitespace.", nameof(topic));
            }

            if (message is null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            // Checked before anything is sent: a request must not go out for a wait that cannot happen.
            if (timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout, $"{nameof(timeout)} must be finite and greater than zero.");
            }

            // Sending before the reply consumer has pinned its position
            // would risk the answer landing where nobody is reading.
            await WaitForReadyAsync(cancellationToken).ConfigureAwait(false);

            var correlationId = Guid.NewGuid().ToString("N");

            var pendingRequest = new TaskCompletionSource<TReply>(TaskCreationOptions.RunContinuationsAsynchronously);

            _pendingRequests[correlationId] = pendingRequest;

            var acknowledged = false;

            try
            {
                // One clock for the whole call. It starts before the send, so a broker that is slow
                // to acknowledge cannot stretch the wait beyond what the caller asked for.
                using var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                timeoutTokenSource.CancelAfter(timeout);

                using var timeoutTokenRegistration = timeoutTokenSource.Token.Register(
                    static state => ((TaskCompletionSource<TReply>)state).TrySetCanceled(),
                    pendingRequest);

                var request = CreateRequest(message, correlationId, timeout);

                var produceTask = _producer.ProduceAsync(topic, request, timeoutTokenSource.Token);

                // The reply, the timeout or a disposal can all come before the acknowledgement.
                var completedTask = await Task.WhenAny(produceTask, pendingRequest.Task).ConfigureAwait(false);

                if (completedTask == produceTask)
                {
                    await produceTask.ConfigureAwait(false);

                    acknowledged = true;
                }
                else
                {
                    _ = produceTask.ContinueWith(
                        static task => _ = task.Exception,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                }

                return await pendingRequest.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(acknowledged
                    ? $"No reply for the request '{correlationId}' arrived on the topic '{_config.ReplyTopic}' within {timeout}."
                    : $"The request '{correlationId}' was not acknowledged by the topic '{topic}' within {timeout}.");
            }
            finally
            {
                // Completion, timeout, cancellation and failure all converge here. A missed removal is an unbounded leak.
                _pendingRequests.TryRemove(correlationId, out _);
            }
        }

        public async Task WaitForReadyAsync(CancellationToken cancellationToken = default)
        {
            CheckDisposed();

            var ready = _ready.Task;

            if (!ready.IsCompleted)
            {
                // Each caller waits on its own timer. The shared task is only ever completed by the
                // reply loop, so one caller giving up cannot affect the others.
                using var waitTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                var completedTask = await Task.WhenAny(ready, Task.Delay(_config.ReadyTimeout, waitTokenSource.Token))
                    .ConfigureAwait(false);

                waitTokenSource.Cancel();

                if (completedTask != ready)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    throw new InvalidOperationException(
                        $"The reply consumer could not pin its position on '{_config.ReplyTopic}' partition {_config.ReplyPartition} within {_config.ReadyTimeout}.",
                        _lastPinException);
                }
            }

            await ready.ConfigureAwait(false);
        }

        private string GetRequestTopic()
        {
            if (string.IsNullOrWhiteSpace(_config.RequestTopic))
            {
                throw new InvalidOperationException(
                    $"{nameof(_config.RequestTopic)} is not configured, so the topic has to be given on each call.");
            }

            return _config.RequestTopic;
        }

        /// <summary>
        /// The request travels on a copy, so the caller's message is never modified and can be sent again,
        /// even concurrently.
        /// </summary>
        private Message<TKey, TValue> CreateRequest(Message<TKey, TValue> message, string correlationId, TimeSpan timeout)
        {
            var headerNames = _config.HeaderNames;

            var headers = new Headers();

            if (message.Headers is not null)
            {
                foreach (var header in message.Headers)
                {
                    if (header.Key == headerNames.CorrelationId ||
                        header.Key == headerNames.ReplyTopic ||
                        header.Key == headerNames.ReplyPartition ||
                        header.Key == headerNames.ReplyExpiresAt)
                    {
                        continue;
                    }

                    headers.Add(header.Key, header.GetValueBytes());
                }
            }

            var expiresAt = DateTimeOffset.UtcNow.Add(timeout).ToUnixTimeMilliseconds();

            headers.Add(headerNames.CorrelationId, _encoding.GetBytes(correlationId));
            headers.Add(headerNames.ReplyTopic, _encoding.GetBytes(_config.ReplyTopic));
            headers.Add(headerNames.ReplyPartition, _encoding.GetBytes(_config.ReplyPartition.ToString(CultureInfo.InvariantCulture)));
            headers.Add(headerNames.ReplyExpiresAt, _encoding.GetBytes(expiresAt.ToString(CultureInfo.InvariantCulture)));

            var request = new Message<TKey, TValue>
            {
                Key = message.Key,
                Value = message.Value,
                Timestamp = message.Timestamp,
                Headers = headers
            };

            return request;
        }

        private void ConsumeReplies(CancellationToken cancellationToken)
        {
            try
            {
                if (!TryPinStartPosition(cancellationToken))
                {
                    return;
                }

                _ready.TrySetResult(true);

                while (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        var consumeResult = _replyConsumer.Consume(cancellationToken);

                        if (consumeResult?.Message is null)
                        {
                            continue;
                        }

                        CompletePendingRequest(consumeResult);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (ConsumeException ex)
                    {
                        FailPendingRequest(ex);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogReplyConsumptionFailure(ex, _config.ReplyTopic);

                        cancellationToken.WaitHandle.WaitOne(ConsumeErrorBackoff);
                    }
                }
            }
            finally
            {
                // Whoever is still waiting for readiness learns the client is gone.
                if (_ready.TrySetException(new ObjectDisposedException(_options.ClientType!.ExtractTypeName())))
                {
                    _ = _ready.Task.Exception;
                }

                // The consumer is released on the thread that uses it. Releasing it from Dispose()
                // while this loop sits inside a native poll is not safe.
                try
                {
                    _replyConsumer.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogReplyConsumerDisposalFailure(ex, _config.ReplyTopic);
                }
            }
        }

        /// <summary>
        /// Pins the start position explicitly rather than relying on auto.offset.reset resolving before the
        /// first reply lands. Nothing is ever committed on this topic, so yesterday's replies are of no
        /// interest. Assign is used rather than Seek: Seek requires fetching to have started already.
        /// It keeps trying until it succeeds or the client is disposed, because a topic that was just
        /// created has no leader for a moment and a broker may simply not be reachable yet.
        /// </summary>
        private bool TryPinStartPosition(CancellationToken cancellationToken)
        {
            var topicPartition = new TopicPartition(_config.ReplyTopic, new Partition(_config.ReplyPartition));

            var backoff = InitialPinBackoff;

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var watermarkOffsets = _replyConsumer.QueryWatermarkOffsets(topicPartition, WatermarkQueryTimeout);

                    _replyConsumer.Assign(new TopicPartitionOffset(topicPartition, watermarkOffsets.High));

                    _lastPinException = null;

                    return true;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
                catch (Exception ex)
                {
                    _lastPinException = ex;

                    _logger.LogReplyPositionPinFailure(ex, _config.ReplyTopic, _config.ReplyPartition, backoff);

                    if (cancellationToken.WaitHandle.WaitOne(backoff))
                    {
                        return false;
                    }

                    backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxPinBackoff.Ticks));
                }
            }

            return false;
        }

        private void CompletePendingRequest(ConsumeResult<byte[], TReply> consumeResult)
        {
            var headers = consumeResult.Message.Headers;

            if (headers is null || !headers.TryGetLastBytes(_config.HeaderNames.CorrelationId, out var rawCorrelationId))
            {
                _logger.LogReplyWithoutCorrelationId();
                return;
            }

            var correlationId = _encoding.GetString(rawCorrelationId);

            if (!_pendingRequests.TryRemove(correlationId, out var pendingRequest))
            {
                // Expected whenever instances share a reply partition, so this is Debug and never Error.
                _logger.LogUnknownCorrelationId(correlationId);
                return;
            }

            if (headers.TryGetLastBytes(_config.HeaderNames.ReplyError, out var rawReplyError))
            {
                pendingRequest.TrySetException(new KafkaReplyException(_encoding.GetString(rawReplyError)));
                return;
            }

            pendingRequest.TrySetResult(consumeResult.Message.Value);
        }

        /// <summary>
        /// A reply that could not be deserialized still names its request in the raw record. Failing that
        /// request now beats letting its caller wait out the timeout for an answer that did arrive.
        /// </summary>
        private void FailPendingRequest(ConsumeException consumeException)
        {
            var headers = consumeException.ConsumerRecord?.Message?.Headers;

            if (headers is null || !headers.TryGetLastBytes(_config.HeaderNames.CorrelationId, out var rawCorrelationId))
            {
                _logger.LogReplyConsumptionFailure(consumeException, _config.ReplyTopic);
                return;
            }

            var correlationId = _encoding.GetString(rawCorrelationId);

            if (!_pendingRequests.TryRemove(correlationId, out var pendingRequest))
            {
                // Somebody else's reply, possibly of another type altogether.
                _logger.LogUnknownCorrelationId(correlationId);
                return;
            }

            if (headers.TryGetLastBytes(_config.HeaderNames.ReplyError, out var rawReplyError))
            {
                pendingRequest.TrySetException(new KafkaReplyException(_encoding.GetString(rawReplyError)));
                return;
            }

            pendingRequest.TrySetException(consumeException);
        }

        private void CheckDisposed()
        {
            if (!_disposed)
            {
                return;
            }

            throw new ObjectDisposedException(_options.ClientType!.ExtractTypeName());
        }

        #region IDisposable Members

        private bool _disposed;

        private void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _stoppingTokenSource.Cancel();

                    // The loop releases the consumer itself, so it is given the chance to finish first.
                    var replyLoopStopped = false;

                    try
                    {
                        replyLoopStopped = _replyLoop.Wait(ShutdownTimeout);
                    }
                    catch (AggregateException)
                    {
                        replyLoopStopped = true;
                    }

                    foreach (var pendingRequest in _pendingRequests.Values)
                    {
                        pendingRequest.TrySetException(new ObjectDisposedException(_options.ClientType!.ExtractTypeName()));
                    }

                    _pendingRequests.Clear();

                    _producer?.Dispose();

                    // A loop that is still running keeps using the token, so its source is left to the
                    // garbage collector in that case.
                    if (replyLoopStopped)
                    {
                        _stoppingTokenSource.Dispose();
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
