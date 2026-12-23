using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Internal;
using Confluent.Kafka.Core.Models.Internal;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    /// <summary>
    /// A consumer worker that answers requests. Follows the same shape as KafkaRetryConsumerWorker:
    /// a subclass carrying its own extra producer, so nothing is added to IKafkaConsumerWorkerOptions.
    ///
    /// Success replies are sent from the processing pipeline by KafkaReplyConsumeResultHandler.
    /// Only the failure reply lives here, because whether processing has finally failed is knowable
    /// at this point and nowhere inside the pipeline.
    /// </summary>
    internal sealed class KafkaRequestReplyConsumerWorker<TKey, TValue, TReply> : KafkaConsumerWorker<TKey, TValue>
    {
        private readonly IKafkaConsumerWorkerOptions<TKey, TValue> _options;
        private readonly IKafkaReplier<TReply> _replier;

        public KafkaRequestReplyConsumerWorker(
            IKafkaConsumerWorkerOptions<TKey, TValue> options,
            IKafkaReplier<TReply> replier)
            : base(options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _replier = replier ?? throw new ArgumentNullException(nameof(replier));
        }

        /// <summary>
        /// A plain worker hands control back at its first pause between polls. This one is built to run
        /// without pauses, so its loop is started on another thread: a caller awaiting this method,
        /// such as a hosted service that is starting, must not be held by it.
        /// </summary>
        public override Task ExecuteAsync(CancellationToken stoppingToken)
            => Task.Run(() => ExecuteLoopAsync(stoppingToken), CancellationToken.None);

        private Task ExecuteLoopAsync(CancellationToken stoppingToken)
            => base.ExecuteAsync(stoppingToken);

        protected override async Task HandleFaultedWorkItem(BackgroundWorkItem<TKey, TValue> workItem)
        {
            try
            {
                // The caller is told first. Dead letter routing and the error handler can take their
                // time without keeping it waiting.
                await ReplyWithErrorAsync(workItem).ConfigureAwait(false);
            }
            finally
            {
                await base.HandleFaultedWorkItem(workItem).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// The answer of the first delivery is not kept, so the caller of a duplicate is told that it
        /// will get none, rather than left to wait out its timeout.
        /// </summary>
        protected override async Task HandleDuplicateConsumeResultAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken)
        {
            try
            {
                var requestHeaders = consumeResult.Message!.Headers;

                if (!_replier.CanReply(requestHeaders) || _replier.IsExpired(requestHeaders))
                {
                    return;
                }

                await _replier.ReplyErrorAsync(requestHeaders, new KafkaDuplicateRequestException(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var messageId = consumeResult.Message!.GetId(_options.Consumer!.Options!.MessageIdHandler);

                Logger.LogReplyProductionFailure(ex, messageId);
            }
        }

        private async Task ReplyWithErrorAsync(BackgroundWorkItem<TKey, TValue> workItem)
        {
            try
            {
                var requestHeaders = workItem?.ConsumeResult?.Message?.Headers;

                if (!_replier.CanReply(requestHeaders))
                {
                    return;
                }

                var exception = await workItem.GetExceptionAsync().ConfigureAwait(false);

                if (exception is null)
                {
                    return;
                }

                await _replier.ReplyErrorAsync(requestHeaders, exception).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A failed error reply must not mask the original failure, which the base still has to handle.
                Logger.LogReplyProductionFailure(ex, workItem?.MessageId);
            }
        }

        #region IDisposable Members

        private bool _disposed;

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _replier?.Dispose();
                }

                _disposed = true;

                base.Dispose(disposing);
            }
        }

        #endregion IDisposable Members
    }
}
