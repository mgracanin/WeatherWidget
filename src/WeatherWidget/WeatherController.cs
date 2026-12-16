using System.IO;
using System.Net;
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
    private bool recovering;
    private DateTimeOffset providerUntil;
    private volatile bool disposed;

    // The application owns the client shared with city search. The controller owns its timer.
    public WeatherController(
        AppSettings settings,
        IRefreshScheduler scheduler,
        WeatherClient client,
        string? cachePath = null,
        Action<string>? logger = null,
        TimeProvider? clock = null
    )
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

    private void NotifyChanged()
    {
        // A failed view must not block other views or stop the refresh timer.
        foreach (var subscriber in Delegate.EnumerateInvocationList(Changed))
        {
            try
            {
                subscriber();
            }
            catch (Exception ex)
            {
                log("Weather change notification failed: " + ex);
            }
        }
    }

    private TimeSpan RetryDelay()
    {
        ReadOnlySpan<int> seconds = recovering ? [10, 30, 60, 120, 240, 480] : [60, 120, 240, 480];
        return failures > 0 && failures <= seconds.Length
            ? TimeSpan.FromSeconds(seconds[failures - 1])
            : TimeSpan.FromMinutes(15);
    }

    private void ScheduleNext()
    {
        var remaining = providerUntil - clock.GetUtcNow();
        var delay = remaining > TimeSpan.Zero ? remaining : RetryDelay();
        // Recheck long Retry-After dates within the dispatcher timer's supported range.
        scheduler.Schedule(delay > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : delay, () => RefreshAsync());
    }

    public async Task RefreshAsync(bool changedCity = false)
    {
        if (disposed || (IsLoading && !changedCity))
            return;
        if (changedCity)
        {
            request?.Cancel();
            Snapshot = null;
            failures = 0;
            recovering = false;
        }
        if (clock.GetUtcNow() < providerUntil)
        {
            ScheduleNext();
            if (changedCity)
                NotifyChanged();
            return;
        }
        using var own = new CancellationTokenSource(TimeSpan.FromSeconds(25), clock);
        request = own;
        IsLoading = true;
        Error = null;
        NotifyChanged();
        var location = Location();
        try
        {
            var result = await client.FetchAsync(location, own.Token);
            if (disposed || request != own)
                return;
            Snapshot = result;
            Offline = false;
            Error = null;
            failures = 0;
            recovering = false;
            cache.Save(result);
        }
        catch (OperationCanceledException)
        {
            if (disposed || request != own)
                return;
            Offline = true;
            Error = UiText.T(
                settings.Language,
                "Zahtjev je istekao. Ponovni pokušaj slijedi automatski.",
                "Request timed out. Retrying automatically."
            );
            failures++;
        }
        catch (Exception ex)
            when (ex
                    is HttpRequestException
                        or IOException
                        or JsonException
                        or InvalidDataException
                        or ArgumentException
                        or InvalidTimeZoneException
            )
        {
            if (disposed || request != own)
                return;
            Offline = true;
            Error = ex.Message;
            failures++;
            if (ex is not (HttpRequestException { StatusCode: null } or IOException))
                recovering = false;
            if (
                ex is HttpRequestException
                {
                    StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
                }
            )
            {
                var now = clock.GetUtcNow();
                var retry = (ex as WeatherProviderException)?.RetryAfter;
                var requested = retry?.Date ?? now + (retry?.Delta ?? TimeSpan.Zero);
                providerUntil = now + RetryDelay();
                if (requested > providerUntil)
                    providerUntil = requested;
            }
            log("Weather refresh failed: " + ex.Message);
        }
        finally
        {
            if (request == own && !disposed)
            {
                IsLoading = false;
                request = null;
                ScheduleNext();
                NotifyChanged();
            }
        }
    }

    public void ScheduleRefresh(bool resumed = false)
    {
        if (disposed)
            return;
        scheduler.Post(() =>
        {
            if (resumed && clock.GetUtcNow() >= providerUntil)
            {
                recovering = true;
                failures = 0;
            }
            return RefreshAsync();
        });
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        scheduler.Dispose();
        request?.Cancel();
    }
}
