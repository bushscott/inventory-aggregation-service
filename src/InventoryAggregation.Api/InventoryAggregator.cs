namespace InventoryAggregation.Api;

/// <summary>Turns records into one Category Summary per category. No HTTP, no state.</summary>
public static class InventoryAggregator
{
    /// <summary>
    /// Groups the available records by category. Categories and their records keep the order the
    /// records arrived in.
    /// </summary>
    /// <exception cref="InvalidDatasetException">A record has an Unknown Category.</exception>
    public static IReadOnlyList<CategorySummary> Aggregate(IEnumerable<InventoryRecord> records) =>
        records
            // Match the category before leaving out records with no stock, so an Unknown
            // Category fails the request even on a record that would not be counted.
            .Select(record => (Category: CategoryNormalizer.Normalize(record.Category), Record: record))
            .Where(entry => IsAvailable(entry.Record))
            .GroupBy(entry => entry.Category, entry => entry.Record)
            .Select(group => new CategorySummary(
                Category: group.Key.DisplayName(),
                TotalInventoryValue: group.Sum(record => record.Price * record.Quantity),
                AvailableRecordCount: group.Count(),
                MostRecentlyUpdated: FindMostRecentlyUpdated(group),
                AvailableRecords: group.Select(ToAvailableRecord).ToList()))
            .ToList();

    /// <summary>Only records with stock count. Zero and negative quantities are left out of every figure.</summary>
    private static bool IsAvailable(InventoryRecord record) => record.Quantity > 0;

    /// <summary>
    /// The available record with the latest last-updated time, or null when none of them has one.
    /// A record with no last-updated time is never chosen. On a tie, the first to arrive wins,
    /// because MaxBy keeps the first of equal values.
    /// </summary>
    private static RecordReference? FindMostRecentlyUpdated(IEnumerable<InventoryRecord> availableRecords)
    {
        var latest = availableRecords
            .Where(record => record.LastUpdated is not null)
            .MaxBy(record => record.LastUpdated);

        return latest is null ? null : ToRecordReference(latest);
    }

    private static AvailableRecord ToAvailableRecord(InventoryRecord record) =>
        new(record.Id, record.Name, record.Price, record.Quantity, record.LastUpdated?.UtcDateTime);

    private static RecordReference ToRecordReference(InventoryRecord record) =>
        new(record.Id, record.Name, record.LastUpdated?.UtcDateTime);
}
