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
    internal const double SceneWidth=420, SceneHeight=SceneWidth*194/264;
    private const double ContentWidth=360, HourWidth=60;
    private readonly Canvas scene=new() { Width=SceneWidth,Height=SceneHeight,Background=Brushes.Transparent };
    private readonly Canvas content=new() { Width=SceneWidth,Height=SceneHeight };
    private readonly AppSettings? preferences;
    private ThemeDefinition theme=ThemeCatalog.Get("modern");
    private readonly Thumb resizeGrip;
    private WeatherSnapshot? snapshot;
    private string language="en",unit="C",windUnit="km/h";
    private bool offline,showDays,closing,dismissScheduled,moving,resizing,pendingRender;
    private string? error;
    private double resizeWidth,resizeHeight;
    private Native.Point resizeOrigin;
    private ScrollViewer? hoursViewport;
    private double hourOffset;
    private TextBlock? freshnessLabel;
    private bool keepOpen;
    private (string City,bool IsLoading)? loadingState;
    private ComboBox? locationPicker;
    private readonly Action<WeatherLocation>? selectLocation;
    private WeatherSnapshot? renderedSnapshot;
    private ForecastState? renderedState;
    private readonly record struct ForecastState(string Theme,string Language, string Unit, string WindUnit, bool Offline,
        string? Error, bool ShowDays, bool Expired, bool Stale, DateOnly Today, DateTimeOffset? FirstHour, int ArtGeneration);

    public ForecastWindow(AppSettings? preferences=null, Action<WeatherLocation>? selectLocation=null, Func<double, bool>? saveScale=null)
    {
        this.preferences=preferences;
        this.selectLocation=selectLocation;
        theme=ThemeCatalog.Get(preferences?.Theme);
        language=preferences?.Language ?? "system";
        var scale=Math.Clamp(preferences?.DetailScale ?? 1, AppSettings.MinDetailScale, AppSettings.MaxDetailScale);
        Title="WeatherWidget — Forecast";Width=SceneWidth*scale;Height=SceneHeight*scale;
        SetWindowIcon();
        WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
        ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;FontFamily=new FontFamily("Segoe UI");
        scene.Children.Add(content);
        var thumb=UiChrome.ResizeGrip(T("Povucite za promjenu veličine","Drag to resize"),theme.ForegroundBrush);
        resizeGrip=thumb;
        Canvas.SetLeft(thumb,376);Canvas.SetTop(thumb,265);scene.Children.Add(thumb);
        System.Windows.Automation.AutomationProperties.SetName(thumb,"Resize forecast");
        thumb.DragStarted += (_,_) =>
        {
            resizing=true;resizeWidth=Width;resizeHeight=Height;Native.GetCursorPos(out resizeOrigin);
        };
        thumb.DragDelta += (_,_) =>
        {
            Native.GetCursorPos(out var cursor);
            var dpi=VisualTreeHelper.GetDpi(this);
            double dx=(cursor.X-resizeOrigin.X)/dpi.DpiScaleX;
            double dy=(cursor.Y-resizeOrigin.Y)/dpi.DpiScaleY*SceneWidth/SceneHeight;
            double delta=Math.Abs(dx)>=Math.Abs(dy)?dx:dy;
            double next=Math.Clamp(resizeWidth+delta,SceneWidth * AppSettings.MinDetailScale, SceneWidth * AppSettings.MaxDetailScale);
            Width=next;Height=resizeHeight*(next/resizeWidth);
        };
        thumb.DragCompleted += (_,_) =>
        {
            resizing=false;
            if (saveScale != null && !saveScale(Width / SceneWidth))
            {
                Width = resizeWidth;
                Height = resizeHeight;
            }
            FinishManipulation();
        };
        Content=new Viewbox { Child=scene,Stretch=Stretch.Uniform };
        PreviewMouseLeftButtonDown += BeginMove;
        Deactivated += (_,_)=>DismissWhenInactive();
        PreviewKeyDown += (_,e)=> { if(e.Key==Key.Escape) {RequestClose();e.Handled=true;} };
    }
    private void BeginMove(object sender,MouseButtonEventArgs e)
    {
        if (locationPicker?.IsDropDownOpen==true || UiChrome.IsInteractiveSource(e.OriginalSource as DependencyObject) || Mouse.LeftButton != MouseButtonState.Pressed) return;
        var point=e.GetPosition(scene);
        if(point.Y>143) return;
        moving=true;
        try { DragMove();e.Handled=true; }
        finally { moving=false;FinishManipulation(); }
    }
    private void FinishManipulation()
    {
        if(pendingRender) {pendingRender=false;Render();}
        if(!IsActive) DismissWhenInactive();
    }
    private void SetWindowIcon()
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Assets","Brand","weather-widget-512.png");
        try
        {
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
            image.UriSource=new Uri(path,UriKind.Absolute);image.EndInit();image.Freeze();Icon=image;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        {AppSettings.Log("Forecast window icon unavailable: "+ex.Message);}
    }
    internal void RequestClose()
    {
        if(closing) return;
        closing=true;
        try {Close();} catch {closing=false;throw;}
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        closing=true;base.OnClosing(e);if(e.Cancel) closing=false;
    }
    internal void DismissWhenInactive()
    {
        if(closing || dismissScheduled || moving || resizing || keepOpen || locationPicker?.IsDropDownOpen==true) return;
        dismissScheduled=true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>
        {
            dismissScheduled=false;
            if(!closing && !moving && !resizing && !keepOpen && locationPicker?.IsDropDownOpen!=true && IsVisible && !IsActive) RequestClose();
        }));
    }
    public void Update(WeatherSnapshot data,string lang,string temperatureUnit,string speedUnit,bool isOffline,string? lastError,DateTimeOffset? nowUtc=null)
    {
        if(closing) return;
        loadingState=null;
        snapshot=data;language=lang;unit=temperatureUnit;windUnit=speedUnit;offline=isOffline;error=lastError;
        if(moving || resizing || locationPicker?.IsDropDownOpen==true) {pendingRender=true;return;} Render(nowUtc);
    }
    private void Render(DateTimeOffset? nowUtc=null)
    {
        if(closing || snapshot is not {} data) return;
        var now=nowUtc ?? DateTimeOffset.UtcNow;
        var zone=TimeZoneInfo.FindSystemTimeZoneById(data.TimeZoneId);
        var status = WeatherFreshnessPolicy.Evaluate(data, now);
        var age = status.Age;
        bool expired = !status.CanShowMeasurements;
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime);
        var localNow=TimeZoneInfo.ConvertTime(now,zone);
        var hourStart=new DateTimeOffset(localNow.Year,localNow.Month,localNow.Day,localNow.Hour,0,0,localNow.Offset);
        var firstHour=showDays ? null : data.Hourly.FirstOrDefault(h=>h.TimeUtc>=hourStart)?.TimeUtc;
        var nextTheme=ThemeCatalog.Get(preferences?.Theme);
        var state=new ForecastState(nextTheme.Id,UiText.Resolve(language),unit,windUnit,offline,error,showDays,expired,
            !status.CanPredict,today,firstHour,WeatherArt.Generation);
        var freshness=offline?T("Izvan mreže","Offline"):expired?T("Prestaro","Expired"):
            !status.CanPredict?T("Zastarjelo","Stale"):T("Osvježeno","Updated");
        var ageText=freshness+" · "+Math.Max(0,(int)age.TotalMinutes)+" min";
        if(ReferenceEquals(renderedSnapshot,data) && renderedState==state)
        {
            if (freshnessLabel is { } label && label.Text!=ageText) label.Text=ageText;
            return;
        }
        theme=nextTheme;resizeGrip.Foreground=theme.ForegroundBrush;
        content.Children.Clear();
        Put(new Image {Source=WeatherArt.Background(data.Current.WeatherCode,data.Current.IsDay,true,theme.Id),
            Width=SceneWidth,Height=SceneHeight,Stretch=Stretch.Uniform},0,0);
        Title=data.Location.Name+" — "+T("Prognoza","Forecast");
        AddHeader(data.Location.Name);
        Put(Label(expired?T("Podaci su prestari","Weather too old"):ConditionCatalog.Description(
            data.Current.WeatherCode,data.Current.IsDay,UiText.Resolve(language)),13,211),30,57);
        var currentDay=data.Daily.FirstOrDefault(d=>d.Date==today);
        Put(Label(currentDay==null || expired?"":"↑ "+Temp(currentDay.HighC)+"   ↓ "+Temp(currentDay.LowC),12,211),30,78);
        var temperature=Label(expired?"—":Temp(data.Current.TemperatureC),38,143);
        temperature.TextAlignment=TextAlignment.Right;Put(temperature,247,51);
        var metrics=new UniformGrid {Columns=3,Width=ContentWidth,Height=41};
        metrics.Children.Add(Metric(T("Osjet","Feels like"),expired?"—":Temp(data.Current.FeelsLikeC)));
        metrics.Children.Add(Metric(T("Vlažnost","Humidity"),expired?"—":data.Current.Humidity+"%"));
        metrics.Children.Add(Metric(T("Vjetar","Wind"),expired?"—":Wind(data.Current.WindKmh)));
        Put(metrics,30,102);
        var hourly=FlatButton(T("Sljedećih 12 sati","Next 12 hours"),T("Satna prognoza","Hourly forecast"),(_,_)=>{showDays=false;Render();},!showDays);
        hourly.Width=139;Put(hourly,30,149);
        var daily=FlatButton(T("Za 5 dana","5-day forecast"),T("Dnevna prognoza","Daily forecast"),(_,_)=>{showDays=true;Render();},showDays);
        daily.Width=129;Put(daily,175,149);
        var columns=new StackPanel {Orientation=Orientation.Horizontal};
        if(showDays)
        {
            foreach(var day in data.Daily.Where(d=>d.Date>=today).Take(5))
            {
                var stack=new StackPanel {Width=72};
                var heading=Label((day.Date==today?T("Danas","Today"):day.Date.ToString("ddd",UiText.Culture(language))),11,72);
                heading.ToolTip=ConditionCatalog.Description(day.WeatherCode,true,UiText.Resolve(language));
                stack.Children.Add(heading);
                stack.Children.Add(WeatherSymbol(day.WeatherCode,true,72));
                stack.Children.Add(Label(Temp(day.HighC).Replace(unit,"")+" / "+Temp(day.LowC).Replace(unit,""),13,72,true));
                stack.Children.Add(Label(day.PrecipitationProbability+"%",11,72));
                foreach (var label in stack.Children.OfType<TextBlock>()) label.TextAlignment=TextAlignment.Center;
                columns.Children.Add(stack);
            }
            Put(columns,30,183);hoursViewport=null;
        }
        else
        {
            foreach(var hour in data.Hourly.Where(h=>h.TimeUtc>=hourStart).Take(12))
            {
                var stack=new StackPanel {Width=HourWidth};
                var heading=Label(TimeZoneInfo.ConvertTime(hour.TimeUtc,zone).ToString("HH:mm"),11,HourWidth);
                heading.ToolTip=ConditionCatalog.Description(hour.WeatherCode,hour.IsDay,UiText.Resolve(language));
                stack.Children.Add(heading);
                stack.Children.Add(WeatherSymbol(hour.WeatherCode,hour.IsDay,HourWidth));
                stack.Children.Add(Label(Temp(hour.TemperatureC),13,HourWidth,true));
                stack.Children.Add(Label(hour.PrecipitationProbability+"%",11,HourWidth));foreach (var label in stack.Children.OfType<TextBlock>()) label.TextAlignment=TextAlignment.Center;
                columns.Children.Add(stack);
            }
            var viewer=new ScrollViewer {Content=columns,Width=ContentWidth,Height=74,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false,PanningMode=PanningMode.HorizontalOnly};
            var savedOffset=hourOffset;
            hoursViewport=viewer;viewer.ScrollChanged+=(_,_)=>hourOffset=viewer.HorizontalOffset;
            viewer.Loaded+=(_,_)=>viewer.ScrollToHorizontalOffset(savedOffset);
            viewer.PreviewMouseWheel+=(_,e)=>{viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset-(e.Delta>0?HourWidth*3:-HourWidth*3));e.Handled=true;};
            Put(viewer,30,183);
            var previous=FlatButton("‹",T("Raniji sati","Earlier hours"),(_,_)=>hoursViewport?.ScrollToHorizontalOffset((hoursViewport?.HorizontalOffset??0)-ContentWidth));
            var next=FlatButton("›",T("Kasniji sati","Later hours"),(_,_)=>hoursViewport?.ScrollToHorizontalOffset((hoursViewport?.HorizontalOffset??0)+ContentWidth));
            previous.Width=34;next.Width=34;previous.FontSize=21;next.FontSize=21;Put(previous,316,149);Put(next,356,149);
        }
        var weatherTime=TimeZoneInfo.ConvertTime(data.Current.TimeUtc,zone).ToString("g",UiText.Culture(language));
        var fetched=TimeZoneInfo.ConvertTime(data.FetchedAtUtc,zone).ToString("g",UiText.Culture(language));
        var ageLabel=freshnessLabel=Label(ageText,11,177);
        ageLabel.ToolTip=T("Vrijeme podataka: ","Weather time: ")+weatherTime+"\n"+
            T("Dohvaćeno: ","Fetched: ")+fetched+" · "+data.TimeZoneId;
        Put(ageLabel,30,265);
        var source=FlatButton("Open-Meteo · CC BY 4.0 ↗","Open-Meteo.com",(_,_)=>OpenProvider());
        source.Width=160;source.Height=20;source.FontSize=10;Put(source,206,261);
        ToolTip=(error==null?"":error+"\n")+T("Postotci: vjerojatnost oborina. Lokalno vrijeme odabranog grada. Povucite zaglavlje za pomicanje.","Percentages: precipitation probability. Times are local to the selected city. Drag the header to move.");
        renderedSnapshot=data;renderedState=state;
    }
    internal void ShowLoadingLocation(string city,bool isLoading)
    {
        if (loadingState==(city,isLoading)) return;
        loadingState=(city,isLoading);
        snapshot=null;
        renderedSnapshot=null;
        hourOffset=0;
        content.Children.Clear();
        Put(new Image {Source=WeatherArt.Background(-1,true,true,theme.Id),Width=SceneWidth,Height=SceneHeight},0,0);
        AddHeader(city);
        Put(Label(isLoading?T("Dohvaćanje prognoze…","Loading forecast…"):
            T("Prognoza nije dostupna","Forecast unavailable"),14,ContentWidth),30,78);
    }

    private void AddHeader(string city)
    {
        locationPicker=null;
        if (selectLocation is not null && preferences is { SavedLocations.Count: >0 })
        {
            var picker=ForecastLocationStyle.Create(theme);
            var current=new WeatherLocation(city,preferences.Latitude,preferences.Longitude);
            var locations=new[]{current}.Concat(preferences.SavedLocations.Where(location=>
                !SavedLocations.Same(location,current.Latitude,current.Longitude))).ToArray();
            picker.ItemsSource=locations;
            picker.SelectedIndex=0;
            System.Windows.Automation.AutomationProperties.SetName(picker,T("Lokacija prognoze","Forecast location"));
            picker.SelectionChanged+=(_,_) =>
            {
                if (picker.SelectedItem is WeatherLocation location && picker.SelectedIndex>0)
                    Dispatcher.BeginInvoke(() => { if (!closing) selectLocation(location); });
            };
            picker.DropDownClosed+=(_,_) =>
            {
                if (pendingRender) Dispatcher.BeginInvoke(() =>
                {
                    if (ReferenceEquals(locationPicker,picker) && !picker.IsDropDownOpen && pendingRender)
                    {
                        pendingRender=false;
                        Render();
                    }
                });
            };
            locationPicker=picker;
            Put(picker,30,25);
        }
        else Put(Label(city,19,213,true),30,25);

        var pin=FlatButton(keepOpen?T("Prikvačeno","Pinned"):T("Zadrži otvoreno","Keep open"),
            T("Zadrži prognozu otvorenom","Keep forecast open"),(_,_)=>{});
        pin.Width=109;
        pin.Click+=(_,_) =>
        {
            keepOpen=!keepOpen;
            pin.Content=keepOpen?T("Prikvačeno","Pinned"):T("Zadrži otvoreno","Keep open");
            pin.Background=keepOpen?theme.SelectionBrush:Brushes.Transparent;
        };
        if (keepOpen) pin.Background=theme.SelectionBrush;
        Put(pin,249,24);
        var close=FlatButton("×",T("Zatvori prognozu (Esc)","Close forecast (Esc)"),(_,_)=>RequestClose());
        close.Width=28;close.FontSize=22;Put(close,362,24);
    }

    private TextBlock WeatherSymbol(int code,bool isDay,double width)
    {
        var label=Label(Symbol(code,isDay),17,width);
        var description=ConditionCatalog.Description(code,isDay,UiText.Resolve(language));
        label.ToolTip=description;
        System.Windows.Automation.AutomationProperties.SetName(label,description);
        return label;
    }

    private void OpenProvider()
    {
        try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://open-meteo.com/"){UseShellExecute=true});}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {AppSettings.Log("Cannot open provider: "+ex.Message);}
    }
    private StackPanel Metric(string title,string value)
    {
        var stack=new StackPanel();stack.Children.Add(Label(title,11,120));stack.Children.Add(Label(value,15,120,true));return stack;
    }
    private Button FlatButton(string text,string name,RoutedEventHandler action,bool selected=false)
    {
        var button=UiChrome.FlatButton(text,name,action);
        button.FontFamily=new FontFamily("Segoe UI");button.FontSize=12;button.Foreground=theme.ForegroundBrush;
        button.Background=selected?theme.SelectionBrush:Brushes.Transparent;
        button.BorderBrush=selected?theme.AccentBrush:Brushes.Transparent;
        button.BorderThickness=new Thickness(0,0,0,selected?1:0);
        button.Padding=new Thickness(0);button.Height=28;button.Cursor=Cursors.Hand;
        return button;
    }    private static string Symbol(int code,bool day)=>code switch {0=>day?"☀":"☾",1 or 2 or 3=>"☁",45 or 48=>"≋",>=71 and <=77 or 85 or 86=>"❄",95 or 96 or 99=>"ϟ",>=51 and <=67 or >=80 and <=82=>"☂",_=>"—"};
    private void Put(FrameworkElement item,double x,double y){Canvas.SetLeft(item,x);Canvas.SetTop(item,y);content.Children.Add(item);}
    private TextBlock Label(string value,double size,double width,bool bold=false)=>new(){Text=value,Width=width,FontSize=size,
        Foreground=theme.ForegroundBrush,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis,
        Effect=theme.TextShadow?FrozenStyles.ForecastShadow:null};
    private string T(string hr,string en)=>UiText.T(language,hr,en);
    private string Temp(double c)=>TemperatureFormatter.Format(c, unit=="F" ? TemperatureUnit.Fahrenheit : TemperatureUnit.Celsius,
        provider: UiText.Culture(language));
    private string Wind(double kmh)=>(windUnit=="m/s"?kmh/3.6:windUnit=="mph"?kmh/1.609344:kmh).ToString("0",UiText.Culture(language))+" "+windUnit;
}
