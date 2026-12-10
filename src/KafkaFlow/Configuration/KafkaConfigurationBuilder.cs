using System;
using System.Collections.Generic;
using System.Linq;
using KafkaFlow.Clusters;
using KafkaFlow.Consumers;
using KafkaFlow.Producers;

namespace KafkaFlow.Configuration;

internal class KafkaConfigurationBuilder : IKafkaConfigurationBuilder
{
    private readonly IDependencyConfigurator _dependencyConfigurator;
    private readonly List<ClusterConfigurationBuilder> _clusters = new();
    private readonly IList<Action<IGlobalEvents>> _globalEventsConfigurators = new List<Action<IGlobalEvents>>();
    private Type _logHandlerType = typeof(NullLogHandler);

    public KafkaConfigurationBuilder(IDependencyConfigurator dependencyConfigurator)
    {
        _dependencyConfigurator = dependencyConfigurator;
    }

    /// <summary>
    /// Registers KafkaFlow services. The <see cref="KafkaConfiguration"/> itself is built by the container on first use,
    /// so handlers registered with WithDeferredConfig can resolve services; everything that needs a registration
    /// (producers, consumers, middlewares...) is known at this point and registered right away.
    /// </summary>
    public void Build()
    {
        var clusters = _clusters.ToList();

        _dependencyConfigurator.AddSingleton<KafkaConfiguration>(
            resolver =>
            {
                var configuration = new KafkaConfiguration();
                configuration.AddClusters(clusters.Select(x => x.Build(configuration, resolver)).ToList());
                return configuration;
            });

        _dependencyConfigurator.AddSingleton<IProducerAccessor>(
            resolver => new ProducerAccessor(
                resolver.Resolve<KafkaConfiguration>().Clusters
                    .SelectMany(x => x.Producers)
                    .Select(
                        producer => new MessageProducer(
                            resolver,
                            producer))));

        // One registration per cluster, as the number of clusters is known before the container is built
        for (var i = 0; i < clusters.Count; i++)
        {
            var clusterIndex = i;

            _dependencyConfigurator.AddSingleton<IClusterManager>(
                resolver =>
                    new ClusterManager(
                        resolver.Resolve<ILogHandler>(),
                        resolver.Resolve<KafkaConfiguration>().Clusters.ElementAt(clusterIndex)));
        }

        _dependencyConfigurator
            .AddTransient(typeof(ILogHandler), _logHandlerType)
            .AddSingleton<IDateTimeProvider, DateTimeProvider>()
            .AddSingleton<IConsumerAccessor>(new ConsumerAccessor())
            .AddSingleton<IConsumerManagerFactory>(new ConsumerManagerFactory())
            .AddSingleton<IClusterManagerAccessor, ClusterManagerAccessor>()
            .AddScoped<ConsumerMiddlewareContext>()
            .AddScoped<IConsumerMiddlewareContext>(r => r.Resolve<ConsumerMiddlewareContext>())
            .AddSingleton(
                r =>
                {
                    var logHandler = r.Resolve<ILogHandler>();

                    var globalEvents = new GlobalEvents(logHandler);

                    foreach (var del in _globalEventsConfigurators)
                    {
                        del.Invoke(globalEvents);
                    }

                    return globalEvents;
                });
    }

    public IKafkaConfigurationBuilder AddCluster(Action<IClusterConfigurationBuilder> cluster)
    {
        var builder = new ClusterConfigurationBuilder(_dependencyConfigurator);

        cluster(builder);

        _clusters.Add(builder);

        return this;
    }

    public IKafkaConfigurationBuilder UseLogHandler<TLogHandler>()
        where TLogHandler : ILogHandler
    {
        _logHandlerType = typeof(TLogHandler);
        return this;
    }

    public IKafkaConfigurationBuilder SubscribeGlobalEvents(Action<IGlobalEvents> observers)
    {
        _globalEventsConfigurators.Add(observers);

        return this;
    }
}
