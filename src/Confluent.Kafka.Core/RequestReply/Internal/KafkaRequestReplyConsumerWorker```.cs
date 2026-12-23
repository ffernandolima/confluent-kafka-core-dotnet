using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Internal;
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
        // A reply nobody can receive must not hold the worker's loop for long.
        private static readonly TimeSpan ErrorReplyTimeout = TimeSpan.FromSeconds(5);

        private readonly IKafkaReplier<TReply> _replier;

        public KafkaRequestReplyConsumerWorker(
            IKafkaConsumerWorkerOptions<TKey, TValue> options,
            IKafkaReplier<TReply> replier)
            : base(options)
        {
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

                using var errorReplyTokenSource = new CancellationTokenSource(ErrorReplyTimeout);

                await _replier.ReplyErrorAsync(requestHeaders, exception, errorReplyTokenSource.Token).ConfigureAwait(false);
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
