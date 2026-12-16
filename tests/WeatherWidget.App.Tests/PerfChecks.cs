using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WeatherWidget;
using WeatherWidget.Core;

internal static class PerfChecks
{
    public static async Task ForecastRefresh(string fixture)
    {
        using var http = new HttpClient(new FixtureHandler(fixture));
        using var client = new WeatherClient(http);
        var seed = await client.FetchAsync(new WeatherLocation("Zagreb", 45.81, 15.98));
        var now = new DateTimeOffset(2026, 11, 11, 10, 0, 0, TimeSpan.Zero);
        var today = DateOnly.FromDateTime(now.DateTime);
        var sample = seed with
        {
            FetchedAtUtc = now,
            TimeZoneId = "UTC",
            Current = seed.Current with { TimeUtc = now, WeatherCode = 0, IsDay = true },
            Hourly = Enumerable.Range(0, 12).Select(i => new HourlyForecast(now.AddHours(i), 8, 0, 0, true)).ToArray(),
            Daily = Enumerable.Range(0, 5).Select(i => new DailyForecast(today.AddDays(i), 10, 5, 0, 0)).ToArray(),
        };
        var changed = sample with
        {
            Current = sample.Current with { WeatherCode = 61, FeelsLikeC = 7, Humidity = 86, WindKmh = 36 },
            Hourly = sample
                .Hourly.Select(h => h with { TemperatureC = -2, WeatherCode = 61, PrecipitationProbability = 92 })
                .ToArray(),
            Daily = sample
                .Daily.Select(d => d with { HighC = 17, LowC = -3, WeatherCode = 61, PrecipitationProbability = 75 })
                .ToArray(),
        };
        var panel = new ForecastWindow();
        try
        {
            void Update(WeatherSnapshot data, string language = "en", string? error = null) =>
                panel.Update(data, language, "C", "m/s", false, error, now);
            var view = (Viewbox)panel.Content;
            var canvas = ((Canvas)view.Child).Children.OfType<Canvas>().Single();
            void Layout()
            {
                view.Measure(new Size(panel.Width, panel.Height));
                view.Arrange(new Rect(0, 0, panel.Width, panel.Height));
                view.UpdateLayout();
            }
            Update(sample);
            Layout();
            var background = canvas.Children.OfType<Image>().Single();
            var oldSource = background.Source;
            var viewer = canvas.Children.OfType<ScrollViewer>().Single();
            var hours = (StackPanel)viewer.Content;
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(viewer);
            var sunny = ConditionCatalog.Description(0, true, "en");
            Require(
                peer.GetChildren().Count(child => child.GetName() == sunny) == sample.Hourly.Count,
                "All hourly conditions must be accessible before scrolling."
            );
            var first = hours.Children[0];
            viewer.ScrollToHorizontalOffset(120);
            Layout();
            Require(viewer.HorizontalOffset > 0, "Test did not scroll the hourly view.");
            var offset = viewer.HorizontalOffset;
            Update(changed, error: "test error");
            Layout();
            Require(
                ReferenceEquals(viewer, canvas.Children.OfType<ScrollViewer>().Single())
                    && viewer.HorizontalOffset == offset
                    && ReferenceEquals(first, hours.Children[0]),
                "Lost hourly scroll or controls."
            );
            Require(
                background.Source != oldSource && ((string)panel.ToolTip).Contains("test error"),
                "Stale art or error."
            );
            var metrics = canvas
                .Children.OfType<System.Windows.Controls.Primitives.UniformGrid>()
                .Single()
                .Children.OfType<StackPanel>()
                .Select(m => ((TextBlock)m.Children[1]).Text);
            Require(metrics.SequenceEqual(new[] { "7°C", "86%", "10 m/s" }), "Stale current conditions.");
            var description = ConditionCatalog.Description(61, true, "en");
            foreach (StackPanel hour in hours.Children)
            {
                var labels = hour.Children.OfType<TextBlock>().ToArray();
                Require(
                    labels[1].Text == "☂"
                        && labels[2].Text == "-2°C"
                        && labels[3].Text == "92%"
                        && Equals(labels[0].ToolTip, description)
                        && Equals(labels[1].ToolTip, description)
                        && AutomationProperties.GetName(labels[1]) == description,
                    "Stale hourly text or accessibility metadata."
                );
            }
            Update(sample with { Hourly = [] });
            Require(
                hours.Children.Count == 0 && !((string)panel.ToolTip).Contains("test error"),
                "Old hours or error retained."
            );
            Update(sample);
            Require(hours.Children.Count == 12, "Missing hours after empty response.");
            var daily = canvas
                .Children.OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Daily forecast");
            daily.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, daily));
            Update(sample);
            var days = canvas.Children.OfType<StackPanel>().Single();
            var day = (StackPanel)days.Children[0];
            Update(changed with { Daily = changed.Daily.Take(2).ToArray() });
            Require(
                days.Children.Count == 2
                    && ReferenceEquals(day, days.Children[0])
                    && ((TextBlock)day.Children[2]).Text == "17° / -3°"
                    && ((TextBlock)day.Children[3]).Text == "75%",
                "Daily refresh did not resize or update in place."
            );
            Update(sample, "hr");
            Require(
                canvas.Children.OfType<Button>().Any(b => Equals(b.Content, "Za 5 dana")),
                "Language change skipped."
            );
            panel.ShowLoadingLocation("Split", true);
            Update(sample with { Location = new WeatherLocation("Split", 43.5, 16.4) });
            Require(
                panel.Title.StartsWith("Split") && canvas.Children.OfType<StackPanel>().Single().Children.Count == 5,
                "Loading transition did not restore forecast."
            );
        }
        finally
        {
            panel.RequestClose();
        }
    }

    public static async Task PresentationReuse(string fixture)
    {
        using var http = new HttpClient(new FixtureHandler(fixture));
        using var client = new WeatherClient(http);
        var seed = await client.FetchAsync(new WeatherLocation("Kathmandu", 27.7, 85.3));
        var now = new DateTimeOffset(2026, 11, 11, 10, 10, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 11, 11);
        var snapshot = seed with
        {
            TimeZoneId = "Asia/Kathmandu",
            FetchedAtUtc = now,
            Current = seed.Current with { TimeUtc = now },
            Hourly = Enumerable
                .Range(0, 24)
                .Select(i =>
                    seed.Hourly[0] with
                    {
                        TimeUtc = new DateTimeOffset(2026, 11, 11, 9, 15, 0, TimeSpan.Zero).AddHours(i),
                    }
                )
                .ToArray(),
            Daily = Enumerable.Range(0, 7).Select(i => seed.Daily[0] with { Date = today.AddDays(i) }).ToArray(),
        };
        var panel = new ForecastWindow();
        try
        {
            void Update(DateTimeOffset at, string unit = "C", bool offline = false, WeatherSnapshot? data = null) =>
                panel.Update(data ?? snapshot, "en", unit, "km/h", offline, null, at);
            Canvas Content() => ((Canvas)((Viewbox)panel.Content).Child).Children.OfType<Canvas>().Single();
            Update(now);
            var priorArt = Content().Children[0];
            WeatherArt.ReloadLegacy();
            Update(now);
            Require(
                !ReferenceEquals(priorArt, Content().Children[0]),
                "Artwork reload was skipped by forecast memoization."
            );
            var first = Content().Children[0];
            Update(now.AddMinutes(1));
            Require(ReferenceEquals(first, Content().Children[0]), "Healthy minute tick rebuilt forecast children.");
            Update(now.AddMinutes(6));
            Require(ReferenceEquals(first, Content().Children[0]), "Hour advance rebuilt the forecast.");
            var scroll = Content().Children.OfType<ScrollViewer>().Single();
            var heading = ((StackPanel)((StackPanel)scroll.Content).Children[0]).Children.OfType<TextBlock>().First();
            Require(heading.Text == "16:00", "Kathmandu forecast did not advance its actual first hour.");
            first = Content().Children[0];
            Update(now.AddMinutes(6), "F");
            Require(
                ReferenceEquals(first, Content().Children[0])
                    && Content().Children.OfType<TextBlock>().Any(label => label.Text.EndsWith("°F")),
                "Unit change failed to update in place."
            );
            first = Content().Children[0];
            Update(
                now.AddMinutes(6),
                "F",
                data: snapshot with
                {
                    Current = snapshot.Current with { TemperatureC = 42 },
                }
            );
            Require(
                ReferenceEquals(first, Content().Children[0])
                    && Content().Children.OfType<TextBlock>().Any(label => label.Text == "108°F"),
                "New snapshot failed to update in place."
            );
            Update(now, "C", true);
            first = Content().Children[0];
            Update(now.AddMinutes(1), "C", true);
            Require(ReferenceEquals(first, Content().Children[0]), "Offline minute tick rebuilt forecast children.");
            Require(
                Content().Children.OfType<TextBlock>().Any(label => label.Text == "Offline · 1 min"),
                "Visible offline age was not updated."
            );
            var daily = Content()
                .Children.OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == "Daily forecast");
            daily.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, daily));
            Require(!Content().Children.OfType<ScrollViewer>().Any(), "Tab selection was skipped.");
            foreach (bool offline in new[] { false, true })
            {
                Update(now.AddMinutes(359), offline: offline);
                Require(
                    Content().Children.OfType<TextBlock>().Any(x => x.Text.EndsWith("°C")),
                    "Forecast expired early."
                );
                Update(now.AddMinutes(360), offline: offline);
                Require(
                    Content().Children.OfType<TextBlock>().Any(x => x.Text == "Weather too old")
                        && !Content().Children.OfType<TextBlock>().Any(x => x.Text.EndsWith("°C")),
                    "Expired forecast reading visible."
                );
            }
        }
        finally
        {
            panel.RequestClose();
        }

        var settings = new AppSettings { Language = "en" };
        var app = PreviewRenderer.FixtureApp;
        using var controller = new WeatherController(
            settings,
            new DispatcherRefreshScheduler(Dispatcher.CurrentDispatcher),
            client,
            Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"),
            _ => { }
        );
        Set(controller, "Snapshot", snapshot);
        Set(controller, "Offline", false);
        Set(app, "Settings", settings);
        Set(app, "Weather", controller);
        var card = new WidgetWindow(app);
        try
        {
            card.UpdateWeatherPresentation(now);
            var content = card.Content;
            var menu = card.ContextMenu;
            card.UpdateWeatherPresentation(now.AddMinutes(1));
            Require(ReferenceEquals(content, card.Content), "Healthy minute tick rebuilt compact content.");
            Require(ReferenceEquals(menu, card.ContextMenu), "Presentation update rebuilt the context menu.");
            settings.TemperatureUnit = "fahrenheit";
            card.UpdateWeatherPresentation(now);
            Require(!ReferenceEquals(content, card.Content), "Compact unit change was skipped.");
            content = card.Content;
            card.UpdateWeatherPresentation(now.AddHours(6));
            Require(!ReferenceEquals(content, card.Content), "Compact expiry boundary was skipped.");
            Require(((string)card.ToolTip).Contains("Weather too old"), "Expired weather remained current.");
            Require(((string)card.ToolTip).Contains("Expired"), "Expired card still marked stale.");
            Set(controller, "Offline", true);
            card.UpdateWeatherPresentation(now.AddHours(6));
            Require(
                ((string)card.ToolTip).Contains("Weather too old") && ((string)card.ToolTip).Contains("Offline"),
                "Offline card did not suppress expired weather."
            );
            card.UpdateWeatherPresentation(now);
            content = card.Content;
            card.UpdateWeatherPresentation(now.AddMinutes(1));
            Require(
                ReferenceEquals(content, card.Content) && ((string)card.ToolTip).Contains("Offline · 1 min"),
                "Offline minute tick rebuilt the card or lost the visible age."
            );
            Set(controller, "Offline", false);
            card.UpdateWeatherPresentation(now.AddMinutes(60));
            content = card.Content;
            card.UpdateWeatherPresentation(now.AddMinutes(61));
            Require(
                ReferenceEquals(content, card.Content) && ((string)card.ToolTip).Contains("Stale · 61 min"),
                "Stale tick rebuilt the card or lost the visible age."
            );
            card.UpdateWeatherPresentation(now.AddMinutes(360));
            Require(
                !ReferenceEquals(content, card.Content) && ((string)card.ToolTip).Contains("Expired · 360 min"),
                "Expiry was skipped after an incremental update."
            );

            // The tooltip includes the local day's high even with the range hidden.
            var beforeMidnight = new DateTimeOffset(2026, 11, 11, 18, 14, 0, TimeSpan.Zero);
            var night = snapshot with
            {
                FetchedAtUtc = beforeMidnight,
                Current = snapshot.Current with { TimeUtc = beforeMidnight },
                Daily = [snapshot.Daily[0] with { HighC = 11 }, snapshot.Daily[1] with { HighC = 22 }],
            };
            settings.TemperatureUnit = "celsius";
            settings.ShowDailyRange = false;
            Set(controller, "Snapshot", night);
            Set(controller, "Offline", true);
            card.UpdateWeatherPresentation(beforeMidnight);
            Require(((string)card.ToolTip).Contains("↑ 11°C"), "Missing pre-midnight high.");
            card.UpdateWeatherPresentation(beforeMidnight.AddMinutes(1));
            Require(((string)card.ToolTip).Contains("↑ 22°C"), "Local midnight retained yesterday's high.");

            var canvas = (Canvas)((Viewbox)card.Content).Child;
            var grip = canvas.Children.OfType<System.Windows.Controls.Primitives.Thumb>().Single();
            void Drag(double dx) =>
                grip.RaiseEvent(
                    new System.Windows.Controls.Primitives.DragDeltaEventArgs(dx, 0)
                    {
                        RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent,
                    }
                );
            Drag(-200);
            Require(card.Width == 65 && settings.Scale == 1, "Drag must reach the editor minimum of 50%.");
            Drag(500);
            Require(card.Width == 390 && settings.Scale == 1, "Drag must stop at 300%.");
        }
        finally
        {
            card.Close();
        }
    }

    private static void Set(object target, string name, object value) =>
        target
            .GetType()
            .GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(target, value);

    private static void Require(bool success, string message)
    {
        if (!success)
            throw new InvalidOperationException(message);
    }

    private sealed class FixtureHandler(string fixture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(fixture, Encoding.UTF8, "application/json"),
                }
            );
    }
}
