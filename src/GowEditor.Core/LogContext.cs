using System.Text;

namespace GowEditor.Core;

public class LogContext
{
    public string Directory { get; init; }
    public string Prefix { get; init; }

    public LogContext(string dir, string prefix = "")
    {
        Directory = dir;
        Prefix = prefix;
    }

    public static readonly LogContext Root = new("./logs/");

    public LogContext Sub(string name)
    {
        var newDir = Path.Combine(Directory, SanitizeName(name));
        var newPrefix = string.IsNullOrEmpty(Prefix) ? name : $"{Prefix}/{name}";
        return new LogContext(newDir, newPrefix);
    }

    public void Info(string message) => Console.WriteLine($"[{Prefix}] {message}");
    public void Info(string format, params object[] args) => Info(string.Format(format, args));
    public void Warn(string message) => Console.WriteLine($"[{Prefix}] WARN: {message}");
    public void Warn(string format, params object[] args) => Warn(string.Format(format, args));
    public void Error(string message) => Console.WriteLine($"[{Prefix}] ERROR: {message}");
    public void Error(string format, params object[] args) => Error(string.Format(format, args));

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "unnamed";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        return sb.ToString();
    }
}
