using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Threading;
using WeatherWidget;
using WeatherWidget.Core;

internal static partial class Program
{
    private sealed class ManualScheduler : IRefreshScheduler
    {
        public TimeSpan Delay { get; private set; }
        public Func<Task>? Pending { get; private set; }
        public Func<Task>? Posted { get; private set; }

        public void Schedule(TimeSpan delay, Func<Task> refresh)
        {
            Delay = delay;
            Pending = refresh;
        }

        public void Post(Func<Task> refresh) => Posted = refresh;

        public void Dispose() => Pending = null;
    }

    private static async Task DispatcherScheduling()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var scheduler = new DispatcherRefreshScheduler(dispatcher);
        var posted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.Run(() =>
            scheduler.Post(() =>
            {
                posted.TrySetResult(dispatcher.CheckAccess());
                return Task.CompletedTask;
            })
        );
        True(await posted.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        var fired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler.Schedule(TimeSpan.Zero, () =>
        {
            fired.TrySetResult(false);
            return Task.CompletedTask;
        });
        scheduler.Schedule(TimeSpan.FromMilliseconds(10), () =>
        {
            fired.TrySetResult(dispatcher.CheckAccess());
            return Task.CompletedTask;
        });
        True(await fired.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private sealed class TimeoutClock : TimeProvider
    {
        public TimeSpan Delay { get; private set; }
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;

        public Action? Fire { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delay = dueTime;
            Fire = () => callback(state);
            return new System.Threading.Timer(callback, state, Timeout.Infinite, Timeout.Infinite);
        }
    }

    private static async Task SchedulerFaults()
    {
        var logged = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new DispatcherRefreshScheduler(Dispatcher.CurrentDispatcher, text =>
            logged.TrySetResult(text)
        );
        scheduler.Post(() => throw new InvalidOperationException("posted fault"));
        True((await logged.Task.WaitAsync(TimeSpan.FromSeconds(5))).Contains("posted fault"));

        logged = new(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler.Schedule(TimeSpan.Zero, async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("timer fault");
        });
        True((await logged.Task.WaitAsync(TimeSpan.FromSeconds(5))).Contains("timer fault"));
    }

    private static async Task SubscriberFaults()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var logs = new List<string>();
        int requests = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
                ++requests == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Ok(fixture)
            )
        );
        using var client = new WeatherClient(http);
        var clock = new TimeoutClock();
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            logs.Add,
            clock
        );
        int notifications = 0;
        controller.Changed += () => throw new InvalidOperationException("test subscriber");
        controller.Changed += () => notifications++;

        await controller.RefreshAsync();
        True(!controller.IsLoading && controller.Offline);
        Equal(TimeSpan.FromMinutes(1), scheduler.Delay);
        clock.Now += scheduler.Delay;
        await scheduler.Pending!();
        True(!controller.IsLoading && !controller.Offline && controller.Snapshot != null);
        Equal(2, requests);
        Equal(4, notifications);
        Equal(4, logs.Count(message => message.Contains("test subscriber")));
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
    }

    private static async Task RefreshTimeout()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var clock = new TimeoutClock();
        var handler = new BlockingHandler();
        using var http = new HttpClient(handler);
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            _ => { },
            clock
        );
        var pending = controller.RefreshAsync();
        await handler.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Equal(TimeSpan.FromSeconds(25), clock.Delay);
        clock.Fire!();
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        True(handler.CancellationObserved.Task.IsCompleted && controller.Offline && !controller.IsLoading);
        True(controller.Error?.Contains("timed out") == true);
        Equal(TimeSpan.FromMinutes(1), scheduler.Delay);
    }

    private static async Task RefreshSchedule()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var clock = new TimeoutClock();
        int calls = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
                ++calls <= 6 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Ok(fixture)
            )
        );
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            _ => { },
            clock
        );
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
        foreach (var seconds in new[] { 60, 120, 240, 480, 900, 900 })
        {
            await scheduler.Pending!();
            True(controller.Offline && !controller.IsLoading);
            Equal(TimeSpan.FromSeconds(seconds), scheduler.Delay);
            clock.Now += scheduler.Delay;
        }
        controller.ScheduleRefresh();
        await scheduler.Posted!();
        True(!controller.Offline && controller.Snapshot != null && File.Exists(workspace.CachePath));
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
        controller.ScheduleRefresh();
        controller.Dispose();
        True(scheduler.Pending == null);
        await scheduler.Posted!();
        Equal(7, calls);
    }

    private static async Task WakeRecovery()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        int calls = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
                ++calls switch
                {
                    2 => throw new OperationCanceledException(),
                    9 => Ok(fixture),
                    _ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "DNS unavailable"),
                }
            )
        );
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(Settings(), scheduler, client, workspace.CachePath, _ => { });
        controller.ScheduleRefresh(resumed: true);
        await scheduler.Posted!();
        foreach (int seconds in new[] { 10, 30, 60, 120, 240, 480, 900, 900 })
        {
            True(controller.Offline && !controller.IsLoading);
            Equal(TimeSpan.FromSeconds(seconds), scheduler.Delay);
            await scheduler.Pending!();
        }
        True(!controller.Offline && controller.Snapshot != null && File.Exists(workspace.CachePath));
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
        await scheduler.Pending!();
        Equal(TimeSpan.FromSeconds(60), scheduler.Delay);
    }

    private static async Task ProviderBackoff()
    {
        using var workspace = new TestWorkspace();
        var scheduler = new ManualScheduler();
        var clock = new TimeoutClock { Now = DateTimeOffset.FromUnixTimeSeconds(1800000000) };
        int calls = 0;
        using var http = new HttpClient(
            new FixtureHandler(_ =>
            {
                if (++calls == 1)
                    throw new HttpRequestException("DNS unavailable");
                if (calls == 5)
                    return Ok(fixture);
                var response = new HttpResponseMessage(
                    calls == 3 ? HttpStatusCode.TooManyRequests : HttpStatusCode.ServiceUnavailable
                );
                if (calls == 3)
                    response.Headers.RetryAfter = new(TimeSpan.FromMinutes(20));
                if (calls == 4)
                    response.Headers.RetryAfter = new(clock.Now.AddMinutes(25));
                return response;
            })
        );
        using var client = new WeatherClient(http);
        using var controller = new WeatherController(
            Settings(),
            scheduler,
            client,
            workspace.CachePath,
            _ => { },
            clock
        );
        controller.ScheduleRefresh(resumed: true);
        await scheduler.Posted!();
        clock.Now += scheduler.Delay;
        await scheduler.Pending!();
        foreach (int seconds in new[] { 120, 1200, 1500 })
        {
            Equal(TimeSpan.FromSeconds(seconds), scheduler.Delay);
            int before = calls;
            clock.Now += scheduler.Delay - TimeSpan.FromSeconds(1);
            controller.ScheduleRefresh(resumed: true);
            await scheduler.Posted!();
            controller.ScheduleRefresh();
            await scheduler.Posted!();
            await controller.RefreshAsync();
            Equal(before, calls);
            clock.Now += TimeSpan.FromSeconds(1);
            await scheduler.Pending!();
        }
        Equal(5, calls);
        True(!controller.Offline && controller.Snapshot != null);
        Equal(TimeSpan.FromMinutes(15), scheduler.Delay);
    }
}
