using Confluent.Kafka.Core.Threading.Internal;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.Hosting.Internal
{
    internal sealed class BackgroundWorkItem<TKey, TValue>
    {
        private Exception _exception;

        public bool IsHandled { get; private set; }
        public bool IsCancelledByStop { get; private set; }

        /// <summary>
        /// Set when the faulted message was produced to the retry topic or the dead letter topic.
        /// </summary>
        public bool IsForwarded { get; private set; }

        /// <summary>
        /// Set when an earlier message of the same partition is left to be delivered again, which
        /// brings this one back as well.
        /// </summary>
        public bool IsSuperseded { get; private set; }
        public object MessageId { get; private set; }
        public TaskActivity TaskActivity { get; private set; }
        public ConsumeResult<TKey, TValue> ConsumeResult { get; private set; }

        /// <summary>
        /// Taken at dispatch, so messaging.process.duration covers the whole processing lifecycle rather
        /// than the activity, which is absent when nothing listens and when sampling drops the span.
        /// </summary>
        public long StartTimestamp { get; } = Stopwatch.GetTimestamp();

        public int Id => TaskActivity.ExecutingTask!.Id;
        public bool IsCompleted => TaskActivity.ExecutingTask!.IsCompleted;
        public bool IsCanceled => TaskActivity.ExecutingTask!.IsCanceled;
        public bool IsFaulted => TaskActivity.ExecutingTask!.IsFaulted;
        public AggregateException Exception => TaskActivity.ExecutingTask!.Exception;

        public BackgroundWorkItem(object messageId, TaskActivity taskActivity, ConsumeResult<TKey, TValue> consumeResult)
        {
            MessageId = messageId;
            TaskActivity = taskActivity ?? throw new ArgumentNullException(nameof(taskActivity));
            ConsumeResult = consumeResult ?? throw new ArgumentNullException(nameof(consumeResult));
        }

        public async Task<Exception> GetExceptionAsync()
        {
            if (!TaskActivity.ExecutingTask!.IsFaulted && !TaskActivity.ExecutingTask!.IsCanceled)
            {
                return null;
            }

            if (_exception is null)
            {
                try
                {
                    await TaskActivity.ExecutingTask!.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    _exception = exception;
                }
            }

            return _exception ?? TaskActivity.ExecutingTask!.Exception;
        }

        public void SetHandled()
        {
            IsHandled = true;
        }

        public void SetCancelledByStop()
        {
            IsCancelledByStop = true;
        }

        public void SetForwarded()
        {
            IsForwarded = true;
        }

        public void SetSuperseded()
        {
            IsSuperseded = true;
        }
    }
}
