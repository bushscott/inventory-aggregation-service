namespace InventoryAggregation.Api;

/// <summary>Reads records from the Inventory API. The only part of the service that knows about HTTP.</summary>
public interface IInventoryApiClient
{
    /// <summary>
    /// Fetches the Dataset: every page, checked by <see cref="DatasetValidator"/>. Returns the
    /// unique records in the order they arrived. Any page that fails, or any failed check, fails
    /// the whole fetch.
    /// </summary>
    Task<IReadOnlyList<InventoryRecord>> FetchDatasetAsync(CancellationToken cancellationToken);
}
