using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ShutdownAnimator.Services;

public sealed record WallpaperTheme(Color Start, Color End, Color Accent);

public static class WallpaperService
{
    private const int SpiSetDesktopWallpaper = 0x0014;
    private const int SpifUpdateIniFile = 0x01;
    private const int SpifSendWinIniChange = 0x02;

    public static readonly WallpaperTheme[] Themes =
    [
        new(Color.FromRgb(5, 7, 12), Color.FromRgb(20, 47, 64), Color.FromRgb(125, 211, 252)),
        new(Color.FromRgb(16, 24, 39), Color.FromRgb(68, 64, 42), Color.FromRgb(250, 204, 21)),
        new(Color.FromRgb(14, 26, 31), Color.FromRgb(35, 65, 56), Color.FromRgb(52, 211, 153)),
        new(Color.FromRgb(28, 25, 23), Color.FromRgb(79, 45, 32), Color.FromRgb(251, 146, 60)),
        new(Color.FromRgb(17, 24, 39), Color.FromRgb(53, 45, 78), Color.FromRgb(196, 181, 253))
    ];

    public static WallpaperTheme GetTheme(int index) => Themes[Math.Abs(index) % Themes.Length];

    public static string ApplyGeneratedWallpaper(int themeIndex)
    {
        Directory.CreateDirectory(SettingsStore.AppDataDirectory);

        WallpaperTheme theme = GetTheme(themeIndex);
        int width = Math.Max(1280, (int)SystemParameters.PrimaryScreenWidth);
        int height = Math.Max(720, (int)SystemParameters.PrimaryScreenHeight);
        string wallpaperPath = Path.Combine(SettingsStore.AppDataDirectory, $"wallpaper-{themeIndex % Themes.Length}.bmp");

        DrawingVisual visual = new();
        using (DrawingContext context = visual.RenderOpen())
        {
            Rect bounds = new(0, 0, width, height);
            LinearGradientBrush background = new(theme.Start, theme.End, 45);
            context.DrawRectangle(background, null, bounds);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(70, theme.Accent.R, theme.Accent.G, theme.Accent.B)), null, new Point(width * 0.28, height * 0.38), width * 0.23, width * 0.23);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)), null, new Point(width * 0.72, height * 0.62), width * 0.18, width * 0.18);
            context.DrawEllipse(new SolidColorBrush(Color.FromArgb(40, theme.Accent.R, theme.Accent.G, theme.Accent.B)), null, new Point(width * 0.52, height * 0.52), width * 0.34, width * 0.34);
        }

        RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        BmpBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream stream = File.Create(wallpaperPath))
        {
            encoder.Save(stream);
        }

        using RegistryKey? desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true);
        desktop?.SetValue("WallpaperStyle", "10");
        desktop?.SetValue("TileWallpaper", "0");

        if (!SystemParametersInfo(SpiSetDesktopWallpaper, 0, wallpaperPath, SpifUpdateIniFile | SpifSendWinIniChange))
        {
            throw new InvalidOperationException("Windows did not accept the generated wallpaper.");
        }

        return wallpaperPath;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);
}
