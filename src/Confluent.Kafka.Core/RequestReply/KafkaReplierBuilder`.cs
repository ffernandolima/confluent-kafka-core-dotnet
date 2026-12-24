using Confluent.Kafka.Core.Conversion.Internal;
using Confluent.Kafka.Core.Internal;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;

namespace Confluent.Kafka.Core.RequestReply
{
    /// <summary>
    /// Builds the standalone replier. Nothing here requires a worker or a host: a bare
    /// <c>IKafkaConsumer</c> loop can build one of these and call it directly.
    /// </summary>
    public sealed class KafkaReplierBuilder<TReply> :
        IKafkaReplierBuilder<TReply>,
        IOptionsConverter<KafkaReplierOptions<TReply>>
    {
        #region Private Fields

        private static readonly Type DefaultReplierType = typeof(KafkaReplier<TReply>);

        private object _replierKey;
        private bool _replierConfigured;
        private IKafkaProducer<byte[], TReply> _producer;

        [DebuggerBrowsable(DebuggerBrowsableState.Never)]
        private IKafkaReplier<TReply> _builtReplier;

        [DebuggerBrowsable(DebuggerBrowsableState.Never)]
        private KafkaReplierOptions<TReply> _builtOptions;

        #endregion Private Fields

        #region Ctors

        public KafkaReplierBuilder()
            : this(replierConfig: null)
        { }

        public KafkaReplierBuilder(IKafkaReplierConfig replierConfig)
        {
            ReplierConfig = replierConfig ?? KafkaReplierConfigBuilder.BuildConfig();
        }

        #endregion Ctors

        #region IOptionsConverter Explicity Members

        KafkaReplierOptions<TReply> IOptionsConverter<KafkaReplierOptions<TReply>>.ToOptions()
        {
            _builtOptions ??= new KafkaReplierOptions<TReply>
            {
                ReplierType = DefaultReplierType,
                ReplierConfig = ReplierConfig,
                Producer = _producer
            };

            return _builtOptions;
        }

        #endregion IOptionsConverter Explicity Members

        #region IKafkaReplierBuilder Members

        public IConfiguration Configuration { get; private set; }
        public ILoggerFactory LoggerFactory { get; private set; }
        public IServiceProvider ServiceProvider { get; private set; }
        public IKafkaReplierConfig ReplierConfig { get; private set; }

        public IKafkaReplierBuilder<TReply> WithReplierKey(object replierKey)
        {
            if (_replierKey is not null)
            {
                throw new InvalidOperationException("Replier key may not be specified more than once.");
            }

            _replierKey = replierKey;
            return this;
        }

        public IKafkaReplierBuilder<TReply> WithConfiguration(IConfiguration configuration)
        {
            if (Configuration is not null)
            {
                throw new InvalidOperationException("Configuration may not be specified more than once.");
            }

            Configuration = configuration;
            return this;
        }

        public IKafkaReplierBuilder<TReply> WithLoggerFactory(ILoggerFactory loggerFactory)
        {
            if (LoggerFactory is not null)
            {
                throw new InvalidOperationException("Logger factory may not be specified more than once.");
            }

            LoggerFactory = loggerFactory;
            return this;
        }

        public IKafkaReplierBuilder<TReply> WithServiceProvider(IServiceProvider serviceProvider)
        {
            if (ServiceProvider is not null)
            {
                throw new InvalidOperationException("Service provider may not be specified more than once.");
            }

            ServiceProvider = serviceProvider;
            return this;
        }

        public IKafkaReplierBuilder<TReply> WithProducer(IKafkaProducer<byte[], TReply> producer)
        {
            if (_producer is not null)
            {
                throw new InvalidOperationException("Producer may not be specified more than once.");
            }

            _producer = producer;
            return this;
        }

        public IKafkaReplierBuilder<TReply> WithReplierConfiguration(Action<IKafkaReplierConfigBuilder> configureReplier)
        {
            if (_replierConfigured)
            {
                throw new InvalidOperationException("Replier may not be configured more than once.");
            }

            ReplierConfig = KafkaReplierConfigBuilder.BuildConfig(Configuration, ReplierConfig, configureReplier);

            _replierConfigured = true;

            return this;
        }

        public IKafkaReplier<TReply> Build()
        {
            if (_builtReplier is not null)
            {
                return _builtReplier;
            }

            try
            {
                ReplierConfig.ValidateAndThrow<KafkaReplierConfigException>();

                if (_producer is null)
                {
                    throw new InvalidOperationException("Producer cannot be null.");
                }

                _builtReplier = (IKafkaReplier<TReply>)Activator.CreateInstance(DefaultReplierType, this);
            }
            catch
            {
                // What the builder was given would have belonged to what it builds. Nothing else disposes it now.
                _producer?.Dispose();

                throw;
            }

            return _builtReplier;
        }

        #endregion IKafkaReplierBuilder Members

        #region Internal Methods

        internal static IKafkaReplier<TReply> Build(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey)
        {
            var builder = Configure(serviceProvider, configuration, loggerFactory, configureReplier, replierKey);

            var replier = builder.Build();

            return replier;
        }

        internal static IKafkaReplierBuilder<TReply> Configure(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey)
        {
            var builder = new KafkaReplierBuilder<TReply>()
                .WithReplierKey(replierKey)
                .WithConfiguration(configuration)
                .WithLoggerFactory(loggerFactory)
                .WithServiceProvider(serviceProvider);

            configureReplier?.Invoke(serviceProvider, builder);

            return builder;
        }

        #endregion Internal Methods

        #region Public Methods

        public static IKafkaReplierBuilder<TReply> CreateBuilder(IKafkaReplierConfig replierConfig = null)
            => new KafkaReplierBuilder<TReply>(replierConfig);

        #endregion Public Methods
    }
}
