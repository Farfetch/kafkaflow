using System;
using System.Collections.Generic;

namespace KafkaFlow.Configuration;

/// <summary>
/// Helpers shared by the configuration builders to run handlers registered with WithDeferredConfig
/// </summary>
internal static class DeferredConfig
{
    /// <summary>
    /// An <see cref="IDependencyConfigurator"/> exposed to deferred handlers: by the time they run the container is
    /// already built, so any registration would be silently lost. Fail loudly instead.
    /// </summary>
    public static readonly IDependencyConfigurator LockedDependencyConfigurator = new LockedConfigurator();

    public static void Apply<TBuilder>(
        List<Action<IDependencyResolver, TBuilder>> handlers,
        IDependencyResolver resolver,
        TBuilder builder,
        Func<string> describeTarget)
    {
        foreach (var handler in handlers)
        {
            try
            {
                handler(resolver, builder);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"KafkaFlow: failed to apply the deferred configuration of {describeTarget()}: {ex.Message}",
                    ex);
            }
        }
    }

    public static void EnsureNotDeferred(bool isDeferred, string operation)
    {
        if (isDeferred)
        {
            throw NotAllowed(operation);
        }
    }

    private static InvalidOperationException NotAllowed(string operation) =>
        new(
            $"'{operation}' cannot be called inside WithDeferredConfig. " +
            "Deferred handlers run after the dependency container is built, so they can only change configuration values " +
            "(brokers, topics, group id, client configs...). Move producers, consumers, middlewares and any service " +
            "registration outside of WithDeferredConfig.");

    private sealed class LockedConfigurator : IDependencyConfigurator
    {
        public IDependencyConfigurator Add(Type serviceType, Type implementationType, InstanceLifetime lifetime) =>
            throw NotAllowed($"Register service {serviceType.Name}");

        public IDependencyConfigurator Add<TService, TImplementation>(InstanceLifetime lifetime)
            where TService : class
            where TImplementation : class, TService =>
            throw NotAllowed($"Register service {typeof(TService).Name}");

        public IDependencyConfigurator Add<TService>(InstanceLifetime lifetime)
            where TService : class =>
            throw NotAllowed($"Register service {typeof(TService).Name}");

        public IDependencyConfigurator Add<TImplementation>(TImplementation service)
            where TImplementation : class =>
            throw NotAllowed($"Register service {typeof(TImplementation).Name}");

        public IDependencyConfigurator Add<TImplementation>(
            Type serviceType,
            Func<IDependencyResolver, TImplementation> factory,
            InstanceLifetime lifetime) =>
            throw NotAllowed($"Register service {serviceType.Name}");
    }
}
