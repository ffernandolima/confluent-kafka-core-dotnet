# Changelog

## Unreleased

### Added

- `RedeliverFaultedMessages` on the worker and the retry worker, off by default, with
  `WithRedeliverFaultedMessages`. A faulted message that reached neither the retry topic nor the dead
  letter topic is read again: the worker seeks its partition back to it, and neither the message nor
  the later messages of the partition are committed until it is processed. This also covers a retry
  or dead letter message that could not be produced. `FaultedMessageRedeliveryDelay`, 5 seconds by
  default, is the wait before the worker fetches again. The setting cannot be combined with
  `CommitFaultedMessages`, and a request-reply worker refuses it.

### Changed

- A message whose processing is cancelled because the worker is stopping is no longer handled as a
  failure. It is left uncommitted, whatever `CommitFaultedMessages` says, and it reaches neither the
  retry topic, the dead letter topic nor the error handler, so it is delivered again when a worker
  starts. The later messages of its partition that were already dispatched are not committed either.
  A request-reply worker sends no error reply for such a request. Processing cancelled for another
  reason is still a failure.
- `IKafkaConsumerWorkerConfig`, `IKafkaConsumerWorkerConfigBuilder`, `IKafkaRetryConsumerWorkerConfig`
  and `IKafkaRetryConsumerWorkerConfigBuilder` gained the members of the redelivery settings. Code
  that implements one of these interfaces has to add them.
- `IKafkaProducerBuilder<TKey, TValue>.Build()` and `IKafkaConsumerBuilder<TKey, TValue>.Build()` return
  `IKafkaProducer<TKey, TValue>` and `IKafkaConsumer<TKey, TValue>` on every target. On `netstandard2.0`
  and `netstandard2.1` they were declared to return `IProducer<TKey, TValue>` and
  `IConsumer<TKey, TValue>`, so a library compiled against those targets failed with a
  `MissingMethodException` when it ran on .NET 8 or later, where the method had another signature.
  Nothing changes on `net8.0` and later. Code compiled against the .NET Standard targets has to be
  compiled again, and it no longer needs the cast.
- Each target references the `Microsoft.Extensions` packages of its own runtime line: 8.0.x on
  `netstandard2.0`, `netstandard2.1` and `net8.0`, 9.0.x on `net9.0` and 10.0.x on `net10.0`. Every
  target used to reference 10.0.11, which moved an application on .NET 8 or .NET 9 to the 10.x
  packages. An application that relied on the 10.x versions arriving through Kafka Core has to
  reference them itself. `System.Text.Json` stays at 10.0.16 on every target.
- `Confluent.Kafka.Core` references `System.Diagnostics.DiagnosticSource` 9.0.23 on the targets
  below .NET 9, for the tracing and metrics APIs it uses. The package used to arrive through
  `Microsoft.Extensions` 10.
- Packages are published when a GitHub release is published, and no longer by every push to `main`.
  The `build-and-publish` workflow checks that the release tag is `v` followed by the package
  version, runs the tests and then pushes the packages, in a `nuget` environment that can require an
  approval. The README describes the steps.
- `global.json` selects the .NET 10 SDK, and the images of `docker-compose.yml` are pinned to the
  versions the tests were verified against: Kafka and Schema Registry 8.0.0, Redis 8.0.2 and Control
  Center 7.9.1.
- The build validates each package against its last release and its targets against one another
  (`EnablePackageValidation`, baseline 2.1.0). A breaking change to the public API now fails the
  build unless it is recorded in the `CompatibilitySuppressions.xml` of the project. The intended
  changes since 2.1.0 are recorded there.

### Fixed

- A consumer with `EnableRetryOnFailure` no longer reads the next record when an interceptor throws.
  With `EnableInterceptorExceptionPropagation` on, the exception was retried by reading again, so the
  record the interceptor rejected was skipped.
- A worker keeps its consumer in the group while every processing slot is busy. It used not to poll
  until a slot was free, so a handler that ran longer than `max.poll.interval.ms` had its consumer
  removed from the group: the offset of the message could no longer be committed and the message was
  delivered again. The worker now pauses its partitions and keeps polling, also while it waits for
  the messages in flight at shutdown.
- The retry worker no longer sends a message back to its source topic before `RetryTopicDelay` has
  passed when it is stopped during the wait. The message stays on the retry topic and is read again.
- A message that was still waiting for a processing slot when the worker stopped is no longer sent to
  the retry topic or the dead letter topic.
- A builder whose `Build` is rejected disposes the components it was given: the consumer, the
  producers and the idempotency handler of a worker or a retry worker, the producer and the reply
  consumer of a request client, the producer of a replier, the consumer and the replier of a
  request-reply worker, and the dead letter producer of a consumer. They used to stay open, because
  only the built object disposes them. An instance given to a builder whose `Build` threw can no
  longer be reused.
- The links of the README work on nuget.org. They were relative to the repository, and the README is
  also the page of each package there.

## 2.2.0

### Added

- **Request-reply.** Send a request and wait for its answer. See
  [docs/RequestReply](docs/RequestReply/RequestReply.md), which leads with when not to use it.
- `IKafkaRequestClient<TKey, TValue, TReply>`, built with `KafkaRequestClientBuilder` or registered with
  `AddKafkaRequestClient`. The client runs its own loop to read replies, so it needs no generic host and
  works in a console application. A failure on the responder surfaces as `KafkaReplyException`, and the
  timeout of a call covers the send as well as the wait.
- `IKafkaReplier<TReply>`, built with `KafkaReplierBuilder` or registered with `AddKafkaReplier`: the
  reply mechanic on its own, usable from a consumer loop with no worker involved.
- `IKafkaReplyHandler<TKey, TValue, TReply>`, `KafkaRequestReplyConsumerWorkerBuilder` and
  `AddKafkaRequestReplyConsumerWorker` for the worker path, which also replies with the error once
  processing has failed. `WithPollyRetryHandler` and `WithRedisIdempotencyHandler` are available on its
  builder.
- `KafkaRequestClientConfig` and `KafkaReplierConfig`, each with a configuration builder that reads from
  `IConfiguration`.
- `KafkaReplyHeaderNames`, defaulting to `X-Correlation-Id`, `X-Reply-Topic`, `X-Reply-Partition`,
  `X-Reply-Expires-At` and `X-Reply-Error`.
- Request expiry. Each request carries the moment its caller stops waiting, and a responder skips one
  that is past it by more than `RequestExpiryTolerance` (30 seconds by default).

Replies are routed by assigned partition, not by consumer group. The client never subscribes and never
commits, so no consumer group is registered on the broker: none is left behind by each restart, no
rebalance holds replies up, and no reply can arrive before the consumer has a position.

Known limits: scatter-gather, transactions and the retry topic on a request-reply worker are not
covered. A duplicate that an idempotency check suppresses gets an error reply, not the answer of the
first delivery.

- `IReleasableIdempotencyHandler<TKey, TValue>`, an optional extension of
  `IIdempotencyHandler<TKey, TValue>` for a handler that can forget a message. The Redis handler
  implements it.
- `RetrySpecification.UnresolvedExceptionTypeFilters` lists the exception type filters that did not
  resolve to a type. The Polly retry handler, and a worker with the retry topic enabled, log them once
  as a warning. They used to be ignored without notice. A type from outside the core library has to be
  given by its assembly-qualified name.
- `IKafkaConsumerWorkerConfigBuilder.WithEnableMessageOrderGuarantee`. `EnableMessageOrderGuarantee` was
  the one worker setting with no `With*` method, so it could only be set on the config object or bound
  from `IConfiguration`. An implementation of that interface outside this library has to add the method.
- Every package now carries the repository README, and a `.snupkg` symbol package is built next to it.
  The symbols point at the exact commit through Source Link, so a debugger can step into the library.

### Changed

- `IKafkaBuilder` gained `AddKafkaRequestClient`, `AddKafkaReplier` and
  `AddKafkaRequestReplyConsumerWorker`. An implementation of that interface outside this library has to
  add them.
- `System.Text.Json` is now 10.0.16, which fixes CVE-2026-128145 and CVE-2026-136570.
- A worker and a retry worker are rejected when they are built if the `DefaultTimeout` of their
  consumer is not above zero. Zero is its default, and a worker polling for that long read nothing.
  Set `WithDefaultTimeout(...)` on the consumer. The request-reply worker already had this rule. The
  failure is a `KafkaConsumerWorkerConfigException` or a `KafkaRetryConsumerWorkerConfigException`.
- A worker with `EnableRetryTopic` or `EnableDeadLetterTopic`, and a retry worker with
  `EnableDeadLetterTopic`, is rejected when it is built if no serializer can be derived from the key
  or value deserializer of its consumer. The retry or dead letter message used to be produced with a
  null key or value, so the payload was lost. Use a deserializer that is also a serializer, as the
  ones in this library are.
- A message whose processing ended cancelled is handled as a failed message. The error handler
  receives the `OperationCanceledException` where it used to receive `null`, the retry topic applies
  to it, and a request-reply worker replies with the error.
- **Source-breaking.** `KafkaRetryConsumerWorkerServiceCollectionExtensions` moved from the
  `Confluent.Kafka.Core.Hosting.Retry` namespace to `Microsoft.Extensions.DependencyInjection`, where
  every other `Add*` extension already is. A file that calls `services.AddKafkaRetryConsumerWorker(...)`
  now needs `using Microsoft.Extensions.DependencyInjection;`, and a reference to the class by its full
  name has to be updated. An assembly compiled against an earlier version has to be recompiled.
  `IKafkaBuilder.AddKafkaRetryConsumerWorker` is not affected.
- The message of a validation exception now lists each failed rule on its own line, after the sentence
  it already had. It used to say only that validation had failed, and the rules had to be read from
  `Results`. This applies to `KafkaConsumerConfigException`, `KafkaProducerConfigException`,
  `KafkaConsumerWorkerConfigException`, `KafkaRetryConsumerWorkerConfigException`,
  `KafkaRequestClientConfigException`, `KafkaReplierConfigException`, `TopicPartitionException`,
  `AsyncLockOptionsException`, `PollyRetryHandlerOptionsException` and
  `RedisIdempotencyHandlerOptionsException`. `Results` is unchanged.

### Fixed

- A consumer can be disposed after `Close()`. `Dispose` used to throw `ObjectDisposedException` there,
  which broke the usual pattern of closing inside a `using` block. `Close()` now completes the disposal,
  and a close that fails no longer stops `Dispose` from releasing the handle.
- A worker registered with a `workerKey` is now started by the host. Its hosted service was registered
  under the key, where the host does not look, so the worker never ran. This applies to
  `AddKafkaConsumerWorker` and `AddKafkaRetryConsumerWorker`.
- `IKafkaBuilder.AddKafkaProducer` now registers the producer under the given `producerKey`. It used to
  ignore the key.
- The `process` span of a message whose processing failed is now ended, with an error status. It used
  to be left open and was never exported.
- The retry count header is read and written with the invariant culture.
- The retry worker republishes every message on its retry topic. It used to skip, and never
  republish, a message from a source worker whose consumer group differed from its own, which is the
  setup the documentation shows.
- `ConsumeBatch` returns the messages it has already read when a later read fails, and throws that
  failure on the next call. The messages used to be dropped although the consumer had moved past
  them.
- A message whose processing ended cancelled while a trace listener was active is sent to the retry
  topic or the dead letter topic. Handling it used to fail before either message was produced.
- With idempotency enabled, a message whose processing failed is no longer skipped as already
  processed when it is delivered again. This needs a handler that implements
  `IReleasableIdempotencyHandler<TKey, TValue>`.
- The Redis idempotency handler keeps expiring old message ids after an expiration pass fails. One
  error used to stop the expiration until the handler was created again.
- A worker that processes in parallel no longer keeps one lock in memory for every distinct message
  key it has seen. The lock of a key is dropped once nothing holds it or waits on it.
- Messages with equal `byte[]` keys are processed one at a time when `MaxDegreeOfParallelism` is
  above 1. The keys were compared by reference, so two messages with the same key ran side by side.
  This is the key type of the retry worker.
- A processing slot is no longer lost when a message that waits for the lock of its key is cancelled.
- The worker waits `UnavailableProcessingSlotsDelay`, and not `ExceptionDelay`, when its processing
  slots fill up between its check and its poll.
- A consumer with `EnableRetryOnFailure` no longer retries a record that failed to deserialize. The
  retry read the next record, so the failed one was skipped and never reached the dead letter topic.
- A consumer no longer commits past a record whose dead letter message could not be produced.
- A negative delay is rejected when a worker is built. `KafkaConsumerWorkerConfig` and
  `KafkaRetryConsumerWorkerConfig` only rejected an infinite delay, so another negative value passed
  validation and `Task.Delay` threw when the worker waited.
- A negative `RetryCount` is rejected on `KafkaRetryConsumerWorkerConfig`.
- A `DefaultBatchSize` of zero or less is rejected on `KafkaConsumerConfig`. It used to pass validation
  and make `ConsumeBatch()` throw.

## 2.1.0

### Added

- **OpenTelemetry messaging metrics.** All four metrics defined by semantic conventions v1.44.0 are
  emitted from the `Confluent.Kafka.Core` meter: `messaging.client.operation.duration`,
  `messaging.process.duration`, `messaging.client.sent.messages` and
  `messaging.client.consumed.messages`. Both histograms carry the conventions' explicit bucket advice.
- `MeterProviderBuilder.AddKafkaCoreInstrumentation()` in `Confluent.Kafka.Core.OpenTelemetry`,
  mirroring the existing `TracerProviderBuilder` extension.

There is no new configuration. Recording is nearly free while no `MeterProvider` listens, so
registering the meter is the opt-in; `EnableDiagnostics = false` disables tracing and metrics
together. No public interface changed, so this release is additive for implementers as well as callers.

Metrics are recorded independently of the spans, because a span is absent when nothing is listening
and when sampling drops it — metrics derived from one would undercount in proportion to the sampling
rate.

Consumer lag is not included: it is absent from the messaging conventions and cannot be derived
without the broker high-watermark.

## 2.0.0

### Breaking: telemetry attributes renamed

The diagnostics were pinned to OpenTelemetry semantic conventions v1.23.1 and now follow **v1.44.0**.
Eight attribute keys had been deprecated upstream. **Dashboards, alerts and saved queries built on the
old names will silently stop matching** — nothing fails at build or run time.

| Before (v1.23.1) | After (v1.44.0) |
|---|---|
| `messaging.client_id` | `messaging.client.id` |
| `messaging.operation` | `messaging.operation.type`, plus the new `messaging.operation.name` |
| `messaging.kafka.consumer.group` | `messaging.consumer.group.name` |
| `messaging.kafka.destination.partition` | `messaging.destination.partition.id` (now a string) |
| `messaging.kafka.message.offset` | `messaging.kafka.offset` |
| `exception.type`, `exception.message`, `exception.stacktrace` | `error.type`, plus the exception as a span event |
| `network.transport` | removed — no longer part of the Kafka attribute set |
| — | `server.port` added |

Unchanged: `messaging.system`, `messaging.destination.name`, `messaging.message.id`,
`messaging.message.body.size`, `messaging.kafka.message.key`, `messaging.kafka.message.tombstone`,
`server.address`, and the library-specific `messaging.kafka.result.*` / `messaging.kafka.processing.is_error`.

### Breaking: span names, kinds and values

- **Span names are now `{operation} {topic}`**, not `{topic} {operation}`: `publish orders`, not `orders publish`.
- **A pull-based receive is now `ActivityKind.Client`**, not `Consumer`. Only push-based processing stays `Consumer`.
- **`messaging.operation.type` uses the conventions' closed set**, so producing reports `send`, not `publish`.
  `publish` survives as the `messaging.operation.name` value.
- **`server.address` reports the configured bootstrap host**, for example `localhost`, rather than the result
  of a reverse DNS lookup. It also describes a single server rather than every bootstrap entry joined together.
- Attributes that the conventions mark conditionally required are no longer emitted unconditionally, so
  `messaging.kafka.message.tombstone` and `messaging.kafka.result.is_error` appear only when true.

### Breaking: dependency floors

Three of these cross a major version, so consumers pinned to the older majors must upgrade to take this release.

| Package | Before | After |
|---|---|---|
| `StackExchange.Redis` | 2.8.41 | **3.1.13** |
| `System.Text.Json` | 9.0.6 | **10.0.11** |
| `Microsoft.Extensions.*` | 9.0.6 | **10.0.11** |
| `Confluent.Kafka`, `Confluent.SchemaRegistry.Serdes.*` | 2.11.0 | 2.15.0 |
| `protobuf-net`, `protobuf-net.Reflection` | 3.2.52 | 3.3.8 |
| `OpenTelemetry.Api` | 1.12.0 | 1.17.0 |
| `Newtonsoft.Json` | 13.0.3 | 13.0.4 |
| `Polly` | 8.6.1 | 8.7.0 |

The `OpenTelemetry.Api` bump also clears CVE-2026-40894, which made `dotnet restore` fail under
`TreatWarningsAsErrors`.

### Breaking: public API

- Members were added to `IClientConfig`, `IConsumerConfig`, `IClientConfigBuilder`, `IConsumerConfigBuilder`,
  `IConfigurationOptionsBuilder`, `ISchemaRegistryConfigBuilder`, `IJsonSerializerConfigBuilder`,
  `IJsonDeserializerConfigBuilder`, `IJsonSerializerOptionsBuilder` and `IKafkaDiagnosticsManager`. This is a
  compile break for anyone implementing those interfaces; calling them is unaffected.
- `IConfigurationOptionsBuilder.WithSocketManager` is now `[Obsolete]`. StackExchange.Redis 3.x no longer uses
  `SocketManager`, so the setting has no effect.
- XML documentation files are no longer produced or packaged. They contained no documented members.

### Added

- `net10.0` target framework, alongside `netstandard2.0`, `netstandard2.1`, `net8.0` and `net9.0`.
- Configuration surfaced from the upgraded packages: `SaslOauthbearerMetadataAuthenticationType`,
  `SaslOauthbearerSubClaimName`, `MaxPollRecords`, `ShareAcknowledgementMode`, `MaxConnectionsPerServer`,
  `BearerAuthTokenEndpointQuery`, `ValidateBeforeDomainRules`, `AllowDuplicateProperties`,
  `RequestBufferPool`, `ResponseBufferPool`, `SentinelUser`, `SentinelPassword`, `TcpKeepAlive` and
  `HighIntegrity`.
- `IKafkaDiagnosticsManager.StartConsumerActivity` overload accepting an `ActivityKind`.

`CircuitBreaker` and `RetryPolicy` are deliberately not surfaced: StackExchange.Redis marks them
`[Experimental("SER007")]`, and wrapping them would republish an unstable API without its diagnostic.

### Fixed

- **A blocking DNS lookup ran on every span.** `KafkaServersInfo` used the `GetOrAdd` value overload, so the
  cache never prevented the lookup.
- **`messaging.client.id` ignored the configured `ClientId`** and always reported librdkafka's `rdkafka`
  default. The configured value is now used, falling back to `rdkafka` when unset, which is what the broker sees.
- **`server.address` emitted every bootstrap host joined by commas** into an attribute specified as a single
  server address.
- **Message keys of type `byte[]` were recorded as the string `System.Byte[]`.** They are now decoded.
