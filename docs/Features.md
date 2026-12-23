| [Main](/README.md) > Features |
|-------------------------------|

### Features :bulb:

- **:electric_plug: Plug-and-Play Components**: Instantly integrate powerful components with minimal setup.
- **:link: Seamless Dependency Injection (DI)**: Effortlessly register your services and streamline your application architecture.
- **:gear: Configuration Binding and Standalone Builders**: Read settings from `IConfiguration` with `FromConfiguration`, or use the builders without a container. See [Configuration and Builders](/docs/Core/Configuration.md).
- **:warning: Robust Exception Handling**: Ensure your application remains resilient and reliable in the face of errors.
- **:mag: Comprehensive Diagnostics**: Leverage System.Diagnostics for in-depth monitoring and troubleshooting.
- **:globe_with_meridians: Advanced Distributed Tracing**: Gain visibility into your application's flow across services for better observability.
- **:dna: Interception and Mutation**: Modify messages in transit with precision, tailoring behaviors as needed.
- **:package: Efficient Batching**: Optimize message processing with intelligent batching strategies.
- **:envelope_with_arrow: Dead Letter Topic (DLT) Implementation**: Handle message failures gracefully, ensuring no data is lost. See [Retry and Dead Letter Topics](/docs/Core/RetryAndDeadLetter.md).
- **:repeat: Non-Blocking Retry Topic Implementation**: Effortlessly manage message retries without blocking the processing pipeline, ensuring that your application maintains high throughput and responsiveness. See [Retry and Dead Letter Topics](/docs/Core/RetryAndDeadLetter.md).
- **:repeat: Customizable Blocking Retry Pattern**: Tailor your retry logic with precision, choosing from various blocking strategies that fit your specific use cases while ensuring reliable message processing. Choose from Immediate, Regular, Exponential, and more.
- **:stop_sign: Graceful Shutdown**: Safely terminate processes without losing in-flight messages.
- **:recycle: Idempotent Consumer Pattern**: Guarantee that message processing is safe and repeatable, preventing duplicate actions.
- **:left_right_arrow: Request-Reply**: Send a request and await its answer, for the times a caller genuinely cannot continue without it.
- **:outbox_tray: Support for Multiple Serializers**: Easily switch between various serialization formats based on your requirements.
- **:scroll: Schema Registry Support**: Seamlessly integrate with schema registries for better data governance.
- **:computer: Broad Compatibility**: Targets `netstandard2.0`, `netstandard2.1`, `net8.0`, `net9.0` and `net10.0`, so it runs on current .NET and stays reachable from older runtimes, including .NET Framework, through .NET Standard.

| [Go Back](/README.md) |
|-----------------------|