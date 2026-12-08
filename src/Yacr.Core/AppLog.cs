using System.Text;

namespace Yacr.Core;

/// <summary>Process-wide text log shown in the Log tab. Keeps a bounded
/// backlog so text written before the tab exists is not lost.</summary>
public static class AppLog
{
    private const int MaxBacklogChars = 200_000;
    private static readonly StringBuilder Backlog = new();
    private static readonly object Gate = new();

    public static event Action<string>? TextWritten;

    public static void Write(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (Gate)
        {
            Backlog.Append(text);
            if (Backlog.Length > MaxBacklogChars)
                Backlog.Remove(0, Backlog.Length - MaxBacklogChars / 2);
        }
        try
        {
            TextWritten?.Invoke(text);
        }
        catch
        {
            // A failing subscriber (e.g. a closed window) must never break logging.
        }
    }

    public static string Snapshot()
    {
        lock (Gate) return Backlog.ToString();
    }

    public static void Info(string message) => Line("INFO", message);
    public static void Warn(string message) => Line("WARN", message);
    public static void Error(string message) => Line("ERROR", message);
    public static void Error(string message, Exception ex) => Line("ERROR", $"{message}: {ex}");

    private static void Line(string level, string message) =>
        Write($"{DateTime.Now:HH':'mm':'ss} [{level}] {message}{Environment.NewLine}");
}

/// <summary>TextWriter that forwards to <see cref="AppLog"/>; installed
/// with Console.SetOut / Console.SetError.</summary>
public sealed class AppLogWriter : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;
    public override void Write(char value) => AppLog.Write(value.ToString());
    public override void Write(string? value) => AppLog.Write(value ?? "");
    public override void WriteLine(string? value) => AppLog.Write((value ?? "") + Environment.NewLine);
}
