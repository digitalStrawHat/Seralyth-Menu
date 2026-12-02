# Shutdown Animator

A standalone Windows WPF app built from the original `ShutdownAnimation.ps1` idea.

## Hotkeys

- `Ctrl+Alt+S`: starts the selected action.
- `Ctrl+Alt+B`: changes the app background. If the wallpaper checkbox is enabled, it also sets a generated Windows desktop wallpaper.
- `Ctrl+Alt+D`: starts or stops the temporary animated desktop background.

## Safety

The default action is preview only. Change the action dropdown to `Shutdown` or `Restart` when you want the real power action.

During the full-screen animation, hold `Escape` for 2 seconds to cancel.

## Animated Desktop

Set `Desktop animation video` and `Desktop animation seconds` in the app, then press `Animate Desktop` or `Ctrl+Alt+D`. The app plays that separate video as a temporary live desktop background and closes it automatically when the timer finishes.

Enable `Play desktop intro before animating desktop` to run the full-screen desktop intro animation first. Use `Desktop intro video` to choose a file that is different from both the normal shutdown/restart video and the desktop animation video. If it is not separate, the app skips the intro so the desktop animation does not appear as a shutdown-style animation.

Set `Transition video` and `Transition seconds` to play an optional full-screen transition after the desktop intro and before the live desktop animation starts. Leave the transition video blank to skip this step.

Enable `Play selected sound with desktop animation`, choose a sound file, and the app will loop that sound while the animated desktop is running. The picker accepts common audio types including `.mp3`, `.wav`, `.m4a`, `.flac`, and `.ogg`.

## Build

```powershell
dotnet build .\ShutdownAnimator.csproj
```

## Publish

```powershell
dotnet publish .\ShutdownAnimator.csproj -c Release -r win-x64 --self-contained false
```

The published app will be in:

```text
bin\Release\net8.0-windows\win-x64\publish
```
