using System;
using System.Linq;
using System.Threading.Tasks;
using AutoFixture;
using AwesomeAssertions;
using KafkaFlow.Configuration;
using KafkaFlow.IntegrationTests.Core;
using KafkaFlow.IntegrationTests.Core.Handlers;
using KafkaFlow.IntegrationTests.Core.Messages;
using KafkaFlow.IntegrationTests.Core.Producers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KafkaFlow.IntegrationTests;

[TestClass]
public class DeferredConfigTest
{
    private readonly Fixture _fixture = new();

    private IServiceProvider _provider;

    [TestInitialize]
    public void Setup()
    {
        _provider = Bootstrapper.GetServiceProvider();
        MessageStorage.Clear();
    }

    [TestMethod]
    public async Task ProduceAndConsume_ClusterConfiguredWithDeferredConfig_MessageIsConsumed()
    {
        // Arrange
        var producer = _provider.GetRequiredService<IMessageProducer<DeferredConfigProducer>>();
        var message = _fixture.Create<TestMessage1>();

        // Act
        await producer.ProduceAsync(message.Id.ToString(), message);

        // Assert
        await MessageStorage.AssertMessageAsync(message);

        var cluster = _provider.GetRequiredService<KafkaConfiguration>().Clusters.Single(x => x.Name == "deferred-config");
        cluster.Brokers.Should().NotBeEmpty();
        cluster.TopicsToCreateIfNotExist.Select(x => x.Name).Should().BeEquivalentTo(Bootstrapper.DeferredConfigTopicName);
        cluster.Consumers.Single().Topics.Should().BeEquivalentTo(Bootstrapper.DeferredConfigTopicName);
        cluster.Consumers.Single().GroupId.Should().Be(Bootstrapper.DeferredConfigGroupId);
        cluster.Producers.Single().DefaultTopic.Should().Be(Bootstrapper.DeferredConfigTopicName);
    }
}
