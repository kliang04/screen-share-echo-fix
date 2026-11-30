# Screen Share Echo Fix

Screen Share Echo Fix is a small Windows tray utility for echo during Discord screen sharing with SteelSeries GG Sonar. It targets the Discord playback session on the Sonar Microphone playback endpoint when Windows exposes a separate Discord listening path.

![Screen Share Echo Fix with all three settings enabled](docs/dashboard.png)

## Run

The app runs on 64-bit Windows with .NET Framework 4.8 or newer. [Download ScreenShareEchoFix.exe](https://github.com/kliang04/screen-share-echo-fix/releases/latest/download/ScreenShareEchoFix.exe)

- **Automatically detect and mute** watches for Discord's matching Sonar playback path and mutes it when active.
- **Start with Windows** opens the app when you sign in.
- **Start in system tray** keeps the window hidden when the app launches.

Enable all three to run the fix in the notification area at each sign-in. Double-click the tray icon to see the current status or change the settings. If you move the EXE, turn on **Start with Windows** from its new location.

## Audio behaviour

The app looks for a unique Discord desktop client on the **Sonar Microphone playback endpoint** and a separate, unmuted Discord session on Sonar Chat or Gaming. When the fix is enabled, it checks Windows playback activity whenever the app is running. If it cannot identify the path, it waits.

Turning off automatic detection restores the live sessions that the app muted. **Quit and restore** in the tray menu also restores them for the current run and keeps your saved choices. An existing mute stays in place. If a session has already ended, check Discord's mute state in Windows Volume Mixer when it appears again. The [SteelSeries setup guide](https://support.steelseries.com/hc/en-us/articles/4412048537869-Setup-Sonar-on-Discord) shows the standard Sonar Chat output configuration.

The app uses [Windows Core Audio](https://learn.microsoft.com/en-us/windows/win32/coreaudio/audio-sessions). It runs without administrator access and does not record audio.

## Build

On 64-bit Windows with .NET Framework 4.8, run `./build.ps1` from PowerShell to build `dist/ScreenShareEchoFix.exe`. The build uses the in-box Windows C# compiler and no NuGet packages.

Run `./test.ps1` to test saved preferences, route matching, and mute restoration with simulated sessions.
