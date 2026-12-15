# WeatherWidget.App controller tests

Run on Windows from the repository root:

```powershell
& .\tools\dotnet\dotnet.exe run --project .\tests\WeatherWidget.App.Tests\WeatherWidget.App.Tests.csproj -c Release
```

The harness uses an STA WPF dispatcher and only local HTTP fixtures. Each controller receives a unique temporary cache path and a no-op test logger, so these tests do not read or write the user's WeatherWidget cache or log.

## Interactive desktop checks

On an interactive Windows desktop, run the following from the repository root.

    .\tools\dotnet\dotnet.exe run --project tests/WeatherWidget.App.Tests -c Release -- --desktop-checks

This temporarily shows a widget, a tray icon and a forecast window. It tests ownership against the running shell, hides and restores its own window, and checks topmost transitions. The outage test substitutes a missing shell and advances a test clock. It does not restart Explorer or change monitor settings.
