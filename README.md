# AirDesk

AirDesk turns a Windows PC into an AirPlay receiver. Mirror an iPad or iPhone to a resizable window, play audio through the PC, and switch to full screen without reconnecting.

- Move the pointer over the video to show the full-screen button. It hides when you move away or stop moving.
- In full screen, the pointer hides after two seconds of inactivity. Move the mouse to show it again.
- Press **F11** or **Alt+Enter** to toggle full screen, or **Esc** to return to a window.
- AirDesk keeps Windows awake during playback and releases the request when streaming ends.
- Built-in mDNS discovery works without a separate Bonjour installation.

**Use a trusted network.** AirDesk accepts connections without a password. Any device that can reach the receiver can start a stream. Stop the receiver when you finish.

## Build on Windows

This repository contains source code and build scripts. Build the app locally on x64 Windows. The build has been tested on Windows 11.

You need PowerShell 7, Node.js, the Windows .NET Framework 4.x compiler and WPF assemblies, `curl.exe`, and a version of `tar.exe` that supports Zstandard. The Windows 11 tools used for development include the compiler at `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`. Run `tar.exe --version` to check for `libzstd`.

From PowerShell 7, run

```powershell
git clone https://github.com/cxfcxf/AirDesk.git
Set-Location AirDesk
.\build\Rebuild.ps1
.\app\AirDesk.exe
```

The first build downloads about 370 MB of source and dependencies and needs roughly 2.5 GB of free space. It verifies SHA-256 hashes, extracts a local MSYS2 UCRT64 toolchain, builds the receiver, and collects the runtime DLLs and media plugins. It does not install a system service. Keep `app\engine` beside `app\AirDesk.exe`.

After changing only the Windows interface, close AirDesk and run `.\Build.ps1` to recompile the controller. For native receiver changes, edit `build/integrate.cjs`, `build/PlaybackClock.h` or `build/VideoCursor.h` and rerun the full build. That script applies the AirDesk changes to the pinned upstream source.

## Connect an iPad or iPhone

1. Connect both devices to the same trusted local network.
2. Open AirDesk, choose a receiver name, and select **Start receiver**.
3. On the iPad or iPhone, open **Control Center** and tap **Screen Mirroring** (two overlapping rectangles).
4. Select your receiver. To disconnect, open Screen Mirroring again and tap **Stop Mirroring**.

If you hear audio without a picture, check that you used Screen Mirroring. The audio output picker can start an audio-only session. Protected video may appear black. The mirrored picture keeps the source device's aspect ratio.

## Playback timing

AirDesk uses a shared playback clock for mirrored audio and video. It continuously updates the clock mapping using the sender’s timing estimates and recent video arrival times. If timing estimates are unavailable, it uses frame arrivals alone. The clock adjusts gradually to small changes and resets on a new stream or a large timestamp jump.

AirDesk schedules video up to 120 ms ahead and limits the decoded queue to four frames or 120 ms, whichever comes first. The renderer can skip frames more than 180 ms late to catch up after a stall. These are internal playback limits. Total delay also depends on the sender, network and hardware.

## Network access

With **Allow local devices while receiving** enabled, Windows asks for administrator approval for a PowerShell helper. The helper limits its temporary inbound rule to the receiver executable, the selected Private network adapter, and IPv4 devices on the local subnet. The controller runs without elevation.

**Stop receiver** removes the rule. Starting again in the same session restores it without another prompt on the same adapter. Closing AirDesk ends the helper. Uncheck the option before starting if you manage the firewall yourself. Existing firewall rules still apply.

AirDesk sends its discovery announcements through the adapter shown in the window. It repeats them about 1, 3, and 7 seconds after startup so devices can recover from a missed packet. If the receiver is missing, check the network profile and adapter. Guest Wi-Fi, client isolation, and VPNs can interfere with discovery. Stop and restart the receiver after changing networks.

Settings and the GStreamer plugin cache are stored in `%LOCALAPPDATA%\AirDesk`. If that location is unavailable, AirDesk tries `app\data` and can run without saving settings.

## Tests

Run these commands from the repository root after building.

| Command | What it checks |
| --- | --- |
| `.\build\Test.ps1` | Windows display and sleep requests during simulated stream transitions, failure, and shutdown |
| `.\build\Test.ps1 -Frames` | Simulates long playback with clock drift, network jitter and stalls. Checks how a hidden Direct3D window handles recoverable and stale frames. |
| `.\build\Test.ps1 -Video` | Shows a blank Direct3D window, toggles full screen and briefly moves the pointer to test hiding and restoring it. Run on an unlocked desktop and leave the mouse and keyboard idle during the test. |
| `.\build\Test.ps1 -Discovery` | Starts a password-free test receiver twice. Checks Wi-Fi announcements before any test query, multicast and direct replies, the current port, and shutdown notices |

Run the discovery test only on a trusted Wi-Fi network. A physical device is needed to verify live mirroring end to end.

## Credits and license

The Windows controller and AirDesk modifications are licensed under the [GNU GPL v3](LICENSE). The receiver is built from [UxPlay 1.74 experimental](https://github.com/FDH2/UxPlay/tree/026f9ba0a59d41002958e32f594c50d4be12c687). AirDesk adds stream status events, shutdown handling, network adapter selection, and a Windows discovery shutdown fix.

The build uses [MSYS2](https://www.msys2.org/), [GStreamer](https://gstreamer.freedesktop.org/), and [FFmpeg](https://ffmpeg.org/). Third-party components retain their respective licenses. The package versions and hashes are in [build/locked.json](build/locked.json).
