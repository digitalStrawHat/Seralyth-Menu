using System.IO;
using System.Text.Json;
using ShutdownAnimator.Models;

namespace ShutdownAnimator.Services;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    public static string AppDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShutdownAnimator");

    public static string SettingsPath => Path.Combine(AppDataDirectory, "settings.json");

    public static AppSettings Load()
    {
        Directory.CreateDirectory(AppDataDirectory);

        if (!File.Exists(SettingsPath))
        {
            return CreateDefault();
        }

        try
        {
            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), SerializerOptions);
            return Normalize(settings ?? CreateDefault());
        }
        catch
        {
            return CreateDefault();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(AppDataDirectory);
        string tempPath = Path.Combine(AppDataDirectory, $"{Path.GetFileName(SettingsPath)}.tmp");
        File.WriteAllText(tempPath, JsonSerializer.Serialize(Normalize(settings), SerializerOptions));
        File.Move(tempPath, SettingsPath, overwrite: true);
    }

    public static AppSettings CreateDefault()
    {
        string bundledVideo = Path.Combine(AppContext.BaseDirectory, "Assets", "shutdown.mp4");
        string desktopVideo = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "Making an app",
            "shutdown.mp4");

        return new AppSettings
        {
            VideoPath = File.Exists(bundledVideo) ? bundledVideo : File.Exists(desktopVideo) ? desktopVideo : "",
            DesktopIntroVideoPath = File.Exists(bundledVideo) ? bundledVideo : File.Exists(desktopVideo) ? desktopVideo : "",
            DesktopAnimationPath = File.Exists(bundledVideo) ? bundledVideo : File.Exists(desktopVideo) ? desktopVideo : "",
            DurationSeconds = 31,
            Message = "Powering down...",
            LoopVideo = true,
            AnimateBackdrop = true
        };
    }

    public static AppSettings Normalize(AppSettings settings)
    {
        settings.DurationSeconds = Math.Clamp(settings.DurationSeconds, 1, 60);
        settings.DesktopIntroSeconds = Math.Clamp(settings.DesktopIntroSeconds, 1, 600);
        settings.DesktopTransitionSeconds = Math.Clamp(settings.DesktopTransitionSeconds, 1, 600);
        settings.DesktopAnimationSeconds = Math.Clamp(settings.DesktopAnimationSeconds, 1, 600);
        settings.Message = string.IsNullOrWhiteSpace(settings.Message) ? "Powering down..." : settings.Message.Trim();
        settings.VideoPath = settings.VideoPath?.Trim() ?? "";
        settings.DesktopIntroVideoPath = settings.DesktopIntroVideoPath?.Trim() ?? "";
        settings.DesktopTransitionVideoPath = settings.DesktopTransitionVideoPath?.Trim() ?? "";
        settings.DesktopAnimationPath = settings.DesktopAnimationPath?.Trim() ?? "";
        settings.SoundPath = settings.SoundPath?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(settings.SoundPath))
        {
            settings.PlayDesktopSound = false;
        }
        settings.ThemeIndex = Math.Max(0, settings.ThemeIndex);
        return settings;
    }
}
