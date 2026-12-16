using System.Windows;
using System.Windows.Threading;

namespace WeatherWidget;

public sealed partial class App : System.Windows.Application
{
    private Mutex? instanceMutex;
    private EventWaitHandle? showEvent,
        exitEvent;
    private RegisteredWaitHandle? showWait,
        exitWait;
    private PresentationCoordinator? presentation;
    private WidgetWindow? widget;
    private readonly DispatcherTimer recoveryTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool exiting;

    // WPF queues startup from the Application constructor, even without Run().
    internal bool FixtureMode { get; init; }
    public bool InspectionMode { get; private set; }
    private AppSettings settings = new();
    private SettingsCoordinator? preferences;
    public AppSettings Settings
    {
        get => settings;
        private set
        {
            settings = value;
            preferences = null;
        }
    }
    internal SettingsCoordinator Preferences => preferences ??= new(Settings, ConfigureStartup);
    private WeatherWidget.Core.WeatherClient weatherClient = null!;
    internal WeatherController Weather { get; private set; } = null!;

    public string Text(string hr, string en) => UiText.T(Settings.Language, hr, en);

    [STAThread]
    public static void Main()
    {
        // Tiny, mostly static layered windows do not need a dedicated GPU rendering device.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (FixtureMode)
            return;
#if DEBUG
        InspectionMode = e.Args.Contains("--inspect");
#endif
        if (e.Args.Contains("--exit"))
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(@"Local\WeatherWidget.Exit");
                signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
            Shutdown();
            return;
        }
        instanceMutex = new Mutex(true, @"Local\WeatherWidget.Instance", out bool created);
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WeatherWidget.Show");
        if (!created)
        {
            showEvent.Set();
            Shutdown();
            return;
        }
        exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WeatherWidget.Exit");
        DispatcherUnhandledException += (_, args) =>
            AppSettings.Log("Unhandled dispatcher exception: " + args.Exception);
        Settings = AppSettings.Load();
        weatherClient = new WeatherWidget.Core.WeatherClient();
        Weather = new WeatherController(Settings, new DispatcherRefreshScheduler(Dispatcher), weatherClient);
        AppSettings.Log(
            "Starting WeatherWidget "
                + typeof(App).Assembly.GetName().Version
                + "; OS "
                + Environment.OSVersion
                + "; inspect="
                + InspectionMode
        );
        showWait = ThreadPool.RegisterWaitForSingleObject(
            showEvent,
            (_, _) => Dispatcher.BeginInvoke(() => Recover(true)),
            null,
            Timeout.Infinite,
            false
        );
        exitWait = ThreadPool.RegisterWaitForSingleObject(
            exitEvent,
            (_, _) => Dispatcher.BeginInvoke(ExitWidget),
            null,
            Timeout.Infinite,
            false
        );
        var forecast = new ForecastCoordinator(
            Settings,
            Weather,
            Preferences,
            () => widget,
            () => _ = RefreshWeather(true),
            ShowStatus
        );
        var tray = new TrayController(Settings, Preferences, BuildWidgetMenu, () => Recover(true));
        presentation = new PresentationCoordinator(Weather, () => widget, forecast, tray);
        Recover(false);
        recoveryTimer.Tick += (_, _) => Recover(false);
        recoveryTimer.Start();
        StartLifecycle();
        _ = RefreshWeather();
        base.OnStartup(e);
    }

    public void ShowStatus()
    {
        var data = Weather?.Snapshot;
        var fetched = data is null
            ? Text("Još nema vremenskih podataka.", "No weather data yet.")
            : Text("Dohvaćeno: ", "Fetched: ")
                + data.FetchedAtUtc.ToLocalTime().ToString("g", UiText.Culture(Settings.Language));
        System.Windows.MessageBox.Show(
            (widget?.DesktopStatus ?? "Window unavailable.")
                + "\n\n"
                + fetched
                + "\n"
                + (Weather?.Error ?? "")
                + "\n\nOpen-Meteo · CC BY 4.0\n"
                + AppSettings.DataDirectory,
            "WeatherWidget " + typeof(App).Assembly.GetName().Version,
            MessageBoxButton.OK,
            MessageBoxImage.Information
        );
    }

    private void Recover(bool requested)
    {
        if (exiting)
            return;
        if (widget is null || !widget.IsNativeWindowAlive)
        {
            widget = new WidgetWindow(this);
            widget.CardClicked += (_, _) => presentation?.Forecast.Toggle();
            MainWindow = widget;
            widget.Show();
            widget.UpdateWeatherPresentation();
            AppSettings.Log("Created widget window.");
        }
        widget.CheckDesktopHost();
        if (requested)
            widget.RevealOnScreen();
    }

    public void ExitWidget()
    {
        exiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true;
        recoveryTimer.Stop();
        StopLifecycle();
        presentation?.Dispose();
        settingsWindow?.Close();
        Weather?.Dispose();
        weatherClient?.Dispose();
        showWait?.Unregister(null);
        exitWait?.Unregister(null);
        showEvent?.Dispose();
        exitEvent?.Dispose();
        instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
