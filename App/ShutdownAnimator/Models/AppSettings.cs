namespace ShutdownAnimator.Models;

public enum PowerAction
{
    None,
    Shutdown,
    Restart
}

public sealed class AppSettings
{
    public PowerAction Action { get; set; } = PowerAction.None;

    public int DurationSeconds { get; set; } = 31;

    public string Message { get; set; } = "Powering down...";

    public string VideoPath { get; set; } = "";

    public string DesktopIntroVideoPath { get; set; } = "";

    public string DesktopTransitionVideoPath { get; set; } = "";

    public string DesktopAnimationPath { get; set; } = "";

    public bool LoopVideo { get; set; } = true;

    public bool AnimateBackdrop { get; set; } = true;

    public bool SetDesktopWallpaper { get; set; }

    public bool PlayShutdownAnimationBeforeDesktop { get; set; }

    public bool PlayDesktopSound { get; set; }

    public bool ShowDesktopAnimationCircles { get; set; } = true;

    public string SoundPath { get; set; } = "";

    public int DesktopIntroSeconds { get; set; } = 31;

    public int DesktopTransitionSeconds { get; set; } = 5;

    public int DesktopAnimationSeconds { get; set; } = 20;

    public int ThemeIndex { get; set; }

    public AppSettings Clone() =>
        new()
        {
            Action = Action,
            DurationSeconds = DurationSeconds,
            Message = Message,
            VideoPath = VideoPath,
            DesktopIntroVideoPath = DesktopIntroVideoPath,
            DesktopTransitionVideoPath = DesktopTransitionVideoPath,
            DesktopAnimationPath = DesktopAnimationPath,
            LoopVideo = LoopVideo,
            AnimateBackdrop = AnimateBackdrop,
            SetDesktopWallpaper = SetDesktopWallpaper,
            PlayShutdownAnimationBeforeDesktop = PlayShutdownAnimationBeforeDesktop,
            PlayDesktopSound = PlayDesktopSound,
            ShowDesktopAnimationCircles = ShowDesktopAnimationCircles,
            SoundPath = SoundPath,
            DesktopIntroSeconds = DesktopIntroSeconds,
            DesktopTransitionSeconds = DesktopTransitionSeconds,
            DesktopAnimationSeconds = DesktopAnimationSeconds,
            ThemeIndex = ThemeIndex
        };
}
