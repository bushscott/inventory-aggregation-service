using Microsoft.AspNetCore.Mvc;

namespace InventoryAggregation.Api.Controllers;

[ApiController]
[Route("api/inventory")]
public class InventoryController(InventoryApiClient inventoryApiClient) : ControllerBase
{
    /// <summary>Fetches the Dataset, then reports it as one Category Summary per category.</summary>
    [HttpGet("summary")]
    public async Task<InventorySummary> GetSummary(CancellationToken cancellationToken)
    {
        var records = await inventoryApiClient.FetchDatasetAsync(cancellationToken);
        return new InventorySummary(InventoryAggregator.Aggregate(records));
    }
}
