using System.Windows.Threading;

namespace WeatherWidget;

internal interface IRefreshScheduler : IDisposable
{
    void Schedule(TimeSpan delay, Func<Task> refresh);
    void Post(Func<Task> refresh);
}

internal sealed class DispatcherRefreshScheduler : IRefreshScheduler
{
    private readonly DispatcherTimer timer;
    private readonly Dispatcher dispatcher;
    private readonly Action<string> log;
    private Func<Task>? pending;

    internal DispatcherRefreshScheduler(Dispatcher dispatcher, Action<string>? logger = null)
    {
        this.dispatcher = dispatcher;
        log = logger ?? AppSettings.Log;
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
        timer.Tick += Tick;
    }

    public void Schedule(TimeSpan delay, Func<Task> refresh)
    {
        timer.Stop();
        pending = refresh;
        timer.Interval = delay;
        timer.Start();
    }

    private async void Tick(object? sender, EventArgs args)
    {
        timer.Stop();
        var refresh = pending;
        pending = null;
        if (refresh != null)
            await RunAsync(refresh);
    }

    public void Post(Func<Task> refresh) => dispatcher.BeginInvoke(() => RunAsync(refresh));

    private async Task RunAsync(Func<Task> refresh)
    {
        try
        {
            await refresh();
        }
        catch (Exception ex)
        {
            log("Scheduled weather refresh failed: " + ex);
        }
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= Tick;
        pending = null;
    }
}
