using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WeatherWidget;
using WeatherWidget.Core;

internal static class SettingsChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok)
            throw new Exception(message);
    }

    public static Task Reapply()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var live = new AppSettings { Language = "en" };
        var owner = new SettingsCoordinator(live, _ => { }, path, _ => { });
        var edit = owner.BeginEdit();
        using var client = new WeatherClient();
        var window = new SettingsWindow(edit.Draft, client, draft => edit.Apply(out _, out _), () => { });
        try
        {
            var apply = Descendants<Button>(window).Single(button => Equals(button.Content, "Apply"));
            owner.SetScale(1.75);
            owner.SetLocked(true);
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(
                ControlByLabel<Slider>(window, "Widget").Value == 1.75
                    && ControlByLabel<CheckBox>(window, "Lock widget position").IsChecked == true,
                "Controls did not reflect the merged values."
            );
            ControlByLabel<ComboBox>(window, "Choose a theme").SelectedValue = "forest";
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = AppSettings.Load(path);
            Check(
                saved.Locked && saved.Scale == 1.75 && saved.Theme == "forest",
                "Second Apply reverted a runtime change."
            );
        }
        finally
        {
            window.Close();
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    public static Task Merge()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var live = new AppSettings();
            var owner = new SettingsCoordinator(live, _ => { }, path, _ => { });
            var edit = owner.BeginEdit();
            Check(owner.SetScale(1.7) && owner.SetScale(1.2, true) && owner.SetLocked(true), "Runtime changes failed.");
            Check(owner.SelectLocation(new("Split", 43.5, 16.4), out var error), error);
            owner.UpdatePlacement(-200, 80);
            edit.Draft.Theme = "forest";
            Check(edit.Apply(out var effects, out error) && !effects.City, "Unedited city triggered refresh.");
            var saved = AppSettings.Load(path);
            Check(
                saved.Theme == "forest"
                    && saved.Scale == 1.7
                    && saved.DetailScale == 1.2
                    && saved.Locked
                    && saved.CityName == "Split"
                    && saved.Left == -200,
                "Lost concurrent change."
            );
            Check(edit.Draft.Locked && edit.Draft.Scale == 1.7, "Editor was not rebased.");
            owner.SetScale(2);
            edit.Draft.Locked = false;
            edit.Draft.DetailScale = 1.4;
            owner.SetScale(1.6, true);
            SavedLocations.Select(edit.Draft, new("Rijeka", 45.3, 14.4));
            Check(edit.Apply(out effects, out error) && effects.City, "Edited location not applied.");
            Check(
                !live.Locked && live.Scale == 2 && live.DetailScale == 1.4 && live.CityName == "Rijeka",
                "Second Apply failed."
            );
            var blocked = new SettingsCoordinator(live, _ => { }, Path.GetDirectoryName(path), _ => { });
            Check(
                !blocked.SetLocked(true) && !live.Locked && !blocked.SetScale(3) && live.Scale == 2,
                "Failed save changed preferences."
            );
        }
        finally
        {
            File.Delete(path);
        }
        return Task.CompletedTask;
    }

    public static Task Persistence()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WidgetSettings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var live = new AppSettings
            {
                CityName = "Zagreb",
                Left = -100,
                Top = 20,
                AlertLocation = "original",
            };
            var draft = live.CreateDraft();
            draft.Theme = "forest";
            draft.CityName = "Split";
            draft.Latitude = 43.5;
            draft.Longitude = 16.4;
            draft.TemperatureUnit = "fahrenheit";
            draft.WindUnit = "ms";
            draft.Language = "hr";
            draft.Scale = 1.7;
            draft.DetailScale = 1.4;
            draft.Locked = true;
            draft.SnapToEdges = false;
            draft.AlwaysOnTop = true;
            draft.StartWithWindows = true;
            draft.WeatherNotifications = true;
            draft.QuietHours = true;
            draft.QuietStart = 23;
            draft.QuietEnd = 8;
            Check(live.Theme == "modern" && !live.StartWithWindows, "Draft mutated live preferences.");
            // Simulate card movement and alert delivery while settings were open.
            live.Left = -200;
            live.Top = 70;
            live.AlertHistory["rain"] = DateTimeOffset.UtcNow;
            var registrations = new List<bool>();
            Check(
                SettingsChanges.Commit(live, draft, value => registrations.Add(value), out var error, path, _ => { }),
                error
            );
            Check(registrations.SequenceEqual(new[] { true }), "Startup was not configured once.");
            var loaded = AppSettings.Load(path, _ => { });
            Check(
                loaded.CityName == "Split"
                    && loaded.Latitude == 43.5
                    && loaded.Longitude == 16.4
                    && loaded.Theme == "forest",
                "Location/theme did not survive restart."
            );
            Check(
                loaded.TemperatureUnit == "fahrenheit"
                    && loaded.WindUnit == "ms"
                    && loaded.Language == "hr"
                    && loaded.Scale == 1.7
                    && loaded.DetailScale == 1.4,
                "Units/appearance did not persist."
            );
            Check(
                loaded.Locked
                    && !loaded.SnapToEdges
                    && loaded.AlwaysOnTop
                    && loaded.StartWithWindows
                    && loaded.WeatherNotifications
                    && loaded.QuietHours
                    && loaded.QuietStart == 23
                    && loaded.QuietEnd == 8,
                "Desktop/notification choices did not persist."
            );
            Check(
                loaded.Left == -200
                    && loaded.Top == 70
                    && loaded.AlertHistory.ContainsKey("rain")
                    && loaded.AlertLocation == "original",
                "Apply overwrote live placement/history with stale draft state."
            );
            Check(
                live.Theme == loaded.Theme && live.Scale == loaded.Scale,
                "Apply did not update running preferences."
            );
            foreach (var (card, detail) in new[] { (.5, .8), (3d, 2d) })
            {
                draft.Scale = card;
                draft.DetailScale = detail;
                Check(SettingsChanges.Commit(live, draft, _ => { }, out error, path, _ => { }), error);
                loaded = AppSettings.Load(path, _ => { });
                Check(loaded.Scale == card && loaded.DetailScale == detail, "Scale limit lost on restart.");
            }
            registrations.Clear();
            SettingsChanges.Commit(live, draft, value => registrations.Add(value), out _, path, _ => { });
            Check(registrations.Count == 0, "Unchanged startup preference rewrote the registry.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
        return Task.CompletedTask;
    }

    public static Task SaveFailures()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WidgetSettingsFailure-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var live = new AppSettings();
            var draft = live.CreateDraft();
            draft.Theme = "nordic";
            draft.StartWithWindows = true;
            var calls = new List<bool>();
            Check(
                !SettingsChanges.Commit(live, draft, value => calls.Add(value), out var error, directory, _ => { }),
                "Blocked settings path was reported saved."
            );
            Check(
                error.Length > 0
                    && calls.SequenceEqual(new[] { true, false })
                    && !live.StartWithWindows
                    && live.Theme == "modern",
                "Save failure did not roll back startup/live preferences."
            );
            var path = Path.Combine(directory, "never-written.json");
            Check(
                !SettingsChanges.Commit(
                    live,
                    draft,
                    _ => throw new UnauthorizedAccessException("test refusal"),
                    out error,
                    path,
                    _ => { }
                ),
                "Startup failure was ignored."
            );
            Check(
                !File.Exists(path) && error.Contains("test refusal") && live.Theme == "modern",
                "Startup failure wrote preferences."
            );
            Check(!live.Save(directory, _ => { }), "Save must report failure to the editor.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
        return Task.CompletedTask;
    }

    private static T ControlByLabel<T>(SettingsWindow window, string label)
        where T : Control =>
        Descendants<T>(window)
            .Single(control =>
                AutomationProperties.GetName(control) == label
                || AutomationProperties.GetLabeledBy(control) is TextBlock heading && heading.Text == label
            );

    internal static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        if (root is T match)
            yield return match;
        foreach (var item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        foreach (var child in Descendants<T>(item))
            yield return child;
    }

    public static Task Editor()
    {
        using var client = new WeatherClient();
        var live = new AppSettings { Language = "en", Scale = 1.37 };
        int applied = 0;
        AppSettings? captured = null;
        var window = new SettingsWindow(
            live.CreateDraft(),
            client,
            draft =>
            {
                applied++;
                captured = draft.CreateDraft();
                return true;
            },
            () => { }
        );
        try
        {
            Check(Descendants<TabItem>(window).Count() == 5, "Expected five settings sections.");
            var about = Descendants<TabItem>(window).Single(tab => Equals(tab.Header, "About"));
            var aboutText = string.Join(" ", Descendants<TextBlock>(about).Select(text => text.Text));
            Check(
                aboutText.Contains(typeof(App).Assembly.GetName().Version!.ToString(3))
                    && aboutText.Contains("CC BY 4.0"),
                "About version or credits missing."
            );
            Check(
                Descendants<TextBlock>(about)
                    .SelectMany(text => text.Inlines.OfType<System.Windows.Documents.Hyperlink>())
                    .Count() == 8,
                "About links missing."
            );
            Check(
                ControlByLabel<Slider>(window, "Widget") is { Minimum: .5, Maximum: 3 },
                "Unexpected card scale range."
            );
            Check(
                ControlByLabel<Slider>(window, "Forecast details") is { Minimum: .8, Maximum: 2 },
                "Unexpected forecast scale range."
            );
            Check(ControlByLabel<Slider>(window, "Widget").Value == 1.37, "Editor rounded an existing custom size.");
            ControlByLabel<ComboBox>(window, "Choose a theme").SelectedValue = "forest";
            Check(
                ControlByLabel<ComboBox>(window, "Choose a theme").Text == "Forest",
                "Selected theme label is blank."
            );
            ControlByLabel<ComboBox>(window, "Temperature").SelectedValue = "fahrenheit";
            ControlByLabel<ComboBox>(window, "Compact card layout").SelectedValue = "today";
            ControlByLabel<CheckBox>(window, "Enable local weather notifications").IsChecked = true;
            ControlByLabel<CheckBox>(window, "Mute notifications during selected hours").IsChecked = false;
            Check(!ControlByLabel<ComboBox>(window, "Start").IsEnabled, "Quiet time controls remained enabled.");
            var apply = Descendants<Button>(window).Single(button => Equals(button.Content, "Apply"));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(
                applied == 1
                    && captured?.Theme == "forest"
                    && captured.TemperatureUnit == "fahrenheit"
                    && captured.ShowDailyRange
                    && captured.WeatherNotifications
                    && !captured.QuietHours,
                "Apply ignored edited controls."
            );
            Check(live.Theme == "modern", "UI changed live preferences outside apply callback.");
            ControlByLabel<ComboBox>(window, "Choose a theme").SelectedValue = "nordic";
            Descendants<Button>(window)
                .Single(button => Equals(button.Content, "Cancel"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(applied == 1 && captured?.Theme == "forest", "Cancel applied pending changes.");
        }
        finally
        {
            window.Close();
        }
        var refused = new SettingsWindow(live.CreateDraft(), client, _ => false, () => { });
        try
        {
            int closing = 0;
            refused.Closing += (_, _) => closing++;
            Descendants<Button>(refused)
                .Single(b => Equals(b.Content, "Save and close"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(closing == 0, "Failed Save closed the editor.");
        }
        finally
        {
            refused.Close();
        }
        return Task.CompletedTask;
    }

    public static Task<int> Render()
    {
        var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/previews"));
        Directory.CreateDirectory(output);
        using var client = new WeatherClient();
        foreach (var language in new[] { "en", "hr" })
        foreach (bool small in new[] { false, true })
        {
            var window = new SettingsWindow(
                new AppSettings { Language = language, Theme = "forest" },
                client,
                _ => true,
                () => { }
            );
            try
            {
                var tabs = Descendants<TabControl>(window).Single();
                for (int i = 0; i < tabs.Items.Count; i++)
                {
                    tabs.SelectedIndex = i;
                    var root = (FrameworkElement)window.Content;
                    int width = small ? 520 : 620,
                        height = small ? 440 : 580;
                    root.Measure(new Size(width, height));
                    root.Arrange(new Rect(0, 0, width, height));
                    root.UpdateLayout();
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                        width,
                        height,
                        96,
                        96,
                        System.Windows.Media.PixelFormats.Pbgra32
                    );
                    bitmap.Render(root);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    var path = Path.Combine(output, $"settings-{language}-{(small ? "small" : "normal")}-{i}.png");
                    using var stream = File.Create(path);
                    encoder.Save(stream);
                }
            }
            finally
            {
                window.Close();
            }
        }
        Console.WriteLine("Settings fixture previews: " + output);
        return Task.FromResult(0);
    }
}
