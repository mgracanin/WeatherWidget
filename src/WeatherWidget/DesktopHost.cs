using System.Windows.Threading;

namespace WeatherWidget;

// The HWND is owned by WPF. Only this instance changes its desktop owner and Z order.
internal sealed class DesktopHost : IDisposable
{
    private readonly nint handle;
    private readonly AppSettings settings;
    private readonly bool inspection;
    private readonly Func<nint> findShell;
    private readonly Action<string> log;
    private readonly TimeProvider clock;
    private readonly DispatcherTimer lift = new() { Interval = TimeSpan.FromSeconds(5) };
    private nint desktopHost;
    private uint hostProcess;
    private long failedAt;
    private int retrySeconds;
    private bool disposed;
    internal string Status { get; private set; } = "Starting desktop host";

    internal DesktopHost(
        nint handle,
        AppSettings settings,
        bool inspection,
        Action<string> log,
        Func<nint>? findShell = null,
        TimeProvider? clock = null
    )
    {
        this.handle = handle;
        this.settings = settings;
        this.inspection = inspection;
        this.log = log;
        this.findShell = findShell ?? FindShell;
        this.clock = clock ?? TimeProvider.System;
        lift.Tick += EndLift;
        if (!inspection)
            Native.SetWindowLongPtr(
                handle,
                Native.ExStyle,
                (nint)(Native.GetWindowLongPtr(handle, Native.ExStyle).ToInt64() | 0x80)
            );
    }

    private static nint FindShell()
    {
        var shell = Native.GetShellWindow();
        return shell != 0 ? shell : Native.FindWindow("Progman", null);
    }

    private bool Alive => !disposed && Native.IsWindow(handle);

    private string Text(string hr, string en) => UiText.T(settings.Language, hr, en);

    internal void ShellRestarted() => retrySeconds = 0;

    internal void Check()
    {
        if (settings.AlwaysOnTop || inspection || !Alive)
            return;
        bool attached =
            desktopHost != 0
            && Native.GetWindow(handle, 4) == desktopHost
            && Native.GetWindowThreadProcessId(desktopHost, out var process) != 0
            && process == hostProcess;
        if (!attached && (retrySeconds == 0 || clock.GetElapsedTime(failedAt) >= TimeSpan.FromSeconds(retrySeconds)))
            Attach();

        // Visibility recovery must continue even when the shell is unavailable.
        if (!Native.IsWindowVisible(handle) || Native.IsIconic(handle))
        {
            Native.ShowWindow(handle, 4);
            log("Recovered hidden desktop popup.");
        }
    }

    internal void Apply()
    {
        retrySeconds = 0;
        Attach();
    }

    private void Attach()
    {
        if (!Alive || !Native.GetWindowRect(handle, out var bounds))
            return;
        lift.Stop();
        Detach();
        if (settings.AlwaysOnTop)
        {
            Native.SetWindowPos(
                handle,
                -1,
                bounds.Left,
                bounds.Top,
                0,
                0,
                Native.NoActivate | Native.NoSize | Native.Show
            );
            SetStatus(Text("Uvijek na vrhu", "Always on top"));
            return;
        }
        if (inspection)
        {
            Native.SetWindowPos(handle, 0, bounds.Left, bounds.Top, 0, 0, Native.NoSize | Native.Show);
            SetStatus("Inspection window — desktop host disabled for UI testing");
            return;
        }
        // Keep WPF's layered HWND top-level: a wallpaper child can be composed
        // underneath Explorer's wallpaper despite valid parent/visible flags.
        // Ownership uses a documented API; Progman's virtual-desktop behavior is
        // undocumented shell compatibility behavior requiring actual UI acceptance.
        var shell = findShell();
        if (shell != 0 && Native.IsWindow(shell))
        {
            Native.SetWindowLongPtr(handle, Native.Owner, shell);
            if (Native.GetWindow(handle, 4) == shell)
            {
                retrySeconds = 0;
                desktopHost = shell;
                Native.GetWindowThreadProcessId(shell, out hostProcess);
                Native.SetWindowPos(
                    handle,
                    1,
                    bounds.Left,
                    bounds.Top,
                    0,
                    0,
                    Native.NoActivate | Native.NoSize | Native.FrameChanged | Native.Show
                );
                Native.ShowWindow(handle, 4);
                SetStatus(
                    Text(
                        "Vlasnik: radna površina · provjera kompatibilnosti",
                        "Desktop-owned popup · compatibility validation"
                    )
                );
                return;
            }
            if (retrySeconds == 0)
                log("Shell ownership could not be verified.");
        }
        Native.SetWindowPos(handle, 0, bounds.Left, bounds.Top, 0, 0, Native.NoActivate | Native.NoSize | Native.Show);
        SetStatus(Text("Vidljivi rezervni prozor · otvori Status", "Visible recovery window · open Status"));
        failedAt = clock.GetTimestamp();
        retrySeconds = retrySeconds == 0 ? 3 : Math.Min(60, retrySeconds * 2);
    }

    private void SetStatus(string text)
    {
        if (Status == text)
            return;
        Status = text;
        log(text);
    }

    private void Detach()
    {
        // SetParent is only needed to recover an HWND created by the old child-host
        // implementation. New windows never acquire WS_CHILD or a foreign parent.
        var style = Native.GetWindowLongPtr(handle, Native.Style).ToInt64();
        if ((style & Native.Child) != 0)
            Native.SetParent(handle, 0);
        Native.SetWindowLongPtr(handle, Native.Style, (nint)((style & ~Native.Child) | Native.Popup));
        Native.SetWindowLongPtr(handle, Native.Owner, 0);
        Native.SetWindowPos(
            handle,
            -2,
            0,
            0,
            0,
            0,
            Native.NoActivate | Native.NoMove | Native.NoSize | Native.FrameChanged
        );
        desktopHost = 0;
    }

    internal void Reveal()
    {
        if (!Alive || settings.AlwaysOnTop || inspection)
            return;
        Native.SetWindowPos(handle, -1, 0, 0, 0, 0, Native.NoActivate | Native.NoMove | Native.NoSize | Native.Show);
        lift.Stop();
        lift.Start();
    }

    private void EndLift(object? sender, EventArgs e)
    {
        lift.Stop();
        Lower();
    }

    internal void Lower()
    {
        if (Alive && !lift.IsEnabled && !settings.AlwaysOnTop && !inspection)
            Native.SetWindowPos(handle, 1, 0, 0, 0, 0, Native.NoActivate | Native.NoMove | Native.NoSize);
    }

    public void Dispose()
    {
        disposed = true;
        lift.Stop();
        lift.Tick -= EndLift;
    }
}
