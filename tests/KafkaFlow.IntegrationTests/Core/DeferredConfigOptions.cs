namespace KafkaFlow.IntegrationTests.Core;

/// <summary>
/// Options resolved from the container by the cluster configured with WithDeferredConfig
/// </summary>
internal class DeferredConfigOptions
{
    public string Brokers { get; set; }

    public string Topic { get; set; }

    public string GroupId { get; set; }
}
