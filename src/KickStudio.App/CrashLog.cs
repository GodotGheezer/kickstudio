using Avalonia.Threading;
using KickStudio.Core.Settings;

namespace KickStudio.App;

/// <summary>
/// Keeps the IDE alive when a UI handler throws, and writes every unexpected error to crash.log in the app's data
/// folder so it can be reported. Errors on the UI thread are logged and reported in the status bar instead of
/// closing the window (and losing unsaved work).
/// </summary>
internal static class CrashLog
{
    public static string LogPath => Path.Combine(AppSettings.DataDirectory, "crash.log");

    /// <summary>Raised on the UI thread with a one-line summary after an error was caught and logged.</summary>
    public static event Action<string>? ErrorCaught;

    public static void Install()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Write("UI", e.Exception);
            e.Handled = true;
            ErrorCaught?.Invoke($"{e.Exception.GetType().Name}: {e.Exception.Message}");
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("Fatal", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write("Task", e.Exception);
            e.SetObserved();
        };
    }

    public static void Write(string kind, Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDirectory);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {kind} error in KickStudio {KickStudio.App.Views.AboutWindow.VersionText}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Never let logging itself crash the app.
        }
    }
}
