using System.Text;

namespace PodLink.Core.Diagnostics;

/// <summary>极简文件日志（线程安全，按大小滚动）。</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _path;
    private const long MaxBytes = 4 * 1024 * 1024;

    public static bool Verbose { get; set; }
    public static bool EchoToConsole { get; set; }
    public static string? FilePath => _path;

    public static void Init(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "podlink.log");
    }

    public static void Info(string msg) => Write("INF", msg);
    public static void Warn(string msg) => Write("WRN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERR", ex is null ? msg : $"{msg}: {ex}");
    public static void Debug(string msg) { if (Verbose) Write("DBG", msg); }

    private static void Write(string level, string msg)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}";
        System.Diagnostics.Debug.WriteLine(line);
        if (EchoToConsole) Console.WriteLine(line);
        if (_path is null) return;
        lock (Gate)
        {
            try
            {
                var fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    File.Move(_path, _path + ".1", overwrite: true);
                }
                File.AppendAllText(_path, line + Environment.NewLine, Encoding.UTF8);
            }
            catch { /* 日志失败不影响主流程 */ }
        }
    }
}
