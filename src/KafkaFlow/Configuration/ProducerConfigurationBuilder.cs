using System;
using System.Collections.Generic;
using System.Linq;
using Confluent.Kafka;

namespace KafkaFlow.Configuration;

internal class ProducerConfigurationBuilder : IProducerConfigurationBuilder
{
    private readonly string _name;
    private readonly ProducerMiddlewareConfigurationBuilder _middlewareConfigurationBuilder;
    private List<Action<string>> _statisticsHandlers = new();
    private List<Action<IDependencyResolver, IProducerConfigurationBuilder>> _deferredConfigHandlers = new();

    private string _topic;
    private ProducerConfig _producerConfig;
    private Acks? _acks;
    private int _statisticsInterval;
    private double? _lingerMs;
    private ProducerCustomFactory _customFactory = (producer, _) => producer;
    private bool _isDeferred;

    public ProducerConfigurationBuilder(IDependencyConfigurator dependencyConfigurator, string name)
    {
        _name = name;
        this.DependencyConfigurator = dependencyConfigurator;
        _middlewareConfigurationBuilder = new ProducerMiddlewareConfigurationBuilder(dependencyConfigurator);
    }

    public IDependencyConfigurator DependencyConfigurator { get; private set; }

    public IProducerConfigurationBuilder AddMiddlewares(Action<IProducerMiddlewareConfigurationBuilder> middlewares)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.AddMiddlewares));

        middlewares(_middlewareConfigurationBuilder);
        return this;
    }

    public IProducerConfigurationBuilder DefaultTopic(string topic)
    {
        _topic = topic;
        return this;
    }

    public IProducerConfigurationBuilder WithProducerConfig(ProducerConfig config)
    {
        _producerConfig = config;
        return this;
    }

    public IProducerConfigurationBuilder WithCompression(CompressionType compressionType, int? compressionLevel)
    {
        _producerConfig ??= new ProducerConfig();
        _producerConfig.CompressionType = compressionType;
        _producerConfig.CompressionLevel = compressionLevel;
        return this;
    }

    public IProducerConfigurationBuilder WithAcks(Acks acks)
    {
        _acks = acks;
        return this;
    }

    public IProducerConfigurationBuilder WithLingerMs(double lingerMs)
    {
        _lingerMs = lingerMs;
        return this;
    }

    public IProducerConfigurationBuilder WithStatisticsHandler(Action<string> statisticsHandler)
    {
        _statisticsHandlers.Add(statisticsHandler);
        return this;
    }

    public IProducerConfigurationBuilder WithStatisticsIntervalMs(int statisticsIntervalMs)
    {
        _statisticsInterval = statisticsIntervalMs;
        return this;
    }

    public IProducerConfigurationBuilder WithCustomFactory(ProducerCustomFactory customFactory)
    {
        _customFactory = customFactory;
        return this;
    }

    public IProducerConfigurationBuilder WithDeferredConfig(Action<IDependencyResolver, IProducerConfigurationBuilder> handler)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.WithDeferredConfig));

        _deferredConfigHandlers.Add(handler ?? throw new ArgumentNullException(nameof(handler)));
        return this;
    }

    public IProducerConfiguration Build(ClusterConfiguration clusterConfiguration, IDependencyResolver resolver)
    {
        // Deferred handlers are applied to a copy, so building the configuration more than once
        // (e.g. two containers created from the same service collection) gives independent results
        var builder = _deferredConfigHandlers.Count == 0 ? this : this.CreateDeferredCopy();

        DeferredConfig.Apply(
            _deferredConfigHandlers,
            resolver,
            builder,
            () => $"producer '{_name}' of cluster '{clusterConfiguration.Name}'");

        return builder.BuildCore(clusterConfiguration);
    }

    private ProducerConfigurationBuilder CreateDeferredCopy()
    {
        var copy = (ProducerConfigurationBuilder)this.MemberwiseClone();

        copy._isDeferred = true;
        copy.DependencyConfigurator = DeferredConfig.LockedDependencyConfigurator;
        copy._statisticsHandlers = new(_statisticsHandlers);
        copy._deferredConfigHandlers = new(_deferredConfigHandlers);

        // ProducerConfig is mutated in place (WithCompression, BuildCore), so each copy needs its own instance
        if (_producerConfig is not null)
        {
            copy._producerConfig = new ProducerConfig(_producerConfig.ToDictionary(x => x.Key, x => x.Value));
        }

        return copy;
    }

    private IProducerConfiguration BuildCore(ClusterConfiguration clusterConfiguration)
    {
        _producerConfig ??= new ProducerConfig();

        _producerConfig.StatisticsIntervalMs = _statisticsInterval;
        _producerConfig.LingerMs = _lingerMs;

        _producerConfig.ReadSecurityInformationFrom(clusterConfiguration);

        var configuration = new ProducerConfiguration(
            clusterConfiguration,
            _name,
            _topic,
            _acks,
            _middlewareConfigurationBuilder.Build(),
            _producerConfig,
            _statisticsHandlers,
            _customFactory);

        return configuration;
    }
}
