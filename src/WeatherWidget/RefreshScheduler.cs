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
    private Func<Task>? pending;

    internal DispatcherRefreshScheduler(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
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
        if (refresh != null) await refresh();
    }

    public void Post(Func<Task> refresh) => dispatcher.BeginInvoke(async () => await refresh());

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= Tick;
        pending = null;
    }
}
