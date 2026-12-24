| [Main](/README.md) > [Usage](/docs/Usage.md) > Configuration and Builders |
|---------------------------------------------------------------------------|

### Configuration and Builders :gear:

The samples on the other pages set every value in code and register everything through `AddKafka`. This page covers the two alternatives: reading settings from `IConfiguration`, and using the builders without dependency injection.

### Settings from appsettings.json :page_facing_up:

The configuration builders of producers, consumers, workers and retry workers have a `FromConfiguration(sectionKey)` method. It binds a configuration section to the settings being built, matching the keys of the section to property names. Those are the names in the configuration tables of the [Producers/Consumers](/docs/Core/PubSub.md) and [Workers](/docs/Core/Workers.md) pages, together with the properties inherited from `Confluent.Kafka`, such as `BootstrapServers` and `GroupId`. The options builders of the add-on packages have the same method.

```json
{
  "Kafka": {
    "Producer": {
      "BootstrapServers": "localhost:9092",
      "DefaultTopic": "test-topic",
      "DefaultTimeout": "00:00:05"
    },
    "Consumer": {
      "BootstrapServers": "localhost:9092",
      "GroupId": "test-worker-group",
      "DefaultTimeout": "00:00:01"
    },
    "Worker": {
      "MaxDegreeOfParallelism": 4,
      "EmptyTopicDelay": "00:00:05",
      "EnableLogging": true
    }
  }
}
```

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder =>
                    builder.FromConfiguration("Kafka:Producer")))
           .AddKafkaConsumerWorker<Null, string>((_, builder) =>
                builder.WithConsumer(builder =>
                            builder.WithConsumerConfiguration(builder =>
                                builder.FromConfiguration("Kafka:Consumer")
                                       .WithEnableAutoCommit(false)
                                       .WithEnableAutoOffsetStore(false)
                                       .WithTopicSubscriptions(["test-topic"])))
                       .WithConsumeResultHandler(ConsumeResultHandler.Create())
                       .WithWorkerConfiguration(builder =>
                            builder.FromConfiguration("Kafka:Worker"))));
```

The section is read from the `IConfiguration` registered in the container. A property that is missing from the section keeps its default.

The calls on a configuration builder are applied in the order they are written. A `With...` call placed after `FromConfiguration` overrides the value read from the section. One placed before it is overridden when the section holds the same property.

### Without Dependency Injection :jigsaw:

The builders are public and work without a container. Each one has a static `CreateBuilder` method:

```C#
using var producer = KafkaProducerBuilder<Null, string>.CreateBuilder()
    .WithProducerConfiguration(builder =>
        builder.WithBootstrapServers("localhost:9092"))
    .Build();

await producer.ProduceAsync("test-topic", new Message<Null, string> { Value = "test" });

using var consumer = KafkaConsumerBuilder<Null, string>.CreateBuilder()
    .WithConsumerConfiguration(builder =>
        builder.WithBootstrapServers("localhost:9092")
               .WithGroupId("test-consumer-group")
               .WithAutoOffsetReset(AutoOffsetReset.Earliest)
               .WithTopicSubscriptions(["test-topic"]))
    .Build();

var consumeResult = consumer.Consume(TimeSpan.FromSeconds(1));
```

A worker is built in the same way and driven through its three methods:

```C#
using var worker = KafkaConsumerWorkerBuilder<Null, string>.CreateBuilder()
    .WithConsumer(builder =>
        builder.WithConsumerConfiguration(builder =>
            builder.WithBootstrapServers("localhost:9092")
                   .WithGroupId("test-worker-group")
                   .WithEnableAutoCommit(false)
                   .WithEnableAutoOffsetStore(false)
                   .WithDefaultTimeout(TimeSpan.FromSeconds(1))
                   .WithTopicSubscriptions(["test-topic"])))
    .WithConsumeResultHandler(ConsumeResultHandler.Create())
    .Build();

using var tokenSource = new CancellationTokenSource();

await worker.StartAsync(tokenSource.Token);

// Returns after the token is cancelled and the dispatched messages are finished.
await worker.ExecuteAsync(tokenSource.Token);

await worker.StopAsync(CancellationToken.None);
```

`KafkaRetryConsumerWorkerBuilder.CreateBuilder()` does the same for a retry worker. To run a worker built this way under a host, wrap it in `KafkaConsumerService<TKey, TValue>` or `KafkaRetryConsumerService`, the `BackgroundService` classes that `AddKafkaConsumerWorker` and `AddKafkaRetryConsumerWorker` register.

A few things the container otherwise supplies have to be passed by hand:

| Method                | Without it                                                                                                                                                                                          |
|-----------------------|-----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `WithLoggerFactory`   | Nothing is logged, unless the service provider passed with `WithServiceProvider` holds an `ILoggerFactory`.                                                                                         |
| `WithConfiguration`   | `FromConfiguration` has no configuration to read. Call it before `WithProducerConfiguration`, `WithConsumerConfiguration` or `WithWorkerConfiguration`, because the section is read when those run. |
| `WithServiceProvider` | Registered handlers, serializers, clients and keyed producers or consumers cannot be looked up, and `With...FromAssemblies` creates types with their parameterless constructor.                     |

`CreateBuilder` also accepts a configuration object, such as a `KafkaProducerConfig`, `KafkaConsumerConfig`, `KafkaConsumerWorkerConfig` or `KafkaRetryConsumerWorkerConfig`, for those who prefer object initializers to the fluent calls.

> [!NOTE]
> `Build()` on `IKafkaProducerBuilder<TKey, TValue>` and `IKafkaConsumerBuilder<TKey, TValue>`, the types `CreateBuilder`
> and every `With...` method return, gives `IKafkaProducer<TKey, TValue>` or `IKafkaConsumer<TKey, TValue>` on every
> target. One case differs. On `netstandard2.0` and `netstandard2.1`, `Build()` called on a variable typed as the
> `KafkaProducerBuilder` or `KafkaConsumerBuilder` class is declared to return `IProducer<TKey, TValue>` or
> `IConsumer<TKey, TValue>`, because an override cannot narrow its return type on those targets. The object is the same,
> so cast it, or call `Build()` through the interface.

| [Go Back](/docs/Usage.md) |
|---------------------------|