using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Polly.Timeout;

namespace InventoryAggregation.Api;

/// <summary>
/// Reads the Dataset from the Inventory API. The only part of the service that knows about HTTP.
/// It is a typed client: the <see cref="HttpClient"/> it is given is set up in Program.cs, with
/// the base URL, the API key header and the resilience handler.
/// </summary>
public sealed class InventoryApiClient(
    HttpClient httpClient,
    IOptions<InventoryApiOptions> options,
    ILogger<InventoryApiClient> logger)
{
    /// <summary>
    /// The usual web JSON settings, made strict so a malformed response fails instead of being
    /// read as something plausible.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // A number written as text, such as "19.99", is a value in the wrong format.
        NumberHandling = JsonNumberHandling.Strict,
        // Every field must be present. Without this, a missing price or quantity would read as 0.
        // Name, category and last-updated time may still be null.
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>
    /// Fetches the Dataset: every page, checked by <see cref="DatasetValidator"/>. Returns the
    /// unique records in the order they arrived. Any page that fails, or any failed check, fails
    /// the whole fetch.
    /// </summary>
    /// <exception cref="InventoryApiUnavailableException">
    /// The Inventory API could not be reached, timed out or answered with an error status, even
    /// after retries.
    /// </exception>
    /// <exception cref="InvalidDatasetException">
    /// A page could not be read, or the Dataset failed a check.
    /// </exception>
    public async Task<IReadOnlyList<InventoryRecord>> FetchDatasetAsync(CancellationToken cancellationToken)
    {
        // Read once, so the pages are requested and validated with the same page size.
        var pageSize = options.Value.PageSize;

        // The time includes any retries, and the wait for the rate limit to reset.
        var stopwatch = Stopwatch.StartNew();
        var pages = await FetchAllPagesAsync(pageSize, cancellationToken);
        stopwatch.Stop();

        var records = DatasetValidator.Validate(pages, pageSize);

        // Validation passed, so every record received beyond the unique ones was an identical copy.
        var recordsReceived = pages.Sum(page => page.Records.Count);
        logger.LogInformation(
            "Fetched the dataset from the Inventory API. Pages: {PageCount}, unique records: {UniqueRecordCount}, repeated records removed: {RepeatedRecordCount}, time taken: {ElapsedMilliseconds} ms.",
            pages.Count, records.Count, recordsReceived - records.Count, stopwatch.ElapsedMilliseconds);

        return records;
    }

    /// <summary>
    /// Fetches every page, one after another, from page 1 up to the page count that page 1
    /// reports. Any page that fails fails the whole fetch.
    /// </summary>
    private async Task<IReadOnlyList<InventoryPage>> FetchAllPagesAsync(int pageSize, CancellationToken cancellationToken)
    {
        // Page 1 says how many pages there are. The rest follow one at a time; the resilience
        // handler waits out the rate limit when the requests exceed it.
        var firstPage = await FetchPageAsync(pageNumber: 1, pageSize, cancellationToken);
        var pages = new List<InventoryPage> { firstPage };
        for (var pageNumber = 2; pageNumber <= firstPage.TotalPages; pageNumber++)
        {
            pages.Add(await FetchPageAsync(pageNumber, pageSize, cancellationToken));
        }

        return pages;
    }

    /// <summary>
    /// Fetches one page. Every way the request can fail becomes one of our two exceptions, with
    /// the lower-level exception kept as the inner exception.
    /// </summary>
    private async Task<InventoryPage> FetchPageAsync(int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        InventoryPage? page;
        try
        {
            page = await httpClient.GetFromJsonAsync<InventoryPage>(
                $"/api/records?page={pageNumber}&pageSize={pageSize}", JsonOptions, cancellationToken);
        }
        catch (HttpRequestException exception) when (exception.StatusCode is { } status)
        {
            throw new InventoryApiUnavailableException(
                $"The Inventory API answered page {pageNumber} with status {(int)status} ({status}).", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new InventoryApiUnavailableException(
                $"The Inventory API could not be reached for page {pageNumber}.", exception);
        }
        catch (TimeoutRejectedException exception)
        {
            // The resilience handler gave up waiting for the response (its timeouts are in Program.cs).
            throw new InventoryApiUnavailableException(
                $"The Inventory API did not answer page {pageNumber} in time.", exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient's own timeout elapsed. The resilience handler's timeouts end once the
            // headers arrive, so this one is what stops a body that stalls. (When our own caller
            // cancels, that is not a failure to report.)
            throw new InventoryApiUnavailableException(
                $"The Inventory API did not answer page {pageNumber} in time.", exception);
        }
        catch (IOException exception)
        {
            // The body is read after the headers arrive, so a dropped connection can surface here.
            throw new InventoryApiUnavailableException(
                $"The connection to the Inventory API dropped before page {pageNumber} was complete.", exception);
        }
        catch (JsonException exception)
        {
            throw new InvalidDatasetException(
                $"The Inventory API's page {pageNumber} could not be read at {exception.Path}.", exception);
        }

        RejectNulls(page, pageNumber);

        return page;
    }

    /// <summary>
    /// Fails when the response has null in place of the page, its records list or a record. The
    /// JSON reader lets these through, but everything after this relies on them being there.
    /// </summary>
    private static void RejectNulls([NotNull] InventoryPage? page, int pageNumber)
    {
        if (page is null)
        {
            throw NullAt(pageNumber, "$");
        }

        if (page.Records is null)
        {
            throw NullAt(pageNumber, "$.records");
        }

        for (var index = 0; index < page.Records.Count; index++)
        {
            if (page.Records[index] is null)
            {
                throw NullAt(pageNumber, $"$.records[{index}]");
            }
        }
    }

    /// <summary>The location is a JSON path, as in the JSON reader's own errors.</summary>
    private static InvalidDatasetException NullAt(int pageNumber, string location) =>
        new($"The Inventory API's page {pageNumber} has null at {location}.");
}
