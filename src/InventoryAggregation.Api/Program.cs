using System.Diagnostics;
using InventoryAggregation.Api;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly.Telemetry;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<InventoryApiOptions>()
    .BindConfiguration(InventoryApiOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddHttpClient<InventoryApiClient>((services, httpClient) =>
{
    var options = services.GetRequiredService<IOptions<InventoryApiOptions>>().Value;
    httpClient.BaseAddress = new Uri(options.BaseUrl);
    httpClient.DefaultRequestHeaders.Add("X-Api-Key", options.ApiKey);
})
// Microsoft's defaults: up to 3 retries on 429, 5xx, 408, timeouts and connection failures,
// honouring Retry-After, with 10 seconds per attempt and 30 seconds per request in total.
.AddStandardResilienceHandler();

// A breakpoint stops the code but not the clock. When the code resumes, a timeout that was
// running counts the whole pause as waiting time and fires at once, setting off a retry or a 503.
// So when the service is started in Development under a debugger, calls to the Inventory API
// have no timeouts. Tests run in the "Testing" environment, so debugging a test keeps its timeouts.
var debuggingLocally = builder.Environment.IsDevelopment() && Debugger.IsAttached;
if (debuggingLocally)
{
    builder.Services.AddHttpClient<InventoryApiClient>(httpClient => httpClient.Timeout = Timeout.InfiniteTimeSpan);
    // Polly applies no timeout when the generator returns an infinite time span. The Timeout
    // setting itself cannot be turned off: the library caps it at a day.
    builder.Services.ConfigureAll<HttpStandardResilienceOptions>(resilience =>
    {
        resilience.AttemptTimeout.TimeoutGenerator = _ => ValueTask.FromResult(Timeout.InfiniteTimeSpan);
        resilience.TotalRequestTimeout.TimeoutGenerator = _ => ValueTask.FromResult(Timeout.InfiniteTimeSpan);
    });
}

// The resilience library logs the attempt that uses up the last retry as an error. The central
// exception handler logs that failure as an error already, with its full cause, so the library's
// own entries stay at warning level at most.
builder.Services.Configure<TelemetryOptions>(telemetry =>
    telemetry.SeverityProvider = arguments =>
        arguments.Event.Severity > ResilienceEventSeverity.Warning
            ? ResilienceEventSeverity.Warning
            : arguments.Event.Severity);

builder.Services.AddControllers();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
// Our handler writes every error response, but UseExceptionHandler() refuses to start without this.
builder.Services.AddProblemDetails();

var app = builder.Build();

if (debuggingLocally)
{
    // A warning, so it stands out: this run does not time out the way a normal run does.
    app.Logger.LogWarning("The service started under a debugger, so calls to the Inventory API have no timeouts. Retries are unchanged.");
}

app.UseExceptionHandler();
app.MapControllers();

app.Run();
