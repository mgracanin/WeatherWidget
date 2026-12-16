using System.Text.Json;
using WeatherWidget.Core;

namespace WeatherWidget;

internal sealed class WeatherCache(string path, Action<string> log)
{
    internal WeatherSnapshot? Load(WeatherLocation location, DateTimeOffset now)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            var cached = JsonSerializer.Deserialize<WeatherSnapshot>(File.ReadAllText(path));
            if (
                cached == null
                || cached.Location == null
                || cached.Current == null
                || cached.Hourly == null
                || cached.Daily == null
                || cached.Hourly.Any(hour => hour == null)
                || cached.Daily.Any(day => day == null)
                || string.IsNullOrWhiteSpace(cached.TimeZoneId)
                || !WeatherFreshnessPolicy.Evaluate(cached, now).TimestampsValid
                || !double.IsFinite(cached.Location.Latitude)
                || cached.Location.Latitude is < -90 or > 90
                || !double.IsFinite(cached.Location.Longitude)
                || cached.Location.Longitude is < -180 or > 180
                || Math.Abs(cached.Location.Latitude - location.Latitude) > .00001
                || Math.Abs(cached.Location.Longitude - location.Longitude) > .00001
            )
                return null;
            _ = TimeZoneInfo.FindSystemTimeZoneById(cached.TimeZoneId);
            return cached;
        }
        catch (Exception ex)
            when (ex
                    is IOException
                        or JsonException
                        or UnauthorizedAccessException
                        or TimeZoneNotFoundException
                        or InvalidTimeZoneException
                        or ArgumentException
            )
        {
            log("Cache ignored: " + ex.Message);
            return null;
        }
    }

    internal void Save(WeatherSnapshot snapshot)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(snapshot));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log("Cache save failed: " + ex.Message);
        }
    }
}
