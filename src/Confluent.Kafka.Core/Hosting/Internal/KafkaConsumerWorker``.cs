using Confluent.Kafka.Core.Consumer.Internal;
using Confluent.Kafka.Core.Conversion.Internal;
using Confluent.Kafka.Core.Diagnostics.Internal;
using Confluent.Kafka.Core.Idempotency;
using Confluent.Kafka.Core.Internal;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Models.Internal;
using Confluent.Kafka.Core.Producer.Internal;
using Confluent.Kafka.Core.Retry.Internal;
using Confluent.Kafka.Core.Threading.Internal;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Confluent.Kafka.Core.Hosting.Internal
{
    internal class KafkaConsumerWorker<TKey, TValue> : IKafkaConsumerWorker<TKey, TValue>
    {
        private static readonly TimeSpan NonBlockingPollTimeout = TimeSpan.Zero;

        private readonly IKafkaConsumerWorkerOptions<TKey, TValue> _options;

        private bool _fetchingPaused;
        private bool _redeliveryPending;
        private CancellationToken _stoppingToken;

        protected internal ILogger Logger { get; }
        protected internal string ServiceName { get; }
        protected internal AsyncLock AsyncLock { get; }
        protected internal ConcurrentBag<Exception> Exceptions { get; }
        protected internal ConcurrentQueue<BackgroundWorkItem<TKey, TValue>> WorkItems { get; }

        public KafkaConsumerWorker(IKafkaConsumerWorkerBuilder<TKey, TValue> builder)
            : this(
                  builder?.ToOptions<IKafkaConsumerWorkerOptions<TKey, TValue>>())
        { }

        public KafkaConsumerWorker(IKafkaConsumerWorkerOptions<TKey, TValue> options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            Logger = options.LoggerFactory.CreateLogger(options.WorkerConfig!.EnableLogging, options.WorkerType);
            ServiceName = options.WorkerType!.ExtractTypeName();
            AsyncLock = AsyncLockFactory.Instance.CreateAsyncLock(options.ToLockOptions());
            Exceptions = [];
            WorkItems = [];
            _options = options;

            if (options.WorkerConfig!.EnableRetryTopic)
            {
                var unresolvedExceptionTypeFilters = options.WorkerConfig!.RetryTopicSpecification!.UnresolvedExceptionTypeFilters;

                if (unresolvedExceptionTypeFilters.Count > 0)
                {
                    Logger.LogRetryTopicExceptionTypeFiltersUnresolved(string.Join(", ", unresolvedExceptionTypeFilters));
                }
            }
        }

        public virtual async Task StartAsync(CancellationToken cancellationToken)
        {
            CheckDisposed();

            Logger.LogWorkerStarting(ServiceName);

            if (_options.ConsumerLifecycleWorker is not null)
            {
                await _options.ConsumerLifecycleWorker.StartAsync(_options, cancellationToken).ConfigureAwait(false);
            }

            if (_options.IdempotencyHandler is not null)
            {
                await _options.IdempotencyHandler.StartAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public virtual async Task StopAsync(CancellationToken cancellationToken)
        {
            CheckDisposed();

            Logger.LogWorkerStopping(ServiceName);

            if (_options.ConsumerLifecycleWorker is not null)
            {
                await _options.ConsumerLifecycleWorker.StopAsync(_options, cancellationToken).ConfigureAwait(false);
            }
        }

        public virtual async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Logger.LogWorkerExecuting(ServiceName);

            _stoppingToken = stoppingToken;

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    ExecutionResult executionResult;

                    try
                    {
                        await HandleCompletedWorkItemsAsync().ConfigureAwait(false);

                        executionResult = ExecuteInternal(stoppingToken);

                        HandleConsumptionExceptions();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWorkerExecutionFailure(ex, ServiceName);

                        executionResult = ExecutionResult.UnhandledException;
                    }

                    var delay = GetDelay(executionResult);

                    Logger.LogDelayingUntil(DateTime.UtcNow.Add(delay));

                    try
                    {
                        await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            finally
            {
                var delay = _options.WorkerConfig!.PendingProcessingDelay;

                while (!WorkItems.IsEmpty || !Exceptions.IsEmpty)
                {
                    try
                    {
                        await HandleCompletedWorkItemsAsync().ConfigureAwait(false);

                        if (!WorkItems.IsEmpty)
                        {
                            PollWithoutFetching(stoppingToken);
                        }

                        HandleConsumptionExceptions();
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWorkerExecutionFailure(ex, ServiceName);
                    }

                    Logger.LogDelayingUntil(DateTime.UtcNow.Add(delay));

                    await Task.Delay(delay, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        protected virtual ExecutionResult ExecuteInternal(CancellationToken cancellationToken)
        {
            if (_redeliveryPending)
            {
                _redeliveryPending = false;

                return ExecutionResult.FaultedMessageRedelivery;
            }

            if (AsyncLock.CurrentCount <= 0)
            {
                Logger.LogNoAvailableSlots();

                PollWithoutFetching(cancellationToken);

                return ExecutionResult.NoAvailableSlots;
            }

            ResumeFetching();

            IEnumerable<ConsumeResult<TKey, TValue>> consumeResults;

            try
            {
                consumeResults = _options.Consumer!.ConsumeBatch(AsyncLock.CurrentCount);
            }
            catch (ArgumentException aex) when (aex.ParamName == "batchSize")
            {
                Exceptions.Add(aex);

                return ExecutionResult.NoAvailableSlots;
            }
            catch (Exception ex)
            {
                Exceptions.Add(ex);

                return ExecutionResult.UnhandledException;
            }

            if (consumeResults is null || !consumeResults.Any())
            {
                Logger.LogNoAvailableMessages();

                return ExecutionResult.NoAvailableMessages;
            }

            // End-of-partition results have a null Message. Since Confluent.Kafka 2.15.0, passing one
            // to Commit or StoreOffset throws an InvalidOperationException.
            foreach (var consumeResult in consumeResults.Where(consumeResult => consumeResult!.Message is not null))
            {
                DispatchWorkItem(consumeResult, cancellationToken);
            }

            return ExecutionResult.Dispatched;
        }

        /// <summary>
        /// A consumer that is not polled for max.poll.interval.ms is removed from its group, and the
        /// offsets of the messages still being processed can no longer be committed. While no message
        /// can be taken, the partitions are paused and the consumer is polled all the same.
        /// </summary>
        protected virtual void PollWithoutFetching(CancellationToken cancellationToken)
        {
            try
            {
                // Paused on every call: a partition assigned by a rebalance during an earlier poll is not paused yet.
                var assignment = _options.Consumer!.Assignment;

                if (assignment is not null && assignment.Count > 0)
                {
                    _options.Consumer!.Pause(assignment);

                    if (!_fetchingPaused)
                    {
                        Logger.LogFetchingPaused();
                    }

                    _fetchingPaused = true;
                }

                var consumeResult = _options.Consumer!.Consume(NonBlockingPollTimeout);

                // Only a partition assigned during this poll can deliver. Its message waits for a slot like any other.
                if (consumeResult?.Message is not null)
                {
                    DispatchWorkItem(consumeResult, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                Exceptions.Add(ex);
            }
        }

        protected virtual void ResumeFetching()
        {
            if (!_fetchingPaused)
            {
                return;
            }

            try
            {
                var assignment = _options.Consumer!.Assignment;

                if (assignment is not null && assignment.Count > 0)
                {
                    _options.Consumer!.Resume(assignment);
                }

                _fetchingPaused = false;

                Logger.LogFetchingResumed();
            }
            catch (Exception ex)
            {
                // Left as paused, so the next iteration tries again.
                Exceptions.Add(ex);
            }
        }

        protected virtual async Task HandleCompletedWorkItemsAsync()
        {
            if (WorkItems.IsEmpty)
            {
                return;
            }

            try
            {
                while (WorkItems.TryPeek(out BackgroundWorkItem<TKey, TValue> workItem))
                {
                    if (!workItem.IsCompleted || !WorkItems.TryDequeue(out workItem))
                    {
                        break;
                    }

                    if (workItem.IsSuperseded)
                    {
                        if (!workItem.IsHandled)
                        {
                            await HandleSupersededWorkItemAsync(workItem).ConfigureAwait(false);
                        }
                    }
                    else if (!workItem.IsFaulted && !workItem.IsCanceled)
                    {
                        Commit(workItem);

                        StoreOffset(workItem);

                        if (!workItem.IsHandled)
                        {
                            HandleCompletedWorkItem(workItem);
                        }
                    }
                    else if (await IsCancelledByStopAsync(workItem).ConfigureAwait(false))
                    {
                        SupersedeFollowingWorkItems(workItem);

                        if (!workItem.IsHandled)
                        {
                            HandleUnprocessedWorkItem(workItem);
                        }
                    }
                    else
                    {
                        if (_options.WorkerConfig!.CommitFaultedMessages)
                        {
                            Commit(workItem);

                            StoreOffset(workItem);
                        }

                        try
                        {
                            if (!workItem.IsHandled)
                            {
                                await HandleFaultedWorkItem(workItem).ConfigureAwait(false);
                            }
                        }
                        finally
                        {
                            if (_options.WorkerConfig!.RedeliverFaultedMessages && !workItem.IsForwarded)
                            {
                                RedeliverWorkItem(workItem);
                            }
                        }
                    }
                }

                var enumerator = WorkItems.GetEnumerator();

                while (enumerator.MoveNext())
                {
                    var workItem = enumerator.Current;

                    if (!workItem.IsCompleted || workItem.IsHandled)
                    {
                        continue;
                    }

                    if (workItem.IsSuperseded)
                    {
                        await HandleSupersededWorkItemAsync(workItem).ConfigureAwait(false);
                    }
                    else if (!workItem.IsFaulted && !workItem.IsCanceled)
                    {
                        HandleCompletedWorkItem(workItem);
                    }
                    else if (await IsCancelledByStopAsync(workItem).ConfigureAwait(false))
                    {
                        SupersedeFollowingWorkItems(workItem);

                        HandleUnprocessedWorkItem(workItem);
                    }
                    else
                    {
                        await HandleFaultedWorkItem(workItem).ConfigureAwait(false);
                    }
                }

                void Commit(BackgroundWorkItem<TKey, TValue> workItem)
                {
                    try
                    {
                        _options.Consumer!.Commit(workItem.ConsumeResult);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogMessageCommitFailure(ex, workItem.MessageId);
                    }
                }

                void StoreOffset(BackgroundWorkItem<TKey, TValue> workItem)
                {
                    try
                    {
                        if (!_options.Consumer!.Options!.ConsumerConfig!.EnableAutoOffsetStore.GetValueOrDefault(defaultValue: true))
                        {
                            _options.Consumer!.StoreOffset(workItem.ConsumeResult);
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.LogMessageOffsetStorageFailure(ex, workItem.MessageId);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.LogCompletionHandlingFailure(ex);
            }
        }

        protected virtual void HandleConsumptionExceptions()
        {
            if (Exceptions.IsEmpty)
            {
                return;
            }

            try
            {
                while (Exceptions.TryTake(out Exception exception))
                {
                    Logger.LogMessageConsumptionFailure(exception);
                }
            }
            catch (Exception ex)
            {
                Logger.LogExceptionHandlingFailure(ex);
            }
        }

        protected virtual void DispatchWorkItem(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken)
        {
            TaskActivity taskActivity = null;

            var messageId = consumeResult.Message!.GetId(_options.Consumer!.Options!.MessageIdHandler);

            var headers = consumeResult.Message!.Headers?.ToDictionary();

            try
            {
                taskActivity = TaskActivity.Run(async setTraceActivity =>
                {
                    var stopwatch = Stopwatch.StartNew();

                    var activity = StartActivity(consumeResult.Topic, headers);

                    // Handed over before anything can throw, so a failed message keeps its activity.
                    setTraceActivity.Invoke(activity);

                    var lockContext = new AsyncLockContext { [ConsumeResultConstants.ConsumeResult] = consumeResult };

                    using var releaser = await AsyncLock.LockAsync(lockContext, cancellationToken).ConfigureAwait(false);

                    try
                    {
                        await BeforeProcessingAsync(consumeResult, cancellationToken).ConfigureAwait(false);

                        Logger.LogCurrentThreadBlocked(messageId, stopwatch.Elapsed);

                        var idempotencyRecorded = false;

                        if (_options.WorkerConfig!.EnableIdempotency)
                        {
                            Logger.LogIdempotencyEnabled(messageId);

                            if (ShouldBypassIdempotency(consumeResult))
                            {
                                Logger.LogIdempotencyBypassed(messageId);
                            }
                            else if (!await _options.IdempotencyHandler!.TryHandleAsync(consumeResult.Message!.Value, cancellationToken)
                                .ConfigureAwait(false))
                            {
                                Logger.LogMessageAlreadyProcessed(messageId);

                                await HandleDuplicateConsumeResultAsync(consumeResult, cancellationToken).ConfigureAwait(false);

                                return;
                            }
                            else
                            {
                                idempotencyRecorded = true;
                            }
                        }
                        else
                        {
                            Logger.LogIdempotencyDisabled(messageId);

                            if (!ShouldHandleFetchedConsumeResult(consumeResult))
                            {
                                Logger.LogMessageProcessingSkip(messageId);

                                return;
                            }
                        }

                        try
                        {
                            if (_options.WorkerConfig!.EnableRetryOnFailure)
                            {
                                Logger.LogRetryStrategyEnabled(messageId);

                                await _options.RetryHandler!.HandleAsync(
                                    executeAction: async cancellationToken =>
                                        await HandleFetchedConsumeResultAsync(consumeResult, cancellationToken).ConfigureAwait(false),
                                    cancellationToken: cancellationToken,
                                    onRetryAction: (exception, _, retryAttempt) =>
                                        Logger.LogMessageProcessingRetryFailure(exception, messageId, retryAttempt))
                                .ConfigureAwait(false);
                            }
                            else
                            {
                                Logger.LogRetryStrategyDisabled(messageId);

                                await HandleFetchedConsumeResultAsync(consumeResult, cancellationToken).ConfigureAwait(false);
                            }
                        }
                        catch when (idempotencyRecorded)
                        {
                            // The message was recorded before it was processed. Left recorded, it would be
                            // skipped as already processed when it is delivered again.
                            await ReleaseIdempotencyAsync(consumeResult, messageId).ConfigureAwait(false);

                            throw;
                        }
                    }
                    finally
                    {
                        await AfterProcessingAsync(consumeResult, cancellationToken).ConfigureAwait(false);
                    }

                    return;

                    async Task HandleFetchedConsumeResultAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken)
                    {
                        foreach (var consumeResultHandler in _options.ConsumeResultHandlers)
                        {
                            await consumeResultHandler.HandleAsync(consumeResult, cancellationToken).ConfigureAwait(false);
                        }
                    }
                });
            }
            finally
            {
                if (taskActivity is not null)
                {
                    Logger.LogWorkItemDispatched(
                        messageId,
                        consumeResult.Topic,
                        consumeResult.Partition,
                        consumeResult.Offset,
                        consumeResult.Message!.Value,
                        headers);

                    var workItem = new BackgroundWorkItem<TKey, TValue>(messageId, taskActivity, consumeResult);

                    WorkItems.Enqueue(workItem);
                }
            }
        }

        protected virtual Task BeforeProcessingAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken) => Task.CompletedTask;

        protected virtual Task AfterProcessingAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken) => Task.CompletedTask;

        protected virtual Task HandleDuplicateConsumeResultAsync(ConsumeResult<TKey, TValue> consumeResult, CancellationToken cancellationToken) => Task.CompletedTask;

        private async Task ReleaseIdempotencyAsync(ConsumeResult<TKey, TValue> consumeResult, object messageId)
        {
            if (_options.IdempotencyHandler is not IReleasableIdempotencyHandler<TKey, TValue> releasableIdempotencyHandler)
            {
                return;
            }

            try
            {
                // Not the processing token: a message cancelled by a stopping worker still has to be released.
                await releasableIdempotencyHandler.ReleaseAsync(consumeResult.Message!.Value, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.LogIdempotencyReleaseFailure(ex, messageId);
            }
        }

        protected virtual void HandleCompletedWorkItem(BackgroundWorkItem<TKey, TValue> workItem)
        {
            var messageId = workItem.MessageId;

            var consumeResult = workItem.ConsumeResult;

            var activity = workItem.TaskActivity!.TraceActivity;

            try
            {
                Logger.LogMessageProcessingSuccess(messageId);

                _options.DiagnosticsManager!.Enrich(activity, consumeResult, _options);

                RecordProcessingMetrics(workItem);
            }
            finally
            {
                activity?.SetStatus(ActivityStatusCode.Ok);
                activity?.Dispose();

                workItem.SetHandled();
            }
        }

        protected virtual async Task HandleFaultedWorkItem(BackgroundWorkItem<TKey, TValue> workItem)
        {
            var messageId = workItem.MessageId;

            var consumeResult = workItem.ConsumeResult;

            var activity = workItem.TaskActivity!.TraceActivity;

            var exception = await workItem.GetExceptionAsync().ConfigureAwait(false);

            try
            {
                Logger.LogMessageProcessingFailure(exception, messageId);

                _options.DiagnosticsManager!.Enrich(activity, exception, consumeResult, _options);

                RecordProcessingMetrics(workItem, exception);

                var forwarded = false;

                if (_options.WorkerConfig!.EnableRetryTopic && ShouldProduceRetryMessage(exception, messageId))
                {
                    forwarded = await ProduceRetryMessageAsync(consumeResult, messageId, exception).ConfigureAwait(false);
                }
                else if (_options.WorkerConfig!.EnableDeadLetterTopic)
                {
                    forwarded = await ProduceDeadLetterMessageAsync(consumeResult, messageId, exception).ConfigureAwait(false);
                }

                if (forwarded)
                {
                    workItem.SetForwarded();
                }
            }
            finally
            {
                activity?.SetStatus(ActivityStatusCode.Error);
                activity?.Dispose();

                workItem.SetHandled();

                if (_options.ConsumeResultErrorHandler is not null)
                {
                    try
                    {
                        await _options.ConsumeResultErrorHandler.HandleAsync(consumeResult, exception).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogErrorHandlerFailure(ex, messageId);
                    }
                }
            }
        }

        /// <summary>
        /// Processing that the stopping worker cancelled did not fail: the message was not processed.
        /// It is left uncommitted, so it is delivered again when a worker starts.
        /// </summary>
        protected virtual void HandleUnprocessedWorkItem(BackgroundWorkItem<TKey, TValue> workItem)
        {
            try
            {
                Logger.LogMessageProcessingCancelledByStop(workItem.MessageId);
            }
            finally
            {
                workItem.TaskActivity!.TraceActivity?.Dispose();

                workItem.SetHandled();
            }
        }

        /// <summary>
        /// The message is delivered again, so what this delivery ended with decides nothing: it is
        /// neither committed nor sent to the retry topic, the dead letter topic or the error handler.
        /// </summary>
        protected virtual async Task HandleSupersededWorkItemAsync(BackgroundWorkItem<TKey, TValue> workItem)
        {
            var activity = workItem.TaskActivity!.TraceActivity;

            var exception = await workItem.GetExceptionAsync().ConfigureAwait(false);

            try
            {
                Logger.LogMessageProcessingSuperseded(workItem.MessageId);

                if (exception is null)
                {
                    _options.DiagnosticsManager!.Enrich(activity, workItem.ConsumeResult, _options);
                }
                else
                {
                    _options.DiagnosticsManager!.Enrich(activity, exception, workItem.ConsumeResult, _options);
                }

                RecordProcessingMetrics(workItem, exception);
            }
            finally
            {
                activity?.SetStatus(exception is null ? ActivityStatusCode.Ok : ActivityStatusCode.Error);
                activity?.Dispose();

                workItem.SetHandled();
            }
        }

        private async Task<bool> IsCancelledByStopAsync(BackgroundWorkItem<TKey, TValue> workItem)
        {
            if (workItem.IsCancelledByStop)
            {
                return true;
            }

            // Handled as a failure before the stop was requested. That decision stands.
            if (workItem.IsHandled || !_stoppingToken.IsCancellationRequested)
            {
                return false;
            }

            var exception = await workItem.GetExceptionAsync().ConfigureAwait(false);

            if (workItem.IsCanceled || exception is OperationCanceledException)
            {
                workItem.SetCancelledByStop();
            }

            return workItem.IsCancelledByStop;
        }

        /// <summary>
        /// Puts the partition back on the faulted message, so the next fetch returns it again. The
        /// messages of the partition that were dispatched after it come back with it.
        /// </summary>
        private void RedeliverWorkItem(BackgroundWorkItem<TKey, TValue> workItem)
        {
            // A stopping worker fetches nothing more. Leaving the message uncommitted is what brings it back.
            if (!_stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _options.Consumer!.Seek(workItem.ConsumeResult.TopicPartitionOffset);
                }
                catch (Exception ex)
                {
                    // Typically the partition is no longer assigned to this consumer. Its new owner
                    // reads from the committed offset, which is not past this message.
                    Logger.LogMessageRedeliveryFailure(ex, workItem.MessageId);

                    return;
                }

                _redeliveryPending = true;
            }

            SupersedeFollowingWorkItems(workItem);

            Logger.LogMessageRedelivery(workItem.MessageId);
        }

        // A later message of the same partition must not be committed, or its offset would cover this one.
        private void SupersedeFollowingWorkItems(BackgroundWorkItem<TKey, TValue> workItem)
        {
            foreach (var followingWorkItem in WorkItems)
            {
                if (!ReferenceEquals(followingWorkItem, workItem) &&
                    followingWorkItem.ConsumeResult.TopicPartition == workItem.ConsumeResult.TopicPartition)
                {
                    followingWorkItem.SetSuperseded();
                }
            }
        }

        protected virtual bool ShouldProduceRetryMessage(Exception exception, object messageId)
        {
            var shouldProduce = _options.WorkerConfig!.RetryTopicSpecification!.IsSatisfiedBy(exception);

            if (!shouldProduce)
            {
                Logger.LogMessageProcessingNotRetriable(messageId);
            }

            return shouldProduce;
        }

        protected virtual async Task<bool> ProduceRetryMessageAsync(ConsumeResult<TKey, TValue> consumeResult, object messageId, Exception exception = null)
        {
            var headers = consumeResult.Message!.Headers?.ToDictionary();

            headers?.AddOrUpdate(KafkaRetryConstants.RetryGroupIdKey, _options.Consumer!.Options!.ConsumerConfig!.GroupId);

            var message = CreateMetadataMessage(consumeResult, messageId, exception);

            var producerConfig = _options.RetryProducer!.Options!.ProducerConfig;

            var retryTopic = !string.IsNullOrWhiteSpace(producerConfig!.DefaultTopic)
                ? producerConfig!.DefaultTopic
                : $"{consumeResult.Topic}{KafkaRetryConstants.RetryTopicSuffix}";

            try
            {
                await _options.RetryProducer!.ProduceAsync(retryTopic, message).ConfigureAwait(false);

                return true;
            }
            catch (Exception ex)
            {
                Logger.LogRetryProductionFailure(ex, messageId, retryTopic);

                return false;
            }
        }

        protected virtual async Task<bool> ProduceDeadLetterMessageAsync(ConsumeResult<TKey, TValue> consumeResult, object messageId, Exception exception = null)
        {
            var message = CreateMetadataMessage(consumeResult, messageId, exception);

            var producerConfig = _options.DeadLetterProducer!.Options!.ProducerConfig;

            var deadLetterTopic = !string.IsNullOrWhiteSpace(producerConfig!.DefaultTopic)
                ? producerConfig!.DefaultTopic
                : $"{consumeResult.Topic}{KafkaProducerConstants.DeadLetterTopicSuffix}";

            try
            {
                await _options.DeadLetterProducer!.ProduceAsync(deadLetterTopic, message).ConfigureAwait(false);

                return true;
            }
            catch (Exception ex)
            {
                Logger.LogDeadLetterProductionFailure(ex, messageId, deadLetterTopic);

                return false;
            }
        }

        protected virtual Message<byte[], KafkaMetadataMessage> CreateMetadataMessage(ConsumeResult<TKey, TValue> consumeResult, object messageId, Exception exception)
        {
            var key = _options.KeySerializer?.Serialize(
                consumeResult.Message!.Key,
                new SerializationContext(MessageComponentType.Key, consumeResult.Topic, consumeResult.Message!.Headers));

            var value = _options.ValueSerializer?.Serialize(
                consumeResult.Message!.Value,
                new SerializationContext(MessageComponentType.Value, consumeResult.Topic, consumeResult.Message!.Headers));

            var reason = exception is null
                ? null
                : string.Join(Environment.NewLine, exception.GetInnerExceptions().Select(ex => ex.Message));

            var message = new Message<byte[], KafkaMetadataMessage>
            {
                Key = key,
                Value = new KafkaMetadataMessage
                {
                    Id = Guid.NewGuid(),
                    SourceId = messageId,
                    SourceTopic = consumeResult.Topic,
                    SourceGroupId = _options.Consumer!.Options!.ConsumerConfig!.GroupId,
                    SourcePartition = consumeResult.Partition,
                    SourceOffset = consumeResult.Offset,
                    SourceKey = key,
                    SourceValue = value,
                    SourceKeyType = typeof(TKey).AssemblyQualifiedName,
                    SourceValueType = typeof(TValue).AssemblyQualifiedName,
                    ErrorCode = ErrorCode.Unknown,
                    Reason = reason ?? ErrorCode.Unknown.GetReason()
                },
                Headers = consumeResult.Message!.Headers
            };

            return message;
        }

        protected virtual bool ShouldBypassIdempotency(ConsumeResult<TKey, TValue> consumeResult)
        {
            var headers = consumeResult.Message!.Headers?.ToDictionary();

            var hasRetryCountHeader = HasRetryCountHeader(headers);

            var hasRetryGroupIdHeader = HasRetryGroupIdHeader(headers, out string retryGroupId);

            var hasSameGroupId = HasSameGroupId(retryGroupId);

            var shouldBypass = hasRetryCountHeader && hasRetryGroupIdHeader && hasSameGroupId;

            return shouldBypass;
        }

        protected virtual bool ShouldHandleFetchedConsumeResult(ConsumeResult<TKey, TValue> consumeResult)
        {
            var headers = consumeResult.Message!.Headers?.ToDictionary();

            var hasRetryGroupIdHeader = HasRetryGroupIdHeader(headers, out string retryGroupId);

            var hasSameGroupId = HasSameGroupId(retryGroupId);

            var shouldHandle = !hasRetryGroupIdHeader || hasSameGroupId;

            return shouldHandle;
        }

        protected virtual bool HasRetryCountHeader(IDictionary<string, string> headers)
        {
            var hasRetryCountHeader = headers is not null && headers.ContainsKey(KafkaRetryConstants.RetryCountKey);

            return hasRetryCountHeader;
        }

        protected virtual bool HasRetryGroupIdHeader(IDictionary<string, string> headers, out string retryGroupId)
        {
            retryGroupId = null;

            var hasRetryGroupIdHeader = headers is not null && headers.TryGetValue(KafkaRetryConstants.RetryGroupIdKey, out retryGroupId);

            return hasRetryGroupIdHeader;
        }

        protected virtual bool HasSameGroupId(string retryGroupId)
        {
            var hasSameGroupId = string.Equals(_options.Consumer!.Options!.ConsumerConfig!.GroupId, retryGroupId, StringComparison.Ordinal);

            return hasSameGroupId;
        }

        /// <summary>
        /// Recorded independently of the activity: 
        /// a span is absent when nothing is listening and when sampling drops it, 
        /// so metrics taken from one would undercount.
        /// </summary>
        private void RecordProcessingMetrics(BackgroundWorkItem<TKey, TValue> workItem, Exception exception = null)
        {
            if (!_options.WorkerConfig!.EnableDiagnostics)
            {
                return;
            }

            var consumerConfig = _options.Consumer!.Options!.ConsumerConfig;

            KafkaMetricsRecorder.RecordProcessing(
                workItem.StartTimestamp,
                consumerConfig!.BootstrapServers,
                consumerConfig!.GroupId,
                workItem.ConsumeResult!.Topic,
                workItem.ConsumeResult!.Partition,
                exception);
        }

        protected virtual Activity StartActivity(string topic, IDictionary<string, string> headers)
        {
            var activityName = $"{OperationNames.ProcessOperation} {topic}";

            var activity = _options.DiagnosticsManager!.StartConsumerActivity(activityName, ActivityKind.Consumer, headers);

            return activity;
        }

        protected virtual TimeSpan GetDelay(ExecutionResult executionResult)
        {
            var delay = executionResult switch
            {
                ExecutionResult.NoAvailableSlots => _options.WorkerConfig!.UnavailableProcessingSlotsDelay,
                ExecutionResult.NoAvailableMessages => _options.WorkerConfig!.EmptyTopicDelay,
                ExecutionResult.Dispatched => _options.WorkerConfig!.NotEmptyTopicDelay,
                ExecutionResult.FaultedMessageRedelivery => _options.WorkerConfig!.FaultedMessageRedeliveryDelay,
                ExecutionResult.UnhandledException => _options.WorkerConfig!.ExceptionDelay,
                _ => throw new ArgumentOutOfRangeException(nameof(executionResult))
            };

            return delay;
        }

        private void CheckDisposed()
        {
            if (!_disposed)
            {
                return;
            }

            throw new ObjectDisposedException(ServiceName);
        }

        #region IDisposable Members

        private bool _disposed;

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    var disposables = new IDisposable[]
                    {
                        _options.Consumer,
                        _options.IdempotencyHandler,
                        _options.RetryProducer,
                        _options.DeadLetterProducer,
                        AsyncLock
                    };

                    foreach (var disposable in disposables)
                    {
                        disposable?.Dispose();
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
