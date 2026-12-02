using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ShutdownAnimator.Models;
using ShutdownAnimator.Services;

namespace ShutdownAnimator;

public partial class OverlayWindow : Window
{
    private const int VirtualKeyEscape = 0x1B;

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _videoWatchdog;
    private readonly string _logPath;
    private DateTime _startTime = DateTime.UtcNow;
    private DateTime? _escapeStartedAt;
    private bool _cancelled;
    private bool _completed;
    private bool _videoReady;
    private bool _restartingVideo;
    private int _lastLoggedSecond = -1;
    private string _closeReason = "Unknown";

    public OverlayWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = SettingsStore.Normalize(settings);
        _logPath = Path.Combine(SettingsStore.AppDataDirectory, "ShutdownAnimator.log");

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        MainText.Text = _settings.Message;
        SubText.Text = _settings.Action == PowerAction.None
            ? "Preview mode - hold Escape for 2 seconds to close"
            : "Hold Escape for 2 seconds to cancel";

        ApplyTheme();
        ConfigureVideo();

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _timer.Tick += Timer_Tick;

        _videoWatchdog = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _videoWatchdog.Tick += VideoWatchdog_Tick;
    }

    public bool Completed => _completed;

    public bool Cancelled => _cancelled;

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsStore.AppDataDirectory);
        _startTime = DateTime.UtcNow;
        Log($"Starting animation. Action={_settings.Action}; Duration={_settings.DurationSeconds}; VideoPath={_settings.VideoPath}");

        Stage.Width = ActualWidth;
        Stage.Height = ActualHeight;

        if (VideoPlayer.Source is not null)
        {
            VideoPlayer.Play();
            _videoWatchdog.Start();
            Log("Video playback started.");
        }

        _timer.Start();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (IsEscapeKey(e) && _escapeStartedAt is null && IsEscapePhysicallyDown())
        {
            _escapeStartedAt = DateTime.UtcNow;
            Log("Escape hold started.");
            e.Handled = true;
        }
    }

    private void Window_KeyUp(object sender, KeyEventArgs e)
    {
        if (IsEscapeKey(e))
        {
            ResetEscapeHold("Escape key released.");
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        ResetEscapeHold("Window deactivated.");
    }

    private void Window_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        ResetEscapeHold("Keyboard focus lost.");
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_completed && !_cancelled)
        {
            _closeReason = "Blocked early window close";
            Log(_closeReason);
            e.Cancel = true;
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        Log($"Window closed. Reason={_closeReason}; Completed={_completed}; Cancelled={_cancelled}");
    }

    private void ConfigureVideo()
    {
        if (string.IsNullOrWhiteSpace(_settings.VideoPath))
        {
            Log("No video path supplied. Built-in animation only.");
            return;
        }

        if (!File.Exists(_settings.VideoPath))
        {
            Log($"Video file was not found: {_settings.VideoPath}");
            return;
        }

        VideoPlayer.Source = new Uri(_settings.VideoPath);
        VideoPlayer.Stretch = Stretch.UniformToFill;
        VideoPlayer.Volume = 1;
        VideoPlayer.Opacity = 1;

        VideoPlayer.MediaOpened += (_, _) =>
        {
            _videoReady = true;
            Log($"Video opened. NaturalDuration={VideoPlayer.NaturalDuration}");
        };

        VideoPlayer.MediaFailed += (_, eventArgs) =>
        {
            Log("Video failed: " + eventArgs.ErrorException);
            VideoPlayer.Opacity = 0;
        };

        VideoPlayer.MediaEnded += (_, _) =>
        {
            if (_settings.LoopVideo)
            {
                RestartVideo("Video restarted from ended event.");
            }
        };
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        try
        {
            double elapsed = (DateTime.UtcNow - _startTime).TotalSeconds;
            double progress = Math.Min(1.0, elapsed / _settings.DurationSeconds);

            int wholeSecond = (int)Math.Floor(elapsed);
            if (wholeSecond != _lastLoggedSecond)
            {
                _lastLoggedSecond = wholeSecond;
                Log($"Tick: elapsed={elapsed:N2}; progress={progress:N2}; videoPosition={VideoPlayer.Position}");
            }

            RenderFrame(elapsed, progress);

            UpdateEscapeHold();
            if (_escapeStartedAt is not null)
            {
                double escapeHeldSeconds = (DateTime.UtcNow - _escapeStartedAt.Value).TotalSeconds;
                if (escapeHeldSeconds >= 2)
                {
                    Cancel();
                    return;
                }
            }

            if (progress >= 1)
            {
                Complete();
            }
        }
        catch (Exception ex)
        {
            Log("Timer error: " + ex);
        }
    }

    private void VideoWatchdog_Tick(object? sender, EventArgs e)
    {
        try
        {
            if (!_settings.LoopVideo || VideoPlayer.Source is null || !_videoReady)
            {
                return;
            }

            double elapsed = (DateTime.UtcNow - _startTime).TotalSeconds;
            if (elapsed >= _settings.DurationSeconds)
            {
                return;
            }

            Duration naturalDuration = VideoPlayer.NaturalDuration;
            if (naturalDuration.HasTimeSpan && naturalDuration.TimeSpan.TotalMilliseconds > 0)
            {
                double remainingMs = naturalDuration.TimeSpan.TotalMilliseconds - VideoPlayer.Position.TotalMilliseconds;
                if (remainingMs <= 350)
                {
                    RestartVideo("Watchdog restarted video near end.");
                }
            }
        }
        catch (Exception ex)
        {
            Log("Video watchdog error: " + ex);
        }
    }

    private void RenderFrame(double elapsed, double progress)
    {
        double width = Math.Max(1, ActualWidth);
        double height = Math.Max(1, ActualHeight);
        double cx = width / 2;
        double cy = height / 2;
        double pulse = Math.Sin(elapsed * 3.4);
        double drift = Math.Sin(elapsed * 1.2);

        double coreSize = 92 + 14 * pulse;
        double ringSize = 170 + 34 * ((pulse + 1) / 2);
        double glowASize = 340 + 42 * Math.Sin(elapsed * 1.5);
        double glowBSize = 220 + 30 * Math.Cos(elapsed * 1.8);

        if (_settings.AnimateBackdrop)
        {
            Core.Width = coreSize;
            Core.Height = coreSize;
            Ring.Width = ringSize;
            Ring.Height = ringSize;
            GlowA.Width = glowASize;
            GlowA.Height = glowASize;
            GlowB.Width = glowBSize;
            GlowB.Height = glowBSize;
        }

        Canvas.SetLeft(Core, cx - coreSize / 2);
        Canvas.SetTop(Core, cy - 150 - coreSize / 2);
        Canvas.SetLeft(Ring, cx - ringSize / 2);
        Canvas.SetTop(Ring, cy - 150 - ringSize / 2);
        Canvas.SetLeft(GlowA, cx - glowASize / 2 + 26 * drift);
        Canvas.SetTop(GlowA, cy - 150 - glowASize / 2);
        Canvas.SetLeft(GlowB, cx - glowBSize / 2 - 44 * drift);
        Canvas.SetTop(GlowB, cy - 150 - glowBSize / 2 + 20 * Math.Cos(elapsed));

        Ring.RenderTransformOrigin = new Point(0.5, 0.5);
        Ring.RenderTransform = new RotateTransform((elapsed * 90) % 360);
        Core.Opacity = 0.82 + 0.16 * ((pulse + 1) / 2);

        MainText.Width = Math.Min(900, width - 80);
        SubText.Width = MainText.Width;
        Canvas.SetLeft(MainText, cx - MainText.Width / 2);
        Canvas.SetTop(MainText, cy + 10);
        Canvas.SetLeft(SubText, cx - SubText.Width / 2);
        Canvas.SetTop(SubText, cy + 76);

        Canvas.SetLeft(Track, cx - 210);
        Canvas.SetTop(Track, cy + 128);
        Fill.Width = 420 * progress;
    }

    private void ApplyTheme()
    {
        WallpaperTheme theme = WallpaperService.GetTheme(_settings.ThemeIndex);
        GlowA.Fill = new SolidColorBrush(Color.FromArgb(58, theme.Accent.R, theme.Accent.G, theme.Accent.B));
        GlowB.Fill = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
        Ring.Stroke = new SolidColorBrush(theme.Accent);
        Fill.Background = new SolidColorBrush(theme.Accent);
    }

    private void RestartVideo(string reason)
    {
        if (_restartingVideo || !IsVisible)
        {
            return;
        }

        try
        {
            _restartingVideo = true;
            VideoPlayer.Stop();
            VideoPlayer.Position = TimeSpan.Zero;
            VideoPlayer.Play();
            Log(reason);
        }
        finally
        {
            _restartingVideo = false;
        }
    }

    private void Cancel()
    {
        _cancelled = true;
        _closeReason = "Escape held for 2 seconds";
        Log(_closeReason);
        StopTimers();
        Close();
    }

    private static bool IsEscapeKey(KeyEventArgs e) =>
        e.Key == Key.Escape || e.SystemKey == Key.Escape || e.ImeProcessedKey == Key.Escape;

    private static bool IsEscapePhysicallyDown() =>
        (GetAsyncKeyState(VirtualKeyEscape) & 0x8000) != 0;

    private void UpdateEscapeHold()
    {
        bool escapeDown = IsEscapePhysicallyDown();
        if (escapeDown && _escapeStartedAt is null)
        {
            _escapeStartedAt = DateTime.UtcNow;
            Log("Physical Escape hold started.");
        }
        else if (!escapeDown)
        {
            ResetEscapeHold("Physical Escape state was not down.");
        }
    }

    private void ResetEscapeHold(string reason)
    {
        if (_escapeStartedAt is null)
        {
            return;
        }

        _escapeStartedAt = null;
        Log(reason);
    }

    private void Complete()
    {
        _completed = true;
        _closeReason = "Timer completed";
        Log(_closeReason);
        StopTimers();
        Close();
        ShutdownController.Execute(_settings.Action);
    }

    private void StopTimers()
    {
        _timer.Stop();
        _videoWatchdog.Stop();
        VideoPlayer.Stop();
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
            // Logging must never interrupt shutdown cancellation.
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}
