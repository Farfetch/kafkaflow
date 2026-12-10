using System;
using Confluent.SchemaRegistry;
using KafkaFlow.Configuration;

namespace KafkaFlow;

/// <summary>
/// No needed
/// </summary>
public static class ClusterConfigurationBuilderExtensions
{
    /// <summary>
    /// Configures schema registry to the cluster
    /// </summary>
    /// <param name="cluster">Instance of <see cref="IClusterConfigurationBuilder"/></param>
    /// <param name="handler">A handler to set the configuration values</param>
    /// <returns></returns>
    public static IClusterConfigurationBuilder WithSchemaRegistry(
        this IClusterConfigurationBuilder cluster,
        Action<SchemaRegistryConfig> handler)
    {
        var config = new SchemaRegistryConfig();
        handler(config);
        cluster.DependencyConfigurator.AddSingleton<ISchemaRegistryClient>(_ => new CachedSchemaRegistryClient(config));
        return cluster;
    }

    /// <summary>
    /// Configures schema registry to the cluster using services from the dependency container.
    /// The handler runs when the schema registry client is first resolved, after the container is built.
    /// </summary>
    /// <param name="cluster">Instance of <see cref="IClusterConfigurationBuilder"/></param>
    /// <param name="handler">A handler to set the configuration values</param>
    /// <returns></returns>
    public static IClusterConfigurationBuilder WithSchemaRegistry(
        this IClusterConfigurationBuilder cluster,
        Action<IDependencyResolver, SchemaRegistryConfig> handler)
    {
        cluster.DependencyConfigurator.AddSingleton<ISchemaRegistryClient>(
            resolver =>
            {
                var config = new SchemaRegistryConfig();
                handler(resolver, config);
                return new CachedSchemaRegistryClient(config);
            });

        return cluster;
    }
}
