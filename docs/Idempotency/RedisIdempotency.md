| [Main](/README.md) > [Usage](/docs/Usage.md) > Idempotency |
|------------------------------------------------------------|

### Idempotency (Redis Provider) :recycle:

The Idempotent Consumer leverages Redis to ensure message processing idempotency. This functionality is especially beneficial in scenarios where avoiding duplicate message processing in Kafka is essential.

By implementing Redis-based idempotency, the Idempotent Consumer can track which messages have been processed using unique identifiers. When a message is received, the consumer checks if it has already been processed based on its identifier. If it has, the consumer skips processing.

> [!NOTE]
> An idempotency handler does nothing until `EnableIdempotency` is turned on. The flag is `false` by default, and adding
> a handler with `WithRedisIdempotencyHandler` does not change it. Workers and Retry Workers each have the flag, set with
> `WithWorkerConfiguration(builder => builder.WithEnableIdempotency(true))`. When the flag is `true` and no handler is
> configured, building the worker fails with a configuration exception.

### What It Does and Where It Stops :triangular_ruler:

Before a message reaches its handlers, the message id is added to a Redis sorted set, on the condition that it is not there yet. When the id was added, the message is handled. When it was already there, the message is skipped and its offset is committed like that of any handled message.

Within `ExpirationInterval`, and while Redis answers, a message id therefore gets through once for each `GroupId` and `ConsumerName` pair. This is duplicate suppression, and it has limits:

- A message whose id is `null`, empty or white space is always handled.
- When Redis fails or the call is cancelled, the message is handled. The error is logged and the check is skipped.
- The id is stored before the handlers run. When they throw or are cancelled, the worker removes it again, so a later delivery of that message is handled. A process that dies between the two leaves the id stored, and that message is then skipped although it was never processed with success. A message that comes back through the [retry topic](/docs/Core/RetryAndDeadLetter.md) of this library is let through without the check by a worker of the consumer group that failed.
- An id otherwise leaves the set by expiring. A background task removes ids older than `ExpirationInterval` and runs every `ExpirationDelay`. After that, the same id is handled again.

### Installation :hammer_and_wrench:

To install the package and start integrating with Redis:
```bash
dotnet add package Confluent.Kafka.Core.Idempotency.Redis
```

The package references `Confluent.Kafka.Core.Abstractions` only. `AddKafka` and the worker builders used below come from `Confluent.Kafka.Core`, so that package is required as well.

### Usage and Configuration :jigsaw:
To configure the idempotency handler, use the `WithRedisIdempotencyHandler` method. This handler can be added to both worker and retry worker for idempotent processing.

To add the Redis idempotency handler to a Kafka worker:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, Message>((_, builder) =>
        // ...
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableIdempotency(true)) // Turns the idempotency handler on
               .WithRedisIdempotencyHandler(builder =>
                   builder.WithRedisClient(builder =>
                       builder.WithEndPoints([EndPointCollection.TryParse("localhost:6379")])
                              .WithAbortOnConnectFail(false)
                              /*.With...*/) // Additional options can be added here
                   .WithHandlerOptions(builder =>
                       builder.WithGroupId("test-group")
                              .WithConsumerName("test-consumer")
                              .WithMessageIdHandler(message => message.Id.ToString())
                              /*.With...*/)))); // Additional options can be added here
```

To add the Redis idempotency handler to a Kafka retry worker:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaRetryConsumerWorker((_, builder) =>
        // ...
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableIdempotency(true)) // Turns the idempotency handler on
               .WithRedisIdempotencyHandler(builder =>
                   builder.WithRedisClient(builder =>
                       builder.WithEndPoints([EndPointCollection.TryParse("localhost:6379")])
                              .WithAbortOnConnectFail(false)
                              /*.With...*/) // Additional options can be added here
                   .WithHandlerOptions(builder =>
                       builder.WithGroupId("test-group")
                              .WithConsumerName("test-consumer")
                              .WithMessageIdHandler(message => message.Id.ToString())
                              /*.With...*/)))); // Additional options can be added here
```

`WithWorkerConfiguration` can be called once per worker, so the other flags of the worker go in the same call.

### Recommended Interface for Message Value :e-mail:

It is strongly recommended to implement the `IMessageValue` interface from the namespace `Confluent.Kafka.Core.Models` within the message value to create a standard and simplify message Id discovery. This interface includes the `Id` property as a `Guid` and can be used with the `MessageIdHandler`. The handler is a `Func<TValue, string>`, so the `Guid` has to be turned into a string, as `message.Id.ToString()` does in the samples.

### Sharing a Handler or a Redis Client :link:

`AddRedisIdempotencyHandler<TKey, TValue>` registers an idempotency handler in the container as a singleton, and `AddRedisClient` does the same for the Redis connection. Both take an optional key and use a default key when none is given. `WithRedisIdempotencyHandler` and `WithRedisClient` look for a registered instance under the same key first. When they find one they use it and ignore the configuration passed inline.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddRedisClient((_, builder) =>
    builder.WithEndPoints([EndPointCollection.TryParse("localhost:6379")])
           .WithAbortOnConnectFail(false));

builder.Services.AddKafka(builder =>
    builder.AddRedisIdempotencyHandler<Null, Message>((_, builder) =>
                builder.WithRedisClient(configureOptions: null) // Uses the registered client
                       .WithHandlerOptions(builder =>
                            builder.WithGroupId("test-group")
                                   .WithConsumerName("test-consumer")
                                   .WithMessageIdHandler(message => message.Id.ToString())))
           .AddKafkaConsumerWorker<Null, Message>((_, builder) =>
                // ...
                builder.WithWorkerConfiguration(builder =>
                            builder.WithEnableIdempotency(true))
                       .WithRedisIdempotencyHandler())); // Uses the registered handler
```

A second registration with the same key is ignored, and for a handler the key and value types count as well. A handler disposes the Redis client it holds when it is disposed, a shared client included.

### Idempotency Handler Configurations :gear:

Some configurations should be pointed out as they enable custom behaviors:

| Configuration        | Description                                                                                                                                                                                   |
|----------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `GroupId`            | The identifier for the consumer group to which this handler belongs. Required.                                                                                                                |
| `ConsumerName`       | The name of the consumer to which this handler belongs. Required.                                                                                                                             |
| `ExpirationInterval` | The duration after which processed messages are considered expired and eligible for removal. Default is `7 days`.                                                                             |
| `ExpirationDelay`    | The delay used by the background task that processes eligible messages for removal. This delay is the period the task waits before checking for new eligible messages. Default is `1 minute`. |
| `MessageIdHandler`   | A function that extracts the unique message Id from the message value. Required: this handler has no default.                                                                                 |
| `EnableLogging`      | Indicates whether logging is enabled for this handler. Default is `true`.                                                                                                                     |

Note: `GroupId` and `ConsumerName` will be used to create a unique key for storing processed messages in Redis, formatted as:
`Idempotency:GroupIds:{GroupId}:Consumers:{ConsumerName}`

Workers that share both values share the set of stored ids. This is how a duplicate is caught when it reaches another instance of the same application.

| [Go Back](/docs/Usage.md) |
|---------------------------|