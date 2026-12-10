using System;
using System.Collections.Generic;
using System.Linq;
using KafkaFlow.Producers;

namespace KafkaFlow.Configuration;

internal class ClusterConfigurationBuilder : IClusterConfigurationBuilder
{
    private List<ProducerConfigurationBuilder> _producers = new();
    private List<ConsumerConfigurationBuilder> _consumers = new();
    private List<TopicConfiguration> _topicsToCreateIfNotExist = new();
    private List<Action<IDependencyResolver, IClusterConfigurationBuilder>> _deferredConfigHandlers = new();
    private Action<IDependencyResolver> _onStartedHandler = _ => { };
    private Action<IDependencyResolver> _onStoppingHandler = _ => { };
    private IEnumerable<string> _brokers;
    private string _name;
    private Func<SecurityInformation> _securityInformationHandler;
    private bool _isDeferred;

    public ClusterConfigurationBuilder(IDependencyConfigurator dependencyConfigurator)
    {
        this.DependencyConfigurator = dependencyConfigurator;
    }

    public IDependencyConfigurator DependencyConfigurator { get; private set; }

    public ClusterConfiguration Build(KafkaConfiguration kafkaConfiguration, IDependencyResolver resolver)
    {
        // Deferred handlers are applied to a copy, so building the configuration more than once
        // (e.g. two containers created from the same service collection) gives independent results
        var builder = _deferredConfigHandlers.Count == 0 ? this : this.CreateDeferredCopy();

        DeferredConfig.Apply(
            _deferredConfigHandlers,
            resolver,
            builder,
            () => $"cluster '{builder._name ?? "(unnamed)"}'");

        return builder.BuildCore(kafkaConfiguration, resolver);
    }

    public IClusterConfigurationBuilder WithBrokers(IEnumerable<string> brokers)
    {
        _brokers = brokers;
        return this;
    }

    public IClusterConfigurationBuilder WithBrokers(Func<IDependencyResolver, IEnumerable<string>> brokersFactory)
    {
        return this.WithDeferredConfig((resolver, cluster) => cluster.WithBrokers(brokersFactory(resolver)));
    }

    public IClusterConfigurationBuilder WithName(string name)
    {
        _name = name;
        return this;
    }

    public IClusterConfigurationBuilder WithSecurityInformation(Action<SecurityInformation> handler)
    {
        // Uses a handler to avoid in-memory stored passwords for long periods
        _securityInformationHandler = () =>
        {
            var config = new SecurityInformation();
            handler(config);
            return config;
        };

        return this;
    }

    public IClusterConfigurationBuilder WithSecurityInformation(Action<IDependencyResolver, SecurityInformation> handler)
    {
        // The resolver is captured but the handler still runs on every read, so passwords are not kept in memory
        return this.WithDeferredConfig(
            (resolver, cluster) => cluster.WithSecurityInformation(security => handler(resolver, security)));
    }

    public IClusterConfigurationBuilder WithDeferredConfig(Action<IDependencyResolver, IClusterConfigurationBuilder> handler)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.WithDeferredConfig));

        _deferredConfigHandlers.Add(handler ?? throw new ArgumentNullException(nameof(handler)));
        return this;
    }

    public IClusterConfigurationBuilder AddProducer<TProducer>(Action<IProducerConfigurationBuilder> producer)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.AddProducer));

        this.DependencyConfigurator.AddSingleton<IMessageProducer<TProducer>>(
            resolver => new MessageProducerWrapper<TProducer>(
                resolver.Resolve<IProducerAccessor>().GetProducer<TProducer>()));

        return this.AddProducer(typeof(TProducer).FullName, producer);
    }

    public IClusterConfigurationBuilder AddProducer(string name, Action<IProducerConfigurationBuilder> producer)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.AddProducer));

        var builder = new ProducerConfigurationBuilder(this.DependencyConfigurator, name);

        producer(builder);

        _producers.Add(builder);

        return this;
    }

    public IClusterConfigurationBuilder AddConsumer(Action<IConsumerConfigurationBuilder> consumer)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.AddConsumer));

        var builder = new ConsumerConfigurationBuilder(this.DependencyConfigurator);

        consumer(builder);

        _consumers.Add(builder);

        return this;
    }

    public IClusterConfigurationBuilder OnStopping(Action<IDependencyResolver> handler)
    {
        _onStoppingHandler += handler;
        return this;
    }

    public IClusterConfigurationBuilder OnStarted(Action<IDependencyResolver> handler)
    {
        _onStartedHandler += handler;
        return this;
    }

    public IClusterConfigurationBuilder CreateTopicIfNotExists(
        string topicName,
        int numberOfPartitions = -1,
        short replicationFactor = -1,
        Dictionary<string, string> configs = null)
    {
        _topicsToCreateIfNotExist.Add(new TopicConfiguration(topicName, numberOfPartitions, replicationFactor, configs));
        return this;
    }

    private ClusterConfiguration BuildCore(KafkaConfiguration kafkaConfiguration, IDependencyResolver resolver)
    {
        if (_brokers is null)
        {
            throw new InvalidOperationException(
                $"KafkaFlow: no brokers configured for cluster '{_name ?? "(unnamed)"}'. " +
                "Use WithBrokers, either directly or inside WithDeferredConfig.");
        }

        var configuration = new ClusterConfiguration(
            kafkaConfiguration,
            _name,
            _brokers.ToList(),
            _securityInformationHandler,
            _onStartedHandler,
            _onStoppingHandler,
            _topicsToCreateIfNotExist);

        configuration.AddProducers(_producers.Select(x => x.Build(configuration, resolver)));
        configuration.AddConsumers(_consumers.Select(x => x.Build(configuration, resolver)));

        return configuration;
    }

    private ClusterConfigurationBuilder CreateDeferredCopy()
    {
        var copy = (ClusterConfigurationBuilder)this.MemberwiseClone();

        copy._isDeferred = true;
        copy.DependencyConfigurator = DeferredConfig.LockedDependencyConfigurator;
        copy._producers = new(_producers);
        copy._consumers = new(_consumers);
        copy._topicsToCreateIfNotExist = new(_topicsToCreateIfNotExist);
        copy._deferredConfigHandlers = new(_deferredConfigHandlers);

        return copy;
    }
}
