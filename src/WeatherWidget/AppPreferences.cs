using System.Windows;
using Microsoft.Win32;

namespace WeatherWidget;

public sealed partial class App
{
    private SettingsWindow? settingsWindow;

    private void ShowSettings()
    {
        presentation?.Forecast.Close();
        if (settingsWindow != null)
        {
            if (settingsWindow.WindowState == WindowState.Minimized)
                settingsWindow.WindowState = WindowState.Normal;
            settingsWindow.Activate();
            return;
        }
        var edit = Preferences.BeginEdit();
        var window = new SettingsWindow(edit.Draft, weatherClient, _ => ApplySettings(edit), ShowStatus);
        settingsWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(settingsWindow, window))
                settingsWindow = null;
        };
        window.LanguageApplied += () =>
        {
            window.Close();
            ShowSettings();
        };
        window.Show();
    }

    private bool ApplySettings(SettingsCoordinator.Edit edit)
    {
        if (!edit.Apply(out var changes, out var error))
        {
            AppSettings.Log("Settings were not applied: " + error);
            MessageBox.Show(
                settingsWindow!,
                Text("Postavke nisu spremljene. ", "Settings were not saved. ") + error,
                Text("Postavke", "Settings"),
                MessageBoxButton.OK,
                MessageBoxImage.Error
            );
            return false;
        }
        if (changes.City)
        {
            presentation?.Forecast.Close();
            _ = RefreshWeather(true);
        }
        PreferenceChanged(changes.Host, changes.Notifications);
        return true;
    }

    private static void ConfigureStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (!enabled)
        {
            key.DeleteValue("WeatherWidget", false);
            return;
        }
        var executable = Environment.ProcessPath ?? throw new IOException("Executable path unavailable.");
        var command = "\"" + executable + "\"";
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            command += " \"" + Path.Combine(AppContext.BaseDirectory, "WeatherWidget.dll") + "\"";
        key.SetValue("WeatherWidget", command);
    }
}
