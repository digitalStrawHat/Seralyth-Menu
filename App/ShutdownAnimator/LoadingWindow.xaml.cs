using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace ShutdownAnimator;

public partial class LoadingWindow : Window
{
    private readonly DispatcherTimer _fallbackTimer;

    public LoadingWindow()
    {
        InitializeComponent();

        _fallbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(12)
        };
        _fallbackTimer.Tick += (_, _) => Finish();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        string videoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "loading.mp4");
        if (!File.Exists(videoPath))
        {
            Finish();
            return;
        }

        VideoPlayer.Source = new Uri(videoPath);
        VideoPlayer.MediaOpened += (_, _) =>
        {
            VideoPlayer.Opacity = 1;
            _fallbackTimer.Start();
        };
        VideoPlayer.MediaEnded += (_, _) => Finish();
        VideoPlayer.MediaFailed += (_, _) => Finish();
        VideoPlayer.Play();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.Space || e.Key == Key.Enter)
        {
            Finish();
        }
    }

    private void Finish()
    {
        if (!IsVisible)
        {
            return;
        }

        _fallbackTimer.Stop();
        VideoPlayer.Stop();
        DialogResult = true;
        Close();
    }
}
