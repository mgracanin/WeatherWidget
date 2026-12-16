using System.Windows.Interop;
using WeatherWidget.Core;

namespace WeatherWidget;

internal sealed class ForecastCoordinator(
    AppSettings settings,
    WeatherController weather,
    SettingsCoordinator preferences,
    Func<WidgetWindow?> currentWidget,
    Action cityChanged,
    Action showStatus
)
{
    private ForecastWindow? forecast;

    internal void Update()
    {
        if (forecast is null)
            return;
        if (weather.Snapshot is { } data)
            forecast.Update(
                data,
                settings.Language,
                settings.TemperatureUnit == "fahrenheit" ? "F" : "C",
                settings.WindUnit switch
                {
                    "ms" => "m/s",
                    "mph" => "mph",
                    _ => "km/h",
                },
                weather.Offline,
                weather.Error
            );
        else
            forecast.ShowLoadingLocation(settings.CityName, weather.IsLoading);
    }

    private void SelectForecastLocation(WeatherLocation location)
    {
        if (!preferences.SelectLocation(location, out var error))
        {
            AppSettings.Log("Location selection could not be saved: " + error);
            Close();
            showStatus();
            return;
        }
        cityChanged();
    }

    internal void Close()
    {
        var panel = forecast;
        forecast = null;
        panel?.RequestClose();
    }

    internal void Show()
    {
        if (forecast == null)
            Toggle();
        else
            forecast.Activate();
    }

    internal void Toggle()
    {
        if (forecast != null)
        {
            Close();
            return;
        }
        var panel = new ForecastWindow(settings, SelectForecastLocation, scale =>
            preferences.SetScale(scale, detail: true)
        );
        forecast = panel;
        panel.Closed += (_, _) =>
        {
            if (ReferenceEquals(forecast, panel))
                forecast = null;
        };
        Update();
        panel.Loaded += (_, _) =>
        {
            if (ReferenceEquals(panel, forecast))
                PositionForecast();
        };
        panel.Show();
    }

    private void PositionForecast()
    {
        var widget = currentWidget();
        if (forecast is null || widget?.IsNativeWindowAlive != true)
            return;
        var panel = new WindowInteropHelper(forecast).Handle;
        var card = new WindowInteropHelper(widget).Handle;
        if (!Native.GetWindowRect(card, out var anchor))
            return;
        if (!Native.GetWindowRect(panel, out var size))
            return;
        var area = System
            .Windows.Forms.Screen.FromRectangle(
                new System.Drawing.Rectangle(anchor.Left, anchor.Top, anchor.Width, anchor.Height)
            )
            .WorkingArea;
        int width = Math.Min(size.Width, area.Width),
            height = Math.Min(size.Height, area.Height);
        int x = anchor.Right + 10;
        if (x + width > area.Right)
            x = anchor.Left - width - 10;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
        int y = Math.Clamp(anchor.Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        Native.SetWindowPos(panel, 0, x, y, width, height, 0x14);
    }
}
