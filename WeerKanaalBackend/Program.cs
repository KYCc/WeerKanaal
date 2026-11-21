using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WeerKanaalBackend.Orchestrator;
using WeerKanaalBackend.Weather;

// The daily-reel workflow retries this exit code: nothing was sent to Instagram yet, so a rerun can't double-post.
const int FailedBeforePublishExitCode = 75;

// Load local .env for development (a no-op in CI, where vars come from the real environment).
if (File.Exists(".env")) DotNetEnv.Env.Load();

var builder = Host.CreateApplicationBuilder(args);

// HttpClient factory for the weather provider.
builder.Services.AddHttpClient<IWeatherProvider, OpenMeteoWeatherProvider>(client =>
{
    client.BaseAddress = new Uri("https://api.open-meteo.com/");
    client.Timeout = Timeout.InfiniteTimeSpan;
    client.DefaultRequestHeaders.Accept.Add(
        new MediaTypeWithQualityHeaderValue("application/json"));
    client.DefaultRequestHeaders.Add("User-Agent", "weer-kanaal-belgie");
})
.AddStandardResilienceHandler(options =>
{
    // Open-Meteo's free tier rate-limits per IP and GitHub runners share IPs, so the odd 429 is expected.
    // The retry honours the 429's Retry-After header; the default 30s total timeout cut that wait short.
    options.Retry.MaxRetryAttempts = 5;
    options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
});

builder.Services.AddScoped<Orchestrator>();

// Disposing the host on exit flushes the console logger, so the last log lines aren't lost.
using var host = builder.Build();

using var scope = host.Services.CreateScope();
var orchestrator = scope.ServiceProvider.GetRequiredService<Orchestrator>();
try
{
    await orchestrator.RunAsync(publish: !args.Contains("--no-publish"));
}
catch (Exception e) when (!orchestrator.PublishStarted)
{
    host.Services.GetRequiredService<ILogger<Program>>().LogError(e, "Daily run failed before publishing");
    return FailedBeforePublishExitCode;
}

return 0;
