| [Main](/README.md) > [Usage](/docs/Usage.md) > Workers |
|--------------------------------------------------------|

### Workers :cyclone:

Here's an example of how to use a Worker in your application:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        builder.WithConsumer(builder =>
            builder.WithConsumerConfiguration(builder =>
                builder.WithBootstrapServers("localhost:9092")
                       .WithGroupId("test-worker-group")
                       .WithAutoOffsetReset(AutoOffsetReset.Earliest)
                       .WithEnableAutoCommit(false)
                       .WithEnableAutoOffsetStore(false)
                       .WithDefaultTimeout(TimeSpan.FromSeconds(1))
                       .WithTopicSubscriptions(["test-topic"])))
               .WithConsumeResultHandler(ConsumeResultHandler.Create())));

public sealed class ConsumeResultHandler : IConsumeResultHandler<Null, string>
{
    public static IConsumeResultHandler<Null, string> Create() => new ConsumeResultHandler();

    public Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
    {
        // Add your processing logic here.
        return Task.CompletedTask;
    }
}
```

Some settings of the worker's consumer are not optional:

- `EnableAutoCommit` and `EnableAutoOffsetStore` must be `false`, and `CommitAfterConsuming` must stay `false`. The worker commits and stores offsets itself, after a message has been handled, and building it fails with a `KafkaConsumerConfigException` otherwise. `WithConsumer` sets the three values only when `WithConsumerConfiguration` is not called inside it. The samples call it, so they set the values themselves.
- `DefaultTimeout` must be above zero. The worker polls for that long and the default is zero, so a worker built without it is rejected with a `KafkaConsumerWorkerConfigException`. The same applies to the consumer of a retry worker, with a `KafkaRetryConsumerWorkerConfigException`.

For enabling Dead Letter Topic (DLT) functionality, the following configuration should be added to the setup. This configuration routes faulted messages directly to the DLT for further inspection or handling:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableDeadLetterTopic(true)) // Enables DLT
                .WithDeadLetterProducer(builder =>
                    builder.WithProducerConfiguration(builder =>
                        builder.WithBootstrapServers("localhost:9092"))
                               .WithJsonCoreValueSerializer()))); // Set your desired serializer.
```
Note: When the retry topic is enabled as well, it comes first. A faulted message then reaches this DLT only when its exception is kept away from the retry topic by `RetryTopicExceptionFilter` or `RetryTopicExceptionTypeFilters`. Messages that used up their retry attempts are routed to a DLT by the Retry Worker, which has a DLT configuration of its own, shown further down.

`WithWorkerConfiguration` can be called once per worker, and a second call throws an `InvalidOperationException`. Put every flag of the worker in the same call.

By default, workers are going to be registered as **Singleton**. A worker registered with a `workerKey` gets a `BackgroundService` of its own, so several workers for the same key and value types can run side by side, one per key.

In this configuration, a `BackgroundService` is automatically added and started when the host starts. This worker will run in the background and handle tasks like consuming Kafka messages, ensuring that your application processes data as soon as it's available, without needing manual intervention. For more information on hosted services and background workers, refer to the official [ASP.NET Core Hosted Services documentation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-8.0&tabs=visual-studio).

### Consume Result Handlers :inbox_tray:

A worker needs at least one `IConsumeResultHandler<TKey, TValue>`. Building it without one throws an `InvalidOperationException`. There are three ways to add handlers:

| Method                                    | Behavior                                                                                                                                                                                                                                                   |
|-------------------------------------------|------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `WithConsumeResultHandler`                | Adds one handler. It can be called several times.                                                                                                                                                                                                          |
| `WithConsumeResultHandlers`               | Sets the whole collection. It throws an `InvalidOperationException` when handlers were already set.                                                                                                                                                        |
| `WithConsumeResultHandlersFromAssemblies` | Finds every concrete `IConsumeResultHandler<TKey, TValue>` for the worker's key and value types in the given assemblies, creates one instance of each and passes them to `WithConsumeResultHandlers`. Without arguments it searches every loaded assembly. |

Every handler runs for every message, one after the other, in the order they were added. When one throws, the handlers after it do not run for that attempt.

A handler lives as long as its worker. The worker is a singleton and keeps the handler instances it was built with, so one instance handles every message. With `MaxDegreeOfParallelism` above 1 that instance is called for several messages at the same time and has to be safe for it.

The worker does not ask the container for handlers, so registering an `IConsumeResultHandler<TKey, TValue>` in the service collection has no effect by itself. Dependencies reach a handler in one of two ways:

- `WithConsumeResultHandlersFromAssemblies` creates each handler through the service provider, so constructor parameters are resolved from the container. Without a service provider the handler needs a parameterless constructor. A handler that cannot be created is left out without an error.
- The first parameter of the `AddKafkaConsumerWorker` callback is the `IServiceProvider`. Use it to build or resolve the instance you pass to `WithConsumeResultHandler`.

Because the instance outlives every message, a handler that needs scoped services can take an `IServiceScopeFactory` and open a scope for each message:

```C#
public sealed class OrderHandler : IConsumeResultHandler<Null, string>
{
    private readonly IServiceScopeFactory _scopeFactory;

    public OrderHandler(IServiceScopeFactory scopeFactory) => _scopeFactory = scopeFactory;

    public async Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<IOrderRepository>();

        await repository.SaveAsync(consumeResult.Message.Value, cancellationToken);
    }
}

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        builder.WithConsumer(builder => { /*...*/ })
               .WithConsumeResultHandlersFromAssemblies(typeof(OrderHandler).Assembly)));
```

### Consume Result Error Handler :rotating_light:

An `IConsumeResultErrorHandler<TKey, TValue>` is called for each message whose processing failed. It runs last, after the blocking retry, the retry topic and the dead letter topic had their turn, and it runs whether or not any of them is enabled.

```C#
public sealed class ConsumeResultErrorHandler : IConsumeResultErrorHandler<Null, string>
{
    public Task HandleAsync(ConsumeResult<Null, string> consumeResult, Exception exception)
    {
        // Processing that was cancelled arrives with its OperationCanceledException.
        return Task.CompletedTask;
    }
}

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ...
        builder.WithConsumeResultErrorHandler(new ConsumeResultErrorHandler())));
```

A worker takes one error handler, and a second `WithConsumeResultErrorHandler` call throws an `InvalidOperationException`. The method receives no `CancellationToken`. An exception it throws is logged and the worker carries on.

### Worker Configurations :gear:

Some configurations should be pointed out as they enable custom behaviors:

| Configuration                     | Default   | Description                                                                                                                                                                                                                                                                                                                                                  |
|-----------------------------------|-----------|--------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `MaxDegreeOfParallelism`          | `1`       | The maximum degree of parallelism for message processing.                                                                                                                                                                                                                                                                                                    |
| `EnableLogging`                   | `true`    | Enables logging for the worker.                                                                                                                                                                                                                                                                                                                              |
| `EnableDiagnostics`               | `true`    | Enables diagnostics through `System.Diagnostics` for the worker.                                                                                                                                                                                                                                                                                             |
| `CommitFaultedMessages`           | `false`   | Indicates whether to commit messages that have faulted during processing. When `false`, the faulted message itself is not committed, but the next message of the same partition that succeeds commits a later offset. The faulted message is therefore redelivered only if the worker restarts before that happens, unless `RedeliverFaultedMessages` is on. |
| `RedeliverFaultedMessages`        | `false`   | Indicates whether a faulted message that reached neither the retry topic nor the DLT is read again. See Redelivery of Faulted Messages below. It cannot be enabled together with `CommitFaultedMessages`.                                                                                                                                                    |
| `EnableIdempotency`               | `false`   | Enables a check before each message is handled, so that a message whose id was already seen is skipped (Idempotent Consumer). A `IIdempotencyHandler<TKey, TValue>` should be configured accordingly. What the check covers, and what it does not, is described on the [Idempotency](/docs/Idempotency/RedisIdempotency.md) page.                            |
| `EnableRetryOnFailure`            | `false`   | Enables retry logic when message processing fails. A `IRetryHandler<TKey, TValue>` should be configured accordingly: the handler is not used while this is `false`.                                                                                                                                                                                          |
| `EnableRetryTopic`                | `false`   | Enables retrying messages to a retry topic when message processing fails. A retry producer should be configured accordingly.                                                                                                                                                                                                                                 |
| `RetryTopicExceptionTypeFilters`  | none      | Exception types that are not retried on a retry topic. See the rules below the table.                                                                                                                                                                                                                                                                        |
| `RetryTopicExceptionFilter`       | none      | A function to filter exceptions and decide which ones will be retried on a retry topic. An exception is retried when the function returns `true`, or when there is no function.                                                                                                                                                                              |
| `EnableDeadLetterTopic`           | `false`   | Enables sending failed messages to a dead-letter topic when processing fails. A dead letter producer should be configured accordingly.                                                                                                                                                                                                                       |
| `EnableMessageOrderGuarantee`     | `false`   | Enables guaranteeing the order of message processing. A `MessageOrderGuaranteeKeyHandler` should be configured accordingly.                                                                                                                                                                                                                                  |
| `EmptyTopicDelay`                 | 3 seconds | The delay when a topic has no messages to process.                                                                                                                                                                                                                                                                                                           |
| `NotEmptyTopicDelay`              | 1 second  | The delay when a topic has messages to process.                                                                                                                                                                                                                                                                                                              |
| `UnavailableProcessingSlotsDelay` | 2 seconds | The delay when processing slots are unavailable for message processing. The consumer is polled, with its partitions paused, once per delay.                                                                                                                                                                                                                  |
| `ExceptionDelay`                  | 5 seconds | The delay after the worker fails to consume, or after an unexpected error in its loop. A failing handler does not cause it.                                                                                                                                                                                                                                  |
| `PendingProcessingDelay`          | 1 second  | The delay between two checks for messages still being processed while the worker shuts down.                                                                                                                                                                                                                                                                 |
| `FaultedMessageRedeliveryDelay`   | 5 seconds | The delay before the worker fetches again after it put a faulted message back. It applies when `RedeliverFaultedMessages` is on.                                                                                                                                                                                                                             |

Building the worker fails with a `KafkaConsumerWorkerConfigException` when a flag is on and the part it needs is missing: `EnableIdempotency` without an idempotency handler, `EnableRetryOnFailure` without a retry handler, `EnableRetryTopic` without a retry producer, `EnableDeadLetterTopic` without a dead letter producer, or `EnableMessageOrderGuarantee` without a key handler.

A worker owns the consumer, the producers and the idempotency handler it is given, and disposes them when it is disposed. When building the worker is rejected, the builder disposes them, since no worker exists to do it. Do not reuse an instance given to a builder whose `Build` threw.

`RetryTopicExceptionTypeFilters` lists the exceptions that stay away from the retry topic:

- A listed type is excluded. Every other exception is retried, as long as `RetryTopicExceptionFilter` accepts it.
- The match is on the exact type of the exception. A subclass of a listed type is still retried.
- Each name is resolved with `Type.GetType(name, throwOnError: false, ignoreCase: true)`. Types of the .NET core library, such as `System.ArgumentException`, resolve by their full name. Any other type needs its assembly-qualified name, such as `MyApp.Orders.OrderRejectedException, MyApp`. A name that cannot be resolved is dropped without an error and filters nothing.

With `MaxDegreeOfParallelism` above 1 and a key type other than `Null` or `Ignore`, the worker already takes a lock per message key, so messages that share a key are processed one at a time. `EnableMessageOrderGuarantee` is not needed for that. It lets a `MessageOrderGuaranteeKeyHandler` choose the value the lock is taken on, which is also the way to get the lock when the key type is `Null` or `Ignore`.

### Retry Worker (Non-Blocking Retry) :cyclone::repeat:

In cases where asynchronous retries through a retry topic are necessary, the following configuration enables a separate `BackgroundService` that manages the retry process in the background. This internal worker orchestrates the retry flow by re-sending faulted messages to the source topic for reprocessing. If Dead Letter Topic (DLT) functionality is enabled, messages that have exhausted all retry attempts are automatically routed to the DLT. If asynchronous retries are not needed, this configuration can be omitted. 

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        builder.WithConsumer(builder =>
            builder.WithConsumerConfiguration(builder =>
                builder.WithBootstrapServers("localhost:9092")
                       .WithGroupId("test-worker-group")
                       .WithAutoOffsetReset(AutoOffsetReset.Earliest)
                       .WithEnableAutoCommit(false)
                       .WithEnableAutoOffsetStore(false)
                       .WithDefaultTimeout(TimeSpan.FromSeconds(1))
                       .WithTopicSubscriptions(["test-topic"])))
               .WithConsumeResultHandler(ConsumeResultHandler.Create())
               .WithWorkerConfiguration(builder => 
                   builder.WithEnableRetryTopic(true)) // Enables retry topic
               .WithRetryProducer(builder =>
                   builder.WithProducerConfiguration(builder =>
                       builder.WithBootstrapServers("localhost:9092"))
                              .WithJsonCoreValueSerializer())) // Set your desired serializer.
           .AddKafkaRetryConsumerWorker((_, builder) =>
               builder.WithConsumer(builder =>
                   builder.WithConsumerConfiguration(builder =>
                       builder.WithBootstrapServers("localhost:9092")
                              .WithGroupId("test-retry-worker-group")
                              .WithAutoOffsetReset(AutoOffsetReset.Earliest)
                              .WithEnableAutoCommit(false)
                              .WithEnableAutoOffsetStore(false)
                              .WithDefaultTimeout(TimeSpan.FromSeconds(1))
                              .WithTopicSubscriptions(["test-topic.Retry"])) // The retry topic of the worker above
                          .WithJsonCoreValueDeserializer()) // Set your desired deserializer.
                      .WithSourceProducer(builder =>
                          builder.WithProducerConfiguration(builder =>
                              builder.WithBootstrapServers("localhost:9092")))));
```

By default, retry workers are going to be registered as **Singleton**.

For the two workers to work together:

- The worker produces a faulted message from `test-topic` to `test-topic.Retry`: the source topic plus the `.Retry` suffix. A `DefaultTopic` on the retry producer replaces that name and must end with `.Retry` too.
- The retry worker has to consume that topic. Either subscribe or assign its consumer to it, as the sample does, or leave the consumer without subscription and assignment and set `DefaultTopic` on the source producer: the retry worker then subscribes to `{DefaultTopic}.Retry` when it starts. With neither, the retry worker has no topic to consume. A topic the retry worker's consumer subscribes to must end with `.Retry`.
- The retry worker's consumer can use any `GroupId`. It handles every message on its retry topic, whichever worker's consumer group the message came from.

The source producer writes the message back to the topic it came from. When it has a `DefaultTopic`, that topic is used instead.

How the retry topic and the DLT work, from the headers to the payload, is described in [Retry and Dead Letter Topics](/docs/Core/RetryAndDeadLetter.md).

For enabling Dead Letter Topic (DLT) functionality, the following configuration should be added to the setup. This ensures that messages which have exhausted all retry attempts are routed to the DLT for further inspection or handling:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) => { /*...*/ })
           .AddKafkaRetryConsumerWorker((_, builder) =>
               // ...
               builder.WithWorkerConfiguration(builder =>
                   builder.WithEnableDeadLetterTopic(true)) // Enables DLT
                       .WithDeadLetterProducer(builder =>
                           builder.WithProducerConfiguration(builder =>
                               builder.WithBootstrapServers("localhost:9092"))
                                      .WithJsonCoreValueSerializer()))); // Set your desired serializer.
```
Note: If DLT functionality is not required, this configuration can be omitted, similar to the retry topic configuration. A message that used up its retry attempts is then logged and not sent anywhere.

### Retry Worker Configurations :gear:

Some configurations should be pointed out as they enable custom behaviors:

| Configuration                     | Default   | Description                                                                                                                                                                                                                                                                                                                       |
|-----------------------------------|-----------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `MaxDegreeOfParallelism`          | `1`       | The maximum degree of parallelism for message processing.                                                                                                                                                                                                                                                                         |
| `EnableLogging`                   | `true`    | Enables logging for the retry worker.                                                                                                                                                                                                                                                                                             |
| `EnableDiagnostics`               | `true`    | Enables diagnostics through `System.Diagnostics` for the retry worker.                                                                                                                                                                                                                                                            |
| `CommitFaultedMessages`           | `false`   | Indicates whether to commit messages that have faulted during processing. It behaves as described for the worker.                                                                                                                                                                                                                 |
| `RedeliverFaultedMessages`        | `false`   | Indicates whether a faulted message that did not reach the DLT is read again. It behaves as described for the worker.                                                                                                                                                                                                             |
| `EnableIdempotency`               | `false`   | Enables a check before each message is handled, so that a message whose id was already seen is skipped (Idempotent Consumer). A `IIdempotencyHandler<TKey, TValue>` should be configured accordingly. What the check covers, and what it does not, is described on the [Idempotency](/docs/Idempotency/RedisIdempotency.md) page. |
| `EnableRetryOnFailure`            | `false`   | Enables retry logic when message processing fails. A `IRetryHandler<TKey, TValue>` should be configured accordingly: the handler is not used while this is `false`.                                                                                                                                                               |
| `EnableDeadLetterTopic`           | `false`   | Enables sending failed messages to a dead-letter topic when processing has exhausted all retry attempts. A dead letter producer should be configured accordingly.                                                                                                                                                                 |
| `RetryCount`                      | `1`       | The number of times a message is sent back to its source topic.                                                                                                                                                                                                                                                                   |
| `EmptyTopicDelay`                 | 3 seconds | The delay when a topic has no messages to process.                                                                                                                                                                                                                                                                                |
| `NotEmptyTopicDelay`              | 1 second  | The delay when a topic has messages to process.                                                                                                                                                                                                                                                                                   |
| `UnavailableProcessingSlotsDelay` | 2 seconds | The delay when processing slots are unavailable for message processing. The consumer is polled, with its partitions paused, once per delay.                                                                                                                                                                                       |
| `ExceptionDelay`                  | 5 seconds | The delay after the retry worker fails to consume, or after an unexpected error in its loop.                                                                                                                                                                                                                                      |
| `PendingProcessingDelay`          | 1 second  | The delay between two checks for messages still being processed while the retry worker shuts down.                                                                                                                                                                                                                                |
| `FaultedMessageRedeliveryDelay`   | 5 seconds | The delay before the retry worker fetches again after it put a faulted message back. It applies when `RedeliverFaultedMessages` is on.                                                                                                                                                                                            |
| `RetryTopicDelay`                 | 1 minute  | The delay before retrying message processing on a retry topic. It is counted from the timestamp of the message on the retry topic.                                                                                                                                                                                                |

### Redelivery of Faulted Messages :leftwards_arrow_with_hook:

By default a faulted message that is not committed is still left behind: the next message of its partition that succeeds commits a later offset. With `RedeliverFaultedMessages` on, the worker reads the faulted message again:

- It applies to a message that was handed to neither the retry topic nor the DLT: both are off, the exception is kept away from the retry topic and the DLT is off, or the retry or dead letter message could not be produced. A message that reached one of the two topics is not read again.
- The worker seeks the partition back to the faulted message, waits `FaultedMessageRedeliveryDelay` and fetches again. The partition does not move past the message until it is processed, so a message that can never succeed holds its partition. Combine the setting with a DLT when that must not happen.
- The messages of the same partition that were dispatched after the faulted one are read again with it, and none of them is committed before it. With `MaxDegreeOfParallelism` above 1 a handler can therefore see those messages twice.
- The blocking retry runs first on every delivery, when `EnableRetryOnFailure` is on.
- With `EnableIdempotency` on, the idempotency handler has to implement `IReleasableIdempotencyHandler<TKey, TValue>`, as the Redis one does. Any other handler keeps the id of the faulted message, and the message read again is skipped as already processed.
- When the partition is no longer assigned to the consumer, the worker cannot seek and logs it. The consumer that owns the partition then reads from the committed offset, which is not past the faulted message.

A request-reply worker does not accept the setting.

### Long-Running Handlers :hourglass_flowing_sand:

Kafka removes a consumer from its group when it is not polled for `max.poll.interval.ms` (`MaxPollIntervalMs`, five minutes by default). A worker takes no new message while all its processing slots are busy. It then pauses its partitions and keeps polling the consumer every `UnavailableProcessingSlotsDelay`, so the consumer stays in its group however long a handler runs, and the offsets of the messages being processed can still be committed. Fetching resumes as soon as a slot is free.

Keep `UnavailableProcessingSlotsDelay` and `PendingProcessingDelay` well below `MaxPollIntervalMs`: they are the time between two polls while the worker is busy.

### Graceful Shutdown :stop_sign:

When the host stops, a worker takes no new message and waits for the ones it has already dispatched. Every `PendingProcessingDelay` it commits the ones that completed, runs the failure steps for the ones that faulted and polls the paused consumer, which keeps it in its group. It returns when none is left. The worker puts no timeout on this wait, so a handler that never returns keeps the worker from finishing.

The `CancellationToken` a handler receives is cancelled when the host stops. A handler that does not react to it runs to its end and its message is committed as usual.

Processing that the stop cancelled counts as not done. This covers a handler that threw an `OperationCanceledException` after the stop was requested, a message that was still waiting for a processing slot, and a message of the retry worker that was still waiting for its `RetryTopicDelay`. Such a message is not committed, whatever `CommitFaultedMessages` says, and it reaches neither the retry topic, the DLT nor the error handler. The later messages of its partition that were already dispatched are not committed either, since their offsets would cover it. All of them are delivered again when a worker starts, so a handler may see a message twice across a restart.

Processing that ends as cancelled while the host is running, for instance because the handler threw an `OperationCanceledException` of its own, is handled as a failure with that exception.

| [Go Back](/docs/Usage.md) |
|---------------------------|