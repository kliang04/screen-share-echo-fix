# Screen Share Echo Fix

Screen Share Echo Fix is a small Windows tray utility for echo during Discord screen sharing with SteelSeries GG Sonar. It targets the Discord playback session on the Sonar Microphone playback endpoint when Windows exposes a separate Discord listening path.

![Screen Share Echo Fix ready to start](docs/dashboard.png)

## Run

The app runs on 64-bit Windows with .NET Framework 4.8 or newer.

1. Turn on Sonar in SteelSeries GG and start your Discord screen share with sound.
2. If viewers hear an echo, click **Fix sharing echo**. The status shows whether the Sonar playback session was found and muted.
3. Click **Stop fix** when sharing ends. The tray menu also offers the fix, **Launch at sign-in**, and **Quit and restore**.

Closing the window keeps the app in the notification area. **Launch at sign-in** starts it in the tray with the fix idle. If you move the EXE, enable sign-in launch again from its new location.

## Audio behaviour

The app looks for a unique Discord desktop client on the **Sonar Microphone playback endpoint** and a separate, unmuted Discord session on Sonar Chat or Gaming. If it cannot identify the path, it waits. You start and stop the fix because these sessions do not expose Discord's screen-sharing state.

Stopping restores the live sessions that the app muted. An existing mute stays in place. If a session has already ended, check Discord's mute state in Windows Volume Mixer when it appears again. The [SteelSeries setup guide](https://support.steelseries.com/hc/en-us/articles/4412048537869-Setup-Sonar-on-Discord) shows the standard Sonar Chat output configuration.

The app uses [Windows Core Audio](https://learn.microsoft.com/en-us/windows/win32/coreaudio/audio-sessions). It runs without administrator access and does not record audio.

## Build

On 64-bit Windows with .NET Framework 4.8, run `./build.ps1` from PowerShell to build `dist/ScreenShareEchoFix.exe`. The build uses the in-box Windows C# compiler and no NuGet packages.

Run `./test.ps1` to test route matching, waiting for a new session, and restoration with simulated sessions.
