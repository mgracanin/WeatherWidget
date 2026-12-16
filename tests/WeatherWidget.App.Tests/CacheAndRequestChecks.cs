using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using WeatherWidget;
using WeatherWidget.Core;

internal static partial class Program
{
    private static async Task CacheClock()
    {
        using var workspace = new TestWorkspace();
        var logs = new List<string>();
        var cache = new WeatherCache(workspace.CachePath, logs.Add);
        var data = await BuildFixtureSnapshot();
        var now = data.FetchedAtUtc;
        cache.Save(data);
        True(cache.Load(data.Location, now.AddMinutes(-5)) != null);
        True(cache.Load(data.Location, now.AddMinutes(-6)) == null);
        Directory.CreateDirectory(workspace.CachePath + ".tmp");
        cache.Save(data with { FetchedAtUtc = now.AddMinutes(1) });
        Equal(now, cache.Load(data.Location, now)!.FetchedAtUtc);
        True(logs.Any(x => x.Contains("Cache save failed")));
    }

    private static async Task CacheCoordinateMatch()
    {
        var snapshot = await BuildFixtureSnapshot();
        using var workspace = new TestWorkspace();
        await workspace.WriteCache(JsonSerializer.Serialize(snapshot));

        using (var matching = NewController(workspace.CachePath, Settings(), new FixtureHandler(_ => Ok("{}"))))
        {
            Equal(snapshot.Location.Latitude, matching.Controller.Snapshot!.Location.Latitude);
            True(matching.Controller.Offline);
        }

        using var mismatched = NewController(
            workspace.CachePath,
            Settings("Split", 43.508, 16.44),
            new FixtureHandler(_ => Ok("{}"))
        );
        True(mismatched.Controller.Snapshot is null);
        True(!mismatched.Controller.Offline);
    }

    private static async Task InvalidCachesAreIgnored()
    {
        var snapshot = await BuildFixtureSnapshot();
        var valid = JsonSerializer.Serialize(snapshot);
        var invalidCases = new List<string> { "{ broken json" };

        var nullCurrent = JsonNode.Parse(valid)!.AsObject();
        nullCurrent["Current"] = null;
        invalidCases.Add(nullCurrent.ToJsonString());

        var nullHourlyEntry = JsonNode.Parse(valid)!.AsObject();
        nullHourlyEntry["Hourly"]!.AsArray().Insert(0, null);
        invalidCases.Add(nullHourlyEntry.ToJsonString());

        var missingTimestamp = JsonNode.Parse(valid)!.AsObject();
        missingTimestamp["FetchedAtUtc"] = DateTimeOffset.MinValue;
        invalidCases.Add(missingTimestamp.ToJsonString());

        var invalidSourceTime = JsonNode.Parse(valid)!.AsObject();
        invalidSourceTime["Current"]!["TimeUtc"] = DateTimeOffset.MinValue;
        invalidCases.Add(invalidSourceTime.ToJsonString());

        foreach (var invalid in invalidCases)
        {
            using var workspace = new TestWorkspace();
            await workspace.WriteCache(invalid);
            using var harness = NewController(workspace.CachePath, Settings(), new FixtureHandler(_ => Ok("{}")));
            True(harness.Controller.Snapshot is null);
            True(!harness.Controller.Offline);
        }
    }

    private static async Task FailurePreservesSnapshot()
    {
        var snapshot = await BuildFixtureSnapshot();
        using var workspace = new TestWorkspace();
        await workspace.WriteCache(JsonSerializer.Serialize(snapshot));
        using var harness = NewController(
            workspace.CachePath,
            Settings(),
            new FixtureHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("temporary outage"),
            })
        );
        var previous = harness.Controller.Snapshot;

        await harness.Controller.RefreshAsync();

        Same(previous, harness.Controller.Snapshot);
        True(harness.Controller.Offline);
        True(!string.IsNullOrWhiteSpace(harness.Controller.Error));
        True(!harness.Controller.IsLoading);
    }

    private static async Task CityChangeSupersedesRequest()
    {
        using var workspace = new TestWorkspace();
        var handler = new SupersedingHandler(fixture);
        using var harness = NewController(workspace.CachePath, Settings(), handler);
        var obsoleteRequest = harness.Controller.RefreshAsync();
        await handler.FirstRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        harness.UpdateSettings("Split", 43.508, 16.44);
        var selectedCityRequest = harness.Controller.RefreshAsync(changedCity: true);
        await selectedCityRequest.WaitAsync(TimeSpan.FromSeconds(5));
        await obsoleteRequest.WaitAsync(TimeSpan.FromSeconds(5));

        Equal("Split", harness.Controller.Snapshot!.Location.Name);
        Equal(43.508, harness.Controller.Snapshot.Location.Latitude);
        True(!harness.Controller.Offline);
        Equal(2, handler.CallCount);
    }

    private static async Task MalformedResponseIsNonfatal()
    {
        using var workspace = new TestWorkspace();
        var calls = 0;
        var handler = new FixtureHandler(_ =>
            Interlocked.Increment(ref calls) == 1
                ? Ok("{\"timezone\":\"Europe/Zagreb\",\"current\":null}")
                : Ok(fixture)
        );
        using var harness = NewController(workspace.CachePath, Settings(), handler);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Offline);
        True(harness.Controller.Snapshot is null);
        True(!string.IsNullOrWhiteSpace(harness.Controller.Error));
        True(!harness.Controller.IsLoading);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Snapshot is not null);
        True(!harness.Controller.Offline);
        True(harness.Controller.Error is null);
    }

    private static async Task IoFailureIsNonfatal()
    {
        using var workspace = new TestWorkspace();
        var calls = 0;
        var handler = new FixtureHandler(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new IOException("fixture read failed");
            return Ok(fixture);
        });
        using var harness = NewController(workspace.CachePath, Settings(), handler);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Offline);
        True(harness.Controller.Snapshot is null);
        True(!string.IsNullOrWhiteSpace(harness.Controller.Error));
        True(!harness.Controller.IsLoading);

        await harness.Controller.RefreshAsync();
        True(harness.Controller.Snapshot is not null);
        True(!harness.Controller.Offline);
    }

    private static async Task DisposalCancelsRequest()
    {
        using var workspace = new TestWorkspace();
        var handler = new BlockingHandler();
        var harness = NewController(workspace.CachePath, Settings(), handler);
        var pending = harness.Controller.RefreshAsync();
        await handler.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        harness.Controller.Dispose();
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        True(handler.CancellationObserved.Task.IsCompleted);
        harness.DisposeHttp();
    }
}
