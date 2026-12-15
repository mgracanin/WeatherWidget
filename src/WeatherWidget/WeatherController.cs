using System.IO;
using System.Net.Http;
using System.Text.Json;
using WeatherWidget.Core;

namespace WeatherWidget;

internal sealed class WeatherController : IDisposable
{
    private readonly WeatherClient client;
    public WeatherSnapshot? Snapshot { get; private set; }
    public bool Offline { get; private set; }
    public string? Error { get; private set; }
    public bool IsLoading { get; private set; }
    public event Action? Changed;
    private readonly AppSettings settings;
    private readonly IRefreshScheduler scheduler;
    private readonly WeatherCache cache;
    private readonly TimeProvider clock;
    private readonly Action<string> log;
    private CancellationTokenSource? request;
    private int failures;
    private volatile bool disposed;

    // The application owns the client shared with city search. The controller owns its timer.
    public WeatherController(AppSettings settings, IRefreshScheduler scheduler, WeatherClient client,
        string? cachePath = null, Action<string>? logger = null, TimeProvider? clock = null)
    {
        this.settings = settings;
        this.scheduler = scheduler;
        this.client = client;
        this.clock = clock ?? TimeProvider.System;
        log = logger ?? AppSettings.Log;
        cache = new WeatherCache(cachePath ?? Path.Combine(AppSettings.DataDirectory, "weather-cache.json"), log);
        Snapshot = cache.Load(Location(), this.clock.GetUtcNow());
        Offline = Snapshot != null;
        ScheduleNext();
    }

    private WeatherLocation Location() => new(settings.CityName, settings.Latitude, settings.Longitude);

    private void ScheduleNext()
    {
        int seconds = failures is 0 or >= 5 ? 900 : 60 << (failures - 1);
        scheduler.Schedule(TimeSpan.FromSeconds(seconds), () => RefreshAsync());
    }

    public async Task RefreshAsync(bool changedCity = false)
    {
        if (disposed || (IsLoading && !changedCity)) return;
        if (changedCity) { request?.Cancel(); Snapshot = null; failures = 0; }
        var own = new CancellationTokenSource(TimeSpan.FromSeconds(25), clock);
        request = own; IsLoading = true; Error = null; Changed?.Invoke();
        var location = Location();
        try
        {
            var result = await client.FetchAsync(location, own.Token);
            if (disposed || request != own) return;
            Snapshot = result; Offline = false; Error = null; failures = 0;
            cache.Save(result);
        }
        catch (OperationCanceledException)
        {
            if (disposed || request != own) return;
            Offline = true; Error = UiText.T(settings.Language, "Zahtjev je istekao. Ponovni pokušaj slijedi automatski.", "Request timed out. Retrying automatically."); failures++;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidDataException or ArgumentException or InvalidTimeZoneException)
        {
            if (disposed || request != own) return;
            Offline = true; Error = ex.Message; failures++;
            log("Weather refresh failed: " + ex.Message);
        }
        finally
        {
            if (request == own && !disposed)
            {
                IsLoading = false; request = null;
                ScheduleNext();
                Changed?.Invoke();
            }
            own.Dispose();
        }
    }

    public void ScheduleRefresh()
    {
        if (!disposed) scheduler.Post(() => RefreshAsync());
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        scheduler.Dispose();
        request?.Cancel();
    }
}
