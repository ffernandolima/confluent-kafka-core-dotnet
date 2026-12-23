using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;

namespace Confluent.Kafka.Core.RequestReply.Internal
{
    internal interface IKafkaReplierFactory
    {
        IKafkaReplier<TReply> GetOrCreateReplier<TReply>(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey);

        IKafkaReplier<TReply> CreateReplier<TReply>(
            IServiceProvider serviceProvider,
            IConfiguration configuration,
            ILoggerFactory loggerFactory,
            Action<IServiceProvider, IKafkaReplierBuilder<TReply>> configureReplier,
            object replierKey);
    }
}
