| [Main](/README.md) > [Usage](/docs/Usage.md) > Producers/Consumers |
|--------------------------------------------------------------------|

### Producers :factory:

Here's an example of how to use a Producer in your application:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaProducer<Null, string>((_, builder) =>
        builder.WithProducerConfiguration(builder =>
            builder.WithBootstrapServers("localhost:9092"))));

 using var serviceProvider = builder.Services.BuildServiceProvider();

 var producer = serviceProvider.GetRequiredService<IKafkaProducer<Null, string>>();

 // Synchronous production of a message
 producer.Produce("test-topic", new Message<Null, string> { Value = "test" });

 // Asynchronous production of a message
 await producer.ProduceAsync("test-topic", new Message<Null, string> { Value = "test" });
```

By default, producers are going to be registered as **Singleton**.

> [!NOTE]
> Disposing a producer flushes it for `DefaultTimeout` first, which is zero unless you set it. A message
> sent with `Produce` and not yet delivered is then dropped. Await `ProduceAsync`, call `Flush`, or set
> `DefaultTimeout` if every message has to leave before the producer goes away.

### Producer Configurations :gear:

Some configurations should be pointed out as they enable custom behaviors:

| Configuration                           | Default         | Description                                                                                                                                                                                                                                    |
|-----------------------------------------|-----------------|------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `DefaultTopic`                          | none            | The topic used by the `Produce` and `ProduceAsync` overloads that take no topic.                                                                                                                                                               |
| `DefaultPartition`                      | `Partition.Any` | The partition used by the `Produce` and `ProduceAsync` overloads that take no partition.                                                                                                                                                       |
| `DefaultTimeout`                        | `TimeSpan.Zero` | How long the producer polls after `Produce` when `PollAfterProducing` is on, and how long it flushes when it is disposed. It is not a timeout for `Produce` or `ProduceAsync`.                                                                 |
| `PollAfterProducing`                    | `false`         | Indicates whether to poll the broker for `DefaultTimeout` after each `Produce` call. `ProduceAsync` does not poll.                                                                                                                             |
| `EnableLogging`                         | `true`          | Enables logging for the producer.                                                                                                                                                                                                              |
| `EnableDiagnostics`                     | `true`          | Enables diagnostics through `System.Diagnostics` for the producer.                                                                                                                                                                             |
| `EnableRetryOnFailure`                  | `false`         | Enables retry logic when message production fails. A `IRetryHandler<TKey, TValue>` should be configured accordingly: the handler is not used while this is `false`, and building the producer fails when this is `true` and no handler is set. |
| `EnableInterceptorExceptionPropagation` | `false`         | Enables the propagation of exceptions thrown by interceptors. When `false`, the exception is logged and the message is still produced. A `IKafkaProducerInterceptor<TKey, TValue>` collection should be configured accordingly.                |

`WithProducerConfiguration` can be called once per producer. A second call throws an `InvalidOperationException`.

### Consumers :zap:

Here's an example of how to use a Consumer in your application:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumer<Null, string>((_, builder) =>
       builder.WithConsumerConfiguration(builder =>
           builder.WithBootstrapServers("localhost:9092")
                  .WithGroupId("test-consumer-group")
                  .WithAutoOffsetReset(AutoOffsetReset.Earliest)
                  .WithDefaultTimeout(TimeSpan.FromSeconds(1)) // How long Consume() and ConsumeBatch() wait
                  .WithTopicSubscriptions(["test-topic"]))));

 using var serviceProvider = builder.Services.BuildServiceProvider();

 var consumer = serviceProvider.GetRequiredService<IKafkaConsumer<Null, string>>();

 // Single consumption
 var consumeResult = consumer.Consume();
 
 // Batch consumption
 var consumeResults = consumer.ConsumeBatch();
```

By default, consumers are going to be registered as **Singleton**.

`Consume()` and `ConsumeBatch()` wait for `DefaultTimeout`, which is zero unless you set it. Set `DefaultTimeout`, or use an overload that takes a timeout or a `CancellationToken`, when the call should wait for messages to arrive.

> [!NOTE]
> Disposing a consumer closes it first, so it leaves its consumer group right away. Calling `Close()`
> yourself and disposing afterwards, as a `using` block does, works too. After either call the consumer
> can no longer be used.

> [!NOTE]
> As of `Confluent.Kafka` 2.15.0, calling `StoreOffset` or `Commit` with an end-of-partition consume result
> throws an `InvalidOperationException`. Consumers only produce such results when `EnablePartitionEof` is set,
> and they are identified by a `null` `Message`. `KafkaConsumerWorker` filters them out before dispatching work,
> so the built-in worker pipeline is unaffected; only code that calls `StoreOffset`/`Commit` directly with the
> result of `Consume()` needs to skip results where `IsPartitionEOF` is `true`.

### Consumer Configurations :gear:

Some configurations should be pointed out as they enable custom behaviors:

| Configuration                           | Default         | Description                                                                                                                                                                                                                                     |
|-----------------------------------------|-----------------|-------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `TopicSubscriptions`                    | none            | The topics the consumer subscribes to when it is built.                                                                                                                                                                                         |
| `PartitionAssignments`                  | none            | The partitions the consumer is assigned when it is built. It cannot be set together with `TopicSubscriptions`.                                                                                                                                  |
| `CommitAfterConsuming`                  | `false`         | Indicates whether to commit offsets after consuming a message. It must stay `false` on the consumer of a worker.                                                                                                                                |
| `DefaultTimeout`                        | `TimeSpan.Zero` | How long `Consume()` and the `ConsumeBatch` overloads without a timeout or a `CancellationToken` wait for messages. A worker polls for this long, so the consumer of a worker must set it above zero.                                           |
| `DefaultBatchSize`                      | `100`           | The batch size used by the `ConsumeBatch` overloads that take no batch size.                                                                                                                                                                    |
| `EnableLogging`                         | `true`          | Enables logging for the consumer.                                                                                                                                                                                                               |
| `EnableDiagnostics`                     | `true`          | Enables diagnostics through `System.Diagnostics` for the consumer.                                                                                                                                                                              |
| `EnableDeadLetterTopic`                 | `false`         | Enables sending failed messages to a dead-letter topic when consumption fails. A dead letter producer should be configured accordingly. See [Retry and Dead Letter Topics](/docs/Core/RetryAndDeadLetter.md).                                   |
| `EnableRetryOnFailure`                  | `false`         | Enables retry logic when message consumption fails. A `IRetryHandler<TKey, TValue>` should be configured accordingly: the handler is not used while this is `false`, and building the consumer fails when this is `true` and no handler is set. |
| `EnableInterceptorExceptionPropagation` | `false`         | Enables the propagation of exceptions thrown by interceptors. When `false`, the exception is logged and the message is still returned. A `IKafkaConsumerInterceptor<TKey, TValue>` collection should be configured accordingly.                 |

`WithConsumerConfiguration` can be called once per consumer. A second call throws an `InvalidOperationException`.

### Batches, Seeking and Lag :package:

`IKafkaConsumer<TKey, TValue>` adds a few members to the `IConsumer<TKey, TValue>` of `Confluent.Kafka`.

`ConsumeBatch` collects messages until the batch is full or the waiting time is over, whichever comes first:

| Overload                                                           | Batch size         | Stops waiting when          |
|--------------------------------------------------------------------|--------------------|-----------------------------|
| `ConsumeBatch()`                                                   | `DefaultBatchSize` | `DefaultTimeout` has passed |
| `ConsumeBatch(int batchSize)`                                      | `batchSize`        | `DefaultTimeout` has passed |
| `ConsumeBatch(TimeSpan timeout)`                                   | `DefaultBatchSize` | `timeout` has passed        |
| `ConsumeBatch(int batchSize, TimeSpan timeout)`                    | `batchSize`        | `timeout` has passed        |
| `ConsumeBatch(CancellationToken cancellationToken)`                | `DefaultBatchSize` | the token is cancelled      |
| `ConsumeBatch(int batchSize, CancellationToken cancellationToken)` | `batchSize`        | the token is cancelled      |

The result may hold fewer messages than the batch size, or none. An `ArgumentException` is thrown when the batch size is zero or less, when the timeout is infinite, and when the token cannot be cancelled, which rules out `CancellationToken.None`.

`SeekBatch` takes consume results and seeks every partition among them back to the lowest offset it finds for that partition, so the same messages are consumed again. It returns the offsets it sought to, and throws an `ArgumentException` for a `null` or empty collection.

`Lag()` returns one `KafkaTopicPartitionLag` for each assigned partition. The lag is the high watermark from `GetWatermarkOffsets` minus the consumer's `Position`, and an unset watermark or position counts as zero.

```C#
// Up to 50 messages, waiting 2 seconds at most
var consumeResults = consumer.ConsumeBatch(50, TimeSpan.FromSeconds(2));

// Up to DefaultBatchSize messages, until the token is cancelled
using var tokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(5));
var otherConsumeResults = consumer.ConsumeBatch(tokenSource.Token);

// Goes back to the first offset of the batch on each partition
if (consumeResults.Any())
{
    var offsets = consumer.SeekBatch(consumeResults);
}

foreach (var lag in consumer.Lag())
{
    Console.WriteLine($"{lag.TopicPartition}: {lag.Lag}");
}
```

### Keyed Registrations :key:

`AddKafkaProducer` and `AddKafkaConsumer` take an optional key, `producerKey` and `consumerKey`. A registration key lets several producers or consumers of the same `TKey` and `TValue` live in the same container:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder =>
                    builder.WithBootstrapServers("localhost:9092")
                           .WithDefaultTopic("orders")),
                producerKey: "orders")
           .AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder =>
                    builder.WithBootstrapServers("localhost:9092")
                           .WithDefaultTopic("payments")),
                producerKey: "payments"));

 using var serviceProvider = builder.Services.BuildServiceProvider();

 var ordersProducer = serviceProvider.GetRequiredKeyedService<IKafkaProducer<Null, string>>("orders");
 var paymentsProducer = serviceProvider.GetRequiredKeyedService<IKafkaProducer<Null, string>>("payments");

 // DefaultTopic is set, so no topic is needed here
 await ordersProducer.ProduceAsync(new Message<Null, string> { Value = "test" });
```

Registration uses `TryAddKeyedSingleton`. A second registration with the same registration key and the same `TKey` and `TValue` is ignored: the first one stays and no exception is thrown. The same holds for two registrations without a key.

Workers and consumers look their parts up the same way. `WithConsumer`, `WithRetryProducer`, `WithDeadLetterProducer` and `WithSourceProducer` also take a key, and they first ask the container for a consumer or producer of the matching types under that key, or without a key when none is given. When one is registered it is used as it is and the configuration passed inline is ignored.

### Interceptors :dna:

An interceptor sees every message before it is produced or after it is consumed, and may change it.

- `IKafkaProducerInterceptor<TKey, TValue>.OnProduce` receives the message, its `TopicPartition` and the producer configuration. It runs before the message is handed to the client, and before missing headers and the timestamp are filled in, so `Headers` may still be `null`.
- `IKafkaConsumerInterceptor<TKey, TValue>.OnConsume` receives the consume result and the consumer configuration. It runs for every result that is returned, including end-of-partition results, whose `Message` is `null`.

Both methods return the context. The value they return is not used, so change the message or the consume result in place.

```C#
public sealed class TenantHeaderInterceptor : IKafkaProducerInterceptor<Null, string>
{
    public IKafkaProducerInterceptorContext<Null, string> OnProduce(IKafkaProducerInterceptorContext<Null, string> context)
    {
        context.Message.Headers ??= new Headers();
        context.Message.Headers.Add("X-Tenant", Encoding.UTF8.GetBytes("tenant-1"));

        return context;
    }
}

public sealed class AuditInterceptor : IKafkaConsumerInterceptor<Null, string>
{
    public IKafkaConsumerInterceptorContext<Null, string> OnConsume(IKafkaConsumerInterceptorContext<Null, string> context)
    {
        if (context.ConsumeResult.Message is not null)
        {
            // Inspect or change the message here.
        }

        return context;
    }
}

builder.Services.AddKafka(builder =>
    builder.AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder =>
                            builder.WithBootstrapServers("localhost:9092"))
                       .WithInterceptor(new TenantHeaderInterceptor()))
           .AddKafkaConsumer<Null, string>((_, builder) =>
                builder.WithConsumerConfiguration(builder =>
                            builder.WithBootstrapServers("localhost:9092")
                                   .WithGroupId("test-consumer-group")
                                   .WithTopicSubscriptions(["test-topic"]))
                       .WithInterceptorsFromAssemblies(typeof(AuditInterceptor).Assembly)));
```

There are three ways to add interceptors, on producers and consumers alike:

| Method                           | Behavior                                                                                                                                                                                                                                |
|----------------------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `WithInterceptor`                | Adds one interceptor. It can be called several times.                                                                                                                                                                                   |
| `WithInterceptors`               | Sets the whole collection. It throws an `InvalidOperationException` when interceptors were already set.                                                                                                                                 |
| `WithInterceptorsFromAssemblies` | Finds every concrete interceptor for the producer's or consumer's key and value types in the given assemblies, creates one instance of each and passes them to `WithInterceptors`. Without arguments it searches every loaded assembly. |

`WithInterceptorsFromAssemblies` creates the instances through the service provider, so constructor parameters are resolved from the container. Without a service provider the type needs a parameterless constructor. A type that cannot be created is left out without an error.

Interceptors run in the order they were added. An exception thrown by one is logged and the remaining ones still run, unless `EnableInterceptorExceptionPropagation` is on, in which case the exception reaches the caller of `Produce` or `Consume`.

### Message Id :label:

Producers, consumers and workers attach a message id to their log entries and to the `messaging.message.id` span attribute. The id comes from a message id handler, a `Func<TValue, object>`.

By default the id is `IMessageValue.Id`, read when the message value implements `IMessageValue` from the `Confluent.Kafka.Core.Models` namespace and the id is not `Guid.Empty`. For any other value there is no id. `WithMessageIdHandler` replaces the default:

```C#
builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumer<Null, Order>((_, builder) =>
        builder.WithConsumerConfiguration(builder => { /*...*/ })
               .WithMessageIdHandler(order => order.Number)));
```

A worker uses the handler of its consumer. The Redis idempotency handler has a message id handler of its own, described on the [Idempotency](/docs/Idempotency/RedisIdempotency.md) page.

### Handler Factories and Client Logs :memo:

`Confluent.Kafka` reports its own logs, errors and statistics through callbacks. When a producer or consumer is built without a callback of a given kind, Kafka Core attaches one that writes to `ILogger`:

| Callback                              | Producer | Consumer | Written as                                       |
|---------------------------------------|----------|----------|--------------------------------------------------|
| Log                                   | Yes      | Yes      | The level of the client's log entry              |
| Error                                 | Yes      | Yes      | `Error`                                          |
| Statistics                            | Yes      | Yes      | `Information`                                    |
| Partitions assigned, revoked and lost | No       | Yes      | `Information`                                    |
| Offsets committed                     | No       | Yes      | `Information`, or `Error` when the commit failed |

These defaults come from a handler factory, `IKafkaProducerHandlerFactory<TKey, TValue>` or `IKafkaConsumerHandlerFactory<TKey, TValue>`, which also supplies the default message id handler. The default factory writes nothing when the producer's or consumer's `EnableLogging` is `false`, or when no `ILoggerFactory` is available.

A callback set on the builder with `WithLogHandler`, `WithErrorHandler`, `WithStatisticsHandler` or one of the partition and offset methods replaces the default of that kind only. To change the defaults as a whole, register a handler factory. It is looked up under the same key as the producer or consumer it serves.

```C#
builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerHandlerFactory<Null, string>((_, builder) =>
                builder.WithEnableLogging(false)) // The default callbacks of this consumer stay silent
           .AddKafkaProducerHandlerFactory<Null, string>(_ => new CustomProducerHandlerFactory()) // Your own IKafkaProducerHandlerFactory<Null, string>
           .AddKafkaConsumer<Null, string>((_, builder) => { /*...*/ })
           .AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder => { /*...*/ })
                       .WithErrorHandler((producer, error) => { /* Replaces the default error callback */ })));
```

A handler factory can also be set on one builder with `WithHandlerFactory`.

| [Go Back](/docs/Usage.md) |
|---------------------------|