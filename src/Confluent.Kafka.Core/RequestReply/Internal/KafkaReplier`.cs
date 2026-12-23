using Confluent.Kafka.Core.Conversion.Internal;
using Confluent.Kafka.Core.Encoding;
using Confluent.Kafka.Core.Internal;
using Confluent.Kafka.Core.Producer;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    using System.Text;

    internal sealed class KafkaReplier<TReply> : IKafkaReplier<TReply>
    {
        // Copied from the request, so the reply joins its trace even when no activity is current.
        private static readonly IReadOnlyCollection<string> PropagationFields = DistributedContextPropagator.CreateDefaultPropagator().Fields;

        private readonly Encoding _encoding;
        private readonly IKafkaReplierConfig _config;
        private readonly IKafkaProducer<byte[], TReply> _producer;
        private readonly KafkaReplierOptions<TReply> _options;

        public KafkaReplier(IKafkaReplierBuilder<TReply> builder)
            : this(
                  builder?.ToOptions<KafkaReplierOptions<TReply>>())
        { }

        public KafkaReplier(KafkaReplierOptions<TReply> options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            _encoding = EncodingFactory.Instance.CreateDefault();
            _config = options.ReplierConfig;
            _producer = options.Producer;
            _options = options;
        }

        public bool CanReply(Headers requestHeaders)
        {
            CheckDisposed();

            if (requestHeaders is null)
            {
                return false;
            }

            var canReply = requestHeaders.TryGetLastBytes(_config.HeaderNames.CorrelationId, out _) &&
                           TryGetReplyTopic(requestHeaders, out var replyTopic) &&
                           IsAllowed(replyTopic);

            return canReply;
        }

        public bool IsExpired(Headers requestHeaders)
        {
            CheckDisposed();

            if (requestHeaders is null || _config.RequestExpiryTolerance is null)
            {
                return false;
            }

            var requestExpiryTolerance = _config.RequestExpiryTolerance.Value;

            if (!TryGetHeader(requestHeaders, _config.HeaderNames.ReplyExpiresAt, out var rawExpiresAt) ||
                !long.TryParse(rawExpiresAt, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiresAt) ||
                expiresAt < 0)
            {
                return false;
            }

            var elapsedSinceExpiry = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - expiresAt;

            var isExpired = elapsedSinceExpiry > requestExpiryTolerance.TotalMilliseconds;

            return isExpired;
        }

        public Task ReplyAsync(Headers requestHeaders, TReply reply, CancellationToken cancellationToken = default)
            => ReplyInternalAsync(requestHeaders, reply, errorMessage: null, cancellationToken);

        public Task ReplyErrorAsync(Headers requestHeaders, Exception exception, CancellationToken cancellationToken = default)
        {
            if (exception is null)
            {
                throw new ArgumentNullException(nameof(exception));
            }

            var errorMessage = _config.ErrorFormatter is not null
                ? _config.ErrorFormatter.Invoke(exception)
                : FormatError(exception);

            // The header is what tells the caller the request failed, so it is never left empty.
            if (string.IsNullOrWhiteSpace(errorMessage))
            {
                errorMessage = exception.GetType().ExtractTypeName();
            }

            if (errorMessage.Length > _config.MaxErrorLength)
            {
                errorMessage = errorMessage.Substring(0, _config.MaxErrorLength);
            }

            return ReplyErrorInternalAsync(requestHeaders, errorMessage, cancellationToken);
        }

        private async Task ReplyErrorInternalAsync(Headers requestHeaders, string errorMessage, CancellationToken cancellationToken)
        {
            using var timeoutTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            timeoutTokenSource.CancelAfter(_config.ErrorReplyTimeout);

            await ReplyInternalAsync(requestHeaders, default, errorMessage, timeoutTokenSource.Token).ConfigureAwait(false);
        }

        private async Task ReplyInternalAsync(
            Headers requestHeaders,
            TReply reply,
            string errorMessage,
            CancellationToken cancellationToken)
        {
            CheckDisposed();

            if (requestHeaders is null)
            {
                throw new ArgumentNullException(nameof(requestHeaders));
            }

            var headerNames = _config.HeaderNames;

            if (!requestHeaders.TryGetLastBytes(headerNames.CorrelationId, out var correlationId))
            {
                throw new InvalidOperationException(
                    $"Request does not carry the '{headerNames.CorrelationId}' header and cannot be replied to.");
            }

            if (!TryGetReplyTopic(requestHeaders, out var replyTopic))
            {
                throw new InvalidOperationException(
                    $"Request does not carry the '{headerNames.ReplyTopic}' header and cannot be replied to.");
            }

            if (!IsAllowed(replyTopic))
            {
                throw new InvalidOperationException(
                    $"Request names the reply topic '{replyTopic}', which this replier does not accept.");
            }

            // The correlation id is opaque to the responder and goes back byte for byte.
            var replyHeaders = new Headers
            {
                { headerNames.CorrelationId, correlationId }
            };

            foreach (var propagationField in PropagationFields)
            {
                if (requestHeaders.TryGetLastBytes(propagationField, out var propagationValue))
                {
                    replyHeaders.Add(propagationField, propagationValue);
                }
            }

            if (errorMessage is not null)
            {
                replyHeaders.Add(headerNames.ReplyError, _encoding.GetBytes(errorMessage));
            }

            var message = new Message<byte[], TReply>
            {
                Key = null,
                Value = reply,
                Headers = replyHeaders
            };

            // The requester advertises the partition it is assigned to.
            // Honouring it is what lets the client avoid a consumer group entirely.
            if (TryGetHeader(requestHeaders, headerNames.ReplyPartition, out var rawReplyPartition) &&
                int.TryParse(rawReplyPartition, NumberStyles.Integer, CultureInfo.InvariantCulture, out var replyPartition) &&
                replyPartition >= 0)
            {
                await _producer.ProduceAsync(replyTopic, new Partition(replyPartition), message, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await _producer.ProduceAsync(replyTopic, message, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        private static string FormatError(Exception exception)
        {
            var errorMessage = $"{exception.GetType().ExtractTypeName()}: {exception.Message}";

            return errorMessage;
        }

        private bool IsAllowed(string replyTopic)
        {
            var isAllowed = _config.ReplyTopicFilter is null || _config.ReplyTopicFilter.Invoke(replyTopic);

            return isAllowed;
        }

        private bool TryGetReplyTopic(Headers requestHeaders, out string replyTopic)
        {
            var hasReplyTopic = TryGetHeader(requestHeaders, _config.HeaderNames.ReplyTopic, out replyTopic) &&
                                !string.IsNullOrWhiteSpace(replyTopic);

            return hasReplyTopic;
        }

        private bool TryGetHeader(Headers headers, string key, out string value)
        {
            if (headers.TryGetLastBytes(key, out var bytes) && bytes is not null)
            {
                value = _encoding.GetString(bytes);
                return true;
            }

            value = null;
            return false;
        }

        private void CheckDisposed()
        {
            if (!_disposed)
            {
                return;
            }

            throw new ObjectDisposedException(_options.ReplierType!.ExtractTypeName());
        }

        #region IDisposable Members

        private bool _disposed;

        private void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _producer?.Dispose();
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
