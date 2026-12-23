using Confluent.Kafka.Core.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    /// <summary>
    /// Runs the user's reply handler and produces its return value. Sits in the processing pipeline, so
    /// it only ever replies on the success path. A failure never reaches the reply here, and the worker
    /// sends the error reply instead once the blocking retries are exhausted.
    /// </summary>
    internal sealed class KafkaReplyConsumeResultHandler<TKey, TValue, TReply> : IConsumeResultHandler<TKey, TValue>
    {
        private readonly ILogger _logger;
        private readonly IKafkaReplyHandler<TKey, TValue, TReply> _replyHandler;
        private readonly IKafkaReplier<TReply> _replier;
        private readonly Func<TValue, object> _messageIdHandler;

        public KafkaReplyConsumeResultHandler(
            IKafkaReplyHandler<TKey, TValue, TReply> replyHandler,
            IKafkaReplier<TReply> replier,
            ILogger logger = null,
            Func<TValue, object> messageIdHandler = null)
        {
            _replyHandler = replyHandler ?? throw new ArgumentNullException(nameof(replyHandler));
            _replier = replier ?? throw new ArgumentNullException(nameof(replier));
            _logger = logger ?? NullLogger.Instance;
            _messageIdHandler = messageIdHandler;
        }

        public async Task HandleAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken)
        {
            if (consumeResult is null)
            {
                throw new ArgumentNullException(nameof(consumeResult));
            }

            var requestHeaders = consumeResult.Message?.Headers;

            // The requester gave up on this one, typically because it sat in a backlog. Running it now
            // would spend the work, and repeat its side effects, for an answer nobody is waiting for.
            if (_replier.IsExpired(requestHeaders))
            {
                _logger.LogExpiredRequestSkipped(GetMessageId(consumeResult));

                return;
            }

            var reply = await _replyHandler.HandleAsync(consumeResult, cancellationToken).ConfigureAwait(false);

            // A request that never asked for a reply is an ordinary message,
            // and answering it would produce to a topic nobody named.
            if (!_replier.CanReply(requestHeaders))
            {
                return;
            }

            try
            {
                await _replier.ReplyAsync(requestHeaders, reply, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // The request itself was processed. Failing it here would run the handler again on a
                // retry and send a handled message down the failure path. The caller times out instead.
                _logger.LogReplyProductionFailure(ex, GetMessageId(consumeResult));
            }
        }

        private object GetMessageId(ConsumeResult<TKey, TValue> consumeResult)
        {
            var message = consumeResult.Message;

            var messageId = message is null || _messageIdHandler is null
                ? null
                : _messageIdHandler.Invoke(message.Value);

            return messageId;
        }
    }
}
