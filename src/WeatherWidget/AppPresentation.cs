using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace WeatherWidget;

public sealed partial class App
{
    private void StartLifecycle()
    {
        NetworkChange.NetworkAvailabilityChanged += NetworkChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
    }

    private void StopLifecycle()
    {
        NetworkChange.NetworkAvailabilityChanged -= NetworkChanged;
        SystemEvents.PowerModeChanged -= PowerChanged;
    }

    private void NetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable)
            Weather?.ScheduleRefresh();
    }

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
            return;
        Weather?.ScheduleRefresh(resumed: true);
        Dispatcher.BeginInvoke(() =>
        {
            if (!exiting)
                widget?.SchedulePlacementRecovery();
        });
    }

    private async Task RefreshWeather(bool changedCity = false)
    {
        try
        {
            await Weather.RefreshAsync(changedCity);
        }
        catch (Exception ex)
        {
            AppSettings.Log("Refresh failed: " + ex);
            if (!exiting)
                System.Windows.MessageBox.Show(
                    Text("Podaci nisu dostupni. ", "Weather unavailable. ") + ex.Message,
                    "WeatherWidget"
                );
        }
    }

    private void PreferenceChanged(bool host = false, bool notificationsChanged = false)
    {
        presentation?.PreferencesChanged(notificationsChanged);
        if (widget?.IsNativeWindowAlive == true)
        {
            widget.ContextMenu = BuildWidgetMenu();
            if (host)
                widget.ApplyDesktopMode();
            widget.RecoverOnScreen();
        }
        else
            Recover(false);
    }

    public ContextMenu BuildWidgetMenu()
    {
        var menu = new ContextMenu();
        MenuItem Command(string label, Action action, bool? check = null)
        {
            var item = new MenuItem
            {
                Header = label,
                IsCheckable = check.HasValue,
                IsChecked = check ?? false,
            };
            item.Click += (_, _) => action();
            return item;
        }
        menu.Items.Add(Command(Text("Prikaži / vrati na zaslon", "Show / recover on screen"), () => Recover(true)));
        menu.Items.Add(Command(Text("Osvježi", "Refresh"), () => _ = RefreshWeather()));
        menu.Items.Add(Command(Text("Prikaži prognozu", "Show forecast"), () => presentation?.Forecast.Show()));
        menu.Items.Add(
            Command(
                Text("Zaključaj položaj", "Lock position"),
                () =>
                {
                    Preferences.SetLocked(!Settings.Locked);
                    PreferenceChanged();
                },
                Settings.Locked
            )
        );
        menu.Items.Add(new Separator());
        menu.Items.Add(Command(Text("Postavke…", "Settings…"), ShowSettings));
        menu.Items.Add(Command(Text("Izlaz", "Exit"), ExitWidget));
        return menu;
    }
}
