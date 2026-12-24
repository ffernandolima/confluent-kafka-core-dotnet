using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Conversion.Internal;
using Confluent.Kafka.Core.Internal;
using Confluent.Kafka.Core.Models.Internal;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
#if NET8_0_OR_GREATER
using System.Collections.Frozen;
#endif
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;

namespace Confluent.Kafka.Core.RequestReply
{
    public sealed class KafkaRequestClientBuilder<TKey, TValue, TReply> :
        IKafkaRequestClientBuilder<TKey, TValue, TReply>,
        IOptionsConverter<KafkaRequestClientOptions<TKey, TValue, TReply>>
    {
        #region Private Fields

        private static readonly Type DefaultClientType = typeof(KafkaRequestClient<TKey, TValue, TReply>);

        private object _clientKey;
        private bool _clientConfigured;
        private IKafkaProducer<TKey, TValue> _producer;
        private IKafkaConsumer<byte[], TReply> _replyConsumer;

        [DebuggerBrowsable(DebuggerBrowsableState.Never)]
        private IKafkaRequestClient<TKey, TValue, TReply> _builtClient;

        [DebuggerBrowsable(DebuggerBrowsableState.Never)]
        private KafkaRequestClientOptions<TKey, TValue, TReply> _builtOptions;

        #endregion Private Fields

        #region Ctors

        public KafkaRequestClientBuilder()
            : this(clientConfig: null)
        { }

        public KafkaRequestClientBuilder(IKafkaRequestClientConfig clientConfig)
        {
            ClientConfig = clientConfig ?? KafkaRequestClientConfigBuilder.BuildConfig();
        }

        #endregion Ctors

        #region IOptionsConverter Explicity Members

        KafkaRequestClientOptions<TKey, TValue, TReply> IOptionsConverter<KafkaRequestClientOptions<TKey, TValue, TReply>>.ToOptions()
        {
            _builtOptions ??= new KafkaRequestClientOptions<TKey, TValue, TReply>
            {
                ClientType = DefaultClientType,
                LoggerFactory = LoggerFactory,
                ClientConfig = ClientConfig,
                Producer = _producer,
                ReplyConsumer = _replyConsumer
            };

            return _builtOptions;
        }

        #endregion IOptionsConverter Explicity Members

        #region IKafkaRequestClientBuilder Members

        public IConfiguration Configuration { get; private set; }
        public ILoggerFactory LoggerFactory { get; private set; }
        public IServiceProvider ServiceProvider { get; private set; }
        public IKafkaRequestClientConfig ClientConfig { get; private set; }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithClientKey(object clientKey)
        {
            if (_clientKey is not null)
            {
                throw new InvalidOperationException("Client key may not be specified more than once.");
            }

            _clientKey = clientKey;
            return this;
        }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithConfiguration(IConfiguration configuration)
        {
            if (Configuration is not null)
            {
                throw new InvalidOperationException("Configuration may not be specified more than once.");
            }

            Configuration = configuration;
            return this;
        }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithLoggerFactory(ILoggerFactory loggerFactory)
        {
            if (LoggerFactory is not null)
            {
                throw new InvalidOperationException("Logger factory may not be specified more than once.");
            }

            LoggerFactory = loggerFactory;
            return this;
        }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithServiceProvider(IServiceProvider serviceProvider)
        {
            if (ServiceProvider is not null)
            {
                throw new InvalidOperationException("Service provider may not be specified more than once.");
            }

            ServiceProvider = serviceProvider;
            return this;
        }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithProducer(IKafkaProducer<TKey, TValue> producer)
        {
            if (_producer is not null)
            {
                throw new InvalidOperationException("Producer may not be specified more than once.");
            }

            _producer = producer;
            return this;
        }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithReplyConsumer(IKafkaConsumer<byte[], TReply> replyConsumer)
        {
            if (_replyConsumer is not null)
            {
                throw new InvalidOperationException("Reply consumer may not be specified more than once.");
            }

            _replyConsumer = replyConsumer;
            return this;
        }

        public IKafkaRequestClientBuilder<TKey, TValue, TReply> WithClientConfiguration(Action<IKafkaRequestClientConfigBuilder> configureClient)
        {
            if (_clientConfigured)
            {
                throw new InvalidOperationException("Client may not be configured more than once.");
            }

            ClientConfig = KafkaRequestClientConfigBuilder.BuildConfig(Configuration, ClientConfig, configureClient);

            _clientConfigured = true;

            return this;
        }

        public IKafkaRequestClient<TKey, TValue, TReply> Build()
        {
            if (_builtClient is not null)
            {
                return _builtClient;
            }

            try
            {
                ClientConfig.ValidateAndThrow<KafkaRequestClientConfigException>();

                if (_producer is null)
                {
                    throw new InvalidOperationException("Producer cannot be null.");
                }

                if (_replyConsumer is null)
                {
                    throw new InvalidOperationException("Reply consumer cannot be null.");
                }

                _replyConsumer.Options!.ConsumerConfig.ValidateAndThrow<KafkaConsumerConfigException>(
                    new ValidationContext(_replyConsumer.Options!.ConsumerConfig, new Dictionary<object, object>
                    {
                        [KafkaSenderConstants.Sender] = new KafkaSender(this, KafkaSenderType.RequestReply)
                    }
#if NET8_0_OR_GREATER
                    .ToFrozenDictionary()));
#else
                    ));
#endif

                if (_replyConsumer.Subscription!.Count > 0 || _replyConsumer.Assignment!.Count > 0)
                {
                    throw new InvalidOperationException("Reply consumer cannot be subscribed or assigned.");
                }

                LoggerFactory ??= ServiceProvider?.GetService<ILoggerFactory>();

                _builtClient = (IKafkaRequestClient<TKey, TValue, TReply>)Activator.CreateInstance(DefaultClientType, this);
            }
            catch
            {
                // What the builder was given would have belonged to what it builds. Nothing else disposes it now.
                _producer?.Dispose();
                _replyConsumer?.Dispose();

                throw;
            }

            return _builtClient;
        }

        #endregion IKafkaRequestClientBuilder Members

        #region Internal Methods

        internal static IKafkaRequestClient<TKey, TValue, TReply> Build(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaRequestClientBuilder<TKey, TValue, TReply>> configureClient,
            object clientKey)
        {
            var builder = Configure(serviceProvider, configuration, loggerFactory, configureClient, clientKey);

            var client = builder.Build();

            return client;
        }

        internal static IKafkaRequestClientBuilder<TKey, TValue, TReply> Configure(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaRequestClientBuilder<TKey, TValue, TReply>> configureClient,
            object clientKey)
        {
            var builder = new KafkaRequestClientBuilder<TKey, TValue, TReply>()
                .WithClientKey(clientKey)
                .WithConfiguration(configuration)
                .WithLoggerFactory(loggerFactory)
                .WithServiceProvider(serviceProvider);

            configureClient?.Invoke(serviceProvider, builder);

            return builder;
        }

        #endregion Internal Methods

        #region Public Methods

        public static IKafkaRequestClientBuilder<TKey, TValue, TReply> CreateBuilder(IKafkaRequestClientConfig clientConfig = null)
            => new KafkaRequestClientBuilder<TKey, TValue, TReply>(clientConfig);

        #endregion Public Methods
    }
}
