| [Main](/README.md) > [Usage](/docs/Usage.md) > [Serialization](/docs/Serialization/Serialization.md) > protobuf-net |
|---------------------------------------------------------------------------------------------------------------------|

### protobuf-net :outbox_tray:

The protobuf-net integration allows you to leverage the protobuf-net library for serializing and deserializing messages in Kafka producers and consumers. This serializer offers flexibility and control over options for serializing data using protocol buffers to suit your application's needs.

### Installation :hammer_and_wrench:

To install the package and start integrating with protobuf-net:
```bash
dotnet add package Confluent.Kafka.Core.Serialization.ProtobufNet
```

The package references `Confluent.Kafka.Core.Abstractions` only. `AddKafka` and the builders used below come from `Confluent.Kafka.Core`, so that package is required as well.

### Usage and Options Configuration :jigsaw:

There are multiple ways to configure the protobuf-net serializer for your Kafka producer and consumer, allowing you to set the serializer for either the Key, the Value, or both, depending on your use case. The protobuf-net library offers some options for configuring how your messages are serialized using protocol buffers. These options can be passed through the protobuf-net serializer, providing fine-grained control over serialization and deserialization behavior. The options configuration is optional, and if not provided, default options will be assumed internally.

Here's an example for configuring a Kafka producer:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaProducer<Null, Message>((_, builder) =>
        // ...
            builder.WithProtobufNetValueSerializer(builder => 
                builder.WithAutomaticRuntimeMap(true) // Maps object fields and properties automatically
                     /*.With...*/))); // Additional options can be added here
```

And here's an example for configuring a Kafka consumer:

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddKafkaConsumer<Null, Message>((_, builder) =>
        // ...
            builder.WithProtobufNetValueDeserializer(builder => 
                builder.WithAutomaticRuntimeMap(true) // Maps object fields and properties automatically
                     /*.With...*/))); // Additional options can be added here
```

### Configuration Methods :nut_and_bolt:

- `WithProtobufNetSerializer`: Sets the serializer for both the Key and Value.
- `WithProtobufNetKeySerializer`: Sets the serializer for the Key only.
- `WithProtobufNetValueSerializer`: Sets the serializer for the Value only.

- `WithProtobufNetDeserializer`: Sets the deserializer for both the Key and Value.
- `WithProtobufNetKeyDeserializer`: Sets the deserializer for the Key only.
- `WithProtobufNetValueDeserializer`: Sets the deserializer for the Value only.

### Sharing One Serializer :link:

`AddProtobufNetSerializer<T>` registers a serializer for `T` in the container as a singleton, under `serializerKey` or under a default key when none is given. The `WithProtobufNet...` methods look for a registered serializer of the same type and key first. When they find one they use it and ignore the options passed inline. The registered instance is used for serializing and for deserializing.

```C#
// Web
var builder = WebApplication.CreateBuilder(args);

// Non-Web
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddKafka(builder =>
    builder.AddProtobufNetSerializer<Message>((_, builder) =>
                builder.WithAutomaticRuntimeMap(true))
           .AddKafkaProducer<Null, Message>((_, builder) =>
                // ...
                builder.WithProtobufNetValueSerializer()) // Uses the registered serializer
           .AddKafkaConsumer<Null, Message>((_, builder) =>
                // ...
                builder.WithProtobufNetValueDeserializer())); // Uses the same instance
```

A second `AddProtobufNetSerializer<T>` call with the same type and key is ignored.

| [Go Back](/docs/Serialization/Serialization.md) |
|-------------------------------------------------|