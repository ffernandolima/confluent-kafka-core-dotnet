| [Main](/README.md) > [Usage](/docs/Usage.md) > Retry and Dead Letter Topics |
|-----------------------------------------------------------------------------|

### Retry and Dead Letter Topics :repeat::envelope_with_arrow:

A worker can pass a message it failed to process to a retry topic, to a Dead Letter Topic (DLT), or to one after the other. This page describes what is produced, where it goes and in which order things happen. The setup is shown on the [Workers](/docs/Core/Workers.md) page.

### When a Handler Throws :boom:

The steps below run in this order for a message whose handler threw:

1. Blocking retry. When `EnableRetryOnFailure` is on, the `IRetryHandler<TKey, TValue>` calls the handlers again inside the same processing slot, as described in [Blocking Retry](/docs/Retry/PollyBlockingRetry.md). All handlers of the worker run again on every attempt. The next steps start only when the retry handler gives up or does not retry the exception.
2. Retry topic. When `EnableRetryTopic` is on and the exception passes `RetryTopicExceptionFilter` and `RetryTopicExceptionTypeFilters`, the message is produced to the retry topic.
3. Dead letter topic. When step 2 did not apply and `EnableDeadLetterTopic` is on, the message is produced to the DLT.
4. `IConsumeResultErrorHandler<TKey, TValue>`. When one is set, it is called last, whatever happened in steps 2 and 3.

A message goes to the retry topic or to the DLT, never to both in the same pass. A failure to produce to either topic is logged and nothing else is tried, so a message that could not reach the retry topic does not fall through to the DLT.

Committing is a separate decision. The offset of the faulted message is committed only when `CommitFaultedMessages` is on, as described in the worker configuration table.

### Topic Names :label:

| Topic                 | Written by                              | Name                                         | Replaced by                                |
|-----------------------|-----------------------------------------|----------------------------------------------|--------------------------------------------|
| Retry topic           | The worker's retry producer             | Source topic + `.Retry`                      | `DefaultTopic` of the retry producer       |
| DLT of a worker       | The worker's dead letter producer       | Source topic + `.DeadLetter`                 | `DefaultTopic` of the dead letter producer |
| DLT of a retry worker | The retry worker's dead letter producer | `SourceTopic` of the message + `.DeadLetter` | `DefaultTopic` of the dead letter producer |
| DLT of a consumer     | The consumer's dead letter producer     | Consumed topic + `.DeadLetter`               | `DefaultTopic` of the dead letter producer |

A custom name has to keep the suffix. Passing a retry producer whose `DefaultTopic` does not end with `.Retry`, or a dead letter producer whose `DefaultTopic` does not end with `.DeadLetter`, throws a `KafkaProducerConfigException`. The consumer of a retry worker is checked in the same way: every topic it subscribes to or is assigned must end with `.Retry`, otherwise a `KafkaConsumerConfigException` is thrown.

When the consumer of a retry worker has no subscription and no assignment, the retry worker subscribes on start to the `DefaultTopic` of its source producer plus `.Retry`, provided that `DefaultTopic` is set.

### The Round Trip :repeat:

1. The worker fails to process a message from the source topic. It adds the `X-Retry-Group-Id` header and produces a `KafkaMetadataMessage` to the retry topic.
2. The retry worker consumes it and waits until `RetryTopicDelay` has passed since the timestamp of that message. The default is 1 minute. The wait takes place inside one of the retry worker's processing slots.
3. The retry worker reads `X-Retry-Count`, which counts as zero when the header is missing, and adds one.
4. If the result is not above `RetryCount`, whose default is `1`, the retry worker writes the new count to the header and produces the original key and value to the source topic. That is the message's `SourceTopic`, or the `DefaultTopic` of the source producer when one is set.
5. Otherwise the retries are used up. The message is produced to the retry worker's DLT when its `EnableDeadLetterTopic` is on. When it is off, the message is logged and dropped.

The headers of the original message travel with it on every hop.

The message returns to the source topic as a new record, so Kafka delivers it to every consumer group subscribed to that topic, including the groups that had already processed it. Workers of this library tell the cases apart with the two headers:

- A worker with `EnableIdempotency` off handles the message when it has no `X-Retry-Group-Id` header or when the header equals the `GroupId` of the worker's consumer. A worker in any other group skips the message and commits it.
- A worker with `EnableIdempotency` on, in the group named by the header, skips the idempotency check when the message also carries `X-Retry-Count`. This is what lets a retried message through although its id is already stored. In any other group the idempotency check runs as usual, and it stops the message while its id is still stored.

Consumers that are not workers of this library, a plain `IKafkaConsumer<TKey, TValue>` included, do not look at these headers and receive the retried message as a new one.

The retry worker is a worker as well and applies the first rule to the retry topic: with `EnableIdempotency` off it handles a message only when `X-Retry-Group-Id` equals the `GroupId` of its own consumer. Give the retry worker's consumer the same `GroupId` as the worker it retries for. In another group, and with `EnableIdempotency` off, it skips every message and commits it.

### Headers :envelope:

| Header             | Set by                                                               | Value                                         | Used for                                                                                  |
|--------------------|----------------------------------------------------------------------|-----------------------------------------------|-------------------------------------------------------------------------------------------|
| `X-Retry-Group-Id` | The worker, when it produces to the retry topic                      | `GroupId` of the worker's consumer            | Deciding which consumer group a retried message is meant for.                             |
| `X-Retry-Count`    | The retry worker, when it sends the message back to the source topic | How many times the message has been sent back | Comparing against `RetryCount`, and skipping the idempotency check for a retried message. |

### The Payload :package:

Retry topics and DLTs carry a `Message<byte[], KafkaMetadataMessage>`. The key holds the bytes of the original key. The value has these fields:

| Field             | Content                                                                                                                                                                    |
|-------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `Id`              | A new `Guid` for every message produced to a retry topic or a DLT.                                                                                                         |
| `SourceId`        | The id of the original message, taken from the consumer's message id handler. A worker fills it. A consumer's own DLT leaves it empty.                                     |
| `SourceTopic`     | The topic the original message was consumed from.                                                                                                                          |
| `SourceGroupId`   | The `GroupId` of the consumer that read it.                                                                                                                                |
| `SourcePartition` | The partition of the original message.                                                                                                                                     |
| `SourceOffset`    | The offset of the original message.                                                                                                                                        |
| `SourceKey`       | The original key as bytes.                                                                                                                                                 |
| `SourceValue`     | The original value as bytes.                                                                                                                                               |
| `SourceKeyType`   | The assembly-qualified name of the consumer's key type.                                                                                                                    |
| `SourceValueType` | The assembly-qualified name of the consumer's value type.                                                                                                                  |
| `ErrorCode`       | `ErrorCode.Unknown` when a handler failed. For a consumer's own DLT, the code of the consume error.                                                                        |
| `Reason`          | When a handler failed, the message of the exception and of each inner exception, innermost first, one per line. For a consumer's own DLT, the reason of the consume error. |

There is no built-in serializer for `KafkaMetadataMessage`, so the retry producer and the dead letter producers need a value serializer, and the consumer of the retry worker needs the matching deserializer. The samples on the Workers page use JsonCore for both.

### How Key and Value Become Bytes Again :arrows_counterclockwise:

A worker holds the deserialized key and value, so it serializes them again before it fills `SourceKey` and `SourceValue`. It looks for a serializer starting from the deserializer of its consumer, separately for the key and for the value:

1. The deserializer itself, when the same object also implements `ISerializer<T>`. The JsonCore, Newtonsoft.Json and protobuf-net serializers of this library do.
2. For an asynchronous deserializer, the deserializer itself when it also implements `IAsyncSerializer<T>`. The Schema Registry serializers of this library do.
3. Otherwise the built-in serializer of the type, which exists for `Null`, `Ignore`, `int`, `long`, `string`, `float`, `double` and `byte[]`.

When none of the three applies, the field stays `null`. A custom deserializer for one of your own types that is not also a serializer therefore yields a `null` `SourceValue`, and the retry worker sends a message with a `null` value back to the source topic.

### Dead Letter Topic on a Consumer :inbox_tray:

A consumer used without a worker has a DLT of its own, enabled with `EnableDeadLetterTopic` and `WithDeadLetterProducer` on the consumer. It covers messages whose consumption failed, and it comes after the consumer's blocking retry. When `Consume` or `ConsumeBatch` ends with a `ConsumeException`, the consumer produces the raw key and value to the DLT, commits the offset after the failed message and rethrows the exception.

| [Go Back](/docs/Usage.md) |
|---------------------------|