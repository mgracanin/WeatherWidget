using System.Windows.Threading;

namespace WeatherWidget;

internal sealed class PresentationCoordinator : IDisposable
{
    private readonly WeatherController weather;
    private readonly Func<WidgetWindow?> currentWidget;
    private readonly TrayController tray;
    private readonly DispatcherTimer ageTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool disposed;

    internal ForecastCoordinator Forecast { get; }

    internal PresentationCoordinator(
        WeatherController weather,
        Func<WidgetWindow?> currentWidget,
        ForecastCoordinator forecast,
        TrayController tray
    )
    {
        this.weather = weather;
        this.currentWidget = currentWidget;
        Forecast = forecast;
        this.tray = tray;
        weather.Changed += Refresh;
        ageTimer.Tick += AgeChanged;
        ageTimer.Start();
    }

    private void AgeChanged(object? sender, EventArgs e) => Refresh();

    internal void PreferencesChanged(bool notificationsChanged)
    {
        if (notificationsChanged)
            tray.ResetNotifications();
        Refresh();
    }

    internal void Refresh()
    {
        if (disposed)
            return;
        var now = DateTimeOffset.UtcNow;
        tray.Update(weather, now);
        var widget = currentWidget();
        if (widget?.IsNativeWindowAlive == true)
            widget.UpdateWeatherPresentation(now);
        Forecast.Update();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        weather.Changed -= Refresh;
        ageTimer.Stop();
        ageTimer.Tick -= AgeChanged;
        Forecast.Close();
        tray.Dispose();
    }
}
