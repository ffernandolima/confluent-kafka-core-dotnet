using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Hosting.Retry;
using Confluent.Kafka.Core.Producer;
using Confluent.Kafka.Core.RequestReply;
using Confluent.Kafka.Core.Retry.Polly;
using Confluent.Kafka.Core.Serialization.ProtobufNet;
using Xunit;

namespace Confluent.Kafka.Core.Tests.Mirrors
{
    /// <summary>
    /// These options types are declared by this library rather than by a package, so a dependency
    /// upgrade cannot desync them. They are covered because adding a property without the matching
    /// <c>With*</c> leaves it unreachable through the fluent API, which nothing else reports.
    /// </summary>
    public sealed class OptionsMirrorTests
    {
        [Fact]
        public void PollyRetryHandlerOptions_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(PollyRetryHandlerOptions), typeof(IPollyRetryHandlerOptionsBuilder));
        }

        [Fact]
        public void KafkaConsumerConfig_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(KafkaConsumerConfig), typeof(IKafkaConsumerConfigBuilder), typeof(IKafkaConsumerConfig));
        }

        [Fact]
        public void KafkaProducerConfig_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(KafkaProducerConfig), typeof(IKafkaProducerConfigBuilder), typeof(IKafkaProducerConfig));
        }

        [Fact]
        public void KafkaConsumerWorkerConfig_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(KafkaConsumerWorkerConfig), typeof(IKafkaConsumerWorkerConfigBuilder), typeof(IKafkaConsumerWorkerConfig));
        }

        [Fact]
        public void KafkaRetryConsumerWorkerConfig_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(KafkaRetryConsumerWorkerConfig), typeof(IKafkaRetryConsumerWorkerConfigBuilder), typeof(IKafkaRetryConsumerWorkerConfig));
        }

        [Fact]
        public void KafkaRequestClientConfig_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(KafkaRequestClientConfig), typeof(IKafkaRequestClientConfigBuilder), typeof(IKafkaRequestClientConfig));
        }

        [Fact]
        public void KafkaReplierConfig_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(KafkaReplierConfig), typeof(IKafkaReplierConfigBuilder), typeof(IKafkaReplierConfig));
        }

        [Fact]
        public void ProtobufNetSerializerOptions_IsFullyMirrored()
        {
            MirrorAssert.IsComplete(typeof(ProtobufNetSerializerOptions), typeof(IProtobufNetSerializerOptionsBuilder));
        }
    }
}
