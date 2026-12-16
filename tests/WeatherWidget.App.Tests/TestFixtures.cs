using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Threading;
using WeatherWidget;
using WeatherWidget.Core;

internal static partial class Program
{
    private static async Task<WeatherSnapshot> BuildFixtureSnapshot()
    {
        using var http = new HttpClient(new FixtureHandler(_ => Ok(fixture)));
        using var client = new WeatherClient(http);
        return await client.FetchAsync(new WeatherLocation("Zagreb", 45.815, 15.982, null, "Croatia"));
    }

    private static AppSettings Settings(string name = "Zagreb", double latitude = 45.815, double longitude = 15.982) =>
        new()
        {
            CityName = name,
            Latitude = latitude,
            Longitude = longitude,
            Language = "en",
        };

    private static ControllerHarness NewController(string cachePath, AppSettings settings, HttpMessageHandler handler)
    {
        var http = new HttpClient(handler);
        var weather = new WeatherClient(http);
        var controller = new WeatherController(
            settings,
            new DispatcherRefreshScheduler(Dispatcher.CurrentDispatcher),
            weather,
            cachePath,
            _ => { }
        );
        return new ControllerHarness(controller, http, settings);
    }

    private static HttpResponseMessage Ok(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static void True(bool value, string? message = null)
    {
        if (!value)
            throw new InvalidOperationException(message ?? "Expected true.");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }

    private static void Same(object? expected, object? actual)
    {
        if (!ReferenceEquals(expected, actual))
            throw new InvalidOperationException("Expected the original object instance to remain unchanged.");
    }

    private sealed class ControllerHarness(WeatherController controller, HttpClient http, AppSettings settings)
        : IDisposable
    {
        public WeatherController Controller { get; } = controller;
        public AppSettings Settings { get; } = settings;

        public void UpdateSettings(string name, double latitude, double longitude)
        {
            Settings.CityName = name;
            Settings.Latitude = latitude;
            Settings.Longitude = longitude;
        }

        public void DisposeHttp() => http.Dispose();

        public void Dispose()
        {
            Controller.Dispose();
            http.Dispose();
        }
    }

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string root = Path.Combine(
            Path.GetTempPath(),
            "WeatherWidget.App.Tests-" + Guid.NewGuid().ToString("N")
        );
        public string CachePath => Path.Combine(root, "weather-cache.json");
        public string SettingsPath => Path.Combine(root, "nested", "settings.json");

        public void EnsureDirectory() => Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);

        public async Task WriteCache(string content)
        {
            Directory.CreateDirectory(root);
            await File.WriteAllTextAsync(CachePath, content);
        }

        public void Dispose()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FixtureHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => Task.FromResult(responseFactory(request));
    }

    private sealed class SupersedingHandler(string body) : HttpMessageHandler
    {
        private int count;
        public int CallCount => Volatile.Read(ref count);
        public TaskCompletionSource FirstRequestStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (Interlocked.Increment(ref count) == 1)
            {
                FirstRequestStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return Ok(body);
        }
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        public TaskCompletionSource RequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                CancellationObserved.TrySetResult();
                throw;
            }
            throw new InvalidOperationException("Unreachable");
        }
    }
}
