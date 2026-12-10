using System;
using System.IO;
using System.Threading;
using Confluent.Kafka;
using Confluent.SchemaRegistry;
using Confluent.SchemaRegistry.Serdes;
using global::Microsoft.Extensions.Configuration;
using global::Microsoft.Extensions.DependencyInjection;
using global::Microsoft.Extensions.Hosting;
using global::Microsoft.Extensions.Options;
using KafkaFlow.Compressor.Gzip;
using KafkaFlow.IntegrationTests.Core.Handlers;
using KafkaFlow.IntegrationTests.Core.Messages;
using KafkaFlow.IntegrationTests.Core.Middlewares;
using KafkaFlow.IntegrationTests.Core.Producers;
using KafkaFlow.Serializer;
using KafkaFlow.Serializer.SchemaRegistry;

namespace KafkaFlow.IntegrationTests.Core;

internal static class Bootstrapper
{
    private static readonly string s_suffix = Guid.NewGuid().ToString("N").Substring(0, 6);

    public static readonly string PauseResumeTopicName = $"test-pause-resume-{s_suffix}";

    public const int MaxPollIntervalMs = 7000;

    public  static readonly string ProtobufTopicName = $"test-protobuf-{s_suffix}";
    public  static readonly string ProtobufSchemaRegistryTopicName = $"test-protobuf-sr-{s_suffix}";
    public  static readonly string JsonSchemaRegistryTopicName = $"test-json-sr-{s_suffix}";
    public  static readonly string JsonTopicName = $"test-json-{s_suffix}";
    public  static readonly string GzipTopicName = $"test-gzip-{s_suffix}";
    public  static readonly string JsonGzipTopicName = $"test-json-gzip-{s_suffix}";
    public  static readonly string ProtobufGzipTopicName = $"test-protobuf-gzip-{s_suffix}";
    public  static readonly string ProtobufGzipTopicName2 = $"test-protobuf-gzip-2-{s_suffix}";
    public  static readonly string AvroTopicName = $"test-avro-{s_suffix}";
    public  static readonly string NullTopicName = $"test-null-{s_suffix}";
    public  static readonly string DefaultParamsTopicName = $"test-default-params-{s_suffix}";
    public  static readonly string DeferredConfigTopicName = $"test-deferred-config-{s_suffix}";

    internal static readonly string ProtobufGroupId = $"consumer-protobuf-{s_suffix}";
    internal static readonly string GzipGroupId = $"consumer-gzip-{s_suffix}";
    internal static readonly string JsonGzipGroupId = $"consumer-json-gzip-{s_suffix}";
    internal static readonly string ProtobufGzipGroupId = $"consumer-protobuf-gzip-{s_suffix}";
    internal static readonly string PauseResumeGroupId = $"consumer-pause-resume-{s_suffix}";
    internal static readonly string AvroGroupId = $"consumer-avro-{s_suffix}";
    internal static readonly string JsonGroupId = $"consumer-json-{s_suffix}";
    internal static readonly string NullGroupId = $"consumer-null-{s_suffix}";
    internal static readonly string DeferredConfigGroupId = $"consumer-deferred-config-{s_suffix}";


    private static readonly Lazy<IServiceProvider> s_lazyProvider = new(SetupProvider);

    public static IServiceProvider GetServiceProvider() => s_lazyProvider.Value;

    private static IServiceProvider SetupProvider()
    {
        var builder = Host
            .CreateDefaultBuilder()
            .ConfigureAppConfiguration(
                (_, config) =>
                {
                    config
                        .SetBasePath(Directory.GetCurrentDirectory())
                        .AddJsonFile(
                            "conf/appsettings.json",
                            false,
                            true)
                        .AddEnvironmentVariables();
                })
            .ConfigureServices(SetupServices)
            .UseDefaultServiceProvider(
                (_, options) =>
                {
                    options.ValidateScopes = true;
                    options.ValidateOnBuild = true;
                });

        var host = builder.Build();
        var bus = host.Services.CreateKafkaBus();
        bus.StartAsync().GetAwaiter().GetResult();

        // Wait partition assignment
        Thread.Sleep(10000);

        return host.Services;
    }

    private static void SetupServices(HostBuilderContext context, IServiceCollection services)
    {
        var kafkaBrokers = context.Configuration.GetValue<string>("Kafka:Brokers");
        var schemaRegistryUrl = context.Configuration.GetValue<string>("SchemaRegistry:Url");

        ConsumerConfig defaultConfig = new()
        {
            Acks = Confluent.Kafka.Acks.All,
            AllowAutoCreateTopics = false,
            AutoCommitIntervalMs = 5000,
            AutoOffsetReset = Confluent.Kafka.AutoOffsetReset.Latest,
            LogConnectionClose = false,
            ReconnectBackoffMs = 1000,
            ReconnectBackoffMaxMs = 6000
        };

        // Values used by the cluster configured with WithDeferredConfig, only resolved after the container is built
        services.Configure<DeferredConfigOptions>(context.Configuration.GetSection("Kafka"));
        services.Configure<DeferredConfigOptions>(
            options =>
            {
                options.Topic = DeferredConfigTopicName;
                options.GroupId = DeferredConfigGroupId;
            });

        services.AddKafka(
            kafka =>
            {
                kafka.UseLogHandler<TraceLogHandler>()
                .AddCluster(
                    cluster => cluster
                        .WithBrokers(kafkaBrokers.Split(';'))
                        .WithSchemaRegistry(config => config.Url = schemaRegistryUrl)
                        .CreateTopicIfNotExists(AvroTopicName, 1, 1)
                        .CreateTopicIfNotExists(ProtobufSchemaRegistryTopicName, 2, 1)
                        .CreateTopicIfNotExists(JsonSchemaRegistryTopicName, 2, 1)
                        .AddProducer<AvroProducer>(
                            producer => producer
                                .DefaultTopic(AvroTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer(
                                            resolver => new ConfluentAvroSerializer(
                                                resolver,
                                                new AvroSerializerConfig
                                                {
                                                    AutoRegisterSchemas = true,
                                                    SubjectNameStrategy = SubjectNameStrategy.Record,
                                                }))))
                        .AddConsumer(
                            consumer => consumer
                                .Topic(AvroTopicName)
                                .WithGroupId(AvroGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .WithConsumerConfig(defaultConfig)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddDeserializer<ConfluentAvroDeserializer>()
                                        .AddTypedHandlers(
                                            handlers => handlers
                                                .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                .AddHandler<AvroMessageHandler>())))
                        .AddProducer<ConfluentProtobufProducer>(
                            producer => producer
                                .DefaultTopic(ProtobufSchemaRegistryTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer(
                                            resolver => new ConfluentProtobufSerializer(
                                                resolver,
                                                new ProtobufSerializerConfig
                                                {
                                                    AutoRegisterSchemas = true,
                                                    SubjectNameStrategy = SubjectNameStrategy.Record,
                                                }))))
                        .AddConsumer(
                            consumer => consumer
                                .Topic(ProtobufSchemaRegistryTopicName)
                                .WithGroupId(ProtobufGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .WithConsumerConfig(defaultConfig)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddDeserializer<ConfluentProtobufDeserializer>()
                                        .AddTypedHandlers(
                                            handlers => handlers
                                                .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                .AddHandler<ConfluentProtobufMessageHandler>())))
                        .AddProducer<ConfluentJsonProducer>(
                            producer => producer
                                .DefaultTopic(JsonSchemaRegistryTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddSerializer(
                                            resolver => new ConfluentJsonSerializer(
                                                resolver,
                                                new JsonSerializerConfig
                                                {
                                                    AutoRegisterSchemas = true,
                                                    SubjectNameStrategy = SubjectNameStrategy.Record,
                                                }))))
                        .AddConsumer(
                            consumer => consumer
                                .Topic(JsonSchemaRegistryTopicName)
                                .WithGroupId(JsonGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .WithConsumerConfig(defaultConfig)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddDeserializer<ConfluentJsonDeserializer>()
                                        .AddTypedHandlers(
                                            handlers => handlers
                                                .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                .AddHandler<ConfluentJsonMessageHandler>()))))
                .AddCluster(
                    cluster => cluster
                        .WithBrokers(kafkaBrokers.Split(';'))
                        .CreateTopicIfNotExists(ProtobufTopicName, 2, 1)
                        .CreateTopicIfNotExists(PauseResumeTopicName, 2, 1)
                        .CreateTopicIfNotExists(JsonTopicName, 1, 1)
                        .CreateTopicIfNotExists(GzipTopicName, 2, 1)
                        .CreateTopicIfNotExists(JsonGzipTopicName, 2, 1)
                        .CreateTopicIfNotExists(ProtobufGzipTopicName, 2, 1)
                        .CreateTopicIfNotExists(ProtobufGzipTopicName2, 2, 1)
                        .CreateTopicIfNotExists(NullTopicName, 1, 1)
                        .CreateTopicIfNotExists(DefaultParamsTopicName)
                        .AddConsumer(
                            consumer => consumer
                                .Topic(ProtobufTopicName)
                                .WithGroupId(ProtobufGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddSingleTypeDeserializer<ProtobufNetDeserializer>(typeof(TestMessage1))
                                        .AddTypedHandlers(
                                            handlers =>
                                                handlers
                                                    .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                    .AddHandler<MessageHandler>())))
                        .AddConsumer(
                            consumer => consumer
                                .Topic(PauseResumeTopicName)
                                .WithGroupId(PauseResumeGroupId)
                                .WithBufferSize(3)
                                .WithWorkersCount(3)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .WithConsumerConfig(
                                    new ConsumerConfig
                                    {
                                        MaxPollIntervalMs = MaxPollIntervalMs,
                                        SessionTimeoutMs = MaxPollIntervalMs,
                                    })
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSingleTypeDeserializer<PauseResumeMessage, ProtobufNetDeserializer>()
                                        .AddTypedHandlers(
                                            handlers =>
                                                handlers
                                                    .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                    .AddHandler<PauseResumeHandler>())))
                        .AddConsumer(
                            consumer => consumer
                                .Topic(JsonTopicName)
                                .WithGroupId(JsonGzipGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddDeserializer<JsonCoreDeserializer>()
                                        .AddTypedHandlers(
                                            handlers =>
                                                handlers
                                                    .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                    .AddHandlersFromAssemblyOf<MessageHandler>())))
                        .AddConsumer(
                            consumer => consumer
                                .Topic(NullTopicName)
                                .WithGroupId(NullGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(1)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .AddMiddlewares(
                                    middlewares => middlewares.Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)))
                        .AddConsumer(
                            consumer => consumer
                                .Topics(GzipTopicName)
                                .WithGroupId(GzipGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddDecompressor<GzipMessageDecompressor>()
                                        .Add<GzipMiddleware>()))
                        .AddConsumer(
                            consumer => consumer
                                .Topics(JsonGzipTopicName)
                                .WithGroupId(JsonGzipGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddDeserializer(_ => new JsonCoreDeserializer())
                                        .AddTypedHandlers(
                                            handlers =>
                                                handlers
                                                    .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                    .AddHandler<MessageHandler>())))
                        .AddConsumer(
                            consumer => consumer
                                .Topics(ProtobufGzipTopicName, ProtobufGzipTopicName2)
                                .WithGroupId(ProtobufGzipGroupId)
                                .WithBufferSize(100)
                                .WithWorkersCount(10)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .WithAutoCommitIntervalMs(1)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .Add<NullHandlerMiddleware>(MiddlewareLifetime.Singleton)
                                        .AddDecompressor<GzipMessageDecompressor>()
                                        .AddDeserializer<ProtobufNetDeserializer>()
                                        .AddTypedHandlers(
                                            handlers =>
                                                handlers
                                                    .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                    .AddHandler<MessageHandler>())))
                        .AddProducer<JsonProducer>(
                            producer => producer
                                .DefaultTopic(JsonTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer<JsonCoreSerializer>()))
                        .AddProducer<NullProducer>(
                            producer => producer
                                .DefaultTopic(NullTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer<JsonCoreSerializer>()))
                        .AddProducer<JsonGzipProducer>(
                            producer => producer
                                .DefaultTopic(JsonGzipTopicName)
                                .WithCompression(CompressionType.Gzip)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer<JsonCoreSerializer>()))
                        .AddProducer<ProtobufProducer>(
                            producer => producer
                                .DefaultTopic(ProtobufTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSingleTypeSerializer<TestMessage1, ProtobufNetSerializer>()))
                        .AddProducer<ProtobufGzipProducer>(
                            producer => producer
                                .DefaultTopic(ProtobufGzipTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer<ProtobufNetSerializer>()
                                        .AddCompressor<GzipMessageCompressor>()))
                        .AddProducer<ProtobufGzipProducer2>(
                            producer => producer
                                .DefaultTopic(ProtobufGzipTopicName2)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer(_ => new ProtobufNetSerializer())
                                        .AddCompressor(_ => new GzipMessageCompressor())))
                        .AddProducer<GzipProducer>(
                            producer => producer
                                .DefaultTopic(GzipTopicName)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddCompressor<GzipMessageCompressor>())))
                .AddCluster(
                    cluster => cluster
                        .WithName("deferred-config")
                        .WithBrokers(resolver => resolver.Resolve<IOptions<DeferredConfigOptions>>().Value.Brokers.Split(';'))
                        .WithDeferredConfig(
                            (resolver, c) => c.CreateTopicIfNotExists(
                                resolver.Resolve<IOptions<DeferredConfigOptions>>().Value.Topic,
                                1,
                                1))
                        .AddConsumer(
                            consumer => consumer
                                .WithDeferredConfig(
                                    (resolver, c) =>
                                    {
                                        var options = resolver.Resolve<IOptions<DeferredConfigOptions>>().Value;
                                        c.Topic(options.Topic).WithGroupId(options.GroupId);
                                    })
                                .WithBufferSize(100)
                                .WithWorkersCount(1)
                                .WithAutoOffsetReset(AutoOffsetReset.Latest)
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddDeserializer<JsonCoreDeserializer>()
                                        .AddTypedHandlers(
                                            handlers => handlers
                                                .WithHandlerLifetime(InstanceLifetime.Singleton)
                                                .AddHandler<MessageHandler>())))
                        .AddProducer<DeferredConfigProducer>(
                            producer => producer
                                .WithDeferredConfig(
                                    (resolver, p) => p.DefaultTopic(
                                        resolver.Resolve<IOptions<DeferredConfigOptions>>().Value.Topic))
                                .AddMiddlewares(
                                    middlewares => middlewares
                                        .AddSerializer<JsonCoreSerializer>())));
            });

        services.AddSingleton<JsonProducer>();
        services.AddSingleton<JsonGzipProducer>();
        services.AddSingleton<ProtobufProducer>();
        services.AddSingleton<ProtobufGzipProducer2>();
        services.AddSingleton<ProtobufGzipProducer>();
        services.AddSingleton<GzipProducer>();
    }
}
