using System.Diagnostics;
using System.IO;
using ShutdownAnimator.Models;

namespace ShutdownAnimator.Services;

public static class ShutdownController
{
    public static void Execute(PowerAction action)
    {
        string? arguments = action switch
        {
            PowerAction.Shutdown => "/s /t 0",
            PowerAction.Restart => "/r /t 0",
            _ => null
        };

        if (arguments is null)
        {
            return;
        }

        string shutdownPath = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        Process.Start(new ProcessStartInfo
        {
            FileName = shutdownPath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }
}
