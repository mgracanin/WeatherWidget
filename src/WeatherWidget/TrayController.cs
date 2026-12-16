using System.Windows;
using WeatherWidget.Core;
using Forms = System.Windows.Forms;

namespace WeatherWidget;

internal sealed class TrayController : IDisposable
{
    private readonly Forms.NotifyIcon tray;
    private readonly System.Drawing.Icon? trayIcon;
    private readonly Forms.ContextMenuStrip menu;
    private readonly AppSettings settings;
    private readonly SettingsCoordinator preferences;

    internal TrayController(
        AppSettings settings,
        SettingsCoordinator preferences,
        Func<System.Windows.Controls.ContextMenu> buildMenu,
        Action reveal
    )
    {
        this.settings = settings;
        this.preferences = preferences;
        menu = BuildTrayMenu(buildMenu);
        trayIcon = LoadTrayIcon();
        tray = new Forms.NotifyIcon
        {
            Icon = trayIcon ?? System.Drawing.SystemIcons.Application,
            Text = "WeatherWidget",
            ContextMenuStrip = menu,
            Visible = true,
        };
        tray.DoubleClick += (_, _) => reveal();
    }

    public void Dispose()
    {
        tray.Dispose();
        menu.Dispose();
        trayIcon?.Dispose();
    }

    internal void ResetNotifications() => lastNotificationSnapshot = null;

    private WeatherSnapshot? lastNotificationSnapshot;

    internal void Update(WeatherController weather, DateTimeOffset now)
    {
        var data = weather.Snapshot;
        tray.Text = BuildTrayText(settings, data, weather.Offline, now);
        // Never alert from cached/offline data or start a new timer for notifications.
        if (data == null || weather.Offline || weather.IsLoading || ReferenceEquals(lastNotificationSnapshot, data))
            return;
        lastNotificationSnapshot = data;
        var due = preferences.TakeNotifications(data, now, now.ToLocalTime());
        if (due.Count == 0)
            return;
        var message = string.Join("\n", due.Select(n => n.Message));
        var title = "WeatherWidget · " + settings.CityName;
        tray.ShowBalloonTip(
            8000,
            title[..Math.Min(63, title.Length)],
            message[..Math.Min(255, message.Length)],
            System.Windows.Forms.ToolTipIcon.Info
        );
    }

    internal static string BuildTrayText(AppSettings settings, WeatherSnapshot? data, bool offline, DateTimeOffset now)
    {
        string city = settings.CityName[..Math.Min(18, settings.CityName.Length)];
        if (data == null)
            return "WeatherWidget · " + city;
        var status = WeatherFreshnessPolicy.Evaluate(data, now);
        if (!status.CanShowMeasurements)
        {
            var expired = UiText.T(settings.Language, "Prestaro", "Expired");
            var connection = offline ? " · " + UiText.T(settings.Language, "Izvan mreže", "Offline") : "";
            return $"{city} · {expired}{connection}";
        }
        var unit = settings.TemperatureUnit == "fahrenheit" ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius;
        string Temp(double c) => TemperatureFormatter.Format(c, unit, provider: UiText.Culture(settings.Language));
        string state =
            offline ? UiText.T(settings.Language, "Izvan mreže", "Offline")
            : !status.CanPredict ? UiText.T(settings.Language, "Zastarjelo", "Stale")
            : WeatherExtras.RainSoon(data, now, settings.Language);
        string arrow = offline
            ? ""
            : TemperatureTrend.Get(data, now) switch
            {
                TemperatureTrendDirection.Rising => " ↑",
                TemperatureTrendDirection.Falling => " ↓",
                TemperatureTrendDirection.Steady => " →",
                _ => "",
            };
        string text =
            $"{city} · {Temp(data.Current.TemperatureC)}{arrow}\n"
            + UiText.T(settings.Language, "Osjet ", "Feels ")
            + Temp(data.Current.FeelsLikeC)
            + (state.Length > 0 ? "\n" + state : "");
        // The conservative legacy shell limit also works on modern Windows.
        return text[..Math.Min(63, text.Length)];
    }

    internal static Forms.ContextMenuStrip BuildTrayMenu(Func<System.Windows.Controls.ContextMenu> buildMenu)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, e) =>
        {
            foreach (Forms.ToolStripItem item in menu.Items.Cast<Forms.ToolStripItem>().ToArray())
                item.Dispose();
            menu.Items.Clear();
            foreach (var item in buildMenu().Items)
                menu.Items.Add(ConvertMenu(item));
            // An initially empty strip arrives with cancellation already set by WinForms.
            e.Cancel = menu.Items.Count == 0;
        };
        return menu;
    }

    private static Forms.ToolStripItem ConvertMenu(object item)
    {
        if (item is not System.Windows.Controls.MenuItem source)
            return new Forms.ToolStripSeparator();
        var result = new Forms.ToolStripMenuItem(source.Header?.ToString())
        {
            Checked = source.IsChecked,
            Enabled = source.IsEnabled,
        };
        if (source.HasItems)
            foreach (var child in source.Items)
                result.DropDownItems.Add(ConvertMenu(child));
        else
            result.Click += (_, _) =>
                source.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent, source));
        return result;
    }

    private static System.Drawing.Icon? LoadTrayIcon()
    {
        try
        {
            using var stream = typeof(App).Assembly.GetManifestResourceStream("WeatherWidget.Brand.Icon")
                ?? throw new FileNotFoundException("The embedded WeatherWidget tray icon resource is missing.");
            using var source = new System.Drawing.Icon(stream);
            return (System.Drawing.Icon)source.Clone();
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or System.Runtime.InteropServices.ExternalException
            )
        {
            AppSettings.Log("WeatherWidget embedded tray icon unavailable; using system fallback: " + ex.Message);
            return null;
        }
    }
}
