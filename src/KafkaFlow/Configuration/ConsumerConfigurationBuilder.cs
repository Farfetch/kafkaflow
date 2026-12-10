using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using KafkaFlow.Consumers.DistributionStrategies;
using KafkaFlow.Extensions;

namespace KafkaFlow.Configuration;

internal sealed class ConsumerConfigurationBuilder : IConsumerConfigurationBuilder
{
    private readonly ConsumerMiddlewareConfigurationBuilder _middlewareConfigurationBuilder;

    private List<string> _topics = new();
    private List<TopicPartitions> _topicsPartitions = new();
    private List<Action<string>> _statisticsHandlers = new();

    private List<PendingOffsetsStatisticsHandler> _pendingOffsetsStatisticsHandlers = new();

    private List<Action<IDependencyResolver, List<Confluent.Kafka.TopicPartition>>> _partitionAssignedHandlers = new();
    private List<Action<IDependencyResolver, List<Confluent.Kafka.TopicPartitionOffset>>> _partitionRevokedHandlers = new();
    private List<Action<IDependencyResolver, IConsumerConfigurationBuilder>> _deferredConfigHandlers = new();

    private Confluent.Kafka.ConsumerConfig _consumerConfig;

    private string _name;
    private bool _disableManagement;
    private string _groupId = string.Empty;
    private Confluent.Kafka.AutoOffsetReset? _autoOffsetReset;
    private int? _maxPollIntervalMs;
    private Func<WorkersCountContext, IDependencyResolver, Task<int>> _workersCountCalculator;
    private TimeSpan _workersCountEvaluationInterval = TimeSpan.FromMinutes(5);
    private int _bufferSize;
    private TimeSpan _workerStopTimeout = TimeSpan.FromSeconds(30);
    private bool _autoMessageCompletion = true;
    private bool _noStoreOffsets;
    private ConsumerInitialState _initialState = ConsumerInitialState.Running;
    private int _statisticsInterval;

    private Factory<IWorkerDistributionStrategy> _distributionStrategyFactory = _ => new BytesSumDistributionStrategy();
    private TimeSpan _autoCommitInterval = TimeSpan.FromSeconds(5);

    private ConsumerCustomFactory _customFactory = (consumer, _) => consumer;
    private bool _isDeferred;

    public ConsumerConfigurationBuilder(IDependencyConfigurator dependencyConfigurator)
    {
        this.DependencyConfigurator = dependencyConfigurator;
        _middlewareConfigurationBuilder = new ConsumerMiddlewareConfigurationBuilder(dependencyConfigurator);
    }

    public IDependencyConfigurator DependencyConfigurator { get; private set; }

    public IConsumerConfigurationBuilder Topic(string topicName)
    {
        _topics.Add(topicName);
        return this;
    }

    public IConsumerConfigurationBuilder ManualAssignPartitions(string topicName, IEnumerable<int> partitions)
    {
        _topicsPartitions.Add(new TopicPartitions(topicName, partitions));
        return this;
    }

    public IConsumerConfigurationBuilder WithConsumerConfig(Confluent.Kafka.ConsumerConfig config)
    {
        _consumerConfig = config;
        return this;
    }

    public IConsumerConfigurationBuilder Topics(IEnumerable<string> topicNames)
    {
        _topics.AddRange(topicNames);
        return this;
    }

    public IConsumerConfigurationBuilder Topics(params string[] topicNames) => this.Topics(topicNames.AsEnumerable());

    public IConsumerConfigurationBuilder WithName(string name)
    {
        _name = name;
        return this;
    }

    public IConsumerConfigurationBuilder DisableManagement()
    {
        _disableManagement = true;
        return this;
    }

    public IConsumerConfigurationBuilder WithGroupId(string groupId)
    {
        _groupId = groupId;
        return this;
    }

    public IConsumerConfigurationBuilder WithAutoOffsetReset(KafkaFlow.AutoOffsetReset autoOffsetReset)
    {
        _autoOffsetReset = autoOffsetReset switch
        {
            KafkaFlow.AutoOffsetReset.Earliest => Confluent.Kafka.AutoOffsetReset.Earliest,
            KafkaFlow.AutoOffsetReset.Latest => Confluent.Kafka.AutoOffsetReset.Latest,
            _ => throw new InvalidEnumArgumentException(
                nameof(autoOffsetReset),
                (int)autoOffsetReset,
                typeof(KafkaFlow.AutoOffsetReset))
        };

        return this;
    }

    public IConsumerConfigurationBuilder WithAutoCommitIntervalMs(int autoCommitIntervalMs)
    {
        _autoCommitInterval = TimeSpan.FromMilliseconds(autoCommitIntervalMs);
        return this;
    }

    public IConsumerConfigurationBuilder WithMaxPollIntervalMs(int maxPollIntervalMs)
    {
        _maxPollIntervalMs = maxPollIntervalMs;
        return this;
    }

    public IConsumerConfigurationBuilder WithWorkersCount(
        Func<WorkersCountContext, IDependencyResolver, Task<int>> calculator,
        TimeSpan evaluationInterval)
    {
        _workersCountCalculator = calculator;
        _workersCountEvaluationInterval = evaluationInterval;
        return this;
    }

    public IConsumerConfigurationBuilder WithWorkersCount(Func<WorkersCountContext, IDependencyResolver, Task<int>> calculator)
    {
        return this.WithWorkersCount(calculator, TimeSpan.FromMinutes(5));
    }

    public IConsumerConfigurationBuilder WithWorkersCount(int workersCount)
    {
        return this.WithWorkersCount((_, _) => Task.FromResult(workersCount));
    }

    public IConsumerConfigurationBuilder WithBufferSize(int size)
    {
        _bufferSize = size;
        return this;
    }

    public IConsumerConfigurationBuilder WithWorkerStopTimeout(int seconds)
    {
        _workerStopTimeout = TimeSpan.FromSeconds(seconds);
        return this;
    }

    public IConsumerConfigurationBuilder WithWorkerStopTimeout(TimeSpan timeout)
    {
        _workerStopTimeout = timeout;
        return this;
    }

    public IConsumerConfigurationBuilder WithWorkerDistributionStrategy<T>(Factory<T> factory)
        where T : class, IWorkerDistributionStrategy
    {
        _distributionStrategyFactory = factory;
        return this;
    }

    public IConsumerConfigurationBuilder WithWorkerDistributionStrategy<T>()
        where T : class, IWorkerDistributionStrategy
    {
        this.DependencyConfigurator.AddTransient<T>();
        _distributionStrategyFactory = resolver => resolver.Resolve<T>();

        return this;
    }

    public IConsumerConfigurationBuilder WithManualMessageCompletion()
    {
        _autoMessageCompletion = false;
        return this;
    }

    public IConsumerConfigurationBuilder WithoutStoringOffsets()
    {
        _noStoreOffsets = true;
        return this;
    }

    public IConsumerConfigurationBuilder WithInitialState(ConsumerInitialState state)
    {
        _initialState = state;
        return this;
    }

    public IConsumerConfigurationBuilder AddMiddlewares(Action<IConsumerMiddlewareConfigurationBuilder> middlewares)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.AddMiddlewares));

        middlewares(_middlewareConfigurationBuilder);
        return this;
    }

    public IConsumerConfigurationBuilder WithPartitionsAssignedHandler(
        Action<IDependencyResolver, List<Confluent.Kafka.TopicPartition>> partitionsAssignedHandler)
    {
        _partitionAssignedHandlers.Add(partitionsAssignedHandler);
        return this;
    }

    public IConsumerConfigurationBuilder WithPartitionsRevokedHandler(
        Action<IDependencyResolver, List<Confluent.Kafka.TopicPartitionOffset>> partitionsRevokedHandler)
    {
        _partitionRevokedHandlers.Add(partitionsRevokedHandler);
        return this;
    }

    public IConsumerConfigurationBuilder WithStatisticsHandler(Action<string> statisticsHandler)
    {
        _statisticsHandlers.Add(statisticsHandler);
        return this;
    }

    public IConsumerConfigurationBuilder WithStatisticsIntervalMs(int statisticsIntervalMs)
    {
        _statisticsInterval = statisticsIntervalMs;
        return this;
    }

    public IConsumerConfigurationBuilder WithPendingOffsetsStatisticsHandler(
        Action<IDependencyResolver, IEnumerable<Confluent.Kafka.TopicPartitionOffset>> pendingOffsetsHandler,
        TimeSpan interval)
    {
        _pendingOffsetsStatisticsHandlers.Add(new(pendingOffsetsHandler, interval));
        return this;
    }

    public IConsumerConfigurationBuilder WithCustomFactory(ConsumerCustomFactory customFactory)
    {
        _customFactory = customFactory;
        return this;
    }

    public IConsumerConfigurationBuilder WithDeferredConfig(Action<IDependencyResolver, IConsumerConfigurationBuilder> handler)
    {
        DeferredConfig.EnsureNotDeferred(_isDeferred, nameof(this.WithDeferredConfig));

        _deferredConfigHandlers.Add(handler ?? throw new ArgumentNullException(nameof(handler)));
        return this;
    }

    public IConsumerConfiguration Build(ClusterConfiguration clusterConfiguration, IDependencyResolver resolver)
    {
        // Deferred handlers are applied to a copy, so building the configuration more than once
        // (e.g. two containers created from the same service collection) gives independent results
        var builder = _deferredConfigHandlers.Count == 0 ? this : this.CreateDeferredCopy();

        DeferredConfig.Apply(
            _deferredConfigHandlers,
            resolver,
            builder,
            () => $"consumer '{builder._name ?? string.Join(",", builder._topics)}' of cluster '{clusterConfiguration.Name}'");

        return builder.BuildCore(clusterConfiguration);
    }

    private ConsumerConfigurationBuilder CreateDeferredCopy()
    {
        var copy = (ConsumerConfigurationBuilder)this.MemberwiseClone();

        copy._isDeferred = true;
        copy.DependencyConfigurator = DeferredConfig.LockedDependencyConfigurator;
        copy._topics = new(_topics);
        copy._topicsPartitions = new(_topicsPartitions);
        copy._statisticsHandlers = new(_statisticsHandlers);
        copy._pendingOffsetsStatisticsHandlers = new(_pendingOffsetsStatisticsHandlers);
        copy._partitionAssignedHandlers = new(_partitionAssignedHandlers);
        copy._partitionRevokedHandlers = new(_partitionRevokedHandlers);
        copy._deferredConfigHandlers = new(_deferredConfigHandlers);

        return copy;
    }

    private IConsumerConfiguration BuildCore(ClusterConfiguration clusterConfiguration)
    {
        var middlewareConfiguration = _middlewareConfigurationBuilder.Build();

        _consumerConfig ??= new Confluent.Kafka.ConsumerConfig();

        var consumerConfigCopy = new Confluent.Kafka.ConsumerConfig(_consumerConfig.ToDictionary(x => x.Key, x => x.Value));

        consumerConfigCopy.BootstrapServers = _consumerConfig.BootstrapServers ?? string.Join(",", clusterConfiguration.Brokers);
        consumerConfigCopy.GroupId = _consumerConfig.GroupId ?? _groupId;
        consumerConfigCopy.AutoOffsetReset = _consumerConfig.AutoOffsetReset ?? _autoOffsetReset;
        consumerConfigCopy.MaxPollIntervalMs = _consumerConfig.MaxPollIntervalMs ?? _maxPollIntervalMs;
        consumerConfigCopy.StatisticsIntervalMs = _consumerConfig.StatisticsIntervalMs ?? _statisticsInterval;

        consumerConfigCopy.EnableAutoOffsetStore = false;
        consumerConfigCopy.EnableAutoCommit = _consumerConfig.PartitionAssignmentStrategy.IsStopTheWorldStrategy() is false;
        consumerConfigCopy.AutoCommitIntervalMs = (int?)_autoCommitInterval.TotalMilliseconds;

        consumerConfigCopy.ReadSecurityInformationFrom(clusterConfiguration);

        return new ConsumerConfiguration(
            consumerConfigCopy,
            _topics,
            _topicsPartitions,
            _name,
            clusterConfiguration,
            _disableManagement,
            _workersCountCalculator,
            _workersCountEvaluationInterval,
            _bufferSize,
            _workerStopTimeout,
            _distributionStrategyFactory,
            middlewareConfiguration,
            _autoMessageCompletion,
            _noStoreOffsets,
            _initialState,
            _autoCommitInterval,
            _statisticsHandlers,
            _partitionAssignedHandlers,
            _partitionRevokedHandlers,
            _pendingOffsetsStatisticsHandlers,
            _customFactory);
    }
}
