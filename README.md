<p align="center"><img src="docs/images/logo.png" width="110" alt=""></p>
<h1 align="center">WinQuickPanel</h1>
<p align="center">Quick controls for Windows 11 laptops, one click away in the tray.</p>

<p align="center"><a href="https://github.com/lealbbruno/WinQuickPanel/releases/latest/download/WinQuickPanel-Setup.exe"><img src="docs/images/download.svg" width="300" alt="Download for Windows 11"></a></p>

<p align="center"><img src="docs/images/panel.png" width="640" alt="Panel with Wi-Fi, Bluetooth, music, brightness, volume, performance modes and a shutdown timer"></p>

One click turns each feature on or off without opening Settings. Right-click a button to open its Settings page.

## Features

- **Connections:** Wi-Fi and Bluetooth on/off, connect from the list, device battery levels
- **Music:** cover, title, time and source of what is playing, with playback buttons
- **Sound:** main volume and volume per app, mute by clicking the icon
- **Display:** brightness, night light, dark theme and refresh rate
- **Power:** display, sleep and hibernate timeouts, separate for plugged in and on battery
- **Shutdown timer**
- **Taskbar:** optionally opens from the Wi-Fi, volume and battery icons (Shift or Alt + click still opens the Windows panel)
- **Four themes:** Windows, Glass, Soft and Galaxy, each in light, dark or following Windows

On Samsung laptops it also switches performance modes, each with its own timeouts and refresh rate, can use one mode when plugged in and another on battery, and controls battery protection, Dolby Atmos, camera block, HDR+, Vision Booster, easy Bluetooth connection and USB charging.

| Volume per app | On other laptops |
|---|---|
| <img src="docs/images/mixer.png" alt="Volume sliders for each program"> | <img src="docs/images/other-laptops.png" alt="Panel without the Samsung features"> |

## Install

Download `WinQuickPanel-Setup.exe` from [Releases](https://github.com/lealbbruno/WinQuickPanel/releases/latest) and run it. It installs for your user only, with no administrator rights.

The program is not digitally signed, so Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**.

## Compatibility

Requires 64-bit Windows 11 with the WebView2 Runtime, which Windows 11 already includes. The interface is in Portuguese when Windows is in Portuguese, and in English otherwise.

The panel looks for Samsung Settings and shows only what the laptop supports.

| Laptop | Status |
|---|---|
| Samsung, Windows in Portuguese | Tested on a Galaxy Book6 Pro |
| Samsung, Windows in English | Supported, not tested yet |
| Samsung, other languages | Performance modes and HDR+ should work; the other Samsung buttons do not |
| Other brands | Simulated only, not tested on real hardware yet |

## Good to know

- It adds itself to the Windows startup the first time it runs. Turn that off by right-clicking the tray icon.
- Samsung features work by operating Samsung Settings in the background, so switching modes takes a few seconds, and a Samsung update may break something.
- In a browser, the site name (YouTube, Spotify...) is shown only if its tab has been in front. Otherwise the browser name is shown.
- The refresh rate changes only when a single display is connected.
- Once a day it asks GitHub whether there is a newer version and, if so, shows an **Update** button that opens the download page. You can also check by hand at the bottom of the window. Nothing is installed by itself. To update, run the new installer; your settings are kept.
- Settings and log are stored in `%LOCALAPPDATA%\WinQuickPanel`. Uninstalling keeps them.

## Build

Visual Studio is not needed: the script uses the C# compiler included in Windows and downloads the WebView2 files from NuGet.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The program is created in `app`. To create the installer, open `installer.iss` in [Inno Setup 6](https://jrsoftware.org/isinfo.php) and compile it. The result goes to `dist`.

| Path | Contents |
|---|---|
| `src/WinQuickPanel.cs` | The program |
| `src/panel.html` | The interface, embedded in the program |
| `build.ps1` | Builds the program |
| `installer.iss`, `installer/` | Builds the installer |
| `docs/` | Download page |

Comments are in English; most names in the code are in Portuguese.

## License

[MIT](LICENSE): free to use, change and share, as long as the copyright notice stays.

---

Independent project, not affiliated with Samsung or Microsoft.
