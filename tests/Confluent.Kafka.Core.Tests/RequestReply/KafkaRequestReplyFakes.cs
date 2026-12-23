using Confluent.Kafka.Core.Consumer;
using Confluent.Kafka.Core.Encoding;
using Confluent.Kafka.Core.Tests.Core.Fakes;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace Confluent.Kafka.Core.Tests.RequestReply
{
    /// <summary>
    /// Stand-ins for the Kafka side of a request-reply exchange, so the client, the replier and the
    /// worker can be exercised without a broker.
    /// </summary>
    internal static class KafkaRequestReplyFakes
    {
        public const string RequestTopic = "requests";
        public const string ReplyTopic = "replies";

        public static byte[] ToBytes(string value) => EncodingFactory.Instance.CreateDefault().GetBytes(value);

        public static string ToText(byte[] value) => EncodingFactory.Instance.CreateDefault().GetString(value);

        public static string ToUnixMilliseconds(DateTimeOffset moment) => moment.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// The headers a request client puts on a request, with the library's default names.
        /// </summary>
        public static Headers CreateRequestHeaders(
            string correlationId = "0123456789abcdef0123456789abcdef",
            string replyTopic = ReplyTopic,
            string replyPartition = "3",
            string replyExpiresAt = null)
        {
            var headers = new Headers();

            if (correlationId is not null)
            {
                headers.Add("X-Correlation-Id", ToBytes(correlationId));
            }

            if (replyTopic is not null)
            {
                headers.Add("X-Reply-Topic", ToBytes(replyTopic));
            }

            if (replyPartition is not null)
            {
                headers.Add("X-Reply-Partition", ToBytes(replyPartition));
            }

            if (replyExpiresAt is not null)
            {
                headers.Add("X-Reply-Expires-At", ToBytes(replyExpiresAt));
            }

            return headers;
        }

        /// <summary>
        /// A reply consumer driven by the test: it pins its position on demand and hands out the
        /// replies, or the failures, the test queues.
        /// </summary>
        public sealed class ReplyConsumer
        {
            private readonly BlockingCollection<Func<ConsumeResult<byte[], string>>> _replies = [];

            public Mock<IKafkaConsumer<byte[], string>> Mock { get; } = KafkaMocks.CreateConsumer<byte[], string>();

            public Func<WatermarkOffsets> QueryWatermarkOffsets { get; set; } = () => new WatermarkOffsets(new Offset(0), new Offset(0));

            public ReplyConsumer()
            {
                Mock.Setup(consumer => consumer.QueryWatermarkOffsets(It.IsAny<TopicPartition>(), It.IsAny<TimeSpan>()))
                    .Returns(() => QueryWatermarkOffsets.Invoke());

                // Blocks until a reply is queued or the client stops, as a real poll does.
                Mock.Setup(consumer => consumer.Consume(It.IsAny<CancellationToken>()))
                    .Returns((CancellationToken cancellationToken) => _replies.Take(cancellationToken).Invoke());
            }

            public void Reply(Headers headers, string value)
                => _replies.Add(() => new ConsumeResult<byte[], string>
                {
                    Topic = ReplyTopic,
                    Partition = 3,
                    Offset = 0,
                    Message = new Message<byte[], string> { Value = value, Headers = headers }
                });

            public void Fail(Exception exception)
                => _replies.Add(() => throw exception);
        }

        /// <summary>
        /// A request consumer for worker tests. It hands a request over the moment the worker polls
        /// for one, and otherwise blocks briefly, as a real poll does.
        /// </summary>
        public sealed class RequestConsumer
        {
            private readonly BlockingCollection<ConsumeResult<string, string>> _requests = [];
            private readonly ConcurrentDictionary<long, bool> _committedOffsets = new();

            private int _offset;

            public Mock<IKafkaConsumer<string, string>> Mock { get; }

            public RequestConsumer(Action<KafkaConsumerConfig> configureConsumer = null)
            {
                Mock = KafkaMocks.CreateConsumer<string, string>(configureConsumer);

                Mock.Setup(consumer => consumer.ConsumeBatch(It.IsAny<int>()))
                    .Returns((int batchSize) =>
                    {
                        var batch = new List<ConsumeResult<string, string>>();

                        var stopwatch = Stopwatch.StartNew();

                        while (batch.Count < batchSize && stopwatch.ElapsedMilliseconds < 50)
                        {
                            if (_requests.TryTake(out var request, millisecondsTimeout: 5))
                            {
                                batch.Add(request);
                            }
                        }

                        return batch;
                    });

                Mock.Setup(consumer => consumer.Commit(It.IsAny<ConsumeResult<string, string>>()))
                    .Callback((ConsumeResult<string, string> consumeResult) => _committedOffsets[consumeResult.Offset.Value] = true);
            }

            public bool IsCommitted(long offset) => _committedOffsets.ContainsKey(offset);

            /// <summary>
            /// Queues a request and returns its offset.
            /// </summary>
            public long Send(string value, Headers headers)
            {
                var offset = Interlocked.Increment(ref _offset);

                _requests.Add(new ConsumeResult<string, string>
                {
                    Topic = RequestTopic,
                    Partition = 0,
                    Offset = offset,
                    Message = new Message<string, string> { Value = value, Headers = headers }
                });

                return offset;
            }
        }
    }
}
