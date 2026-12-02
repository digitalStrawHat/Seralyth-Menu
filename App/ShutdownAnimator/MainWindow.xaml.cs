using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ShutdownAnimator.Models;
using ShutdownAnimator.Services;

namespace ShutdownAnimator;

public partial class MainWindow : Window
{
    private const int PowerHotkeyId = 0x5341;
    private const int BackgroundHotkeyId = 0x4247;
    private const int DesktopAnimationHotkeyId = 0x4441;

    private readonly DispatcherTimer _previewTimer;
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private readonly AppSettings _settings;
    private HotkeyService? _hotkeys;
    private bool _overlayOpen;
    private DesktopAnimationWindow? _desktopAnimationWindow;

    public MainWindow()
    {
        InitializeComponent();

        _settings = SettingsStore.Load();
        ApplySettingsToUi();
        ApplyTheme(_settings.ThemeIndex, animate: false);

        _previewTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _previewTimer.Tick += PreviewTimer_Tick;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _hotkeys = new HotkeyService();
        _hotkeys.HotkeyPressed += Hotkeys_HotkeyPressed;

        bool powerRegistered = _hotkeys.Register(this, PowerHotkeyId, ModifierKeys.Control | ModifierKeys.Alt, Key.S);
        bool backgroundRegistered = _hotkeys.Register(this, BackgroundHotkeyId, ModifierKeys.Control | ModifierKeys.Alt, Key.B);
        bool desktopRegistered = _hotkeys.Register(this, DesktopAnimationHotkeyId, ModifierKeys.Control | ModifierKeys.Alt, Key.D);

        StatusText.Text = powerRegistered && backgroundRegistered && desktopRegistered
            ? "Hotkeys ready"
            : "One hotkey is already in use";

        _previewTimer.Start();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        ApplyUiToSettings();
        SettingsStore.Save(_settings);
        _previewTimer.Stop();
        _desktopAnimationWindow?.Stop();
        _hotkeys?.Dispose();
    }

    private void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        StartOverlay(PowerAction.None);
    }

    private void RunActionButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyUiToSettings();
        StartOverlay(_settings.Action);
    }

    private void BackgroundButton_Click(object sender, RoutedEventArgs e)
    {
        CycleBackground();
    }

    private void DesktopAnimationButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleDesktopAnimation();
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Choose shutdown video",
            Filter = "Video files|*.mp4;*.mov;*.wmv;*.avi;*.mkv|All files|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            VideoPathTextBox.Text = dialog.FileName;
            ApplyUiToSettings();
            SettingsStore.Save(_settings);
        }
    }

    private void BrowseDesktopAnimationButton_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Choose desktop animation video",
            Filter = "Video files|*.mp4;*.mov;*.wmv;*.avi;*.mkv|All files|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            DesktopAnimationPathTextBox.Text = dialog.FileName;
            ApplyUiToSettings();
            SettingsStore.Save(_settings);
        }
    }

    private void BrowseDesktopIntroButton_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Choose desktop intro video",
            Filter = "Video files|*.mp4;*.mov;*.wmv;*.avi;*.mkv|All files|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            DesktopIntroPathTextBox.Text = dialog.FileName;
            ApplyUiToSettings();
            SettingsStore.Save(_settings);
        }
    }

    private void BrowseDesktopTransitionButton_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Choose desktop transition video",
            Filter = "Video files|*.mp4;*.mov;*.wmv;*.avi;*.mkv|All files|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            DesktopTransitionPathTextBox.Text = dialog.FileName;
            ApplyUiToSettings();
            SettingsStore.Save(_settings);
        }
    }

    private void BrowseSoundButton_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Choose desktop animation sound",
            Filter = "Audio files|*.mp3;*.wav;*.wma;*.aac;*.m4a;*.flac;*.ogg;*.opus|Video/audio files|*.mp3;*.wav;*.wma;*.aac;*.m4a;*.flac;*.ogg;*.opus;*.mp4;*.mov;*.wmv;*.avi;*.mkv|All files|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            SoundPathTextBox.Text = dialog.FileName;
            PlayDesktopSoundCheckBox.IsChecked = true;
            ApplyUiToSettings();
            SettingsStore.Save(_settings);
        }
    }

    private void DurationTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(char.IsDigit);
    }

    private void Hotkeys_HotkeyPressed(object? sender, int id)
    {
        Dispatcher.Invoke(() =>
        {
            if (id == PowerHotkeyId)
            {
                ApplyUiToSettings();
                StartOverlay(_settings.Action);
            }
            else if (id == BackgroundHotkeyId)
            {
                CycleBackground();
            }
            else if (id == DesktopAnimationHotkeyId)
            {
                ToggleDesktopAnimation();
            }
        });
    }

    private void StartOverlay(PowerAction action)
    {
        if (_overlayOpen)
        {
            return;
        }

        ApplyUiToSettings();
        SettingsStore.Save(_settings);

        AppSettings overlaySettings = _settings.Clone();
        overlaySettings.Action = action;

        if (!string.IsNullOrWhiteSpace(overlaySettings.VideoPath) && !File.Exists(overlaySettings.VideoPath))
        {
            StatusText.Text = "Video file was not found";
        }

        _overlayOpen = true;
        OverlayWindow overlay = new(overlaySettings)
        {
            Owner = this
        };
        overlay.Closed += (_, _) =>
        {
            _overlayOpen = false;
            StatusText.Text = "Ready";
            Activate();
        };

        StatusText.Text = action == PowerAction.None ? "Preview running" : $"{action} animation running";
        overlay.ShowDialog();
    }

    private void ToggleDesktopAnimation()
    {
        if (_desktopAnimationWindow is not null)
        {
            _desktopAnimationWindow.Stop();
            _desktopAnimationWindow = null;
            StatusText.Text = "Desktop animation stopped";
            return;
        }

        ApplyUiToSettings();
        SettingsStore.Save(_settings);

        if (_settings.PlayShutdownAnimationBeforeDesktop && HasSeparateDesktopIntro() && !RunShutdownAnimationBeforeDesktop())
        {
            StatusText.Text = "Desktop animation cancelled";
            return;
        }

        if (HasDesktopTransition() && !RunDesktopTransition())
        {
            StatusText.Text = "Desktop transition cancelled";
            return;
        }

        StartDesktopAnimation();
    }

    private bool HasSeparateDesktopIntro()
    {
        return File.Exists(_settings.DesktopIntroVideoPath)
            && !PathsEqual(_settings.DesktopIntroVideoPath, _settings.VideoPath)
            && !PathsEqual(_settings.DesktopIntroVideoPath, _settings.DesktopAnimationPath);
    }

    private static bool PathsEqual(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private bool RunShutdownAnimationBeforeDesktop()
    {
        if (_overlayOpen)
        {
            return false;
        }

        AppSettings overlaySettings = _settings.Clone();
        overlaySettings.Action = PowerAction.None;
        overlaySettings.VideoPath = _settings.DesktopIntroVideoPath;
        overlaySettings.Message = "Changing desktop...";
        overlaySettings.DurationSeconds = _settings.DesktopIntroSeconds;

        _overlayOpen = true;
        OverlayWindow overlay = new(overlaySettings)
        {
            Owner = this
        };

        StatusText.Text = "Preparing desktop animation";
        overlay.ShowDialog();
        _overlayOpen = false;

        Activate();
        return overlay.Completed && !overlay.Cancelled;
    }

    private bool HasDesktopTransition()
    {
        return File.Exists(_settings.DesktopTransitionVideoPath);
    }

    private bool RunDesktopTransition()
    {
        if (_overlayOpen)
        {
            return false;
        }

        AppSettings overlaySettings = _settings.Clone();
        overlaySettings.Action = PowerAction.None;
        overlaySettings.VideoPath = _settings.DesktopTransitionVideoPath;
        overlaySettings.Message = "Transitioning...";
        overlaySettings.DurationSeconds = _settings.DesktopTransitionSeconds;

        _overlayOpen = true;
        OverlayWindow overlay = new(overlaySettings)
        {
            Owner = this
        };

        StatusText.Text = "Running desktop transition";
        overlay.ShowDialog();
        _overlayOpen = false;

        Activate();
        return overlay.Completed && !overlay.Cancelled;
    }

    private void StartDesktopAnimation()
    {
        DesktopAnimationWindow desktopAnimationWindow = new(_settings.Clone());
        _desktopAnimationWindow = desktopAnimationWindow;
        desktopAnimationWindow.Closed += (_, _) =>
        {
            if (ReferenceEquals(_desktopAnimationWindow, desktopAnimationWindow))
            {
                _desktopAnimationWindow = null;
            }

            StatusText.Text = "Ready";
        };

        desktopAnimationWindow.Show();
        StatusText.Text = $"Desktop animation running for {_settings.DesktopAnimationSeconds}s";
    }

    private void CycleBackground(bool updateWallpaper = true)
    {
        ApplyUiToSettings();
        _settings.ThemeIndex = (_settings.ThemeIndex + 1) % WallpaperService.Themes.Length;
        ApplyTheme(_settings.ThemeIndex, animate: true);

        if (updateWallpaper && _settings.SetDesktopWallpaper)
        {
            try
            {
                string wallpaperPath = WallpaperService.ApplyGeneratedWallpaper(_settings.ThemeIndex);
                StatusText.Text = $"Wallpaper set: {Path.GetFileName(wallpaperPath)}";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }
        else
        {
            StatusText.Text = "Background changed";
        }

        SettingsStore.Save(_settings);
    }

    private void ApplyTheme(int themeIndex, bool animate)
    {
        WallpaperTheme theme = WallpaperService.GetTheme(themeIndex);
        SetGradientStop(BgStopA, theme.Start, animate);
        SetGradientStop(BgStopB, theme.End, animate);

        PreviewGlowA.Fill = new SolidColorBrush(Color.FromArgb(70, theme.Accent.R, theme.Accent.G, theme.Accent.B));
        PreviewGlowC.Fill = new SolidColorBrush(Color.FromArgb(55, theme.Accent.R, theme.Accent.G, theme.Accent.B));
        MiniProgress.Background = new SolidColorBrush(theme.Accent);
        PaneRing.Stroke = new SolidColorBrush(theme.Accent);

        if (PreviewPaneBrush.GradientStops.Count >= 2)
        {
            PreviewPaneBrush.GradientStops[0].Color = theme.Start;
            PreviewPaneBrush.GradientStops[1].Color = theme.End;
        }
    }

    private static void SetGradientStop(GradientStop stop, Color color, bool animate)
    {
        if (!animate)
        {
            stop.Color = color;
            return;
        }

        stop.BeginAnimation(
            GradientStop.ColorProperty,
            new ColorAnimation(color, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void PreviewTimer_Tick(object? sender, EventArgs e)
    {
        double elapsed = (DateTime.UtcNow - _startedAt).TotalSeconds;
        double width = Math.Max(1, ActualWidth);
        double height = Math.Max(1, ActualHeight);

        Canvas.SetLeft(PreviewGlowA, (width * 0.06) + Math.Sin(elapsed * 0.72) * 24);
        Canvas.SetTop(PreviewGlowA, (height * 0.08) + Math.Cos(elapsed * 0.58) * 16);
        Canvas.SetLeft(PreviewGlowB, (width * 0.67) + Math.Cos(elapsed * 0.62) * 18);
        Canvas.SetTop(PreviewGlowB, (height * 0.12) + Math.Sin(elapsed * 0.64) * 24);
        Canvas.SetLeft(PreviewGlowC, (width * 0.48) + Math.Sin(elapsed * 0.95) * 20);
        Canvas.SetTop(PreviewGlowC, (height * 0.68) + Math.Cos(elapsed * 0.75) * 18);

        double paneWidth = Math.Max(1, PreviewPane.ActualWidth);
        double paneHeight = Math.Max(1, PreviewPane.ActualHeight);
        double pulse = (Math.Sin(elapsed * 3.4) + 1) / 2;
        double ringSize = 132 + pulse * 24;
        double coreSize = 72 + pulse * 10;

        PaneRing.Width = ringSize;
        PaneRing.Height = ringSize;
        PaneCore.Width = coreSize;
        PaneCore.Height = coreSize;

        Canvas.SetLeft(PaneRing, paneWidth / 2 - ringSize / 2);
        Canvas.SetTop(PaneRing, paneHeight / 2 - ringSize / 2 - 30);
        Canvas.SetLeft(PaneCore, paneWidth / 2 - coreSize / 2);
        Canvas.SetTop(PaneCore, paneHeight / 2 - coreSize / 2 - 30);

        PaneRing.RenderTransformOrigin = new Point(0.5, 0.5);
        PaneRing.RenderTransform = new RotateTransform((elapsed * 90) % 360);
        MiniProgress.Width = Math.Max(24, (paneWidth - 36) * ((elapsed % 3.0) / 3.0));
    }

    private void ApplySettingsToUi()
    {
        ActionComboBox.SelectedIndex = _settings.Action switch
        {
            PowerAction.Shutdown => 1,
            PowerAction.Restart => 2,
            _ => 0
        };

        DurationTextBox.Text = _settings.DurationSeconds.ToString();
        DesktopIntroDurationTextBox.Text = _settings.DesktopIntroSeconds.ToString();
        DesktopTransitionDurationTextBox.Text = _settings.DesktopTransitionSeconds.ToString();
        DesktopDurationTextBox.Text = _settings.DesktopAnimationSeconds.ToString();
        MessageTextBox.Text = _settings.Message;
        VideoPathTextBox.Text = _settings.VideoPath;
        DesktopIntroPathTextBox.Text = _settings.DesktopIntroVideoPath;
        DesktopTransitionPathTextBox.Text = _settings.DesktopTransitionVideoPath;
        DesktopAnimationPathTextBox.Text = _settings.DesktopAnimationPath;
        SoundPathTextBox.Text = _settings.SoundPath;
        LoopVideoCheckBox.IsChecked = _settings.LoopVideo;
        AnimateBackdropCheckBox.IsChecked = _settings.AnimateBackdrop;
        WallpaperCheckBox.IsChecked = _settings.SetDesktopWallpaper;
        PlayShutdownBeforeDesktopCheckBox.IsChecked = _settings.PlayShutdownAnimationBeforeDesktop;
        PlayDesktopSoundCheckBox.IsChecked = _settings.PlayDesktopSound;
        ShowDesktopCirclesCheckBox.IsChecked = _settings.ShowDesktopAnimationCircles;
    }

    private void ApplyUiToSettings()
    {
        _settings.Action = ActionComboBox.SelectedIndex switch
        {
            1 => PowerAction.Shutdown,
            2 => PowerAction.Restart,
            _ => PowerAction.None
        };

        _settings.DurationSeconds = ParseSeconds(DurationTextBox.Text, 31, 1, 60);
        _settings.DesktopIntroSeconds = ParseSeconds(DesktopIntroDurationTextBox.Text, 31, 1, 600);
        _settings.DesktopTransitionSeconds = ParseSeconds(DesktopTransitionDurationTextBox.Text, 5, 1, 600);
        _settings.DesktopAnimationSeconds = ParseSeconds(DesktopDurationTextBox.Text, 20, 1, 600);
        _settings.Message = MessageTextBox.Text;
        _settings.VideoPath = VideoPathTextBox.Text;
        _settings.DesktopIntroVideoPath = DesktopIntroPathTextBox.Text;
        _settings.DesktopTransitionVideoPath = DesktopTransitionPathTextBox.Text;
        _settings.DesktopAnimationPath = DesktopAnimationPathTextBox.Text;
        _settings.SoundPath = SoundPathTextBox.Text;
        _settings.LoopVideo = LoopVideoCheckBox.IsChecked == true;
        _settings.AnimateBackdrop = AnimateBackdropCheckBox.IsChecked == true;
        _settings.SetDesktopWallpaper = WallpaperCheckBox.IsChecked == true;
        _settings.PlayShutdownAnimationBeforeDesktop = PlayShutdownBeforeDesktopCheckBox.IsChecked == true;
        _settings.PlayDesktopSound = PlayDesktopSoundCheckBox.IsChecked == true;
        _settings.ShowDesktopAnimationCircles = ShowDesktopCirclesCheckBox.IsChecked == true;
        SettingsStore.Normalize(_settings);
    }

    private static int ParseSeconds(string text, int fallback, int min, int max)
    {
        if (int.TryParse(text, out int exact))
        {
            return Math.Clamp(exact, min, max);
        }

        Match match = Regex.Match(text ?? "", @"\d+");
        return match.Success && int.TryParse(match.Value, out int extracted)
            ? Math.Clamp(extracted, min, max)
            : fallback;
    }
}
