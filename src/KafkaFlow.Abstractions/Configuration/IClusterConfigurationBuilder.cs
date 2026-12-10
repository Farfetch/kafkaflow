using System;
using System.Collections.Generic;

namespace KafkaFlow.Configuration;

/// <summary>
/// A interface to build the cluster configuration
/// </summary>
public interface IClusterConfigurationBuilder
{
    /// <summary>
    /// Gets the dependency injection configurator
    /// </summary>
    IDependencyConfigurator DependencyConfigurator { get; }

    /// <summary>
    /// Set the Kafka Brokers to be used
    /// </summary>
    /// <param name="brokers">The brokers address to be used</param>
    /// <returns></returns>
    IClusterConfigurationBuilder WithBrokers(IEnumerable<string> brokers);

    /// <summary>
    /// Set the Kafka Brokers to be used, resolving them from the dependency container when the configuration is built.
    /// Useful when the brokers come from a service or from the options pattern (e.g. IOptions&lt;T&gt;).
    /// </summary>
    /// <param name="brokersFactory">A factory that returns the brokers address to be used</param>
    /// <returns></returns>
    IClusterConfigurationBuilder WithBrokers(Func<IDependencyResolver, IEnumerable<string>> brokersFactory);

    /// <summary>
    /// Sets a unique name for the cluster
    /// </summary>
    /// <param name="name">A unique name</param>
    /// <returns></returns>
    IClusterConfigurationBuilder WithName(string name);

    /// <summary>
    /// Configures cluster security
    /// </summary>
    /// <param name="handler">A handler to sets the values</param>
    /// <returns></returns>
    IClusterConfigurationBuilder WithSecurityInformation(Action<SecurityInformation> handler);

    /// <summary>
    /// Configures cluster security using services from the dependency container
    /// </summary>
    /// <param name="handler">A handler to sets the values; it is invoked every time the security information is read</param>
    /// <returns></returns>
    IClusterConfigurationBuilder WithSecurityInformation(Action<IDependencyResolver, SecurityInformation> handler);

    /// <summary>
    /// Adds a producer to the cluster
    /// </summary>
    /// <param name="producer">A handler to configure the producer</param>
    /// <typeparam name="TProducer">A type used to get the internal producer instance</typeparam>
    /// <returns></returns>
    IClusterConfigurationBuilder AddProducer<TProducer>(Action<IProducerConfigurationBuilder> producer);

    /// <summary>
    /// Adds a producer to the cluster
    /// </summary>
    /// <param name="name">The producer name used to get its instance</param>
    /// <param name="producer">A handler to configure the producer</param>
    /// <returns></returns>
    IClusterConfigurationBuilder AddProducer(string name, Action<IProducerConfigurationBuilder> producer);

    /// <summary>
    /// Adds a consumer to the cluster
    /// </summary>
    /// <param name="consumer">A handler to configure the consumer</param>
    /// <returns></returns>
    IClusterConfigurationBuilder AddConsumer(Action<IConsumerConfigurationBuilder> consumer);

    /// <summary>
    /// Adds a handler to be executed when KafkaFlow cluster is stopping
    /// </summary>
    /// <param name="handler">A handler to KafkaFlow cluster stopping event</param>
    /// <returns></returns>
    IClusterConfigurationBuilder OnStopping(Action<IDependencyResolver> handler);

    /// <summary>
    /// Adds a handler to be executed after KafkaFlow cluster started
    /// </summary>
    /// <param name="handler">A handler to KafkaFlow cluster started event</param>
    /// <returns></returns>
    IClusterConfigurationBuilder OnStarted(Action<IDependencyResolver> handler);

    /// <summary>
    /// Adds a Topic to the Cluster
    /// </summary>
    /// <param name="topicName">The topic name</param>
    /// <param name="numberOfPartitions">The number of Topic partitions. Default is to use the cluster-defined partitions.</param>
    /// <param name="replicationFactor">The Topic replication factor. Default is to use the cluster-defined replication factor.</param>
    /// <param name="configs">Additional topic creation configuration values.</param>
    /// <returns></returns>
    IClusterConfigurationBuilder CreateTopicIfNotExists(
        string topicName,
        int numberOfPartitions = -1,
        short replicationFactor = -1,
        Dictionary<string, string> configs = null);

    /// <summary>
    /// Registers a handler that configures the cluster with values resolved from the dependency container.
    /// Unlike the other builder methods, whose values are captured when KafkaFlow is registered (before the container
    /// is built), the handler runs after the container is built: once per container, when the KafkaFlow configuration
    /// is first resolved. Because of that, it can only change configuration values (brokers, security, name, topics to create...);
    /// adding producers or consumers, or registering services, is not allowed and throws an <see cref="InvalidOperationException"/>.
    /// </summary>
    /// <param name="handler">A handler to configure the cluster using the dependency resolver</param>
    /// <returns></returns>
    IClusterConfigurationBuilder WithDeferredConfig(Action<IDependencyResolver, IClusterConfigurationBuilder> handler);
}
