using System.IO;
using System.Windows.Threading;
using WeatherWidget;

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
                    exitCode = await RunAsync(args);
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

    private static Task<int> RunAsync(string[] args)
    {
        if (args.Contains("--desktop-checks"))
            return DesktopChecks();
        if (args.Contains("--render-settings"))
            return SettingsChecks.Render();
        if (args.Contains("--benchmark-render", StringComparer.OrdinalIgnoreCase))
            return PreviewRenderer.BenchmarkAsync(fixture, args.Last());
        if (args.Contains("--render-previews", StringComparer.OrdinalIgnoreCase))
            return PreviewRenderer.RenderAsync(fixture);
        return RunAll();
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
}
