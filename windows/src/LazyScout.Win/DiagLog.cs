using System.Diagnostics;
using System.IO;
using System.Text;

namespace LazyScout.Win;

/// <summary>
/// Best-effort diagnostic logger writing to %LocalAppData%\LazyScout\lazyscout.log.
/// Never throws and rotates automatically if the file grows past 512 KB.
/// </summary>
internal static class DiagLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    public static string LogPath
    {
        get
        {
            string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            }
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                baseDir = AppContext.BaseDirectory;
            }
            return Path.Combine(baseDir, "LazyScout", "lazyscout.log");
        }
    }

    public static void Info(string message)
    {
        Write("INFO", message);
    }

    public static void Warn(string message)
    {
        Write("WARN", message);
    }

    public static void Error(string message, Exception? ex = null)
    {
        string text = ex == null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERR ", text);
    }

    private static void Write(string level, string message)
    {
        try
        {
            string path = LogPath;
            lock (Gate)
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    string prev = path + ".old";
                    if (File.Exists(prev)) File.Delete(prev);
                    File.Move(path, prev);
                }
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never disturb the overlay.
        }
    }

    public static void OpenInExplorerOrEditor()
    {
        try
        {
            string path = LogPath;
            if (!File.Exists(path))
            {
                Info("Log opened by user.");
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // Best-effort convenience.
        }
    }
}
