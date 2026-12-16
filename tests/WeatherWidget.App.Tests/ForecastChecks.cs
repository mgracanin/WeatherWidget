using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WeatherWidget;
using WeatherWidget.Core;

internal static partial class Program
{
    private static async Task ForecastCloseRegression()
    {
        var window = new ForecastWindow();
        int closingCount = 0,
            closedCount = 0;
        window.Closing += (_, _) =>
        {
            closingCount++;
            window.DismissWhenInactive();
            window.RequestClose();
        };
        window.Closed += (_, _) => closedCount++;
        window.RequestClose();
        window.RequestClose();
        window.DismissWhenInactive();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Equal(1, closingCount);
        Equal(1, closedCount);
    }

    private static async Task ForecastLayoutAndAssets()
    {
        for (int code = 0; code <= 99; code++)
            foreach (bool day in new[] { true, false })
            foreach (bool expanded in new[] { true, false })
            {
                var art = WeatherArt.Background(code, day, expanded);
                True(
                    art is System.Windows.Media.DrawingImage { IsFrozen: true },
                    "Original art must be frozen vector scenes."
                );
                Equal(expanded ? 264d : 130d, art.Width);
                Equal(expanded ? 194d : 67d, art.Height);
            }
        True(
            (
                !Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "WeatherGadget"))
                || !Directory
                    .EnumerateFiles(
                        Path.Combine(AppContext.BaseDirectory, "Assets", "WeatherGadget"),
                        "*",
                        SearchOption.AllDirectories
                    )
                    .Any()
            ),
            "Legacy images must not ship."
        );
        True(
            (
                !Directory.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "WinPrognoza"))
                || !Directory
                    .EnumerateFiles(
                        Path.Combine(AppContext.BaseDirectory, "Assets", "WinPrognoza"),
                        "*",
                        SearchOption.AllDirectories
                    )
                    .Any()
            ),
            "Legacy cards must not ship."
        );
        await PreviewRenderer.VerifyCompactCardLayoutAsync(fixture);

        var source = await BuildFixtureSnapshot();
        var now = DateTimeOffset.UtcNow;
        var hourFloor = new DateTimeOffset(
            now.UtcDateTime.Year,
            now.UtcDateTime.Month,
            now.UtcDateTime.Day,
            now.UtcDateTime.Hour,
            0,
            0,
            TimeSpan.Zero
        );
        var zone = TimeZoneInfo.FindSystemTimeZoneById(source.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var hourly = Enumerable
            .Range(0, 24 * 7)
            .Select(i => source.Hourly[i % source.Hourly.Count] with { TimeUtc = hourFloor.AddHours(i) })
            .ToArray();
        var daily = Enumerable
            .Range(0, 7)
            .Select(i => source.Daily[i % source.Daily.Count] with { Date = today.AddDays(i) })
            .ToArray();
        var current = source.Current with { TimeUtc = now };
        var currentSnapshot = source with { FetchedAtUtc = now, Current = current, Hourly = hourly, Daily = daily };

        var window = new ForecastWindow();
        try
        {
            Equal(ForecastWindow.SceneWidth, window.Width);
            Equal(ForecastWindow.SceneHeight, window.Height);
            window.Update(currentSnapshot, "en", "F", "mph", isOffline: true, lastError: null);
            var viewbox = (Viewbox)window.Content;
            var scene = (Canvas)viewbox.Child;
            viewbox.Measure(new Size(window.Width, window.Height));
            viewbox.Arrange(new Rect(0, 0, window.Width, window.Height));
            viewbox.UpdateLayout();
            Equal(ForecastWindow.SceneWidth, scene.Width);
            Equal(ForecastWindow.SceneHeight, scene.Height);
            var content = scene.Children.OfType<Canvas>().Single();
            var background = content.Children.OfType<Image>().Single();
            Equal(ForecastWindow.SceneWidth, background.Width);
            Equal(ForecastWindow.SceneHeight, background.Height);
            Equal(264d, background.Source.Width);
            Equal(194d, background.Source.Height);
            var scroll = content.Children.OfType<ScrollViewer>().Single();
            Equal(12, ((StackPanel)scroll.Content).Children.Count);
            var firstHour = (StackPanel)((StackPanel)scroll.Content).Children[0];
            True(
                firstHour.Children.OfType<TextBlock>().Any(label => AutomationProperties.GetName(label).Length > 0),
                "Hourly weather symbol is missing its accessible condition description."
            );
            var labels = CollectText(scene);
            True(labels.Contains("°F", StringComparison.Ordinal), "Temperature unit label missing.");
            True(labels.Contains("mph", StringComparison.Ordinal), "Wind unit label missing.");
            True(labels.Contains("Offline", StringComparison.Ordinal), "Offline label missing.");
            True(labels.Contains("Next 12 hours", StringComparison.Ordinal), "Hourly view control missing.");
            True(labels.Contains("5-day forecast", StringComparison.Ordinal), "Daily view control missing.");

            daily[0] = daily[0] with { LowC = -0.2 };
            window.Update(
                currentSnapshot with
                {
                    Daily = daily,
                },
                "en",
                "C",
                "km/h",
                isOffline: true,
                lastError: null,
                nowUtc: now
            );
            True(CollectText(scene).Contains("↓ 0°C", StringComparison.Ordinal), "Forecast low showed signed zero.");

            var dailyButton = content
                .Children.OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Daily forecast");
            dailyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, dailyButton));
            var dailyColumns = content.Children.OfType<StackPanel>().Single();
            Equal(5, dailyColumns.Children.Count);
        }
        finally
        {
            window.RequestClose();
        }

        var settings = new AppSettings
        {
            CityName = "Zagreb",
            Latitude = 45.81,
            Longitude = 15.98,
            SavedLocations = [new WeatherLocation("Split", 43.51, 16.44)],
        };
        WeatherLocation? chosen = null;
        var forecast = new ForecastWindow(settings, city => chosen = city);
        try
        {
            forecast.ShowLoadingLocation(settings.CityName, true);
            var view = (Canvas)((Viewbox)forecast.Content).Child;
            var picker = view.Children.OfType<Canvas>().Single().Children.OfType<ComboBox>().Single();
            picker.ApplyTemplate();
            True(
                picker.Template.FindName("PART_Popup", picker) is System.Windows.Controls.Primitives.Popup,
                "Forecast picker template has no dropdown popup."
            );
            True(
                UiChrome.IsInteractiveSource(picker) && UiChrome.IsInteractiveSource(new ComboBoxItem()),
                "Forecast header would treat a city-picker click as a drag."
            );
            picker.SelectedIndex = 1;
            await Dispatcher.Yield();
            Equal("Split", chosen?.Name);
        }
        finally
        {
            forecast.RequestClose();
        }

        var scaled = new ForecastWindow(new AppSettings { DetailScale = 1.5 });
        try
        {
            Equal(ForecastWindow.SceneWidth * 1.5, scaled.Width);
            Equal(ForecastWindow.SceneHeight * 1.5, scaled.Height);
            Equal(ForecastWindow.SceneWidth / ForecastWindow.SceneHeight, scaled.Width / scaled.Height);
        }
        finally
        {
            scaled.RequestClose();
        }
    }

    private static Task EmbeddedIconFrames()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("WeatherWidget.Brand.Icon")
            ?? throw new InvalidOperationException("Embedded tray icon resource was not found in the app assembly.");
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad
        );
        var sizes = decoder
            .Frames.Select(frame => $"{frame.PixelWidth}x{frame.PixelHeight}")
            .ToHashSet(StringComparer.Ordinal);
        Equal(9, decoder.Frames.Count);
        foreach (
            var size in new[] { "16x16", "20x20", "24x24", "32x32", "40x40", "48x48", "64x64", "128x128", "256x256" }
        )
            True(sizes.Contains(size), $"Embedded icon frame {size} was missing.");
        return Task.CompletedTask;
    }

    private static string CollectText(DependencyObject root)
    {
        var result = new StringBuilder();
        Walk(root);
        return result.ToString();

        void Walk(DependencyObject node)
        {
            if (node is TextBlock text)
                result.Append(text.Text).Append('\n');
            if (node is Panel panel)
            {
                foreach (UIElement child in panel.Children)
                    Walk(child);
            }
            else if (node is ContentControl content)
            {
                if (content.Content is string value)
                    result.Append(value).Append('\n');
                else if (content.Content is DependencyObject contentNode)
                    Walk(contentNode);
            }
            else if (node is ScrollViewer scroll && scroll.Content is DependencyObject scrollNode)
                Walk(scrollNode);
            else if (node is Viewbox viewbox && viewbox.Child is DependencyObject viewboxChild)
                Walk(viewboxChild);
        }
    }
}
