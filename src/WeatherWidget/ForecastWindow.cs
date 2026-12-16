using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WeatherWidget.Core;

namespace WeatherWidget;

internal sealed class ForecastWindow : Window
{
    internal const double SceneWidth = 420,
        SceneHeight = SceneWidth * 194 / 264;
    private const double ContentWidth = 360,
        HourWidth = 60;
    private readonly Canvas scene = new()
    {
        Width = SceneWidth,
        Height = SceneHeight,
        Background = Brushes.Transparent,
    };
    private readonly Canvas content = new() { Width = SceneWidth, Height = SceneHeight };
    private readonly AppSettings? preferences;
    private ThemeDefinition theme = ThemeCatalog.Get("modern");
    private readonly Thumb resizeGrip;
    private WeatherSnapshot? snapshot;
    private string language = "en",
        unit = "C",
        windUnit = "km/h";
    private bool offline,
        showDays,
        closing,
        dismissScheduled,
        moving,
        resizing,
        pendingRender;
    private string? error;
    private double resizeWidth,
        resizeHeight;
    private Native.Point resizeOrigin;
    private ScrollViewer? hoursViewport;
    private double hourOffset;
    private ForecastLayout? layout;

    private sealed record ForecastLayout(
        Image Background,
        TextBlock Condition,
        TextBlock Range,
        TextBlock Temperature,
        TextBlock FeelsLike,
        TextBlock Humidity,
        TextBlock Wind,
        TextBlock Freshness,
        StackPanel Columns,
        WeatherLocation[] SavedLocations
    )
    {
        internal List<ForecastColumn> Cells { get; } = new(12);
    }

    private sealed record ForecastColumn(TextBlock Heading, TextBlock Symbol, TextBlock Value, TextBlock Probability);

    private bool keepOpen;
    private (string City, bool IsLoading)? loadingState;
    private ComboBox? locationPicker;
    private readonly Action<WeatherLocation>? selectLocation;
    private WeatherSnapshot? renderedSnapshot;
    private ForecastState? renderedState;

    private readonly record struct ForecastState(
        string Theme,
        string Language,
        string Unit,
        string WindUnit,
        bool Offline,
        string? Error,
        bool ShowDays,
        bool Expired,
        bool Stale,
        DateOnly Today,
        DateTimeOffset? FirstHour,
        int ArtGeneration
    );

    public ForecastWindow(
        AppSettings? preferences = null,
        Action<WeatherLocation>? selectLocation = null,
        Func<double, bool>? saveScale = null
    )
    {
        this.preferences = preferences;
        this.selectLocation = selectLocation;
        theme = ThemeCatalog.Get(preferences?.Theme);
        language = preferences?.Language ?? "system";
        var scale = Math.Clamp(preferences?.DetailScale ?? 1, AppSettings.MinDetailScale, AppSettings.MaxDetailScale);
        Title = "WeatherWidget — Forecast";
        Width = SceneWidth * scale;
        Height = SceneHeight * scale;
        SetWindowIcon();
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        scene.Children.Add(content);
        var thumb = UiChrome.ResizeGrip(T("Povucite za promjenu veličine", "Drag to resize"), theme.ForegroundBrush);
        resizeGrip = thumb;
        Canvas.SetLeft(thumb, 376);
        Canvas.SetTop(thumb, 265);
        scene.Children.Add(thumb);
        System.Windows.Automation.AutomationProperties.SetName(thumb, "Resize forecast");
        thumb.DragStarted += (_, _) =>
        {
            resizing = true;
            resizeWidth = Width;
            resizeHeight = Height;
            Native.GetCursorPos(out resizeOrigin);
        };
        thumb.DragDelta += (_, _) =>
        {
            Native.GetCursorPos(out var cursor);
            var dpi = VisualTreeHelper.GetDpi(this);
            double dx = (cursor.X - resizeOrigin.X) / dpi.DpiScaleX;
            double dy = (cursor.Y - resizeOrigin.Y) / dpi.DpiScaleY * SceneWidth / SceneHeight;
            double delta = Math.Abs(dx) >= Math.Abs(dy) ? dx : dy;
            double next = Math.Clamp(
                resizeWidth + delta,
                SceneWidth * AppSettings.MinDetailScale,
                SceneWidth * AppSettings.MaxDetailScale
            );
            Width = next;
            Height = resizeHeight * (next / resizeWidth);
        };
        thumb.DragCompleted += (_, _) =>
        {
            resizing = false;
            if (saveScale != null && !saveScale(Width / SceneWidth))
            {
                Width = resizeWidth;
                Height = resizeHeight;
            }
            FinishManipulation();
        };
        Content = new Viewbox { Child = scene, Stretch = Stretch.Uniform };
        PreviewMouseLeftButtonDown += BeginMove;
        Deactivated += (_, _) => DismissWhenInactive();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                RequestClose();
                e.Handled = true;
            }
        };
    }

    private void BeginMove(object sender, MouseButtonEventArgs e)
    {
        if (
            locationPicker?.IsDropDownOpen == true
            || UiChrome.IsInteractiveSource(e.OriginalSource as DependencyObject)
            || Mouse.LeftButton != MouseButtonState.Pressed
        )
            return;
        var point = e.GetPosition(scene);
        if (point.Y > 143)
            return;
        moving = true;
        try
        {
            DragMove();
            e.Handled = true;
        }
        finally
        {
            moving = false;
            FinishManipulation();
        }
    }

    private void FinishManipulation()
    {
        if (pendingRender)
        {
            pendingRender = false;
            Render();
        }
        if (!IsActive)
            DismissWhenInactive();
    }

    private void SetWindowIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Brand", "weather-widget-512.png");
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            Icon = image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppSettings.Log("Forecast window icon unavailable: " + ex.Message);
        }
    }

    internal void RequestClose()
    {
        if (closing)
            return;
        closing = true;
        try
        {
            Close();
        }
        catch
        {
            closing = false;
            throw;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        closing = true;
        base.OnClosing(e);
        if (e.Cancel)
            closing = false;
    }

    internal void DismissWhenInactive()
    {
        if (closing || dismissScheduled || moving || resizing || keepOpen || locationPicker?.IsDropDownOpen == true)
            return;
        dismissScheduled = true;
        Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background,
            new Action(() =>
            {
                dismissScheduled = false;
                if (
                    !closing
                    && !moving
                    && !resizing
                    && !keepOpen
                    && locationPicker?.IsDropDownOpen != true
                    && IsVisible
                    && !IsActive
                )
                    RequestClose();
            })
        );
    }

    public void Update(
        WeatherSnapshot data,
        string lang,
        string temperatureUnit,
        string speedUnit,
        bool isOffline,
        string? lastError,
        DateTimeOffset? nowUtc = null
    )
    {
        if (closing)
            return;
        loadingState = null;
        snapshot = data;
        language = lang;
        unit = temperatureUnit;
        windUnit = speedUnit;
        offline = isOffline;
        error = lastError;
        if (moving || resizing || locationPicker?.IsDropDownOpen == true)
        {
            pendingRender = true;
            return;
        }
        Render(nowUtc);
    }

    private void Render(DateTimeOffset? nowUtc = null)
    {
        if (closing || snapshot is not { } data)
            return;
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(data.TimeZoneId);
        var status = WeatherFreshnessPolicy.Evaluate(data, now);
        var age = status.Age;
        bool expired = !status.CanShowMeasurements;
        var localNow = TimeZoneInfo.ConvertTime(now, zone);
        var hourStart = new DateTimeOffset(
            localNow.Year,
            localNow.Month,
            localNow.Day,
            localNow.Hour,
            0,
            0,
            localNow.Offset
        );
        var today = DateOnly.FromDateTime(localNow.DateTime);
        int start = 0;
        while (!showDays && start < data.Hourly.Count && data.Hourly[start].TimeUtc < hourStart)
            start++;
        DateTimeOffset? firstHour = showDays || start == data.Hourly.Count ? null : data.Hourly[start].TimeUtc;
        var nextTheme = ThemeCatalog.Get(preferences?.Theme);
        var state = new ForecastState(
            nextTheme.Id,
            UiText.Resolve(language),
            unit,
            windUnit,
            offline,
            error,
            showDays,
            expired,
            !status.CanPredict,
            today,
            firstHour,
            WeatherArt.Generation
        );
        var freshness =
            offline ? T("Izvan mreže", "Offline")
            : expired ? T("Prestaro", "Expired")
            : !status.CanPredict ? T("Zastarjelo", "Stale")
            : T("Osvježeno", "Updated");
        var ageText = freshness + " · " + Math.Max(0, (int)age.TotalMinutes) + " min";
        // A refresh changes values. Only changes to the layout or header need a new visual tree.
        var view = layout;
        if (
            view == null
            || renderedSnapshot == null
            || renderedState is not { } previous
            || previous.Theme != state.Theme
            || previous.Language != state.Language
            || previous.ShowDays != showDays
            || previous.ArtGeneration != state.ArtGeneration
            || renderedSnapshot.Location != data.Location
            || (
                selectLocation != null
                && preferences != null
                && !preferences.SavedLocations.SequenceEqual(view.SavedLocations)
            )
        )
        {
            theme = nextTheme;
            view = layout = BuildLayout(data.Location.Name);
        }
        else if (ReferenceEquals(renderedSnapshot, data) && renderedState == state)
        {
            SetText(view.Freshness, ageText);
            return;
        }
        var image = WeatherArt.Background(data.Current.WeatherCode, data.Current.IsDay, true, theme.Id);
        if (view.Background.Source != image)
            view.Background.Source = image;
        SetText(
            view.Condition,
            expired
                ? T("Podaci su prestari", "Weather too old")
                : ConditionCatalog.Description(data.Current.WeatherCode, data.Current.IsDay, state.Language)
        );
        DailyForecast? currentDay = null;
        for (int i = 0; i < data.Daily.Count; i++)
            if (data.Daily[i].Date == today)
            {
                currentDay = data.Daily[i];
                break;
            }
        SetText(
            view.Range,
            currentDay == null || expired ? "" : "↑ " + Temp(currentDay.HighC) + "   ↓ " + Temp(currentDay.LowC)
        );
        SetText(view.Temperature, expired ? "—" : Temp(data.Current.TemperatureC));
        SetText(view.FeelsLike, expired ? "—" : Temp(data.Current.FeelsLikeC));
        SetText(view.Humidity, expired ? "—" : data.Current.Humidity + "%");
        SetText(view.Wind, expired ? "—" : Wind(data.Current.WindKmh));
        UpdateColumns(view, data, start, today, zone, state.Language);

        SetText(view.Freshness, ageText);
        var weatherTime = TimeZoneInfo.ConvertTime(data.Current.TimeUtc, zone).ToString("g", UiText.Culture(language));
        var fetched = TimeZoneInfo.ConvertTime(data.FetchedAtUtc, zone).ToString("g", UiText.Culture(language));
        view.Freshness.ToolTip =
            T("Vrijeme podataka: ", "Weather time: ")
            + weatherTime
            + "\n"
            + T("Dohvaćeno: ", "Fetched: ")
            + fetched
            + " · "
            + data.TimeZoneId;
        if (
            renderedState == null
            || renderedState.Value.Language != state.Language
            || renderedState.Value.Error != error
        )
            ToolTip =
                (error == null ? "" : error + "\n")
                + T(
                    "Postotci: vjerojatnost oborina. Lokalno vrijeme odabranog grada. Povucite zaglavlje za pomicanje.",
                    "Percentages: precipitation probability. Times are local to the selected city. Drag the header to move."
                );
        renderedSnapshot = data;
        renderedState = state;
    }

    private static void SetText(TextBlock label, string value)
    {
        if (label.Text != value)
            label.Text = value;
    }

    private ForecastLayout BuildLayout(string city)
    {
        resizeGrip.Foreground = theme.ForegroundBrush;
        content.Children.Clear();
        WeatherLocation[] savedLocations = selectLocation == null ? [] : preferences?.SavedLocations.ToArray() ?? [];
        var background = new Image
        {
            Width = SceneWidth,
            Height = SceneHeight,
            Stretch = Stretch.Uniform,
        };
        Put(background, 0, 0);
        Title = city + " — " + T("Prognoza", "Forecast");
        AddHeader(city);
        var condition = Label("", 13, 211);
        var range = Label("", 12, 211);
        Put(condition, 30, 57);
        Put(range, 30, 78);
        var temperature = Label("", 38, 143);
        temperature.TextAlignment = TextAlignment.Right;
        Put(temperature, 247, 51);
        var metrics = new UniformGrid
        {
            Columns = 3,
            Width = ContentWidth,
            Height = 41,
        };
        var feelsLike = AddMetric(metrics, T("Osjet", "Feels like"));
        var humidity = AddMetric(metrics, T("Vlažnost", "Humidity"));
        var wind = AddMetric(metrics, T("Vjetar", "Wind"));
        Put(metrics, 30, 102);
        var hourly = FlatButton(
            T("Sljedećih 12 sati", "Next 12 hours"),
            T("Satna prognoza", "Hourly forecast"),
            (_, _) =>
            {
                showDays = false;
                Render();
            },
            !showDays
        );
        hourly.Width = 139;
        Put(hourly, 30, 149);
        var daily = FlatButton(
            T("Za 5 dana", "5-day forecast"),
            T("Dnevna prognoza", "Daily forecast"),
            (_, _) =>
            {
                showDays = true;
                Render();
            },
            showDays
        );
        daily.Width = 129;
        Put(daily, 175, 149);
        var columns = new StackPanel { Orientation = Orientation.Horizontal };
        if (showDays)
        {
            hoursViewport = null;
            Put(columns, 30, 183);
        }
        else
        {
            var viewer = new ScrollViewer
            {
                Content = columns,
                Width = ContentWidth,
                Height = 74,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
                PanningMode = PanningMode.HorizontalOnly,
            };
            var savedOffset = hourOffset;
            hoursViewport = viewer;
            viewer.ScrollChanged += (_, _) =>
            {
                if (hoursViewport == viewer)
                    hourOffset = viewer.HorizontalOffset;
            };
            viewer.Loaded += (_, _) => viewer.ScrollToHorizontalOffset(savedOffset);
            viewer.PreviewMouseWheel += (_, e) =>
            {
                viewer.ScrollToHorizontalOffset(
                    viewer.HorizontalOffset - (e.Delta > 0 ? HourWidth * 3 : -HourWidth * 3)
                );
                e.Handled = true;
            };
            Put(viewer, 30, 183);
            var previous = FlatButton("‹", T("Raniji sati", "Earlier hours"), (_, _) =>
                hoursViewport?.ScrollToHorizontalOffset((hoursViewport?.HorizontalOffset ?? 0) - ContentWidth)
            );
            var next = FlatButton("›", T("Kasniji sati", "Later hours"), (_, _) =>
                hoursViewport?.ScrollToHorizontalOffset((hoursViewport?.HorizontalOffset ?? 0) + ContentWidth)
            );
            previous.Width = 34;
            next.Width = 34;
            previous.FontSize = 21;
            next.FontSize = 21;
            Put(previous, 316, 149);
            Put(next, 356, 149);
        }
        var freshnessLabel = Label("", 11, 177);
        Put(freshnessLabel, 30, 265);
        var source = FlatButton("Open-Meteo · CC BY 4.0 ↗", "Open-Meteo.com", (_, _) => OpenProvider());
        source.Width = 160;
        source.Height = 20;
        source.FontSize = 10;
        Put(source, 206, 261);
        return new ForecastLayout(
            background,
            condition,
            range,
            temperature,
            feelsLike,
            humidity,
            wind,
            freshnessLabel,
            columns,
            savedLocations
        );
    }

    private void UpdateColumns(
        ForecastLayout view,
        WeatherSnapshot data,
        int start,
        DateOnly today,
        TimeZoneInfo zone,
        string lang
    )
    {
        int count = 0;
        var culture = UiText.Culture(lang);
        if (showDays)
        {
            foreach (var day in data.Daily)
            {
                if (day.Date < today)
                    continue;
                UpdateColumn(
                    view,
                    count++,
                    day.Date == today ? T("Danas", "Today") : day.Date.ToString("ddd", culture),
                    day.WeatherCode,
                    true,
                    Temp(day.HighC).Replace(unit, "") + " / " + Temp(day.LowC).Replace(unit, ""),
                    day.PrecipitationProbability,
                    lang
                );
                if (count == 5)
                    break;
            }
        }
        else
        {
            for (int i = start; i < data.Hourly.Count && count < 12; i++)
            {
                var hour = data.Hourly[i];
                UpdateColumn(
                    view,
                    count++,
                    TimeZoneInfo.ConvertTime(hour.TimeUtc, zone).ToString("HH:mm"),
                    hour.WeatherCode,
                    hour.IsDay,
                    Temp(hour.TemperatureC),
                    hour.PrecipitationProbability,
                    lang
                );
            }
        }
        if (count < view.Cells.Count)
        {
            view.Columns.Children.RemoveRange(count, view.Cells.Count - count);
            view.Cells.RemoveRange(count, view.Cells.Count - count);
        }
    }

    private void UpdateColumn(
        ForecastLayout view,
        int index,
        string title,
        int code,
        bool isDay,
        string value,
        int probability,
        string lang
    )
    {
        if (index == view.Cells.Count)
        {
            double width = showDays ? 72 : HourWidth;
            var stack = new StackPanel { Width = width };
            TextBlock Add(double size, bool bold = false)
            {
                var label = Label("", size, width, bold);
                label.TextAlignment = TextAlignment.Center;
                stack.Children.Add(label);
                return label;
            }
            view.Cells.Add(new ForecastColumn(Add(11), Add(17), Add(13, true), Add(11)));
            view.Columns.Children.Add(stack);
        }
        var cell = view.Cells[index];
        SetText(cell.Heading, title);
        SetText(cell.Symbol, Symbol(code, isDay));
        SetText(cell.Value, value);
        SetText(cell.Probability, probability + "%");
        var description = ConditionCatalog.Description(code, isDay, lang);
        if ((string?)cell.Symbol.ToolTip != description)
        {
            cell.Heading.ToolTip = cell.Symbol.ToolTip = description;
            System.Windows.Automation.AutomationProperties.SetName(cell.Symbol, description);
        }
    }

    internal void ShowLoadingLocation(string city, bool isLoading)
    {
        if (loadingState == (city, isLoading))
            return;
        loadingState = (city, isLoading);
        snapshot = null;
        renderedSnapshot = null;
        renderedState = null;
        hoursViewport = null;
        layout = null;
        hourOffset = 0;
        content.Children.Clear();
        Put(
            new Image
            {
                Source = WeatherArt.Background(-1, true, true, theme.Id),
                Width = SceneWidth,
                Height = SceneHeight,
            },
            0,
            0
        );
        AddHeader(city);
        Put(
            Label(
                isLoading
                    ? T("Dohvaćanje prognoze…", "Loading forecast…")
                    : T("Prognoza nije dostupna", "Forecast unavailable"),
                14,
                ContentWidth
            ),
            30,
            78
        );
    }

    private void AddHeader(string city)
    {
        locationPicker = null;
        if (selectLocation is not null && preferences is { SavedLocations.Count: > 0 })
        {
            var picker = ForecastLocationStyle.Create(theme);
            var current = new WeatherLocation(city, preferences.Latitude, preferences.Longitude);
            var locations = new[] { current }
                .Concat(
                    preferences.SavedLocations.Where(location =>
                        !SavedLocations.Same(location, current.Latitude, current.Longitude)
                    )
                )
                .ToArray();
            picker.ItemsSource = locations;
            picker.SelectedIndex = 0;
            System.Windows.Automation.AutomationProperties.SetName(picker, T("Lokacija prognoze", "Forecast location"));
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is WeatherLocation location && picker.SelectedIndex > 0)
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!closing)
                            selectLocation(location);
                    });
            };
            picker.DropDownClosed += (_, _) =>
            {
                if (pendingRender)
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (ReferenceEquals(locationPicker, picker) && !picker.IsDropDownOpen && pendingRender)
                        {
                            pendingRender = false;
                            Render();
                        }
                    });
            };
            locationPicker = picker;
            Put(picker, 30, 25);
        }
        else
            Put(Label(city, 19, 213, true), 30, 25);

        var pin = FlatButton(
            keepOpen ? T("Prikvačeno", "Pinned") : T("Zadrži otvoreno", "Keep open"),
            T("Zadrži prognozu otvorenom", "Keep forecast open"),
            (_, _) => { }
        );
        pin.Width = 109;
        pin.Click += (_, _) =>
        {
            keepOpen = !keepOpen;
            pin.Content = keepOpen ? T("Prikvačeno", "Pinned") : T("Zadrži otvoreno", "Keep open");
            pin.Background = keepOpen ? theme.SelectionBrush : Brushes.Transparent;
        };
        if (keepOpen)
            pin.Background = theme.SelectionBrush;
        Put(pin, 249, 24);
        var close = FlatButton("×", T("Zatvori prognozu (Esc)", "Close forecast (Esc)"), (_, _) => RequestClose());
        close.Width = 28;
        close.FontSize = 22;
        Put(close, 362, 24);
    }

    private void OpenProvider()
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("https://open-meteo.com/") { UseShellExecute = true }
            );
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppSettings.Log("Cannot open provider: " + ex.Message);
        }
    }

    private TextBlock AddMetric(UniformGrid metrics, string title)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(title, 11, 120));
        var value = Label("", 15, 120, true);
        stack.Children.Add(value);
        metrics.Children.Add(stack);
        return value;
    }

    private Button FlatButton(string text, string name, RoutedEventHandler action, bool selected = false)
    {
        var button = UiChrome.FlatButton(text, name, action);
        button.FontFamily = FontFamily;
        button.FontSize = 12;
        button.Foreground = theme.ForegroundBrush;
        button.Background = selected ? theme.SelectionBrush : Brushes.Transparent;
        button.BorderBrush = selected ? theme.AccentBrush : Brushes.Transparent;
        button.BorderThickness = new Thickness(0, 0, 0, selected ? 1 : 0);
        button.Padding = new Thickness(0);
        button.Height = 28;
        button.Cursor = Cursors.Hand;
        return button;
    }

    private static string Symbol(int code, bool day) =>
        code switch
        {
            0 => day ? "☀" : "☾",
            1 or 2 or 3 => "☁",
            45 or 48 => "≋",
            >= 71 and <= 77 or 85 or 86 => "❄",
            95 or 96 or 99 => "ϟ",
            >= 51 and <= 67 or >= 80 and <= 82 => "☂",
            _ => "—",
        };

    private void Put(FrameworkElement item, double x, double y)
    {
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        content.Children.Add(item);
    }

    private TextBlock Label(string value, double size, double width, bool bold = false) =>
        new()
        {
            Text = value,
            Width = width,
            FontSize = size,
            Foreground = theme.ForegroundBrush,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Effect = theme.TextShadow ? FrozenStyles.ForecastShadow : null,
        };

    private string T(string hr, string en) => UiText.T(language, hr, en);

    private string Temp(double c) =>
        TemperatureFormatter.Format(
            c,
            unit == "F" ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius,
            provider: UiText.Culture(language)
        );

    private string Wind(double kmh) =>
        (
            windUnit == "m/s" ? kmh / 3.6
            : windUnit == "mph" ? kmh / 1.609344
            : kmh
        ).ToString("0", UiText.Culture(language))
        + " "
        + windUnit;
}
