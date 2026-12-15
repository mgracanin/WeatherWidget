<p align="center">
  <img src="Assets/Brand/weather-widget-512.png" alt="" width="80">
</p>

<h1 align="center">WeatherWidget</h1>
<p align="center">A small desktop weather widget for Windows 11, inspired by the Windows 7 gadgets.</p>

<p align="center">
  <a href="https://github.com/mgracanin/WeatherWidget/releases/latest/download/WeatherWidget-win-x64.zip"><strong>Download for Windows x64</strong></a>
  · <a href="https://github.com/mgracanin/WeatherWidget/releases/latest">Release notes and checksum</a>
</p>

<table align="center">
  <thead>
    <tr>
      <th>Desktop card</th>
      <th>Expanded forecast</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td align="center" valign="middle"><img src="docs/images/desktop-card-v081.png" alt="WeatherWidget v0.8.1 compact desktop card showing rain in Zagreb" width="130"></td>
      <td align="center"><img src="docs/images/expanded-forecast-v081.png" alt="WeatherWidget v0.8.1 expanded forecast with the saved city picker, Keep open button and hourly weather" width="420"></td>
    </tr>
  </tbody>
</table>

<p align="center"><sub>WeatherWidget v0.8.1 with sample weather</sub></p>

<p align="center">
  <a href="#get-started">Get started</a> · <a href="#themes">Themes</a> · <a href="#using-windows-7-gadget-images">Windows 7 artwork</a> · <a href="#build-from-source">Build from source</a>
</p>

I got used to the weather gadgets in Windows 7 and later kept a forecast on my desktop with XWidget. When its weather service stopped working, I made WeatherWidget for Windows 11 in C#, WPF and .NET 10.

The compact card starts at **130 × 67**. Move it where you want it, then click it to see the next 12 hours or the five-day forecast. The artwork changes with the conditions and time of day, and the tray icon gives you quick access to settings.

## Get started

1. Download and extract **WeatherWidget-win-x64.zip**. Run **WeatherWidget.exe** with the **Assets** folder beside it. The .NET runtime is included.
2. Right-click the card or tray icon and open **Settings…**. Search for a city or use **Use Windows location** or **Estimate using IP** to get a location estimate, then click **Apply**.
3. Pick a theme under **Appearance**. Choose **Minimal** for a clean card or **Today** to see the daily high and low.
4. Click the card to open the forecast. Switch between saved cities in the forecast header, or choose **Keep open** if you want to use another window alongside it.

## Themes

Choose from seven themes. Each changes with the current weather and has artwork for both the small card and the expanded forecast. The previews use sample weather.

| Modern | Classic | Aurora |
| --- | --- | --- |
| ![Modern theme](docs/images/modern-rain.png) | ![Classic theme](docs/images/classic-sun.png) | ![Aurora theme](docs/images/aurora-rain.png) |
| **Paper** | **Sunset** | **Nordic** |
| ![Paper theme](docs/images/paper-sun.png) | ![Sunset theme](docs/images/sunset-night.png) | ![Nordic theme](docs/images/nordic-snow.png) |

The **Forest** preview shows how the temperature trend appears on the card.

![Forest theme](docs/images/forest-trend.png)

Modern and Classic use original artwork inspired by glass desktop gadgets. You can also use [your own Windows 7 images](#using-windows-7-gadget-images) with Legacy Modern and Legacy Classic.

## Forecasts and reminders

- Current temperature and conditions, feels-like temperature, humidity and wind.
- The next 12 hours and a five-day forecast, with highs, lows and precipitation chances.
- A **Rain soon** indicator when rain is likely in the next few hours.
- A temperature trend for roughly three hours ahead: **↑ warming**, **↓ cooling**, **→ steady**.
- Optional rain, frost-risk and strong-wind reminders, with quiet hours you can set yourself.

Weather normally refreshes every 15 minutes. The forecast shows how old the data is and can display the last available forecast when you are offline. Old current readings are marked stale and eventually hidden.

Reminders are off by default. When enabled, each type is limited to one reminder every six hours; Windows notification settings can also silence them.

## Using Windows 7 gadget images

Use **Legacy Modern** or **Legacy Classic** for the old artwork. **Modern** and **Classic** always use the new artwork that comes with the app.

1. Find the `Weather.Gadget\images` folder on a Windows 7 installation. It is usually here.

   ```text
   C:\Program Files\Windows Sidebar\Gadgets\Weather.Gadget\images
   ```

2. Where your rights allow it, copy that image folder to your Windows 11 PC.
3. Open **Settings → Appearance → Optional legacy artwork → Import legacy images…**.
4. Select the copied `images` folder—or its parent `Weather.Gadget` folder.
5. Choose **Legacy Modern · local images** or **Legacy Classic · local images**, then click **Apply**.

The app copies the supported PNGs into your user profile and leaves the source folder alone. Missing images use the new artwork, so a partial set still works. Your imported images survive app updates.

Microsoft's artwork is not included with WeatherWidget. Access to Windows 7 and an attribution notice do not, by themselves, grant permission to reuse or redistribute it. Use only images you have the right to use.

[**Full import guide: other folder locations, manual copying and troubleshooting**](docs/legacy-artwork.md)

## Settings

| Section | What you will find |
| --- | --- |
| **Location & units** | City search, up to ten saved locations, Windows/IP location discovery, temperature and wind units, and Croatian/English language choices. |
| **Appearance** | Theme previews, separate card and forecast sizes, Minimal or Today card layout, and the legacy image importer. |
| **Desktop** | Position lock, edge snapping, always-on-top and startup with Windows. |
| **About** | App version, project and support links, weather-data credits and artwork notices. |
| **Notifications** | Weather reminders and quiet hours, using your computer's local time. |

**Apply** saves and updates the widget. **Save and close** does the same and closes Settings. **Cancel**, Escape or × discards edits made since the last Apply.

For saved locations, choose a city and click **Save current**, then Apply. Only the selected location downloads a forecast. Location discovery runs when you ask for it: Windows uses its permission controls, while IP lookup gives an approximate city and may be wrong with a VPN or an ISP gateway. Review the result before applying it. [More about locations](docs/locations.md).

## Moving and resizing

| Action | Result |
| --- | --- |
| Click the card | Open or close the forecast. |
| Drag the card | Move it; the position is remembered. |
| Drag a lower-right corner | Resize either window without changing its proportions. |
| Ctrl + mouse wheel over the card | Change the card's size. |
| Drag the forecast header | Move the expanded view. |
| Escape or × | Close the forecast. Clicking outside also closes it unless **Keep open** is on. |
| Double-click the tray icon | Bring the card back on screen. |
| Right-click → Exit | Quit the app. |

The compact card and forecast use the system tray for access and stay off the taskbar. You can change edge snapping and startup with Windows under **Settings → Desktop**.

## Data and privacy

Forecasts and city search come from [Open-Meteo](https://open-meteo.com/), with geocoding based on GeoNames. The selected location's coordinates are sent to the forecast service. An IP estimate contacts [ipapi.co](https://ipapi.co/) only when you choose that option. There is no background location tracking.

Preferences, saved locations and the weather cache are kept in `%LOCALAPPDATA%\WeatherWidget`. Imported artwork goes in its `LegacyArtwork` subfolder.

See [NOTICE.md](NOTICE.md) for provider terms and artwork credits, and the [artwork guide](docs/assets.md) for the difference between included and imported themes.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows and run these commands.

```powershell
git clone https://github.com/mgracanin/WeatherWidget.git
cd WeatherWidget
.\build.ps1 -Test -Publish
```

The portable app is written to `artifacts\win-x64`. Copy that folder's contents together when moving it to another PC. Close a copy running from that folder before publishing over it.

For a development build or just the checks:

```powershell
.\build.ps1
.\build.ps1 -Test
```

The script uses `tools\dotnet\dotnet.exe` if a local SDK is present; otherwise it uses the installed SDK. Tests use saved responses and temporary files. They do not request your location or change your preferences.
