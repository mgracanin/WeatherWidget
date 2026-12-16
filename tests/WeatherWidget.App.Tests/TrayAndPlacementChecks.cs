using WeatherWidget;

internal static partial class Program
{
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
}
