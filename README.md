<p align="center"><img src="docs/images/logo.png" width="110" alt=""></p>
<h1 align="center">WinQuickPanel</h1>
<p align="center">Quick controls for Windows 11 laptops and desktops, one click away in the tray.</p>

<p align="center"><a href="https://github.com/lealbbruno/WinQuickPanel/releases/latest/download/WinQuickPanel-Setup.exe"><img src="docs/images/download.svg" width="300" alt="Download for Windows 11"></a></p>

<p align="center"><img src="docs/images/panel.png" width="640" alt="Panel with power cards, Wi-Fi, Bluetooth, music, brightness, volume and a shutdown button"></p>

One click turns each feature on or off without opening Settings. Right-click a button to open its Settings page.

## Features

- **Connections:** Wi-Fi and Bluetooth on/off, airplane mode (the same switch as in Windows), connect, forget and remove from the list, device battery levels
- **Music:** cover, title, time and source of what is playing, with playback buttons
- **Sound:** choose the output device (speakers, headphones, monitor), main volume and volume per app, mute by clicking the icon
- **Brightness for every screen:** the laptop panel, external monitors over DDC/CI and, with HDR on, the brightness of SDR content. A gear shows the monitor and SDR sliders apart, and a chain links the screens so they move together, keeping the difference between them
- **Display:** night light, dark theme and refresh rate
- **Power:** display, sleep and hibernate timeouts, separate for plugged in and on battery (a single set on desktops). The card of the power source in use stands out
- **Shut down** after the time you pick
- **Taskbar:** opens from the network, volume and battery icons instead of the Windows panel (Shift or Alt + click still opens the Windows panel)
- **AI usage** (off by default): how much of the 5-hour and weekly limits of Claude, Codex and Gemini you used, one card per account. A line marks how much of the time has passed, so you see whether you are spending faster than it
- **Settings:** four themes (Windows, Glass, Soft and Galaxy) in light, dark or following Windows, start with Windows, start minimized and automatic updates

On Samsung laptops it also switches performance modes, each with its own timeouts and refresh rate, can use one mode when plugged in and another on battery, and controls battery protection, Dolby Atmos, camera block, HDR+, Vision Booster, easy Bluetooth connection and USB charging.

| Sound | Desktop with two monitors |
|---|---|
| <img src="docs/images/sound.png" alt="Sound page with output devices and volume per app"> | <img src="docs/images/desktop.png" alt="Panel on a desktop with two linked brightness sliders"> |

| Settings | Themes |
|---|---|
| <img src="docs/images/settings.png" alt="Settings page with themes, startup options and automatic updates"> | <img src="docs/images/themes.png" alt="The four themes: Windows, Glass, Soft and Galaxy"> |

## Install

Download `WinQuickPanel-Setup.exe` from [Releases](https://github.com/lealbbruno/WinQuickPanel/releases/latest) and run it. It installs for your user only, with no administrator rights. After that, new versions install by themselves.

The program is not digitally signed, so Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**.

## Compatibility

Requires 64-bit Windows 11 with the WebView2 Runtime, which Windows 11 already includes. The interface is in Portuguese when Windows is in Portuguese, and in English otherwise.

The panel looks for Samsung Settings and a battery, and shows only what the computer supports.

| Laptop | Status |
|---|---|
| Samsung, Windows in Portuguese | Tested on a Galaxy Book6 Pro |
| Samsung, Windows in English | Supported, not tested yet |
| Samsung, other languages | Performance modes and HDR+ should work; the other Samsung buttons do not |
| Laptops of other brands | Simulated only, not tested on real hardware yet |
| Desktop PCs | In use on a desktop with two monitors |

## Good to know

- It adds itself to the Windows startup the first time it runs. Turn that off in Settings (the gear at the bottom) or by right-clicking the tray icon.
- Samsung features work by operating Samsung Settings in the background, so switching modes takes a few seconds, and a Samsung update may break something.
- In a browser, the site name (YouTube, Spotify...) is shown only if its tab has been in front. Otherwise the browser name is shown.
- With more than one screen, the refresh rate is the one of the laptop's own screen or, on a desktop, of the main monitor.
- External monitor brightness needs DDC/CI, which most monitors have; if a monitor has no slider, turn DDC/CI on in its own menu. The SDR brightness slider shows up only when HDR is on.
- Switching the sound output uses the same Windows call as the Windows panel, which Microsoft does not document.
- Every hour, and when the panel opens, it asks GitHub whether there is a newer version. With **Update automatically** on (the default), the new version installs while the panel is closed and the program comes back in the tray. Otherwise an **Update** button installs it with one click. Your settings are kept.
- **AI usage** uses the sign-ins already on the PC: Claude Code (`~/.claude` and `~/.claude-*`, asking Anthropic directly), the Codex program and `agy usage` (Antigravity). Sign-ins are never renewed, copied or logged; when Claude Code's has expired, the card keeps the last reading and says how old it is. These are not official public interfaces and may change.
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
