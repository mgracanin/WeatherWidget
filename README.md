<p align="center">
  <img src="docs/images/weatherwidget-banner.png" width="100%" alt="WeatherWidget for Windows 11. A compact Zagreb weather card and its five-day forecast, shown with sample data against an illustrated sunset.">
</p>

<p align="center">
  <strong>Current weather on your Windows 11 desktop. Click the card for the next 12 hours or five days.</strong>
</p>

<p align="center">
  <a href="https://github.com/mgracanin/WeatherWidget/releases/download/v0.8.3/WeatherWidget-win-x64.zip"><strong>Download v0.8.3 for Windows x64 ↓</strong></a>
  &nbsp; · &nbsp; <a href="https://github.com/mgracanin/WeatherWidget/releases/tag/v0.8.3">Release notes</a>
  &nbsp; · &nbsp; <a href="https://github.com/mgracanin/WeatherWidget/releases/download/v0.8.3/SHA256SUMS.txt">SHA-256</a>
  &nbsp; · &nbsp; <a href="#themes">Theme gallery</a>
  &nbsp; · &nbsp; <a href="#build-from-source">Build from source</a>
</p>

<p align="center"><sub>The banner uses sample weather. <a href="docs/images/weatherwidget-desktop-zagreb.png">See the actual Windows desktop screenshot</a>.</sub></p>

## What’s new in v0.8.3

- **Faster recovery after sleep.** If the network is still starting up, the widget [retries automatically](#refresh-and-offline-behavior).
- **Forecast updates keep your place.** Routine updates reuse the card and forecast controls and preserve your position in the hourly view.
- **Settings keep recent changes.** If you resize the widget or switch cities while Settings is open, applying unrelated edits preserves those changes.

## Get started

1. **Extract the ZIP.** Run `WeatherWidget.exe` with the `Assets` folder beside it. The portable download includes the .NET runtime.
2. **Choose a city.** Right-click the card or tray icon and open **Settings… → Location & units**. Search for a city, select it and click **Apply**.
3. **Click the card.** Scroll through the hours or switch to **5-day forecast**. Choose **Keep open** to leave the forecast visible while you work.

To update, exit the widget from its tray menu, extract the new ZIP into a fresh folder and run the new executable. Your [settings and imported artwork](#data-and-privacy) live in your Windows profile.

## Themes

Choose a theme in **Settings → Appearance**. All seven have artwork for the compact card and the forecast. Modern appears twice below to show how the scene changes with the weather and time of day. The previews use sample data.

| Modern | Classic | Aurora | Paper |
| :---: | :---: | :---: | :---: |
| ![Modern with rain in Zagreb](docs/images/modern-rain.png) | ![Classic with sunshine in Split](docs/images/classic-sun.png) | ![Aurora with rain in Zagreb](docs/images/aurora-rain.png) | ![Paper with sunshine in Split](docs/images/paper-sun.png) |
| **Sunset** | **Nordic** | **Forest** | **Modern at night** |
| ![Sunset on a cloudy night in Rijeka](docs/images/sunset-night.png) | ![Nordic with snow in Oslo](docs/images/nordic-snow.png) | ![Forest with a rising temperature in Zagreb](docs/images/forest-trend.png) | ![Modern on a cloudy night in Rijeka](docs/images/modern-night.png) |

Prefer the old Windows 7 gadget? [Import your own artwork](#using-windows-7-gadget-images) for the two optional Legacy themes.

## Everyday use

- **On the desktop**, the card starts at 130 × 67. Choose **Minimal** or switch to **Today** for the daily high and low. The arrow shows the temperature trend.
- **In the forecast**, check the feels-like temperature, humidity, wind and chance of precipitation. Save up to ten cities and switch between them in the forecast header.
- **For reminders**, turn on rain, frost-risk or strong-wind alerts and set quiet hours. Reminders are off by default.

<details>
<summary><strong>See the compact card and hourly forecast on Windows 11</strong></summary>

![Desktop screenshot of the Zagreb card and expanded hourly forecast](docs/images/weatherwidget-desktop-zagreb.png)

</details>

### Refresh and offline behavior

Weather normally refreshes every 15 minutes. Right-click the card and choose **Refresh** to request an update. If the service is unreachable, the widget can show cached conditions. After six hours it displays a dash in place of the old temperature.

After Windows wakes, the widget tries immediately. If the network is still unavailable, it retries after 10, 30 and 60 seconds, then waits progressively longer. If Open-Meteo reports overload or rate limiting, the widget backs off and honors the provider’s requested wait, including for manual refreshes.

## Moving and resizing

| Action | Result |
| --- | --- |
| Drag the card | Move it. The widget remembers its position. |
| Drag a lower-right corner | Resize either window proportionally. |
| Ctrl + mouse wheel over the card | Resize the card. |
| Drag the forecast header | Move the forecast. |
| Escape or × | Close the forecast. Clicking outside also closes it unless **Keep open** is on. |
| Double-click the tray icon | Bring the card back on screen. |
| Right-click → Exit | Quit the app. |

## Settings

| Section | Options |
| --- | --- |
| **Location & units** | City search, saved locations, Windows or IP location estimates, temperature and wind units, Croatian or English |
| **Appearance** | Theme previews, separate card and forecast sizes, card layout, legacy image importer |
| **Desktop** | Position lock, edge snapping, always on top, startup with Windows |
| **Notifications** | Weather reminders and quiet hours in your computer’s local time |
| **About** | Version, project and support links, weather and artwork credits |

To store a city, select it and click **Save current**, then **Apply**. Only the selected location downloads a forecast. [More about locations](docs/locations.md)

**Apply** saves changes and updates the widget. **Save and close** also closes Settings. **Cancel**, Escape or × discards changes made since the last Apply.

## Using Windows 7 gadget images

The optional **Legacy Modern** and **Legacy Classic** themes use images you supply. Microsoft’s images are not bundled. Only use artwork you have permission to use.

1. Copy the `images` folder from your Windows 7 installation. Its usual location is `C:\Program Files\Windows Sidebar\Gadgets\Weather.Gadget\images`.
2. Open **Settings → Appearance → Optional legacy artwork → Import legacy images…** and select the copied folder or its parent `Weather.Gadget` folder.
3. Choose **Legacy Modern · local images** or **Legacy Classic · local images** and click **Apply**.

The importer copies supported PNGs into your profile and leaves the originals alone. Built-in artwork fills any gaps. [Full import guide and troubleshooting](docs/legacy-artwork.md)

## Data and privacy

[Open-Meteo](https://open-meteo.com/) provides weather and city search, with geocoding based on GeoNames. The forecast request includes your selected location’s coordinates.

**Use Windows location** asks Windows for a one-time position. **Estimate using IP** contacts [ipapi.co](https://ipapi.co/) only when you choose it. A VPN or ISP gateway can put the estimate in a different city. Review the result before applying it. Neither option tracks your location in the background.

Preferences, saved locations and the weather cache are kept in `%LOCALAPPDATA%\WeatherWidget`. Imported images go in its `LegacyArtwork` subfolder.

[Credits and notices](NOTICE.md) · [Included and imported artwork](docs/assets.md)


## Why I made it

I got used to the weather gadgets in Windows 7 and later kept a forecast on my desktop with XWidget. When its weather service stopped working, I made WeatherWidget for Windows 11 in C#, WPF and .NET 10.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows and run these commands.

```powershell
git clone https://github.com/mgracanin/WeatherWidget.git
cd WeatherWidget
.\build.ps1 -Test -Publish
```

The portable app is written to `artifacts\win-x64`. Copy that folder's contents together when moving it to another PC. Close a copy running from that folder before publishing over it.

To build without publishing, run the first command. The second also runs the tests.

```powershell
.\build.ps1
.\build.ps1 -Test
```

The script uses `tools\dotnet\dotnet.exe` if a local SDK is present. Otherwise it uses the installed SDK. Tests use saved responses and temporary files. They do not request your location or change your preferences.
