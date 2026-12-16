using WeatherWidget.Core;

namespace WeatherWidget;

internal readonly record struct PreferenceChanges(bool Host, bool City, bool Notifications);

internal sealed class SettingsCoordinator(
    AppSettings live,
    Action<bool> configureStartup,
    string? path = null,
    Action<string>? logger = null
)
{
    internal sealed class Edit
    {
        private readonly SettingsCoordinator owner;
        private AppSettings original;
        internal AppSettings Draft { get; }

        internal Edit(SettingsCoordinator owner, AppSettings settings)
        {
            this.owner = owner;
            original = settings.CreateDraft();
            Draft = settings.CreateDraft();
        }

        internal bool Apply(out PreferenceChanges changes, out string error)
        {
            if (!owner.Apply(original, Draft, out changes, out error))
                return false;
            original = Draft.CreateDraft();
            return true;
        }
    }

    internal Edit BeginEdit() => new(this, live);

    private static bool SameCity(AppSettings a, AppSettings b) =>
        a.CityName == b.CityName && a.Latitude == b.Latitude && a.Longitude == b.Longitude;

    private bool Apply(AppSettings original, AppSettings draft, out PreferenceChanges changes, out string error)
    {
        // Only these user choices can also change outside the modeless editor.
        var next = draft.CreateDraft();
        if (draft.Scale == original.Scale)
            next.Scale = live.Scale;
        if (draft.DetailScale == original.DetailScale)
            next.DetailScale = live.DetailScale;
        if (draft.Locked == original.Locked)
            next.Locked = live.Locked;
        if (SameCity(draft, original))
        {
            next.CityName = live.CityName;
            next.Latitude = live.Latitude;
            next.Longitude = live.Longitude;
        }
        var effects = new PreferenceChanges(
            next.AlwaysOnTop != live.AlwaysOnTop,
            !SameCity(next, live),
            next.WeatherNotifications != live.WeatherNotifications
        );
        changes = default;
        if (!Commit(next, out error))
            return false;
        draft.CopyUserChoices(live);
        changes = effects;
        return true;
    }

    private bool Commit(AppSettings next, out string error) =>
        SettingsChanges.Commit(live, next, configureStartup, out error, path, logger);

    internal bool SelectLocation(WeatherLocation location, out string error)
    {
        var next = live.CreateDraft();
        error = "Invalid location.";
        return SavedLocations.Select(next, location) && Commit(next, out error);
    }

    internal bool SetLocked(bool locked)
    {
        var next = live.CreateDraft();
        next.Locked = locked;
        return Commit(next, out _);
    }

    internal bool SetScale(double scale, bool detail = false)
    {
        if (!double.IsFinite(scale))
            return false;
        var next = live.CreateDraft();
        if (detail)
            next.DetailScale = Math.Clamp(scale, AppSettings.MinDetailScale, AppSettings.MaxDetailScale);
        else
            next.Scale = Math.Clamp(scale, AppSettings.MinCardScale, AppSettings.MaxCardScale);
        return Commit(next, out _);
    }

    internal bool UpdatePlacement(double left, double top)
    {
        // Keep a usable in-memory anchor even if the disk is unavailable.
        live.Left = left;
        live.Top = top;
        return live.Save(path, logger);
    }

    internal IReadOnlyList<WeatherNotice> TakeNotifications(
        WeatherSnapshot data,
        DateTimeOffset now,
        DateTimeOffset localNow
    )
    {
        var due = WeatherExtras.TakeNotifications(live, data, now, localNow);
        if (due.Count > 0)
            live.Save(path, logger);
        return due;
    }
}
