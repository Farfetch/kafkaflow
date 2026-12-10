using System;
using System.Linq;
using AwesomeAssertions;
using Confluent.SchemaRegistry;
using KafkaFlow.Clusters;
using KafkaFlow.Configuration;
using KafkaFlow.Producers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KafkaFlow.UnitTests.ConfigurationBuilders;

[TestClass]
public class DeferredConfigTests
{
    [TestMethod]
    public void WithDeferredConfig_ValuesFromContainer_AppliedToClusterConsumerAndProducer()
    {
        // Arrange
        var services = new ServiceCollection();
        services.Configure<TestKafkaOptions>(
            o =>
            {
                o.Brokers = new[] { "broker-1:9092", "broker-2:9092" };
                o.ConsumerTopic = "consumer-topic";
                o.GroupId = "consumer-group";
                o.ProducerTopic = "producer-topic";
            });

        services.AddKafka(
            kafka => kafka.AddCluster(
                cluster => cluster
                    .WithName("main")
                    .WithDeferredConfig((r, c) => c.WithBrokers(r.Resolve<IOptions<TestKafkaOptions>>().Value.Brokers))
                    .AddConsumer(
                        consumer => consumer
                            .WithDeferredConfig(
                                (r, c) =>
                                {
                                    var options = r.Resolve<IOptions<TestKafkaOptions>>().Value;
                                    c.Topic(options.ConsumerTopic).WithGroupId(options.GroupId);
                                })
                            .WithBufferSize(10)
                            .WithWorkersCount(1))
                    .AddProducer<TestProducer>(
                        producer => producer
                            .WithDeferredConfig(
                                (r, p) => p.DefaultTopic(r.Resolve<IOptions<TestKafkaOptions>>().Value.ProducerTopic)))));

        using var provider = services.BuildServiceProvider();

        // Act
        var configuration = provider.GetRequiredService<KafkaConfiguration>();

        // Assert
        var cluster = configuration.Clusters.Single();
        cluster.Brokers.Should().BeEquivalentTo("broker-1:9092", "broker-2:9092");

        var consumer = cluster.Consumers.Single();
        consumer.Topics.Should().BeEquivalentTo("consumer-topic");
        consumer.GroupId.Should().Be("consumer-group");
        consumer.GetKafkaConfig().BootstrapServers.Should().Be("broker-1:9092,broker-2:9092");

        cluster.Producers.Single().DefaultTopic.Should().Be("producer-topic");

        // Registrations made outside of the deferred handlers still work
        provider.GetRequiredService<IMessageProducer<TestProducer>>().ProducerName.Should().Be(typeof(TestProducer).FullName);
        provider.GetRequiredService<IProducerAccessor>().GetProducer<TestProducer>().Should().NotBeNull();
    }

    [TestMethod]
    public void WithBrokersAndSecurityInformation_ResolverOverloads_UseServicesFromContainer()
    {
        // Arrange
        var services = new ServiceCollection();
        services.Configure<TestKafkaOptions>(
            o =>
            {
                o.Brokers = new[] { "secure-broker:9093" };
                o.SaslUsername = "user";
            });

        services.AddKafka(
            kafka => kafka.AddCluster(
                cluster => cluster
                    .WithBrokers(r => r.Resolve<IOptions<TestKafkaOptions>>().Value.Brokers)
                    .WithSecurityInformation(
                        (r, security) =>
                        {
                            security.SecurityProtocol = KafkaFlow.Configuration.SecurityProtocol.SaslSsl;
                            security.SaslUsername = r.Resolve<IOptions<TestKafkaOptions>>().Value.SaslUsername;
                        })));

        using var provider = services.BuildServiceProvider();

        // Act
        var cluster = provider.GetRequiredService<KafkaConfiguration>().Clusters.Single();

        // Assert
        cluster.Brokers.Should().BeEquivalentTo("secure-broker:9093");

        var security = cluster.GetSecurityInformation();
        security.SecurityProtocol.Should().Be(KafkaFlow.Configuration.SecurityProtocol.SaslSsl);
        security.SaslUsername.Should().Be("user");
    }

    [TestMethod]
    public void WithDeferredConfig_TwoContainersFromSameServiceCollection_GetIndependentConfigurations()
    {
        // Arrange
        var services = new ServiceCollection();
        services.Configure<TestKafkaOptions>(o => o.ConsumerTopic = "topic-1");

        services.AddKafka(
            kafka => kafka.AddCluster(
                cluster => cluster
                    .WithBrokers(new[] { "broker:9092" })
                    .AddConsumer(
                        consumer => consumer
                            .Topic("static-topic")
                            .WithGroupId("group")
                            .WithDeferredConfig((r, c) => c.Topic(r.Resolve<IOptions<TestKafkaOptions>>().Value.ConsumerTopic))
                            .WithBufferSize(10)
                            .WithWorkersCount(1))
                    .AddProducer(
                        "producer",
                        producer => producer
                            .WithCompression(Confluent.Kafka.CompressionType.Gzip)
                            .WithDeferredConfig((_, p) => p.WithCompression(Confluent.Kafka.CompressionType.Lz4)))));

        using var provider1 = services.BuildServiceProvider();

        // e.g. integration tests overriding options in a WebApplicationFactory
        services.Configure<TestKafkaOptions>(o => o.ConsumerTopic = "topic-2");
        using var provider2 = services.BuildServiceProvider();

        // Act
        var cluster1 = provider1.GetRequiredService<KafkaConfiguration>().Clusters.Single();
        var cluster2 = provider2.GetRequiredService<KafkaConfiguration>().Clusters.Single();

        // Assert
        cluster1.Consumers.Single().Topics.Should().BeEquivalentTo("static-topic", "topic-1");
        cluster2.Consumers.Single().Topics.Should().BeEquivalentTo("static-topic", "topic-2");

        var producerConfig1 = cluster1.Producers.Single().GetKafkaConfig();
        var producerConfig2 = cluster2.Producers.Single().GetKafkaConfig();
        producerConfig1.Should().NotBeSameAs(producerConfig2);
        producerConfig1.CompressionType.Should().Be(Confluent.Kafka.CompressionType.Lz4);
        producerConfig2.CompressionType.Should().Be(Confluent.Kafka.CompressionType.Lz4);
    }

    [TestMethod]
    public void WithDeferredConfig_AddProducerInsideClusterHandler_ThrowsInvalidOperationException()
    {
        // Arrange
        using var provider = BuildProvider(
            cluster => cluster
                .WithBrokers(new[] { "broker:9092" })
                .WithDeferredConfig((_, c) => c.AddProducer<TestProducer>(_ => { })));

        // Act
        Action act = () => provider.GetRequiredService<KafkaConfiguration>();

        // Assert
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*'AddProducer' cannot be called inside WithDeferredConfig*");
    }

    [TestMethod]
    public void WithDeferredConfig_AddMiddlewaresInsideConsumerHandler_ThrowsInvalidOperationException()
    {
        // Arrange
        using var provider = BuildProvider(
            cluster => cluster
                .WithBrokers(new[] { "broker:9092" })
                .AddConsumer(
                    consumer => consumer
                        .Topic("topic")
                        .WithBufferSize(10)
                        .WithWorkersCount(1)
                        .WithDeferredConfig((_, c) => c.AddMiddlewares(_ => { }))));

        // Act
        Action act = () => provider.GetRequiredService<KafkaConfiguration>();

        // Assert
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*'AddMiddlewares' cannot be called inside WithDeferredConfig*");
    }

    [TestMethod]
    public void WithDeferredConfig_ServiceRegistrationInsideHandler_ThrowsInvalidOperationException()
    {
        // Arrange
        using var provider = BuildProvider(
            cluster => cluster
                .WithBrokers(new[] { "broker:9092" })
                .WithDeferredConfig((_, c) => c.WithSchemaRegistry(config => config.Url = "http://localhost:8081")));

        // Act
        Action act = () => provider.GetRequiredService<KafkaConfiguration>();

        // Assert
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*Register service ISchemaRegistryClient*cannot be called inside WithDeferredConfig*");
    }

    [TestMethod]
    public void Build_NoBrokersConfigured_ThrowsInvalidOperationException()
    {
        // Arrange
        using var provider = BuildProvider(cluster => cluster.WithName("no-brokers"));

        // Act
        Action act = () => provider.GetRequiredService<KafkaConfiguration>();

        // Assert
        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*no brokers configured for cluster 'no-brokers'*");
    }

    [TestMethod]
    public void WithDeferredConfig_MultipleClusters_RegistersOneClusterManagerPerCluster()
    {
        // Arrange
        var services = new ServiceCollection();

        services.AddKafka(
            kafka => kafka
                .AddCluster(cluster => cluster.WithName("cluster-a").WithBrokers(_ => new[] { "a:9092" }))
                .AddCluster(cluster => cluster.WithName("cluster-b").WithBrokers(_ => new[] { "b:9092" })));

        using var provider = services.BuildServiceProvider();

        // Act
        var managers = provider.GetServices<IClusterManager>().ToList();
        var accessor = provider.GetRequiredService<IClusterManagerAccessor>();

        // Assert
        managers.Select(x => x.ClusterName).Should().BeEquivalentTo("cluster-a", "cluster-b");
        accessor["cluster-a"].Should().NotBeNull();
        accessor["cluster-b"].Should().NotBeNull();
    }

    [TestMethod]
    public void WithSchemaRegistry_ResolverOverload_UsesServicesFromContainer()
    {
        // Arrange
        var services = new ServiceCollection();
        services.Configure<TestKafkaOptions>(o => o.SchemaRegistryUrl = "http://schema-registry:8081");

        string usedUrl = null;

        services.AddKafka(
            kafka => kafka.AddCluster(
                cluster => cluster
                    .WithBrokers(new[] { "broker:9092" })
                    .WithSchemaRegistry(
                        (r, config) =>
                        {
                            config.Url = r.Resolve<IOptions<TestKafkaOptions>>().Value.SchemaRegistryUrl;
                            usedUrl = config.Url;
                        })));

        using var provider = services.BuildServiceProvider();

        // Act
        var client = provider.GetRequiredService<ISchemaRegistryClient>();

        // Assert
        client.Should().NotBeNull();
        usedUrl.Should().Be("http://schema-registry:8081");
    }

    private static ServiceProvider BuildProvider(Action<IClusterConfigurationBuilder> cluster)
    {
        var services = new ServiceCollection();
        services.AddKafka(kafka => kafka.AddCluster(cluster));
        return services.BuildServiceProvider();
    }

    private class TestKafkaOptions
    {
        public string[] Brokers { get; set; }

        public string ConsumerTopic { get; set; }

        public string GroupId { get; set; }

        public string ProducerTopic { get; set; }

        public string SaslUsername { get; set; }

        public string SchemaRegistryUrl { get; set; }
    }

    private class TestProducer
    {
    }
}
