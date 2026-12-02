using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ShutdownAnimator.Models;
using ShutdownAnimator.Services;

namespace ShutdownAnimator;

public partial class DesktopAnimationWindow : Window
{
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer;
    private readonly string _logPath;
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private readonly SoundLoopPlayer _soundPlayer = new();

    public DesktopAnimationWindow(AppSettings settings)
    {
        InitializeComponent();

        _settings = SettingsStore.Normalize(settings);
        _logPath = Path.Combine(SettingsStore.AppDataDirectory, "ShutdownAnimator.log");
        Rect desktopBounds = DesktopHostService.GetDesktopBounds();
        Left = desktopBounds.Left;
        Top = desktopBounds.Top;
        Width = desktopBounds.Width;
        Height = desktopBounds.Height;

        ApplyTheme();
        ConfigureVideo();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _timer.Tick += Timer_Tick;
    }

    public void Stop()
    {
        Close();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (!DesktopHostService.AttachToDesktop(this))
        {
            Log("Desktop animation failed: could not attach to desktop host.");
            Close();
            return;
        }

        if (VideoPlayer.Source is not null)
        {
            VideoPlayer.Play();
        }

        ConfigureSound();
        Log($"Desktop animation started. Duration={_settings.DesktopAnimationSeconds}; VideoPath={_settings.DesktopAnimationPath}; SoundPath={_settings.SoundPath}");

        _timer.Start();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        double elapsed = (DateTime.UtcNow - _startedAt).TotalSeconds;
        Log($"Desktop animation closed. Elapsed={elapsed:N2}; Duration={_settings.DesktopAnimationSeconds}");
        _timer.Stop();
        VideoPlayer.Stop();
        _soundPlayer.Stop();
        _soundPlayer.Dispose();
    }

    private void ConfigureVideo()
    {
        if (string.IsNullOrWhiteSpace(_settings.DesktopAnimationPath) || !File.Exists(_settings.DesktopAnimationPath))
        {
            return;
        }

        VideoPlayer.Source = new Uri(_settings.DesktopAnimationPath);
        VideoPlayer.Opacity = 1;
        MotionLayer.Opacity = _settings.ShowDesktopAnimationCircles ? 0.28 : 0;

        VideoPlayer.MediaFailed += (_, eventArgs) =>
        {
            Log("Desktop animation video failed: " + eventArgs.ErrorException);
            VideoPlayer.Opacity = 0;
        };

        VideoPlayer.MediaEnded += (_, _) =>
        {
            VideoPlayer.Position = TimeSpan.Zero;
            VideoPlayer.Play();
        };
    }

    private void ConfigureSound()
    {
        if (!_settings.PlayDesktopSound || string.IsNullOrWhiteSpace(_settings.SoundPath) || !File.Exists(_settings.SoundPath))
        {
            return;
        }

        try
        {
            _soundPlayer.Play(_settings.SoundPath);
        }
        catch (Exception ex)
        {
            Log("Desktop animation sound failed: " + ex);
            _soundPlayer.Stop();
        }
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        double elapsed = (DateTime.UtcNow - _startedAt).TotalSeconds;
        if (elapsed >= _settings.DesktopAnimationSeconds)
        {
            Close();
            return;
        }

        RenderFrame(elapsed);
    }

    private void RenderFrame(double elapsed)
    {
        if (!_settings.ShowDesktopAnimationCircles)
        {
            return;
        }

        double width = Math.Max(1, ActualWidth);
        double height = Math.Max(1, ActualHeight);
        double driftA = Math.Sin(elapsed * 0.55);
        double driftB = Math.Cos(elapsed * 0.68);
        double pulse = (Math.Sin(elapsed * 1.2) + 1) / 2;

        double glowASize = 490 + pulse * 90;
        double glowBSize = 310 + Math.Sin(elapsed * 0.9) * 44;
        double glowCSize = 250 + Math.Cos(elapsed * 0.82) * 38;

        GlowA.Width = glowASize;
        GlowA.Height = glowASize;
        GlowB.Width = glowBSize;
        GlowB.Height = glowBSize;
        GlowC.Width = glowCSize;
        GlowC.Height = glowCSize;

        Canvas.SetLeft(GlowA, width * 0.12 + driftA * 80);
        Canvas.SetTop(GlowA, height * 0.16 + driftB * 55);
        Canvas.SetLeft(GlowB, width * 0.65 + driftB * 70);
        Canvas.SetTop(GlowB, height * 0.18 + driftA * 50);
        Canvas.SetLeft(GlowC, width * 0.42 + Math.Sin(elapsed * 0.77) * 70);
        Canvas.SetTop(GlowC, height * 0.64 + Math.Cos(elapsed * 0.73) * 55);
    }

    private void ApplyTheme()
    {
        WallpaperTheme theme = WallpaperService.GetTheme(_settings.ThemeIndex);
        DesktopStopA.Color = theme.Start;
        DesktopStopB.Color = theme.End;
        GlowA.Fill = new SolidColorBrush(Color.FromArgb(70, theme.Accent.R, theme.Accent.G, theme.Accent.B));
        GlowC.Fill = new SolidColorBrush(Color.FromArgb(56, theme.Accent.R, theme.Accent.G, theme.Accent.B));
    }

    private void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.AppDataDirectory);
            File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}");
        }
        catch
        {
            // Desktop animation should never fail because logging failed.
        }
    }
}
