# Kafka Core :rocket: · [![NuGet Version](https://img.shields.io/nuget/v/Confluent.Kafka.Core)](https://www.nuget.org/packages/Confluent.Kafka.Core)

Kafka Core empowers developers to effortlessly build robust .NET applications on top of Confluent Kafka, focusing on simplicity, maintainability, and extensibility. With intuitive abstractions and builders, it introduces powerful features that enhance functionality and extend the official library's capabilities.

## Status :green_circle::yellow_circle::red_circle:

[![build-and-tests Workflow Status](https://github.com/ffernandolima/confluent-kafka-core-dotnet/actions/workflows/build-and-tests.yml/badge.svg?branch=main)](https://github.com/ffernandolima/confluent-kafka-core-dotnet/actions/workflows/build-and-tests.yml?branch=main)
[![Codacy Badge](https://app.codacy.com/project/badge/Grade/cde90714d28e49c3b121434aa82f2399)](https://app.codacy.com?utm_source=gh&utm_medium=referral&utm_content=&utm_campaign=Badge_grade)

## Quick Start :zap:

Install the core package. It depends on `Confluent.Kafka` 2.15.0 or later and brings it in.

```bash
dotnet add package Confluent.Kafka.Core
```

The program below registers a producer and a worker in a .NET Generic Host application (the `Microsoft.Extensions.Hosting` package), produces one message and prints it when the worker consumes it. It expects a broker on `localhost:9092`, which the `docker-compose.yml` of this repository starts.

```C#
using Confluent.Kafka;
using Confluent.Kafka.Core.Hosting;
using Confluent.Kafka.Core.Producer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaProducer<Null, string>((_, builder) =>
                builder.WithProducerConfiguration(builder =>
                    builder.WithBootstrapServers("localhost:9092")))
           .AddKafkaConsumerWorker<Null, string>((_, builder) =>
                builder.WithConsumer(builder =>
                            builder.WithConsumerConfiguration(builder =>
                                builder.WithBootstrapServers("localhost:9092")
                                       .WithGroupId("quick-start-group")
                                       .WithAutoOffsetReset(AutoOffsetReset.Earliest)
                                       .WithEnableAutoCommit(false)
                                       .WithEnableAutoOffsetStore(false)
                                       .WithDefaultTimeout(TimeSpan.FromSeconds(1))
                                       .WithTopicSubscriptions(["quick-start-topic"])))
                       .WithConsumeResultHandler(new PrintHandler())));

using var host = builder.Build();

await host.StartAsync();

var producer = host.Services.GetRequiredService<IKafkaProducer<Null, string>>();

await producer.ProduceAsync("quick-start-topic", new Message<Null, string> { Value = "Hello, Kafka Core!" });

await host.WaitForShutdownAsync();

public sealed class PrintHandler : IConsumeResultHandler<Null, string>
{
    public Task HandleAsync(ConsumeResult<Null, string> consumeResult, CancellationToken cancellationToken)
    {
        Console.WriteLine(consumeResult.Message.Value);

        return Task.CompletedTask;
    }
}
```

The [Usage](/docs/Usage.md) pages explain each part: [Producers/Consumers](/docs/Core/PubSub.md), [Workers](/docs/Core/Workers.md) and the rest.

## Documentation :open_book:

- [Packages](/docs/Packages.md)
- [Features](/docs/Features.md)
- [Installation](/docs/Installation.md)
- [Usage](/docs/Usage.md)
- [Changelog](/CHANGELOG.md)

## Contributing :handshake:

We welcome contributions to Kafka Core! Please follow these guidelines when contributing:

1. **Fork the repository** and create your branch from `main`.
2. **Make your changes** and ensure that your code adheres to the [C# coding conventions](https://docs.microsoft.com/en-us/dotnet/csharp/programming-guide/inside-a-program/coding-conventions).
3. **Test your changes** thoroughly. **Tests MUST be written** for any new functionality or bug fixes.
4. **Commit your changes** with descriptive commit messages.
5. **Push your branch** and submit a pull request.

Please ensure that your pull request is focused on a single issue and includes relevant tests.

### Running the Tests :test_tube:

Most of the tests talk to real services. `docker-compose.yml` starts them:

```bash
docker compose -f docker-compose.yml up -d
```

| Service           | Port | Used by the tests |
|-------------------|------|-------------------|
| `kafka`           | 9092 | Yes               |
| `schema-registry` | 8081 | Yes               |
| `redis`           | 6379 | Yes               |
| `control-center`  | 9021 | No                |

Give the containers time to become ready. The `build-and-tests` workflow waits until Kafka, Schema Registry and Redis answer before it runs anything.

The test projects target `net8.0`, `net9.0` and `net10.0`, and the workflow runs them once for each:

```bash
dotnet restore
dotnet build --configuration Release --no-restore

dotnet test --framework net8.0 --configuration Release --no-build
dotnet test --framework net9.0 --configuration Release --no-build
dotnet test --framework net10.0 --configuration Release --no-build
```

The workflow adds `--verbosity normal --logger GitHubActions` to each `dotnet test` call. Stop the services when you are done:

```bash
docker compose -f docker-compose.yml down
```

## Authors :man_technologist:

- [ffernandolima](https://github.com/ffernandolima)

We are available through [Issues](https://github.com/ffernandolima/confluent-kafka-core-dotnet/issues) or [Discussions](https://github.com/ffernandolima/confluent-kafka-core-dotnet/discussions).

## License :page_facing_up:

This project is licensed under the MIT License. See the [LICENSE](LICENSE) file for details.

## Donate :heart_hands:

If you would like to show your support for this project, then please feel free to buy me a coffee.

<a href="https://www.buymeacoffee.com/fernandolima" target="_blank"><img src="https://www.buymeacoffee.com/assets/img/custom_images/white_img.png" alt="Buy Me A Coffee" style="height: auto !important;width: auto !important;" ></a>

## Give a Star! :star:

If you like or are using this project to learn or start your solution, please give it a star. Thanks!