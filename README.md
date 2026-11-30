# RouteQuiet

RouteQuiet is a Windows tray utility for inspecting playback sessions and muting a chosen application on one output device. It is useful when a screen share sends voice-chat playback back to the caller and that playback travels through a separately identifiable audio path.

![RouteQuiet dashboard with demonstration playback sessions](docs/dashboard.png)

## Run

Download `RouteQuiet.exe` from [Releases](https://github.com/kliang04/RouteQuiet/releases) and open it on 64-bit Windows with .NET Framework 4.8 or newer.

1. Find the application and output in the playback session list. If an application is missing, start playing audio in it and refresh.
2. Select the session and choose it as the target. The rule matches the application's executable name and the selected output device.
3. Start protection after confirming the selected output is safe to mute. RouteQuiet applies the rule to active matching sessions as they appear.
4. Stop protection to restore sessions changed by the rule. Closing the window hides it in the notification area. Use **Quit and restore** in the tray menu to exit.

**Launch at sign-in** starts RouteQuiet in the tray after you log in. Its settings are kept in `%LOCALAPPDATA%\RouteQuiet`. If you move the EXE, enable sign-in launch again from its new location.

## Audio behaviour

The dashboard starts in monitor-only mode until a rule is enabled. Muting affects the entire Windows playback session. If your headset and stream share that session, you may also lose local playback. Test the chosen route in a call before relying on it. RouteQuiet tracks mutes it applies and restores the same Windows session on stop or quit. If a session has already ended, check the application's mute state in Windows Volume Mixer when it appears again.

RouteQuiet uses [Windows Core Audio](https://learn.microsoft.com/en-us/windows/win32/coreaudio/audio-sessions). It runs without administrator access and does not record audio.

## Build

On 64-bit Windows with .NET Framework 4.8, run `./build.ps1` from PowerShell to build `dist/RouteQuiet.exe`. The build uses the in-box Windows C# compiler and no NuGet packages.

Run `./test.ps1` to test rule scope and restoration with simulated sessions.
