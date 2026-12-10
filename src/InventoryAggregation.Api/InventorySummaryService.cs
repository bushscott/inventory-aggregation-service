namespace InventoryAggregation.Api;

/// <summary>Produces the inventory summary: fetches the Dataset, then aggregates it.</summary>
public sealed class InventorySummaryService(IInventoryApiClient inventoryApi)
{
    public async Task<InventorySummary> GetSummaryAsync(CancellationToken cancellationToken) =>
        new(InventoryAggregator.Aggregate(await inventoryApi.FetchDatasetAsync(cancellationToken)));
}
