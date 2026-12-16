using System.IO;
using WeatherWidget;

internal static partial class Program
{
    private static Task SettingsRoundTrip()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.SettingsPath;
        var logs = new List<string>();
        var settings = Settings("Rijeka", 45.327, 14.442);
        settings.TemperatureUnit = "fahrenheit";
        settings.WindUnit = "mph";
        settings.Theme = "classic";
        settings.Scale = 1.75;
        settings.DetailScale = 1.35;
        settings.Language = "hr";
        settings.Locked = true;
        settings.AlwaysOnTop = true;
        settings.StartWithWindows = true;
        settings.Left = -2560;
        settings.Top = 120;

        settings.Save(path, logs.Add);
        True(File.Exists(path));
        True(!File.Exists(path + ".tmp"));
        var loaded = AppSettings.Load(path, logs.Add);
        Equal("Rijeka", loaded.CityName);
        Equal(45.327, loaded.Latitude);
        Equal(14.442, loaded.Longitude);
        Equal("fahrenheit", loaded.TemperatureUnit);
        Equal("mph", loaded.WindUnit);
        Equal("classic", loaded.Theme);
        Equal(1.75, loaded.Scale);
        Equal(1.35, loaded.DetailScale);
        Equal("hr", loaded.Language);
        True(loaded.Locked && loaded.AlwaysOnTop && loaded.StartWithWindows);
        Equal(-2560d, loaded.Left);
        Equal(120d, loaded.Top);

        settings.CityName = "Osijek";
        settings.Save(path, logs.Add);
        True(!File.Exists(path + ".tmp"));
        Equal("Osijek", AppSettings.Load(path, logs.Add).CityName);
        Equal(0, logs.Count);
        return Task.CompletedTask;
    }

    private static async Task CorruptSettingsRecover()
    {
        using var workspace = new TestWorkspace();
        workspace.EnsureDirectory();
        await File.WriteAllTextAsync(workspace.SettingsPath, "not json {");
        var logs = new List<string>();
        var settings = AppSettings.Load(workspace.SettingsPath, logs.Add);
        Equal("Zagreb", settings.CityName);
        Equal(45.81444, settings.Latitude);
        Equal(15.97798, settings.Longitude);
        Equal(1d, settings.Scale);
        Equal(1d, settings.DetailScale);
        Equal("modern", settings.Theme);
        Equal(1, logs.Count);
    }

    private static async Task SettingsNormalizeValues()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.SettingsPath;
        workspace.EnsureDirectory();
        var logs = new List<string>();
        await File.WriteAllTextAsync(
            path,
            """
            {"CityName":null,"TemperatureUnit":"kelvin","WindUnit":"feet","Theme":"dark","Scale":4,"DetailScale":2.5,"Language":"de","Left":-100001,"Top":null,"Latitude":91,"Longitude":16}
            """
        );
        var invalid = AppSettings.Load(path, logs.Add);
        Equal("Zagreb", invalid.CityName);
        Equal(45.81444, invalid.Latitude);
        Equal(15.97798, invalid.Longitude);
        Equal("celsius", invalid.TemperatureUnit);
        Equal("kmh", invalid.WindUnit);
        Equal("modern", invalid.Theme);
        Equal(1d, invalid.Scale);
        Equal(1d, invalid.DetailScale);
        Equal("system", invalid.Language);
        True(invalid.Left is null && invalid.Top is null);

        var allowedCases = new (
            string Json,
            string Temperature,
            string Wind,
            string Theme,
            double Scale,
            string Language
        )[]
        {
            (
                "\"TemperatureUnit\":\"fahrenheit\",\"WindUnit\":\"mph\",\"Theme\":\"classic\",\"Scale\":3,\"Language\":\"hr\"",
                "fahrenheit",
                "mph",
                "classic",
                3,
                "hr"
            ),
            (
                "\"TemperatureUnit\":\"F\",\"WindUnit\":\"m/s\",\"Theme\":\"modern\",\"Scale\":0.5,\"Language\":\"en\"",
                "fahrenheit",
                "ms",
                "modern",
                .5,
                "en"
            ),
            (
                "\"TemperatureUnit\":\"celsius\",\"WindUnit\":\"kmh\",\"Theme\":\"modern\",\"Scale\":1,\"Language\":\"system\"",
                "celsius",
                "kmh",
                "modern",
                1,
                "system"
            ),
        };
        foreach (var item in allowedCases)
        {
            await File.WriteAllTextAsync(path, "{" + item.Json + "}");
            var valid = AppSettings.Load(path, logs.Add);
            Equal(item.Temperature, valid.TemperatureUnit);
            Equal(item.Wind, valid.WindUnit);
            Equal(item.Theme, valid.Theme);
            Equal(item.Scale, valid.Scale);
            Equal(item.Language, valid.Language);
        }
        Equal(0, logs.Count);
        await File.WriteAllTextAsync(path, "{\"DetailScale\":0.8}");
        Equal(.8, AppSettings.Load(path, logs.Add).DetailScale);
        await File.WriteAllTextAsync(path, "{\"DetailScale\":2}");
        Equal(2d, AppSettings.Load(path, logs.Add).DetailScale);
    }
}
