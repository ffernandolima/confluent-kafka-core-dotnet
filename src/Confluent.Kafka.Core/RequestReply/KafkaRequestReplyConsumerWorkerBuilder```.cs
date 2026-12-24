using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Idempotency;
using Confluent.Kafka.Core.Internal;
using Confluent.Kafka.Core.Models;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply.Internal;
using Confluent.Kafka.Core.Retry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Builds a worker that answers requests. It wraps the plain worker builder, so a request-reply
    /// worker keeps what an ordinary one has: blocking retry, dead letter topic, idempotency and the
    /// rest. The retry topic is the exception and is not offered.
    /// </summary>
    public sealed class KafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> :
        IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>
    {
        #region Private Fields

        private static readonly Type DefaultConsumerWorkerType = typeof(KafkaRequestReplyConsumerWorker<TKey, TValue, TReply>);

        private readonly KafkaConsumerWorkerBuilder<TKey, TValue> _workerBuilder;

        private IKafkaConsumer<TKey, TValue> _consumer;
        private IKafkaReplyHandler<TKey, TValue, TReply> _replyHandler;
        private IKafkaReplier<TReply> _replier;

        [DebuggerBrowsable(DebuggerBrowsableState.Never)]
        private IKafkaConsumerWorker<TKey, TValue> _builtWorker;

        #endregion Private Fields

        #region Ctors

        public KafkaRequestReplyConsumerWorkerBuilder()
            : this(workerConfig: null)
        { }

        public KafkaRequestReplyConsumerWorkerBuilder(IKafkaConsumerWorkerConfig workerConfig)
        {
            _workerBuilder = new KafkaConsumerWorkerBuilder<TKey, TValue>(workerConfig ?? CreateDefaultWorkerConfig());
        }

        #endregion Ctors

        #region IKafkaRequestReplyConsumerWorkerBuilder Members

        public IConfiguration Configuration => _workerBuilder.Configuration;
        public ILoggerFactory LoggerFactory => _workerBuilder.LoggerFactory;
        public IServiceProvider ServiceProvider => _workerBuilder.ServiceProvider;
        public IKafkaConsumerWorkerConfig WorkerConfig => _workerBuilder.WorkerConfig;

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithWorkerKey(object workerKey)
        {
            _workerBuilder.WithWorkerKey(workerKey);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConfiguration(IConfiguration configuration)
        {
            _workerBuilder.WithConfiguration(configuration);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithLoggerFactory(ILoggerFactory loggerFactory)
        {
            _workerBuilder.WithLoggerFactory(loggerFactory);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithServiceProvider(IServiceProvider serviceProvider)
        {
            _workerBuilder.WithServiceProvider(serviceProvider);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumer(IKafkaConsumer<TKey, TValue> consumer)
        {
            _workerBuilder.WithConsumer(consumer);
            _consumer = consumer;
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplyHandler(IKafkaReplyHandler<TKey, TValue, TReply> replyHandler)
        {
            if (_replyHandler is not null)
            {
                throw new InvalidOperationException("Reply handler may not be specified more than once.");
            }

            _replyHandler = replyHandler;
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithReplier(IKafkaReplier<TReply> replier)
        {
            if (_replier is not null)
            {
                throw new InvalidOperationException("Replier may not be specified more than once.");
            }

            _replier = replier;
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithRetryHandler(IRetryHandler<TKey, TValue> retryHandler)
        {
            _workerBuilder.WithRetryHandler(retryHandler);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithIdempotencyHandler(IIdempotencyHandler<TKey, TValue> idempotencyHandler)
        {
            _workerBuilder.WithIdempotencyHandler(idempotencyHandler);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithDeadLetterProducer(IKafkaProducer<byte[], KafkaMetadataMessage> deadLetterProducer)
        {
            _workerBuilder.WithDeadLetterProducer(deadLetterProducer);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumerLifecycleWorker(IKafkaConsumerLifecycleWorker<TKey, TValue> consumerLifecycleWorker)
        {
            _workerBuilder.WithConsumerLifecycleWorker(consumerLifecycleWorker);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithConsumeResultErrorHandler(IConsumeResultErrorHandler<TKey, TValue> consumeResultErrorHandler)
        {
            _workerBuilder.WithConsumeResultErrorHandler(consumeResultErrorHandler);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithMessageOrderGuaranteeKeyHandler(Func<ConsumeResult<TKey, TValue>, object> messageOrderGuaranteeKeyHandler)
        {
            _workerBuilder.WithMessageOrderGuaranteeKeyHandler(messageOrderGuaranteeKeyHandler);
            return this;
        }

        public IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> WithWorkerConfiguration(Action<IKafkaConsumerWorkerConfigBuilder> configureWorker)
        {
            _workerBuilder.WithWorkerConfiguration(configureWorker);
            return this;
        }

        public IKafkaConsumerWorker<TKey, TValue> Build()
        {
            if (_builtWorker is not null)
            {
                return _builtWorker;
            }

            try
            {
                if (_consumer is null)
                {
                    throw new InvalidOperationException("Consumer cannot be null.");
                }

                if (_replyHandler is null)
                {
                    throw new InvalidOperationException("Reply handler cannot be null.");
                }

                if (_replier is null)
                {
                    throw new InvalidOperationException("Replier cannot be null.");
                }

                ValidateAndThrow();

                var loggerFactory = LoggerFactory ?? ServiceProvider?.GetService<ILoggerFactory>();

                var logger = loggerFactory.CreateLogger(WorkerConfig.EnableLogging, DefaultConsumerWorkerType);

                _workerBuilder.WithConsumeResultHandler(
                    new KafkaReplyConsumeResultHandler<TKey, TValue, TReply>(
                        _replyHandler,
                        _replier,
                        logger,
                        _consumer.Options!.MessageIdHandler));

                var options = _workerBuilder.BuildOptions(DefaultConsumerWorkerType);

                _builtWorker = new KafkaRequestReplyConsumerWorker<TKey, TValue, TReply>(options, _replier);
            }
            catch
            {
                // What the builder was given would have belonged to what it builds. Nothing else disposes it now.
                _workerBuilder.DisposeComponents();
                _replier?.Dispose();

                throw;
            }

            return _builtWorker;
        }

        #endregion IKafkaRequestReplyConsumerWorkerBuilder Members

        #region Private Methods

        /// <summary>
        /// A plain worker is tuned for background processing: it pauses between polls. A caller is
        /// waiting on this one, so the pauses are removed and a failed request is committed, since its
        /// caller has already been told.
        /// </summary>
        private static KafkaConsumerWorkerConfig CreateDefaultWorkerConfig()
        {
            var workerConfig = new KafkaConsumerWorkerConfig
            {
                CommitFaultedMessages = true,
                EmptyTopicDelay = TimeSpan.Zero,
                NotEmptyTopicDelay = TimeSpan.Zero,
                UnavailableProcessingSlotsDelay = new TimeSpan(0, 0, 0, 0, 10)
            };

            return workerConfig;
        }

        private void ValidateAndThrow()
        {
            var validationResults = new List<ValidationResult>();

            // A request sent to the retry topic would run again later, for a caller that has already
            // been told it failed.
            if (WorkerConfig.EnableRetryTopic)
            {
                validationResults.Add(
                    new ValidationResult(
                        $"{nameof(WorkerConfig.EnableRetryTopic)} must be false.",
                        [nameof(WorkerConfig.EnableRetryTopic)]));
            }

            // A request read again would be answered a second time, after its caller was told it failed.
            if (WorkerConfig.RedeliverFaultedMessages)
            {
                validationResults.Add(
                    new ValidationResult(
                        $"{nameof(WorkerConfig.RedeliverFaultedMessages)} must be false.",
                        [nameof(WorkerConfig.RedeliverFaultedMessages)]));
            }

            if (validationResults.Count > 0)
            {
                throw new KafkaConsumerWorkerConfigException(validationResults);
            }
        }

        #endregion Private Methods

        #region Internal Methods

        internal static IKafkaConsumerWorker<TKey, TValue> Build(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>> configureWorker,
            object workerKey)
        {
            var builder = Configure(serviceProvider, configuration, loggerFactory, configureWorker, workerKey);

            var worker = builder.Build();

            return worker;
        }

        internal static IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> Configure(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>> configureWorker,
            object workerKey)
        {
            var builder = new KafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>()
                .WithWorkerKey(workerKey)
                .WithConfiguration(configuration)
                .WithLoggerFactory(loggerFactory)
                .WithServiceProvider(serviceProvider);

            configureWorker?.Invoke(serviceProvider, builder);

            return builder;
        }

        #endregion Internal Methods

        #region Public Methods

        public static IKafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply> CreateBuilder(IKafkaConsumerWorkerConfig workerConfig = null)
            => new KafkaRequestReplyConsumerWorkerBuilder<TKey, TValue, TReply>(workerConfig);

        #endregion Public Methods
    }
}
