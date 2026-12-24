| [Main](/README.md) > [Usage](/docs/Usage.md) > Request-Reply |
|---------------------------------------------------------------|

### Request-Reply :left_right_arrow:

Send a request to one topic and wait for its answer on another.

### Read this first :warning:

Request-reply is not natural to Kafka. Kai Waehner says so plainly in
[When to use Request-Response with Apache Kafka?](https://www.kai-waehner.de/blog/2022/06/03/apache-kafka-request-response-vs-cqrs-event-sourcing/):

> "Do not use the request-response concept with Kafka if you do not really have to!"

> "CQRS and event sourcing is the better and more natural approach for data streaming most times."

> "HTTP or better gRPC is suitable for some use cases."

Use this when the caller cannot continue without the answer, already speaks Kafka, and can afford to
block for a few seconds. Validating a payment before proceeding is one case. Querying a service that
exposes nothing but Kafka is another.

Do not use it as general-purpose RPC between your own services. It is far slower than HTTP or gRPC and
has no backpressure on the reply path. The reply is also the result of processing, not a receipt: if
you only need to know a message arrived, the `DeliveryResult` from `ProduceAsync` already tells you.

The reply timeout defaults to 5 seconds, which describes the intended use. If processing takes longer
than the caller can wait, use fire-and-forget plus a separate completion event.

### The client :outbox_tray:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaRequestClient<Null, string, string>((_, builder) =>
        builder.WithProducer(builder =>
                    builder.WithProducerConfiguration(builder =>
                        builder.WithBootstrapServers("localhost:9092"))
                           .WithJsonCoreValueSerializer())
               .WithReplyConsumer(builder =>
                    builder.WithConsumerConfiguration(builder =>
                        builder.WithBootstrapServers("localhost:9092")
                               .WithEnableAutoCommit(false)
                               .WithEnableAutoOffsetStore(false))
                           .WithJsonCoreValueDeserializer())
               .WithClientConfiguration(builder =>
                    builder.WithRequestTopic("orders")
                           .WithReplyTopic("orders.reply")
                           .WithReplyPartition(0))));

using var serviceProvider = builder.Services.BuildServiceProvider();

var client = serviceProvider.GetRequiredService<IKafkaRequestClient<Null, string, string>>();

var reply = await client.SendAndReceiveAsync(new Message<Null, string> { Value = "hello" });
```

By default, request clients are going to be registered as **Singleton**.

The client runs its own loop to read replies, so it needs no host and also works in a console
application. Without a container, start from `KafkaRequestClientBuilder<TKey, TValue, TReply>.CreateBuilder()`
and pass the producer and the reply consumer with `WithProducer(...)` and `WithReplyConsumer(...)`.

The client configuration can come from `IConfiguration` as well:

```C#
builder.WithClientConfiguration(builder => builder.FromConfiguration("Kafka:RequestClient"))
```

```json
{
  "Kafka": {
    "RequestClient": {
      "RequestTopic": "orders",
      "ReplyTopic": "orders.reply",
      "ReplyPartition": 0,
      "ReplyTimeout": "00:00:05"
    }
  }
}
```

What a call can end with:

| Outcome                          | When                                                                                                                                  |
|----------------------------------|---------------------------------------------------------------------------------------------------------------------------------------|
| The reply                        | The responder answered in time.                                                                                                       |
| `KafkaReplyException`            | The responder reported a failure. `ReplyError` holds the text it sent.                                                                |
| `TimeoutException`               | The request was not acknowledged, or no reply arrived, within the timeout. The timeout covers the send as well as the wait.           |
| `InvalidOperationException`      | The reply consumer was not ready within `ReadyTimeout`. The inner exception is the last error it met. The client keeps trying, so a later call succeeds once the broker can be reached. |
| `ConsumeException`               | The reply arrived but could not be deserialized.                                                                                      |
| `ObjectDisposedException`        | The client was disposed, before the call or while it was waiting.                                                                     |

The message you pass is not modified. The protocol headers travel on a copy, so the same instance can
be sent again.

### Client Configurations :gear:

| Configuration         | Description                                                                                                                              |
|-----------------------|------------------------------------------------------------------------------------------------------------------------------------------|
| `RequestTopic`        | The topic requests are sent to when no topic is given per call.                                                                          |
| `ReplyTopic`          | The topic responders reply to.                                                                                                           |
| `ReplyPartition`      | The partition of the reply topic this instance reads and advertises to responders.                                                       |
| `ReplyTimeout`        | How long a call waits, send included, when no timeout is given per call. Defaults to 5 seconds.                                          |
| `ReadyTimeout`        | How long a call waits for the reply consumer to pin its start position. Defaults to 30 seconds.                                          |
| `ReadyAttemptTimeout` | How long one attempt to read the end of the reply partition may take. Defaults to 5 seconds.                                             |
| `ReadyRetryDelay`     | The pause after a failed attempt to pin the start position. It doubles after each failure. Defaults to 200 milliseconds.                 |
| `ReadyRetryMaxDelay`  | The longest pause between two attempts to pin the start position. Defaults to 5 seconds.                                                 |
| `ExceptionDelay`      | The pause after an unexpected error while reading replies. Defaults to 1 second.                                                         |
| `ShutdownTimeout`     | How long `Dispose` waits for the loop that reads replies to end. It has to be longer than `ReadyAttemptTimeout`. Defaults to 10 seconds. |
| `HeaderNames`         | The names of the protocol headers. The responder must use the same.                                                                      |
| `EnableLogging`       | Enables logging for the client.                                                                                                          |

The reply consumer must not commit, store offsets, subscribe or be assigned, and the builder refuses
one that does. The client assigns it the reply partition itself, at the end of that partition.

### Answering requests :inbox_tray:

The whole mechanic is `IKafkaReplier<TReply>`, and it works on its own. A consumer loop of yours can
use it with no worker and no host:

```C#
using var replier = KafkaReplierBuilder<string>.CreateBuilder()
    .WithProducer(builder =>
        builder.WithProducerConfiguration(builder =>
            builder.WithBootstrapServers("localhost:9092"))
               .WithJsonCoreValueSerializer())
    .Build();

var request = consumer.Consume(TimeSpan.FromMilliseconds(200));

if (request?.Message is not null &&
    replier.CanReply(request.Message.Headers) &&
    !replier.IsExpired(request.Message.Headers))
{
    await replier.ReplyAsync(request.Message.Headers, Handle(request));
}
```

If you use workers, register a reply handler and a replier and the rest is wired for you:

```C#
builder.Services.AddKafka(builder =>
    builder.AddKafkaRequestReplyConsumerWorker<Null, string, string>((_, builder) =>
        builder.WithConsumer(builder =>
                    builder.WithConsumerConfiguration(builder =>
                        builder.WithBootstrapServers("localhost:9092")
                               .WithGroupId("orders-responder")
                               .WithEnableAutoCommit(false)
                               .WithEnableAutoOffsetStore(false)
                               .WithDefaultTimeout(TimeSpan.FromMilliseconds(100))
                               .WithTopicSubscriptions(["orders"]))
                           .WithJsonCoreValueDeserializer())
               .WithReplier(builder =>
                    builder.WithProducer(builder =>
                        builder.WithProducerConfiguration(builder =>
                            builder.WithBootstrapServers("localhost:9092"))
                               .WithJsonCoreValueSerializer()))
               .WithReplyHandler(ReplyHandler.Create())));

public sealed class ReplyHandler : IKafkaReplyHandler<Null, string, string>
{
    public static IKafkaReplyHandler<Null, string, string> Create() => new ReplyHandler();

    public Task<string> HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
    {
        // What this returns is what the caller receives.
        return Task.FromResult(consumeResult.Message.Value.ToUpperInvariant());
    }
}
```

A `BackgroundService` is added and started with the host, as for any other worker. The worker owns
the replier and disposes it, and the replier owns its producer. The client owns its producer and its
reply consumer in the same way. A builder whose `Build` is rejected disposes what it was given,
since nothing was built to do it.

A message on the request topic that carries no reply headers is handled like any other message and
gets no reply.

### Replier Configurations :gear:

| Configuration            | Description                                                                                                             |
|--------------------------|-------------------------------------------------------------------------------------------------------------------------|
| `HeaderNames`            | The names of the protocol headers. The client must use the same.                                                        |
| `RequestExpiryTolerance` | How far past its expiry a request may be and still be answered. Defaults to 30 seconds. `null` turns the check off.     |
| `ReplyTopicFilter`       | Decides whether a reply may be produced to the topic a request names. By default every topic is accepted.               |
| `ErrorFormatter`         | Turns a failure into the text sent to the caller. By default the exception type and message are sent.                   |
| `MaxErrorLength`         | The longest failure text sent to the caller, in characters. Longer text is cut, whatever produced it. Defaults to 1024. |
| `ErrorReplyTimeout`      | How long producing a failure reply may take. Defaults to 5 seconds.                                                     |

The reply topic is chosen by whoever sent the request, and the replier produces there with its own
credentials. Set `ReplyTopicFilter` when requests can come from senders you do not control. The default
error text carries the exception message to the caller, so set `ErrorFormatter` if those messages may
hold something the caller should not see.

### Tuning the responder :stopwatch:

A plain worker is tuned for background processing and pauses between polls. A caller is waiting on a
request-reply worker, so its defaults differ:

| Configuration                     | Plain worker | Request-reply worker |
|-----------------------------------|--------------|----------------------|
| `EmptyTopicDelay`                 | 3 seconds    | none                 |
| `NotEmptyTopicDelay`              | 1 second     | none                 |
| `UnavailableProcessingSlotsDelay` | 2 seconds    | 10 milliseconds      |
| `CommitFaultedMessages`           | `false`      | `true`               |

`WithWorkerConfiguration(...)` applies your settings on top of these.

- Set the consumer's `DefaultTimeout` to around 100 milliseconds. The worker polls for that long, so it
  is the longest a lone request waits for a batch to fill. It must be above zero, and the builder
  refuses a consumer where it is not.
- `MaxDegreeOfParallelism` defaults to 1, which answers requests one after another. Raise it when the
  handler can run concurrently.
- Give each client instance its own `ReplyPartition` and create the reply topic with at least that many
  partitions.

### When a request fails :boom:

- The handler throws: the blocking retries run first, if `EnableRetryOnFailure` is set. When they are
  exhausted the caller receives a `KafkaReplyException`, and the request then goes to the dead letter
  topic if one is enabled. A failed request is committed, because its caller has been told.
- The retry topic is not available on a request-reply worker and the builder refuses it. A request
  retried later would run again for a caller that already received its failure. The builder refuses
  `RedeliverFaultedMessages` for the same reason.
- The reply cannot be produced: the failure is logged and the request stays processed. The caller
  times out. Running the handler again would not help, and would repeat what it already did.
- An idempotency check suppresses a duplicate: no handler runs, and the caller receives a
  `KafkaReplyException` saying the request was already received. The answer of the first delivery is
  not kept, so it cannot be sent again. A duplicate is any request whose id the idempotency handler
  already holds, and that covers a first attempt that is still running. When a first attempt fails, a
  handler that implements `IReleasableIdempotencyHandler`, as the Redis one does, forgets the id, so
  the request is processed if it is delivered again.
- The responder stops while the request is handled: when the handler reacts to the cancellation, the
  request is not committed and no error reply is sent. It is read again when a responder starts, and
  answered then unless it has expired.

### Expired requests :hourglass:

Each request carries the moment its caller stops waiting. A responder that was down for a while comes
back to a backlog of requests nobody is waiting for any more, and running them would spend the work,
and repeat their side effects, for nothing.

The worker skips a request once it is past its expiry by more than `RequestExpiryTolerance`. It logs a
warning and commits the request. The tolerance, 30 seconds by default, absorbs the clock difference
between the caller's machine and the responder's. A responder whose clock runs further ahead than the
tolerance would skip live requests, so keep clocks synchronised or widen it. `null` turns the check off.

A consumer loop of your own can make the same check with `IsExpired(...)`, as in the sample above.

### How replies find their way back :round_pushpin:

These headers carry the protocol:

| Purpose                              | Header               | Set by    |
|--------------------------------------|----------------------|-----------|
| Tie a reply to its request           | `X-Correlation-Id`   | Client    |
| Where to reply                       | `X-Reply-Topic`      | Client    |
| Which partition to reply to          | `X-Reply-Partition`  | Client    |
| When the caller stops waiting        | `X-Reply-Expires-At` | Client    |
| The failure, when there is one       | `X-Reply-Error`      | Responder |

The partition is sent as text and the expiry as Unix milliseconds in UTC. The correlation id is opaque
to the responder, which echoes its bytes untouched. To use other names, set `HeaderNames` to a
`KafkaReplyHeaderNames` with the names you need, on both the client and the replier.

Replies are routed by partition, not by consumer group. Each client assigns itself one partition of the
reply topic and advertises it, and responders produce there. The client never subscribes and never
commits, so no consumer group is registered on the broker. There is no group left behind by each
restart, no rebalance holding replies up, and no moment where a reply arrives before the consumer
knows where to read from.

The reply consumer still needs a `group.id`, because the Kafka client requires one. The consumer
configuration builder generates a random one, and you can set your own if your cluster's access rules
call for it.

If there are more client instances than reply partitions, several share a partition. They then read
each other's replies and discard what is not theirs, which costs throughput but stays correct. Replies
that cannot be matched are logged at `Debug`.

### Operating the reply topic :gear:

- Size it by client instances. Fewer partitions than instances costs throughput.
- Give it a short `retention.ms`. A reply is of no use once its timeout has passed.
- A request that could not be sent before its caller timed out stays queued in the producer and is
  delivered when the broker comes back. The expiry check on the responder covers that case. To stop
  such a request from leaving at all, set `message.timeout.ms` on the request producer close to your
  reply timeout.

### Tracing :globe_with_meridians:

A request and its reply belong to one trace, on the failure path too. The request carries its trace
context in its headers and the replier hands that context on to the reply, so the reply joins the
trace even when it is produced outside the processing of the request, as an error reply is.

### Not included :no_entry_sign:

- Scatter-gather, where one request collects replies from several responders.
- Transactions spanning request and reply.
- The original answer for a duplicate that an idempotency check suppressed. The duplicate gets an
  error reply instead.
- The retry topic on a request-reply worker.

| [Go Back](/docs/Usage.md) |
|---------------------------|
