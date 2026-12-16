using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WeatherWidget;

internal static partial class Program
{
    private sealed class HostClock : TimeProvider
    {
        public int Seconds { get; set; }
        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Seconds;
    }

    private static async Task<int> DesktopChecks()
    {
        using var workspace = new TestWorkspace();
        var app = PreviewRenderer.FixtureApp;
        var settings = app.Settings;
        settings.Language = "en";
        settings.WeatherNotifications = false;
        var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        settings.Left = area.Left + 50;
        settings.Top = area.Top + 60;
        using var harness = NewController(workspace.CachePath, settings, new FixtureHandler(_ => Ok(fixture)));
        var weather = harness.Controller;
        typeof(App)
            .GetProperty("Weather", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(app, weather);
        var preferences = new SettingsCoordinator(
            settings,
            _ => throw new Exception("Unexpected startup change"),
            workspace.SettingsPath,
            _ => { }
        );
        var card = new WidgetWindow(app, Console.WriteLine);
        try
        {
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            card.Loaded += (_, _) => loaded.TrySetResult();
            card.Show();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var handle = new WindowInteropHelper(card).Handle;
            var shell = Native.GetShellWindow();
            if (shell == 0)
                shell = Native.FindWindow("Progman", null);
            Console.WriteLine(
                $"Shell present={shell != 0}, owned={Native.GetWindow(handle, 4) == shell}, visible={Native.IsWindowVisible(handle)}, status={card.DesktopStatus}"
            );
            True(
                shell != 0 && Native.GetWindow(handle, 4) == shell && Native.IsWindowVisible(handle),
                "Expected a visible desktop-owned popup on the interactive desktop."
            );
            Console.WriteLine("PASS visible widget attached to the live shell");

            Native.ShowWindow(handle, 0);
            True(!Native.IsWindowVisible(handle));
            card.CheckDesktopHost();
            True(Native.IsWindowVisible(handle));
            Native.SetWindowLongPtr(handle, Native.Owner, 0);
            True(Native.GetWindow(handle, 4) == 0);
            card.CheckDesktopHost();
            True(Native.GetWindow(handle, 4) == shell);
            Console.WriteLine("PASS hidden window and lost ownership recovered");

            bool Topmost() => (Native.GetWindowLongPtr(handle, Native.ExStyle).ToInt64() & 8) != 0;
            settings.AlwaysOnTop = true;
            card.ApplyDesktopMode();
            True(Topmost() && Native.GetWindow(handle, 4) == 0);
            settings.AlwaysOnTop = false;
            card.ApplyDesktopMode();
            True(!Topmost() && Native.GetWindow(handle, 4) == shell);
            card.RevealOnScreen();
            True(Topmost());
            await Task.Delay(TimeSpan.FromSeconds(5.5));
            True(!Topmost() && Native.GetWindow(handle, 4) == shell, "Visibility lift did not expire.");
            Console.WriteLine("PASS always-on-top, desktop restore and timed reveal");

            var forecast = new ForecastCoordinator(
                settings,
                weather,
                preferences,
                () => card,
                () => throw new Exception("Unexpected city change"),
                () => throw new Exception("Unexpected status")
            );
            var tray = new TrayController(settings, preferences, app.BuildWidgetMenu, card.RevealOnScreen);
            using var presentation = new PresentationCoordinator(weather, () => card, forecast, tray);
            forecast.Show();
            forecast.Show();
            var panel = app.Windows.OfType<ForecastWindow>().Single();
            True(panel.IsVisible);
            var prior = card.Content;
            await weather.RefreshAsync();
            True(weather.Snapshot != null && !ReferenceEquals(prior, card.Content));
            True(panel.Title.Contains(settings.CityName), "Forecast did not receive the new snapshot.");
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            True(Native.GetWindowRect(new WindowInteropHelper(panel).Handle, out var rect));
            True(
                rect.Left >= area.Left && rect.Top >= area.Top && rect.Right <= area.Right && rect.Bottom <= area.Bottom
            );
            forecast.Toggle();
            True(!panel.IsVisible);
            forecast.Toggle();
            True(app.Windows.OfType<ForecastWindow>().Count() == 1);
            presentation.Dispose();
            True(!app.Windows.OfType<ForecastWindow>().Any());
            prior = card.Content;
            await weather.RefreshAsync();
            True(ReferenceEquals(prior, card.Content), "Disposed presenter is still subscribed.");
            Console.WriteLine(
                "PASS tray lifecycle, refresh propagation, single forecast, placement, toggle and teardown"
            );
            CheckFallback(handle, settings, shell);
        }
        finally
        {
            card.Close();
        }
        True(!card.IsNativeWindowAlive);
        Console.WriteLine("PASS native handle released");
        return 0;
    }

    private static void CheckFallback(nint handle, AppSettings settings, nint shell)
    {
        var clock = new HostClock();
        var attempts = new List<int>();
        var logs = new List<string>();
        bool available = false;
        using var host = new DesktopHost(
            handle,
            settings,
            false,
            logs.Add,
            () =>
            {
                attempts.Add(clock.Seconds);
                return available ? shell : 0;
            },
            clock
        );
        host.Apply();
        for (int i = 3; i <= 180; i += 3)
        {
            clock.Seconds = i;
            if (i == 6)
                Native.ShowWindow(handle, 0);
            host.Check();
            True(Native.IsWindowVisible(handle), "Fallback lost visibility during backoff.");
        }
        True(attempts.SequenceEqual(new[] { 0, 3, 9, 21, 45, 93, 153 }), "Unexpected retry schedule.");
        True(host.Status.Contains("Visible recovery window"));
        Equal(1, logs.Count(message => message == host.Status));
        available = true;
        host.ShellRestarted();
        host.Check();
        True(Native.GetWindow(handle, 4) == shell);
        Console.WriteLine(
            "PASS simulated shell outage, 7 attempts in 180 seconds, one fallback status and immediate retry after restart signal"
        );
    }
}
