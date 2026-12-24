| [Main](/README.md) > Installation |
|-----------------------------------|

### Installation :hammer_and_wrench:

1. **Confluent.Kafka.Core**  
   For building Kafka producers, consumers and workers. This package includes the core functionalities necessary to interact with Kafka.
   ```bash
   dotnet add package Confluent.Kafka.Core
   ```

2. **Confluent.Kafka.Core.Abstractions**  
   **Note:** This package does not need to be installed directly, as it will be included with the other packages. It provides the interfaces and abstractions used throughout the Kafka Core library.

3. **Confluent.Kafka.Core.Idempotency.Redis**  
   For skipping messages whose id was already seen, using Redis as the backing store (Idempotent Consumer). The [Idempotency](/docs/Idempotency/RedisIdempotency.md) page describes what the check covers and where it stops.
   ```bash
   dotnet add package Confluent.Kafka.Core.Idempotency.Redis
   ```

4. **Confluent.Kafka.Core.Retry.Polly**  
   For managing blocking retries using the Polly library. This package helps implement resilience strategies in message processing.
   ```bash
   dotnet add package Confluent.Kafka.Core.Retry.Polly
   ```

5. **Confluent.Kafka.Core.OpenTelemetry**  
   For integrating with OpenTelemetry, enabling tracing and monitoring of Kafka operations in distributed systems.
   ```bash
   dotnet add package Confluent.Kafka.Core.OpenTelemetry
   ```

6. **Confluent.Kafka.Core.Serialization.JsonCore**  
   For integrating with the System.Text.Json (JsonCore) library for message serialization and deserialization. This is useful for working with JSON data in Kafka.
   ```bash
   dotnet add package Confluent.Kafka.Core.Serialization.JsonCore
   ```

7. **Confluent.Kafka.Core.Serialization.NewtonsoftJson**  
   For integrating with Newtonsoft.Json (Json.NET) for message serialization and deserialization. This package offers flexibility for working with complex JSON structures.
   ```bash
   dotnet add package Confluent.Kafka.Core.Serialization.NewtonsoftJson
   ```

8. **Confluent.Kafka.Core.Serialization.ProtobufNet**  
   For integrating with Protobuf-net for message serialization and deserialization. This package is ideal for efficient binary serialization.
   ```bash
   dotnet add package Confluent.Kafka.Core.Serialization.ProtobufNet
   ```

9. **Confluent.Kafka.Core.Serialization.SchemaRegistry.Avro**  
   For integrating with Avro serialization and schema management through a schema registry. This enables efficient management of Avro schemas in Kafka.
   ```bash
   dotnet add package Confluent.Kafka.Core.Serialization.SchemaRegistry.Avro
   ```

10. **Confluent.Kafka.Core.Serialization.SchemaRegistry.Json**  
    For integrating with JSON serialization and schema management through a schema registry. This enables efficient management of JSON schemas in Kafka.
    ```bash
    dotnet add package Confluent.Kafka.Core.Serialization.SchemaRegistry.Json
    ```

11. **Confluent.Kafka.Core.Serialization.SchemaRegistry.Protobuf**  
    For integrating with Protobuf serialization and schema management through a schema registry. This enables efficient management of Protobuf schemas in Kafka.
    ```bash
    dotnet add package Confluent.Kafka.Core.Serialization.SchemaRegistry.Protobuf
    ```

### Supported Frameworks :dart:

Every package targets `netstandard2.0`, `netstandard2.1`, `net8.0`, `net9.0` and `net10.0`.

Projects on .NET 8 or later resolve a matching target directly. Older runtimes that support .NET
Standard 2.0, including .NET Framework 4.6.2 and above, resolve the `netstandard2.0` target instead.

Kafka Core is built against `Confluent.Kafka` 2.15.0, which comes in as a dependency of `Confluent.Kafka.Core.Abstractions`.

Each target references the `Microsoft.Extensions` packages of its own runtime line, so an application is not moved to a newer major by installing Kafka Core:

| Target                                       | `Microsoft.Extensions.*` |
|----------------------------------------------|--------------------------|
| `netstandard2.0`, `netstandard2.1`, `net8.0` | 8.0.x                    |
| `net9.0`                                     | 9.0.x                    |
| `net10.0`                                    | 10.0.x                   |

`System.Text.Json`, used by `Confluent.Kafka.Core.Serialization.JsonCore`, is 10.0.x on every target, because the serializer options builder mirrors the options of that version.

### Additional Notes :spiral_notepad:
- Packages 3 to 11 are add-ons to `Confluent.Kafka.Core` and do not install it. Add `Confluent.Kafka.Core` next to any of them.
- Ensure you have the .NET SDK installed on your machine to run these commands.
- You can also install these packages using the NuGet Package Manager in Visual Studio by searching for each package name.
- After installation, you can start integrating these packages into your Kafka-related .NET project.

| [Go Back](/README.md) |
|-----------------------|