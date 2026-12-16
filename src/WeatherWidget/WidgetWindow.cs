using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace WeatherWidget;

public sealed partial class WidgetWindow : Window
{
    private readonly App app;
    private static readonly uint TaskbarCreatedMessage = Native.RegisterWindowMessage("TaskbarCreated");
    private nint handle;
    private DesktopHost? host;
    private readonly System.Windows.Threading.DispatcherTimer placementRecovery = new()
    {
        Interval = TimeSpan.FromSeconds(2),
    };
    private bool restoringPlacement;
    private TextBlock status = new();
    private Native.Point? dragOrigin;
    private Native.Rect dragBounds;
    private bool moved;
    public string DesktopStatus => host?.Status ?? "Starting desktop host";
    public bool IsNativeWindowAlive => handle != 0 && Native.IsWindow(handle);
    public event EventHandler? CardClicked;

    public WidgetWindow(App app)
        : this(app, AppSettings.Log) { }

    internal WidgetWindow(App app, Action<string> log)
    {
        this.app = app;
        Title = "WeatherWidget";
        Width = 220;
        Height = 110;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = app.InspectionMode;
        ShowActivated = app.InspectionMode;
        Background = Brushes.Transparent;
        AllowsTransparency = true;
        InitializeCard();
        ContextMenu = CreateContextMenu();
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            host = new DesktopHost(handle, app.Settings, app.InspectionMode, log);
            HwndSource.FromHwnd(handle)?.AddHook(WindowMessage);
        };
        Loaded += (_, _) =>
        {
            RestorePosition();
            ApplyDesktopMode();
        };
        placementRecovery.Tick += (_, _) =>
        {
            placementRecovery.Stop();
            CheckDesktopHost();
            if (dragOrigin is null && !resizingCard)
                RecoverOnScreen();
        };
        Closed += (_, _) =>
        {
            placementRecovery.Stop();
            host?.Dispose();
            handle = 0;
        };
        Deactivated += (_, _) => host?.Lower();
        PreviewMouseLeftButtonDown += BeginDrag;
        PreviewMouseMove += Drag;
        PreviewMouseLeftButtonUp += EndDrag;
        LostMouseCapture += (_, _) =>
        {
            if (dragOrigin != null)
            {
                dragOrigin = null;
                if (moved)
                    SchedulePlacementRecovery();
            }
        };
    }

    public ContextMenu CreateContextMenu() => app.BuildWidgetMenu();

    private nint WindowMessage(nint hwnd, int message, nint wp, nint lp, ref bool handled)
    {
        const int displayChange = 0x007E,
            dpiChanged = 0x02E0,
            settingChange = 0x001A;
        const int setWorkArea = 0x002F,
            windowPosChanged = 0x0047;
        bool shellRestart = TaskbarCreatedMessage != 0 && message == TaskbarCreatedMessage;
        if (shellRestart)
            host?.ShellRestarted();
        if (shellRestart || message is displayChange or dpiChanged || (message == settingChange && wp == setWorkArea))
            SchedulePlacementRecovery();
        else if (message == windowPosChanged && app.Settings.Locked && !restoringPlacement && !IsAtPreferredPosition())
            SchedulePlacementRecovery();
        return 0;
    }

    private bool IsAtPreferredPosition()
    {
        if (!Native.GetWindowRect(handle, out var rect))
            return true;
        var desired = DesiredPosition(app.Settings, rect.Left, rect.Top);
        var work = Forms
            .Screen.FromRectangle(new System.Drawing.Rectangle(desired.X, desired.Y, rect.Width, rect.Height))
            .WorkingArea;
        var fitted = FitPosition(desired, rect.Width, rect.Height, work);
        return rect.Left == fitted.X && rect.Top == fitted.Y;
    }

    internal void SchedulePlacementRecovery()
    {
        if (!IsNativeWindowAlive)
            return;
        placementRecovery.Stop();
        placementRecovery.Start();
    }

    public void CheckDesktopHost() => host?.Check();

    public void ApplyDesktopMode() => host?.Apply();

    private void RestorePosition()
    {
        var work = Forms.Screen.PrimaryScreen!.WorkingArea;
        var left = app.Settings.Left ?? work.Right - 260;
        var top = app.Settings.Top ?? work.Top + 48;
        if (app.Settings.Left is null || app.Settings.Top is null)
            app.Preferences.UpdatePlacement(left, top);
        MoveScreen((int)left, (int)top);
        RecoverOnScreen();
    }

    public void RecoverOnScreen()
    {
        if (!IsNativeWindowAlive)
            return;
        if (!Native.GetWindowRect(handle, out var rect))
            return;
        var desired = DesiredPosition(app.Settings, rect.Left, rect.Top);
        var target = new System.Drawing.Rectangle(desired.X, desired.Y, rect.Width, rect.Height);
        var screen = Forms.Screen.FromRectangle(target).WorkingArea;
        var position = FitPosition(desired, rect.Width, rect.Height, screen);
        restoringPlacement = true;
        try
        {
            if (rect.Left != position.X || rect.Top != position.Y)
                MoveScreen(position.X, position.Y);
            Native.ShowWindow(handle, 4);
        }
        finally
        {
            restoringPlacement = false;
        }
        // A missing monitor may only be temporary. Never replace the user's anchor
        // with a fallback position chosen while displays are reconnecting.
    }

    internal static System.Drawing.Point DesiredPosition(AppSettings settings, int currentX, int currentY) =>
        new((int)(settings.Left ?? currentX), (int)(settings.Top ?? currentY));

    internal static System.Drawing.Point FitPosition(
        System.Drawing.Point desired,
        int width,
        int height,
        System.Drawing.Rectangle work
    ) =>
        new(
            Math.Clamp(desired.X, work.Left, Math.Max(work.Left, work.Right - width)),
            Math.Clamp(desired.Y, work.Top, Math.Max(work.Top, work.Bottom - height))
        );

    public void RevealOnScreen()
    {
        RecoverOnScreen();
        host?.Reveal();
    }

    private void MoveScreen(int x, int y)
    {
        var point = new Native.Point(x, y);
        var parent = Native.GetParent(handle);
        if (parent != 0 && (Native.GetWindowLongPtr(handle, Native.Style).ToInt64() & Native.Child) != 0)
            Native.ScreenToClient(parent, ref point);
        Native.SetWindowPos(handle, 0, point.X, point.Y, 0, 0, Native.NoActivate | Native.NoSize | 0x4);
    }

    public void SavePosition()
    {
        if (app.Settings.Locked || !IsNativeWindowAlive || !Native.GetWindowRect(handle, out var rect))
            return;
        app.Preferences.UpdatePlacement(rect.Left, rect.Top);
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        if (UiChrome.IsInteractiveSource(e.OriginalSource as DependencyObject))
            return;
        Native.GetCursorPos(out var point);
        dragOrigin = point;
        Native.GetWindowRect(handle, out dragBounds);
        moved = false;
        CaptureMouse();
        e.Handled = true;
    }

    private void Drag(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (dragOrigin is not { } origin || e.LeftButton != MouseButtonState.Pressed)
            return;
        Native.GetCursorPos(out var point);
        if (Math.Abs(point.X - origin.X) + Math.Abs(point.Y - origin.Y) > 5)
            moved = true;
        if (moved && !app.Settings.Locked)
            MoveScreen(dragBounds.Left + point.X - origin.X, dragBounds.Top + point.Y - origin.Y);
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (dragOrigin is null)
            return;
        dragOrigin = null;
        ReleaseMouseCapture();
        if (moved && !app.Settings.Locked)
        {
            if (app.Settings.SnapToEdges && !app.Settings.Locked && Native.GetWindowRect(handle, out var bounds))
            {
                var area = Forms
                    .Screen.FromRectangle(
                        new System.Drawing.Rectangle(bounds.Left, bounds.Top, bounds.Width, bounds.Height)
                    )
                    .WorkingArea;
                int distance = (int)Math.Round(12 * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
                var snapped = EdgeSnap.Position(
                    bounds.Left,
                    bounds.Top,
                    bounds.Width,
                    bounds.Height,
                    area.Left,
                    area.Top,
                    area.Right,
                    area.Bottom,
                    distance
                );
                MoveScreen(snapped.X, snapped.Y);
            }
            SavePosition();
            RecoverOnScreen();
        }
        else if (!moved)
            CardClicked?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }
}
