| [Main](/README.md) > [Usage](/docs/Usage.md) > Blocking Retry |
|---------------------------------------------------------------|

### Blocking Retry (Polly Provider) :repeat:

A flexible retry mechanism is available through Polly, allowing configuration of strategies such as immediate retries, fixed delays, and exponential backoff. This retry handler can be seamlessly integrated into Producers, Consumers, Workers, and Retry Workers through builders, ensuring smooth handling of transient issues.

> [!NOTE]
> A retry handler does nothing until `EnableRetryOnFailure` is turned on. The flag is `false` by default, and adding
> a handler with `WithPollyRetryHandler` does not change it. The section "Turning the Handler On" below shows where to set it.

### Installation :hammer_and_wrench:

To install the package and start integrating with Polly:
```bash
dotnet add package Confluent.Kafka.Core.Retry.Polly
```

The package references `Confluent.Kafka.Core.Abstractions` only. `AddKafka` and the builders used below come from `Confluent.Kafka.Core`, so that package is required as well.

### Turning the Handler On :electric_plug:

Each component has its own `EnableRetryOnFailure` flag, set through its own configuration method:

| Component    | Registration                  | Where the flag is set                                                          | What is retried                                           |
|--------------|-------------------------------|--------------------------------------------------------------------------------|-----------------------------------------------------------|
| Producer     | `AddKafkaProducer`            | `WithProducerConfiguration(builder => builder.WithEnableRetryOnFailure(true))` | A `Produce` or `ProduceAsync` call                        |
| Consumer     | `AddKafkaConsumer`            | `WithConsumerConfiguration(builder => builder.WithEnableRetryOnFailure(true))` | A `Consume` call                                          |
| Worker       | `AddKafkaConsumerWorker`      | `WithWorkerConfiguration(builder => builder.WithEnableRetryOnFailure(true))`   | The handlers of a message                                 |
| Retry Worker | `AddKafkaRetryConsumerWorker` | `WithWorkerConfiguration(builder => builder.WithEnableRetryOnFailure(true))`   | Sending a message back to its source topic, or to the DLT |

While the flag is `false`, the handler is never called, even when one is configured. When the flag is `true` and no handler is configured, building the component fails with a configuration exception.

### Usage and Configuration :jigsaw:

To configure the retry handler, use the `WithPollyRetryHandler` method, which is applied to Producers, Consumers, Workers, and Retry Workers via the builder pattern.

The examples below use a Worker. For another component, replace `AddKafkaConsumerWorker` with the registration from the table above and set the flag where that table says.

These examples illustrate how to configure immediate retries, fixed delays, exponential backoff, and a few other variations that might be useful.

#### Immediate Retry

This example demonstrates an immediate retry strategy, where the operation is retried instantly without any delay between attempts.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithDelayProvider(_ => TimeSpan.Zero) // No delay
                          .WithRetryCount(3) // Retry up to 3 times
                        /*.With...*/)));
```

#### Fixed Delay

This example demonstrates a fixed delay strategy, where retries occur with a consistent 5-second delay between attempts.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithDelayProvider(_ => TimeSpan.FromSeconds(5)) // Fixed 5 seconds delay
                          .WithRetryCount(3) // Retry up to 3 times
                        /*.With...*/)));
```

#### Exponential Backoff

This example demonstrates an exponential backoff strategy, where the delay increases exponentially with each retry attempt, starting with a 100-millisecond delay.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithDelayProvider(retryAttempt => TimeSpan.FromMilliseconds(Math.Pow(2, retryAttempt) * 100)) // Exponential backoff
                          .WithRetryCount(5) // Retry up to 5 times
                        /*.With...*/)));
```

#### Linear Backoff

This example demonstrates a linear backoff strategy, where the delay increases by a constant amount (1 second) after each retry attempt.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithDelayProvider(retryAttempt => TimeSpan.FromSeconds(retryAttempt)) // Linear backoff (1s, 2s, 3s, ...)
                          .WithRetryCount(3) // Retry up to 3 times
                        /*.With...*/)));
```

#### Retry Forever

This example demonstrates a retry forever strategy, where the operation is retried indefinitely with a fixed delay of 1 second between each attempt.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithDelayProvider(_ => TimeSpan.FromSeconds(1)) // 1 second delay between retries
                          .WithRetryCount(int.MaxValue) // Retry indefinitely
                        /*.With...*/)));
```

#### Conditional Retry

This example demonstrates a conditional retry strategy, where retries are only attempted if specific exceptions are thrown, such as `TimeoutException`.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithExceptionFilter(ex => ex is TimeoutException) // Retry only on TimeoutException
                          .WithDelayProvider(_ => TimeSpan.FromSeconds(2)) // 2 seconds delay
                          .WithRetryCount(3) // Retry up to 3 times
                        /*.With...*/)));
```

#### Excluded Exception Types

`WithExceptionTypeFilters` works the other way round: it names the exception types that are never retried. This example retries every exception except `ArgumentException`.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumerWorker<Null, string>((_, builder) =>
        // ... 
        builder.WithWorkerConfiguration(builder =>
            builder.WithEnableRetryOnFailure(true)) // Turns the retry handler on
               .WithPollyRetryHandler(builder => 
                   builder.WithExceptionTypeFilters(["System.ArgumentException"]) // Never retried
                          .WithDelayProvider(_ => TimeSpan.FromSeconds(2)) // 2 seconds delay
                          .WithRetryCount(3) // Retry up to 3 times
                        /*.With...*/)));
```

### Sharing One Handler :link:

`AddPollyRetryHandler<TKey, TValue>` registers a retry handler in the container as a singleton, under `handlerKey` or under a default key when none is given. `WithPollyRetryHandler` looks for a registered handler with the same key and the same `TKey` and `TValue` first. When it finds one it uses it and ignores the options passed inline.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddPollyRetryHandler<Null, string>((_, builder) =>
                builder.WithRetryCount(3)
                       .WithRetryDelay(TimeSpan.FromSeconds(1)))
           .AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder =>
                            builder.WithBootstrapServers("localhost:9092")
                                   .WithEnableRetryOnFailure(true))
                       .WithPollyRetryHandler()) // Uses the registered handler
           .AddKafkaConsumerWorker<Null, string>((_, builder) =>
                // ... 
                builder.WithWorkerConfiguration(builder =>
                            builder.WithEnableRetryOnFailure(true))
                       .WithPollyRetryHandler())); // Uses the same instance
```

A second `AddPollyRetryHandler` call with the same key and the same `TKey` and `TValue` is ignored. A Retry Worker looks for a handler registered for `byte[]` and `KafkaMetadataMessage`.

### Retry Handler Configurations :gear:

| **Configuration**      | **Description**                                                                                                                                       |
|------------------------|-------------------------------------------------------------------------------------------------------------------------------------------------------|
| `RetryCount`           | The number of retry attempts. Default is `1`. It is not used when `Delays` is set.                                                                    |
| `RetryDelay`           | The fixed delay between retries. Default is no delay (`TimeSpan.Zero`). It is what the default `DelayProvider` returns.                               |
| `Delays`               | A sequence of custom delays for retries. Setting it clears `DelayProvider`.                                                                           |
| `DelayProvider`        | A function to provide dynamic delays based on the retry attempt number. Default is a function that returns `RetryDelay`. Setting it clears `Delays`.  |
| `ExceptionTypeFilters` | Exception types that are not retried. See the rules below the table.                                                                                  |
| `ExceptionFilter`      | A function to filter which exceptions should trigger a retry. An exception is retried when the function returns `true`, or when there is no function. |
| `EnableLogging`        | Indicates whether logging is enabled for this handler. Default is `true`.                                                                             |

`ExceptionTypeFilters` lists the exceptions that are not retried:

- A listed type is excluded from retry. Every other exception is retried, as long as `ExceptionFilter` accepts it.
- The match is on the exact type of the exception. A subclass of a listed type is still retried.
- Each name is resolved with `Type.GetType(name, throwOnError: false, ignoreCase: true)`. Types of the .NET core library, such as `System.ArgumentException`, resolve by their full name. Any other type needs its assembly-qualified name, such as `MyApp.Orders.OrderRejectedException, MyApp`. A name that cannot be resolved is dropped without an error and filters nothing.


| [Go Back](/docs/Usage.md) |
|---------------------------|