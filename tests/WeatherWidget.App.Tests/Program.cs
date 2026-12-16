using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WeatherWidget;
using WeatherWidget.Core;

internal static partial class Program
{
    private static readonly string FixturePath = Path.Combine(AppContext.BaseDirectory, "fixtures", "Zagreb-live.json");
    private static string fixture = "";

    [STAThread]
    private static void Main(string[] args)
    {
        LegacyArtwork.RootOverride = Path.Combine(
            Path.GetTempPath(),
            "WeatherWidgetNoLegacy-" + Guid.NewGuid().ToString("N")
        );
        if (args.Contains("--desktop-checks"))
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        _ = PreviewRenderer.FixtureApp;
        fixture = File.ReadAllText(FixturePath);
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var exitCode = 0;
        dispatcher.BeginInvoke(
            DispatcherPriority.Normal,
            new Action(async () =>
            {
                try
                {
                    exitCode =
                        args.Contains("--desktop-checks") ? await DesktopChecks()
                        : args.Contains("--render-settings") ? await SettingsChecks.Render()
                        : args.Contains("--benchmark-render", StringComparer.OrdinalIgnoreCase)
                            ? await PreviewRenderer.BenchmarkAsync(fixture, args.Last())
                        : args.Contains("--render-previews", StringComparer.OrdinalIgnoreCase)
                            ? await PreviewRenderer.RenderAsync(fixture)
                        : await RunAll();
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Harness error: {exception}");
                    exitCode = 1;
                }
                dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
            })
        );
        Dispatcher.Run();
        Environment.ExitCode = exitCode;
    }

    private static Task TrayFirstOpen()
    {
        var app = PreviewRenderer.FixtureApp;
        using var menu = TrayController.BuildTrayMenu(app.BuildWidgetMenu);
        var opening = typeof(System.Windows.Forms.ToolStripDropDown).GetMethod(
            "OnOpening",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance
        )!;
        var previous = app.Settings.Locked;
        try
        {
            for (int i = 0; i < 2; i++)
            {
                app.Settings.Locked = i == 0;
                var args = new System.ComponentModel.CancelEventArgs(true);
                opening.Invoke(menu, new object[] { args });
                if (args.Cancel || menu.Items.Count == 0)
                    throw new Exception("First opening was cancelled despite populated items.");
                var items = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToArray();
                if (items.Any(item => item.HasDropDownItems))
                    throw new Exception("Preferences should not be nested in the tray menu.");
                if (!items.Any(item => item.Text is "Settings…" or "Postavke…"))
                    throw new Exception("Settings entry missing.");
                if (items.Length > 6)
                    throw new Exception("Tray menu has too many actions.");
                if (
                    !items.Any(item =>
                        item.Text is "Lock position" or "Zaključaj položaj" && item.Checked == app.Settings.Locked
                    )
                )
                    throw new Exception("Tray lock state is stale.");
            }
        }
        finally
        {
            app.Settings.Locked = previous;
        }
        return Task.CompletedTask;
    }

    private static async Task PlacementRecovery()
    {
        var settings = new AppSettings
        {
            Left = -1100,
            Top = 700,
            Locked = true,
        };
        var original = new System.Drawing.Rectangle(-1920, 0, 1920, 1080);
        var temporary = new System.Drawing.Rectangle(0, 0, 1024, 768);
        var desired = WidgetWindow.DesiredPosition(settings, 0, 0);
        var fallback = WidgetWindow.FitPosition(desired, 130, 67, temporary);
        if (fallback.X != 0 || fallback.Y != 700)
            throw new Exception("Disconnected display fallback is not visible.");
        var restored = WidgetWindow.FitPosition(
            WidgetWindow.DesiredPosition(settings, fallback.X, fallback.Y),
            130,
            67,
            original
        );
        if (restored != desired || settings.Left != -1100 || settings.Top != 700)
            throw new Exception("Temporary fallback replaced the preferred position.");
        settings.Left = 1800;
        settings.Top = 950;
        var reduced = WidgetWindow.FitPosition(WidgetWindow.DesiredPosition(settings, 0, 0), 260, 134, temporary);
        if (reduced.X != 764 || reduced.Y != 634)
            throw new Exception("Reduced resolution/large widget is not clamped.");
        var full = WidgetWindow.FitPosition(
            WidgetWindow.DesiredPosition(settings, reduced.X, reduced.Y),
            130,
            67,
            new(0, 0, 1920, 1080)
        );
        if (full.X != 1800 - 10 || full.Y != 950)
            throw new Exception("Restored resolution did not return to the preferred edge.");
        settings.Left = null;
        settings.Top = null;
        if (WidgetWindow.DesiredPosition(settings, 40, 50) != new System.Drawing.Point(40, 50))
            throw new Exception("First-run position lost.");
        var app = PreviewRenderer.FixtureApp;
        var previous = app.Settings;
        var property = typeof(App).GetProperty(nameof(App.Settings))!;
        WidgetWindow? window = null;
        try
        {
            var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            settings.Left = area.Left + 50;
            settings.Top = area.Top + 60;
            property.SetValue(app, settings);
            window = new WidgetWindow(app, _ => { });
            var handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            Native.SetWindowPos(
                handle,
                0,
                area.Left + 200,
                area.Top + 200,
                0,
                0,
                Native.NoActivate | Native.NoSize | 0x4
            );
            window.SavePosition(); // Even explicit saves cannot replace a locked anchor.
            if (settings.Left != area.Left + 50 || settings.Top != area.Top + 60)
                throw new Exception("Locked save overwrote the anchor.");
            // Exercise the scheduled display recovery with the native window displaced.
            settings.Locked = false;
            Native.SendMessageTimeout(handle, 0x007E, 0, 0, 0, 1000, out _);
            await Task.Delay(TimeSpan.FromSeconds(2.5));
            Native.GetWindowRect(handle, out var rect);
            if (rect.Left != settings.Left || rect.Top != settings.Top)
                throw new Exception(
                    $"Native window {rect.Left},{rect.Top} did not return to {settings.Left},{settings.Top}; size {rect.Width}x{rect.Height}; alive={window.IsNativeWindowAlive}."
                );
        }
        finally
        {
            window?.Close();
            property.SetValue(app, previous);
        }
    }

    private static async Task<int> RunAll()
    {
        var tests = new (string Name, Func<Task> Run)[]
        {
            ("dispatcher scheduler posts from background and replaces pending timer", DispatcherScheduling),
            ("posted and timed refresh faults are logged", SchedulerFaults),
            ("subscriber faults cannot strand a weather refresh", SubscriberFaults),
            ("injected timeout cancels refresh and schedules retry", RefreshTimeout),
            ("refresh schedule, retries, recovery and disposal", RefreshSchedule),
            ("wake retries recover automatically and return to normal cadence", WakeRecovery),
            ("provider overload blocks early wake, network and manual retries", ProviderBackoff),
            ("cache clock tolerance and failed replacement", CacheClock),
            ("matching cache loads offline and mismatching coordinates are ignored", CacheCoordinateMatch),
            ("corrupt and schema-invalid caches are ignored", InvalidCachesAreIgnored),
            ("HTTP failure preserves the previous snapshot", FailurePreservesSnapshot),
            ("city change cancels the obsolete request", CityChangeSupersedesRequest),
            ("malformed provider data is surfaced and remains recoverable", MalformedResponseIsNonfatal),
            ("provider IO failure is surfaced as offline", IoFailureIsNonfatal),
            ("disposal cancels pending work", DisposalCancelsRequest),
            ("settings round-trip and atomically replace the file", SettingsRoundTrip),
            ("corrupt settings recover defaults without app-data logging", CorruptSettingsRecover),
            ("invalid settings normalize and valid option values are preserved", SettingsNormalizeValues),
            ("tray icon is embedded with all Windows sizes", EmbeddedIconFrames),
            ("weather artwork assets load and forecast layout has 12-hour and 5-day views", ForecastLayoutAndAssets),
            ("forecast close is safe when closing triggers deactivation or another close", ForecastCloseRegression),
            ("forecast refresh reuses controls and replaces dynamic values", () => PerfChecks.ForecastRefresh(fixture)),
            ("unchanged presentation reuse and visible state boundaries", () => PerfChecks.PresentationReuse(fixture)),
            ("nine theme choices persist, reuse frozen artwork and repaint correctly", () => ThemeChecks.Run(fixture)),
            ("tray menu opens on the first request and refreshes checked options", TrayFirstOpen),
            ("rain-soon resolution, freshness and precipitation types", ExtraChecks.Rain),
            ("notification opt-in, quiet hours, persisted cooldown and city changes", ExtraChecks.Notifications),
            ("edge snapping across negative and oversized monitor bounds", ExtraChecks.Snapping),
            ("resume recovery preserves the preferred position across temporary display changes", PlacementRecovery),
            ("expired tray readings are hidden online and offline", ExtraChecks.TrayExpiry),
            ("bounded localized tray tooltip with units and offline status", ExtraChecks.TrayTooltip),
            ("editor resynchronizes controls after a concurrent resize and lock", SettingsChecks.Reapply),
            ("editor merges concurrent changes and rebases after apply", SettingsChecks.Merge),
            ("all editor preferences persist without overwriting placement or alerts", SettingsChecks.Persistence),
            (
                "save/startup failures leave live settings unchanged and roll back registration",
                SettingsChecks.SaveFailures
            ),
            ("settings controls apply draft choices, cancel edits and retain failed saves", SettingsChecks.Editor),
            (
                "saved locations persist, normalize and isolate drafts; temperature trends respect freshness",
                LocationPreferenceChecks.Run
            ),
            (
                "IP discovery validates bounded HTTPS responses and respects Windows denial",
                LocationDiscoveryChecks.Provider
            ),
            ("discovery is explicit, drafts results and cancels on editor close", LocationDiscoveryChecks.Editor),
            ("local legacy import validates PNGs, reloads art and safely falls back", LegacyArtworkChecks.Run),
        };
        var failures = 0;
        foreach (var test in tests)
        {
            try
            {
                await test.Run();
                Console.WriteLine($"PASS {test.Name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Name}: {exception.Message}");
            }
        }
        Console.WriteLine($"{tests.Length - failures}/{tests.Length} controller checks passed");
        return failures == 0 ? 0 : 1;
    }

    private static async Task ForecastCloseRegression()
    {
        var window = new ForecastWindow();
        int closingCount = 0,
            closedCount = 0;
        window.Closing += (_, _) =>
        {
            closingCount++;
            window.DismissWhenInactive();
            window.RequestClose();
        };
        window.Closed += (_, _) => closedCount++;
        window.RequestClose();
        window.RequestClose();
        window.DismissWhenInactive();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Equal(1, closingCount);
        Equal(1, closedCount);
    }

    private sealed class ManualScheduler : IRefreshScheduler
    {
        public TimeSpan Delay { get; private set; }
        public Func<Task>? Pending { get; private set; }
        public Func<Task>? Posted { get; private set; }

        public void Schedule(TimeSpan delay, Func<Task> refresh)
        {
            Delay = delay;
            Pending = refresh;
        }

        public void Post(Func<Task> refresh) => Posted = refresh;

        public void Dispose() => Pending = null;
    }

    private static async Task DispatcherScheduling()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var scheduler = new DispatcherRefreshScheduler(dispatcher);
        var posted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.Run(() =>
            scheduler.Post(() =>
            {
                posted.TrySetResult(dispatcher.CheckAccess());
                return Task.CompletedTask;
            })
        );
        True(await posted.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        var fired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler.Schedule(TimeSpan.Zero, () =>
        {
            fired.TrySetResult(false);
            return Task.CompletedTask;
        });
        scheduler.Schedule(TimeSpan.FromMilliseconds(10), () =>
        {
            fired.TrySetResult(dispatcher.CheckAccess());
            return Task.CompletedTask;
        });
        True(await fired.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private sealed class TimeoutClock : TimeProvider
    {
        public TimeSpan Delay { get; private set; }
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;

        public Action? Fire { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delay = dueTime;
            Fire = () => callback(state);
            return new System.Threading.Timer(callback, state, Timeout.Infinite, Timeout.Infinite);
        }
    }

    private static async Task SchedulerFaults()
    {
        var logged = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DispatcherRefreshScheduler(Dispatcher.CurrentDispatcher, text =>
            logged.TrySetResult(text)
        );
        scheduler.Post(() => throw new InvalidOperationException("posted fault"));
        True((await logged.Task.WaitAsync(TimeSpan.FromSeconds(5))).Contains("posted fault"));

        logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler.Schedule(TimeSpan.Zero, async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("timer fault");
        });
        True((await logged.Task.WaitAsync(TimeSpan.FromSeconds(5))).Contains("timer fault"));
    }

    private static async Task SubscriberFaults()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var logs = new List<string>();
        int requests = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
                ++requests == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Ok(fixture)
            )
        );
        using var client = new WeatherClient(http);
        var clock = new TimeoutClock();
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            logs.Add,
            clock
        );
        int notifications = 0;
        controller.Changed += () => throw new InvalidOperationException("test subscriber");
        controller.Changed += () => notifications++;

        await controller.RefreshAsync();
        True(!controller.IsLoading && controller.Offline);
        Equal(TimeSpan.FromMinutes(1), scheduler.Delay);
        clock.Now += scheduler.Delay;
        await scheduler.Pending!();
        True(!controller.IsLoading && !controller.Offline && controller.Snapshot != null);
        Equal(2, requests);
        Equal(4, notifications);
        Equal(4, logs.Count(message => message.Contains("test subscriber")));
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
    }

    private static async Task RefreshTimeout()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var clock = new TimeoutClock();
        var handler = new BlockingHandler();
        using var http = new HttpClient(handler);
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            _ => { },
            clock
        );
        var pending = controller.RefreshAsync();
        await handler.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Equal(TimeSpan.FromSeconds(25), clock.Delay);
        clock.Fire!();
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        True(handler.CancellationObserved.Task.IsCompleted && controller.Offline && !controller.IsLoading);
        True(controller.Error?.Contains("timed out") == true);
        Equal(TimeSpan.FromMinutes(1), scheduler.Delay);
    }

    private static async Task RefreshSchedule()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var clock = new TimeoutClock();
        int calls = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
                ++calls <= 6 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Ok(fixture)
            )
        );
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            _ => { },
            clock
        );
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
        foreach (var seconds in new[] { 60, 120, 240, 480, 900, 900 })
        {
            await scheduler.Pending!();
            True(controller.Offline && !controller.IsLoading);
            Equal(TimeSpan.FromSeconds(seconds), scheduler.Delay);
            clock.Now += scheduler.Delay;
        }
        controller.ScheduleRefresh();
        await scheduler.Posted!();
        True(!controller.Offline && controller.Snapshot != null && File.Exists(workspace.CachePath));
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
        controller.ScheduleRefresh();
        controller.Dispose();
        True(scheduler.Pending == null);
        await scheduler.Posted!();
        Equal(7, calls);
    }

    private static async Task WakeRecovery()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        int calls = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
                ++calls switch
                {
                    2 => throw new OperationCanceledException(),
                    9 => Ok(fixture),
                    _ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "DNS unavailable"),
                }
            )
        );
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(Settings(), scheduler, client, workspace.CachePath, _ => { });
        controller.ScheduleRefresh(resumed: true);
        await scheduler.Posted!();
        foreach (int seconds in new[] { 10, 30, 60, 120, 240, 480, 900, 900 })
        {
            True(controller.Offline && !controller.IsLoading);
            Equal(TimeSpan.FromSeconds(seconds), scheduler.Delay);
            await scheduler.Pending!();
        }
        True(!controller.Offline && controller.Snapshot != null && File.Exists(workspace.CachePath));
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
        await scheduler.Pending!();
        Equal(TimeSpan.FromSeconds(60), scheduler.Delay);
    }

    private static async Task ProviderBackoff()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var clock = new TimeoutClock { Now = DateTimeOffset.FromUnixTimeSeconds(1800000000) };
        int calls = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
            {
                if (++calls == 1)
                    throw new HttpRequestException("DNS unavailable");
                if (calls == 5)
                    return Ok(fixture);
                var response = new HttpResponseMessage(
                    calls == 3 ? HttpStatusCode.TooManyRequests : HttpStatusCode.ServiceUnavailable
                );
                if (calls == 3)
                    response.Headers.RetryAfter = new(TimeSpan.FromMinutes(20));
                if (calls == 4)
                    response.Headers.RetryAfter = new(clock.Now.AddMinutes(25));
                return response;
            })
        );
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            _ => { },
            clock
        );
        controller.ScheduleRefresh(resumed: true);
        await scheduler.Posted!();
        clock.Now += scheduler.Delay;
        await scheduler.Pending!();
        foreach (int seconds in new[] { 120, 1200, 1500 })
        {
            Equal(TimeSpan.FromSeconds(seconds), scheduler.Delay);
            int before = calls;
            clock.Now += scheduler.Delay - TimeSpan.FromSeconds(1);
            controller.ScheduleRefresh(resumed: true);
            await scheduler.Posted!();
            controller.ScheduleRefresh();
            await scheduler.Posted!();
            await controller.RefreshAsync();
            Equal(before, calls);
            clock.Now += TimeSpan.FromSeconds(1);
            await scheduler.Pending!();
        }
        Equal(5, calls);
        True(!controller.Offline && controller.Snapshot != null);
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
    }

    private static async Task CacheClock()
    {
        using var workspace = new TestWorkspace();
        var logs = new List<string>();
        var cache = new WeatherCache(workspace.CachePath, logs.Add);
        var data = await BuildFixtureSnapshot();
        var now = data.FetchedAtUtc;
        cache.Save(data);
        True(cache.Load(data.Location, now.AddMinutes(-5)) != null);
        True(cache.Load(data.Location, now.AddMinutes(-6)) == null);
        Directory.CreateDirectory(workspace.CachePath + ".tmp");
        cache.Save(data with { FetchedAtUtc = now.AddMinutes(1) });
        Equal(now, cache.Load(data.Location, now)!.FetchedAtUtc);
        True(logs.Any(x => x.Contains("Cache save failed")));
    }

    private static async Task CacheCoordinateMatch()
    {
        var snapshot = await BuildFixtureSnapshot();
        using var workspace = new TestWorkspace();
        await workspace.WriteCache(JsonSerializer.Serialize(snapshot));

        using (var matching = NewController(workspace.CachePath, Settings(), new FixtureHandler(_ => Ok("{}"))))
        {
            Equal(snapshot.Location.Latitude, matching.Controller.Snapshot!.Location.Latitude);
            True(matching.Controller.Offline);
        }

        using var mismatched = NewController(
            workspace.CachePath,
            Settings("Split", 43.508, 16.44),
            new FixtureHandler(_ => Ok("{}"))
        );
        True(mismatched.Controller.Snapshot is null);
        True(!mismatched.Controller.Offline);
    }

    private static async Task InvalidCachesAreIgnored()
    {
        var snapshot = await BuildFixtureSnapshot();
        var valid = JsonSerializer.Serialize(snapshot);
        var invalidCases = new List<string> { "{ broken json" };

        var nullCurrent = JsonNode.Parse(valid)!.AsObject();
        nullCurrent["Current"] = null;
        invalidCases.Add(nullCurrent.ToJsonString());

        var nullHourlyEntry = JsonNode.Parse(valid)!.AsObject();
        nullHourlyEntry["Hourly"]!.AsArray().Insert(0, null);
        invalidCases.Add(nullHourlyEntry.ToJsonString());

        var missingTimestamp = JsonNode.Parse(valid)!.AsObject();
        missingTimestamp["FetchedAtUtc"] = DateTimeOffset.MinValue;
        invalidCases.Add(missingTimestamp.ToJsonString());

        var invalidSourceTime = JsonNode.Parse(valid)!.AsObject();
        invalidSourceTime["Current"]!["TimeUtc"] = DateTimeOffset.MinValue;
        invalidCases.Add(invalidSourceTime.ToJsonString());

        foreach (var invalid in invalidCases)
        {
            using var workspace = new TestWorkspace();
            await workspace.WriteCache(invalid);
            using var harness = NewController(workspace.CachePath, Settings(), new FixtureHandler(_ => Ok("{}")));
            True(harness.Controller.Snapshot is null);
            True(!harness.Controller.Offline);
        }
    }

    private static async Task FailurePreservesSnapshot()
    {
        var snapshot = await BuildFixtureSnapshot();
        using var workspace = new TestWorkspace();
        await workspace.WriteCache(JsonSerializer.Serialize(snapshot));
        using var harness = NewController(
            workspace.CachePath,
            Settings(),
            new FixtureHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("temporary outage"),
            })
        );
        var previous = harness.Controller.Snapshot;

        await harness.Controller.RefreshAsync();

        Same(previous, harness.Controller.Snapshot);
        True(harness.Controller.Offline);
        True(!string.IsNullOrWhiteSpace(harness.Controller.Error));
        True(!harness.Controller.IsLoading);
    }

    private static async Task CityChangeSupersedesRequest()
    {
        using var workspace = new TestWorkspace();
        var handler = new SupersedingHandler(fixture);
        using var harness = NewController(workspace.CachePath, Settings(), handler);
        var obsoleteRequest = harness.Controller.RefreshAsync();
        await handler.FirstRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        harness.UpdateSettings("Split", 43.508, 16.44);
        var selectedCityRequest = harness.Controller.RefreshAsync(changedCity: true);
        await selectedCityRequest.WaitAsync(TimeSpan.FromSeconds(5));
        await obsoleteRequest.WaitAsync(TimeSpan.FromSeconds(5));

        Equal("Split", harness.Controller.Snapshot!.Location.Name);
        Equal(43.508, harness.Controller.Snapshot.Location.Latitude);
        True(!harness.Controller.Offline);
        Equal(2, handler.CallCount);
    }

    private static async Task MalformedResponseIsNonfatal()
    {
        using var workspace = new TestWorkspace();
        var calls = 0;
        var handler = new FixtureHandler(_ =>
            Interlocked.Increment(ref calls) == 1
                ? Ok("{\"timezone\":\"Europe/Zagreb\",\"current\":null}")
                : Ok(fixture)
        );
        using var harness = NewController(workspace.CachePath, Settings(), handler);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Offline);
        True(harness.Controller.Snapshot is null);
        True(!string.IsNullOrWhiteSpace(harness.Controller.Error));
        True(!harness.Controller.IsLoading);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Snapshot is not null);
        True(!harness.Controller.Offline);
        True(harness.Controller.Error is null);
    }

    private static async Task IoFailureIsNonfatal()
    {
        using var workspace = new TestWorkspace();
        var calls = 0;
        var handler = new FixtureHandler(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new IOException("fixture read failed");
            return Ok(fixture);
        });
        using var harness = NewController(workspace.CachePath, Settings(), handler);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Offline);
        True(harness.Controller.Snapshot is null);
        True(!string.IsNullOrWhiteSpace(harness.Controller.Error));
        True(!harness.Controller.IsLoading);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Snapshot is not null);
        True(!harness.Controller.Offline);
    }

    private static async Task DisposalCancelsRequest()
    {
        using var workspace = new TestWorkspace();
        var handler = new BlockingHandler();
        var harness = NewController(workspace.CachePath, Settings(), handler);
        var pending = harness.Controller.RefreshAsync();
        await handler.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        harness.Controller.Dispose();
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        True(handler.CancellationObserved.Task.IsCompleted);
        harness.DisposeHttp();
    }

    private static Task SettingsRoundTrip()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.SettingsPath;
        var logs = new List<string>();
        var settings = Settings("Rijeka", 45.327, 14.442);
        settings.TemperatureUnit = "fahrenheit";
        settings.WindUnit = "mph";
        settings.Theme = "classic";
        settings.Scale = 1.75;
        settings.DetailScale = 1.35;
        settings.Language = "hr";
        settings.Locked = true;
        settings.AlwaysOnTop = true;
        settings.StartWithWindows = true;
        settings.Left = -2560;
        settings.Top = 120;

        settings.Save(path, logs.Add);
        True(File.Exists(path));
        True(!File.Exists(path + ".tmp"));
        var loaded = AppSettings.Load(path, logs.Add);
        Equal("Rijeka", loaded.CityName);
        Equal(45.327, loaded.Latitude);
        Equal(14.442, loaded.Longitude);
        Equal("fahrenheit", loaded.TemperatureUnit);
        Equal("mph", loaded.WindUnit);
        Equal("classic", loaded.Theme);
        Equal(1.75, loaded.Scale);
        Equal(1.35, loaded.DetailScale);
        Equal("hr", loaded.Language);
        True(loaded.Locked && loaded.AlwaysOnTop && loaded.StartWithWindows);
        Equal(-2560d, loaded.Left);
        Equal(120d, loaded.Top);

        settings.CityName = "Osijek";
        settings.Save(path, logs.Add);
        True(!File.Exists(path + ".tmp"));
        Equal("Osijek", AppSettings.Load(path, logs.Add).CityName);
        Equal(0, logs.Count);
        return Task.CompletedTask;
    }

    private static async Task CorruptSettingsRecover()
    {
        using var workspace = new TestWorkspace();
        workspace.EnsureDirectory();
        await File.WriteAllTextAsync(workspace.SettingsPath, "not json {");
        var logs = new List<string>();
        var settings = AppSettings.Load(workspace.SettingsPath, logs.Add);
        Equal("Zagreb", settings.CityName);
        Equal(45.81444, settings.Latitude);
        Equal(15.97798, settings.Longitude);
        Equal(1d, settings.Scale);
        Equal(1d, settings.DetailScale);
        Equal("modern", settings.Theme);
        Equal(1, logs.Count);
    }

    private static async Task SettingsNormalizeValues()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.SettingsPath;
        workspace.EnsureDirectory();
        var logs = new List<string>();
        await File.WriteAllTextAsync(
            path,
            """
            {"CityName":null,"TemperatureUnit":"kelvin","WindUnit":"feet","Theme":"dark","Scale":4,"DetailScale":2.5,"Language":"de","Left":-100001,"Top":null,"Latitude":91,"Longitude":16}
            """
        );
        var invalid = AppSettings.Load(path, logs.Add);
        Equal("Zagreb", invalid.CityName);
        Equal(45.81444, invalid.Latitude);
        Equal(15.97798, invalid.Longitude);
        Equal("celsius", invalid.TemperatureUnit);
        Equal("kmh", invalid.WindUnit);
        Equal("modern", invalid.Theme);
        Equal(1d, invalid.Scale);
        Equal(1d, invalid.DetailScale);
        Equal("system", invalid.Language);
        True(invalid.Left is null && invalid.Top is null);

        var allowedCases = new (
            string Json,
            string Temperature,
            string Wind,
            string Theme,
            double Scale,
            string Language
        )[]
        {
            (
                "\"TemperatureUnit\":\"fahrenheit\",\"WindUnit\":\"mph\",\"Theme\":\"classic\",\"Scale\":3,\"Language\":\"hr\"",
                "fahrenheit",
                "mph",
                "classic",
                3,
                "hr"
            ),
            (
                "\"TemperatureUnit\":\"F\",\"WindUnit\":\"m/s\",\"Theme\":\"modern\",\"Scale\":0.5,\"Language\":\"en\"",
                "fahrenheit",
                "ms",
                "modern",
                .5,
                "en"
            ),
            (
                "\"TemperatureUnit\":\"celsius\",\"WindUnit\":\"kmh\",\"Theme\":\"modern\",\"Scale\":1,\"Language\":\"system\"",
                "celsius",
                "kmh",
                "modern",
                1,
                "system"
            ),
        };
        foreach (var item in allowedCases)
        {
            await File.WriteAllTextAsync(path, "{" + item.Json + "}");
            var valid = AppSettings.Load(path, logs.Add);
            Equal(item.Temperature, valid.TemperatureUnit);
            Equal(item.Wind, valid.WindUnit);
            Equal(item.Theme, valid.Theme);
            Equal(item.Scale, valid.Scale);
            Equal(item.Language, valid.Language);
        }
        Equal(0, logs.Count);
        await File.WriteAllTextAsync(path, "{\"DetailScale\":0.8}");
        Equal(.8, AppSettings.Load(path, logs.Add).DetailScale);
        await File.WriteAllTextAsync(path, "{\"DetailScale\":2}");
        Equal(2d, AppSettings.Load(path, logs.Add).DetailScale);
    }

    private static async Task ForecastLayoutAndAssets()
    {
        for (int code = 0; code <= 99; code++)
            foreach (bool day in new[] { true, false })
            foreach (bool expanded in new[] { true, false })
            {
                var art = WeatherArt.Background(code, day, expanded);
                True(
                    art is System.Windows.Media.DrawingImage { IsFrozen: true },
                    "Original art must be frozen vector scenes."
                );
                Equal(expanded ? 264d : 130d, art.Width);
                Equal(expanded ? 194d : 67d, art.Height);
            }
        True(
            (
                !Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "WeatherGadget"))
                || !Directory
                    .EnumerateFiles(
                        Path.Combine(AppContext.BaseDirectory, "Assets", "WeatherGadget"),
                        "*",
                        SearchOption.AllDirectories
                    )
                    .Any()
            ),
            "Legacy images must not ship."
        );
        True(
            (
                !Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "WinPrognoza"))
                || !Directory
                    .EnumerateFiles(
                        Path.Combine(AppContext.BaseDirectory, "Assets", "WinPrognoza"),
                        "*",
                        SearchOption.AllDirectories
                    )
                    .Any()
            ),
            "Legacy cards must not ship."
        );
        await PreviewRenderer.VerifyCompactCardLayoutAsync(fixture);

        var source = await BuildFixtureSnapshot();
        var now = DateTimeOffset.UtcNow;
        var hourFloor = new DateTimeOffset(
            now.UtcDateTime.Year,
            now.UtcDateTime.Month,
            now.UtcDateTime.Day,
            now.UtcDateTime.Hour,
            0,
            0,
            TimeSpan.Zero
        );
        var zone = TimeZoneInfo.FindSystemTimeZoneById(source.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var hourly = Enumerable
            .Range(0, 24 * 7)
            .Select(i => source.Hourly[i % source.Hourly.Count] with { TimeUtc = hourFloor.AddHours(i) })
            .ToArray();
        var daily = Enumerable
            .Range(0, 7)
            .Select(i => source.Daily[i % source.Daily.Count] with { Date = today.AddDays(i) })
            .ToArray();
        var current = source.Current with { TimeUtc = now };
        var currentSnapshot = source with { FetchedAtUtc = now, Current = current, Hourly = hourly, Daily = daily };

        var window = new ForecastWindow();
        try
        {
            Equal(ForecastWindow.SceneWidth, window.Width);
            Equal(ForecastWindow.SceneHeight, window.Height);
            window.Update(currentSnapshot, "en", "F", "mph", isOffline: true, lastError: null);
            var viewbox = (Viewbox)window.Content;
            var scene = (Canvas)viewbox.Child;
            viewbox.Measure(new Size(window.Width, window.Height));
            viewbox.Arrange(new Rect(0, 0, window.Width, window.Height));
            viewbox.UpdateLayout();
            Equal(ForecastWindow.SceneWidth, scene.Width);
            Equal(ForecastWindow.SceneHeight, scene.Height);
            var content = scene.Children.OfType<Canvas>().Single();
            var background = content.Children.OfType<Image>().Single();
            Equal(ForecastWindow.SceneWidth, background.Width);
            Equal(ForecastWindow.SceneHeight, background.Height);
            Equal(264d, background.Source.Width);
            Equal(194d, background.Source.Height);
            var scroll = content.Children.OfType<ScrollViewer>().Single();
            Equal(12, ((StackPanel)scroll.Content).Children.Count);
            var firstHour = (StackPanel)((StackPanel)scroll.Content).Children[0];
            True(
                firstHour.Children.OfType<TextBlock>().Any(label => AutomationProperties.GetName(label).Length > 0),
                "Hourly weather symbol is missing its accessible condition description."
            );
            var labels = CollectText(scene);
            True(labels.Contains("°F", StringComparison.Ordinal), "Temperature unit label missing.");
            True(labels.Contains("mph", StringComparison.Ordinal), "Wind unit label missing.");
            True(labels.Contains("Offline", StringComparison.Ordinal), "Offline label missing.");
            True(labels.Contains("Next 12 hours", StringComparison.Ordinal), "Hourly view control missing.");
            True(labels.Contains("5-day forecast", StringComparison.Ordinal), "Daily view control missing.");

            daily[0] = daily[0] with { LowC = -0.2 };
            window.Update(
                currentSnapshot with
                {
                    Daily = daily,
                },
                "en",
                "C",
                "km/h",
                isOffline: true,
                lastError: null,
                nowUtc: now
            );
            True(CollectText(scene).Contains("↓ 0°C", StringComparison.Ordinal), "Forecast low showed signed zero.");

            var dailyButton = content
                .Children.OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Daily forecast");
            dailyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, dailyButton));
            var dailyColumns = content.Children.OfType<StackPanel>().Single();
            Equal(5, dailyColumns.Children.Count);
        }
        finally
        {
            window.RequestClose();
        }

        var settings = new AppSettings
        {
            CityName = "Zagreb",
            Latitude = 45.81,
            Longitude = 15.98,
            SavedLocations = [new WeatherLocation("Split", 43.51, 16.44)],
        };
        WeatherLocation? chosen = null;
        var forecast = new ForecastWindow(settings, city => chosen = city);
        try
        {
            forecast.ShowLoadingLocation(settings.CityName, true);
            var view = (Canvas)((Viewbox)forecast.Content).Child;
            var picker = view.Children.OfType<Canvas>().Single().Children.OfType<ComboBox>().Single();
            picker.ApplyTemplate();
            True(
                picker.Template.FindName("PART_Popup", picker) is System.Windows.Controls.Primitives.Popup,
                "Forecast picker template has no dropdown popup."
            );
            True(
                UiChrome.IsInteractiveSource(picker) && UiChrome.IsInteractiveSource(new ComboBoxItem()),
                "Forecast header would treat a city-picker click as a drag."
            );
            picker.SelectedIndex = 1;
            await Dispatcher.Yield();
            Equal("Split", chosen?.Name);
        }
        finally
        {
            forecast.RequestClose();
        }

        var scaled = new ForecastWindow(new AppSettings { DetailScale = 1.5 });
        try
        {
            Equal(ForecastWindow.SceneWidth * 1.5, scaled.Width);
            Equal(ForecastWindow.SceneHeight * 1.5, scaled.Height);
            Equal(ForecastWindow.SceneWidth / ForecastWindow.SceneHeight, scaled.Width / scaled.Height);
        }
        finally
        {
            scaled.RequestClose();
        }
    }

    private static Task EmbeddedIconFrames()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("WeatherWidget.Brand.Icon")
            ?? throw new InvalidOperationException("Embedded tray icon resource was not found in the app assembly.");
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad
        );
        var sizes = decoder
            .Frames.Select(frame => $"{frame.PixelWidth}x{frame.PixelHeight}")
            .ToHashSet(StringComparer.Ordinal);
        Equal(9, decoder.Frames.Count);
        foreach (
            var size in new[] { "16x16", "20x20", "24x24", "32x32", "40x40", "48x48", "64x64", "128x128", "256x256" }
        )
            True(sizes.Contains(size), $"Embedded icon frame {size} was missing.");
        return Task.CompletedTask;
    }

    private static string CollectText(DependencyObject root)
    {
        var result = new StringBuilder();
        Walk(root);
        return result.ToString();

        void Walk(DependencyObject node)
        {
            if (node is TextBlock text)
                result.Append(text.Text).Append('\n');
            if (node is Panel panel)
            {
                foreach (UIElement child in panel.Children)
                    Walk(child);
            }
            else if (node is ContentControl content)
            {
                if (content.Content is string value)
                    result.Append(value).Append('\n');
                else if (content.Content is DependencyObject contentNode)
                    Walk(contentNode);
            }
            else if (node is ScrollViewer scroll && scroll.Content is DependencyObject scrollNode)
                Walk(scrollNode);
            else if (node is Viewbox viewbox && viewbox.Child is DependencyObject viewboxChild)
                Walk(viewboxChild);
        }
    }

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
