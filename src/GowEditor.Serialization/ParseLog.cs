using System.Text;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace GowEditor.Serialization;

public static class ParseLog
{
    private static readonly string? _envDir = Environment.GetEnvironmentVariable("GOW_PARSE_LOG_DIR");

    public static bool Enabled { get; set; } = _envDir != null;
    public static string RootDir { get; set; } = _envDir ?? "./parse_logs";

    [ThreadStatic] private static string? _testPrefix;
    [ThreadStatic] private static string? _currentWad;
    [ThreadStatic] private static string? _currentResource;
    [ThreadStatic] private static bool _threadDisabled;
    private static readonly ISerializer _yamlSerializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .Build();

    // Returns true if logging is active on this thread.
    public static bool IsEnabled => Enabled && !_threadDisabled;

    // Set a test-scope prefix for this thread. WadImporter's SetWadContext is nested under it.
    // Returns the previous prefix so callers can restore it.
    public static string? SetTestPrefix(string? prefix)
    {
        var prev = _testPrefix;
        _testPrefix = prefix != null ? SanitizeName(prefix) : null;
        _currentWad = null;
        _currentResource = null;
        return prev;
    }

    // Disable logging on this thread (for AllWads bulk tests and temp-file reimports).
    // Returns previous disabled state.
    public static bool SetThreadDisabled(bool disabled)
    {
        var prev = _threadDisabled;
        _threadDisabled = disabled;
        return prev;
    }

    public static void SetWadContext(string wadName)
    {
        _currentWad = SanitizeName(wadName);
        _currentResource = null;
    }

    public static void SetResourceContext(string resourceName, int tagIndex = -1)
    {
        if (tagIndex >= 0)
            _currentResource = $"{tagIndex:D4}_{SanitizeName(resourceName)}";
        else
            _currentResource = SanitizeName(resourceName);
    }

    public static void ClearContext()
    {
        _currentWad = null;
        _currentResource = null;
    }

    public static string GetCurrentDir()
    {
        var wadPart = _currentWad != null
            ? (_testPrefix != null ? $"{_testPrefix}_{_currentWad}" : _currentWad)
            : _testPrefix;
        if (wadPart == null) return RootDir;
        if (_currentResource == null) return Path.Combine(RootDir, wadPart);
        return Path.Combine(RootDir, wadPart, _currentResource);
    }

    public static string GetWadDir()
    {
        var wadPart = _currentWad != null
            ? (_testPrefix != null ? $"{_testPrefix}_{_currentWad}" : _currentWad)
            : _testPrefix;
        if (wadPart == null) return RootDir;
        return Path.Combine(RootDir, wadPart);
    }

    public static void EnsureCurrentDir()
    {
        if (!IsEnabled) return;
        var dir = GetCurrentDir();
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    public static void WriteYaml(string filename, object data)
    {
        if (!IsEnabled) return;
        EnsureCurrentDir();
        var yaml = _yamlSerializer.Serialize(data);
        File.WriteAllText(Path.Combine(GetCurrentDir(), SanitizeName(filename)), yaml);
    }

    public static void WriteLog(string filename, string content)
    {
        if (!IsEnabled) return;
        EnsureCurrentDir();
        File.WriteAllText(Path.Combine(GetCurrentDir(), SanitizeName(filename)), content);
    }

    public static void WriteBufStackTree(BufStack buf)
    {
        if (!IsEnabled) return;
        EnsureCurrentDir();
        File.WriteAllText(Path.Combine(GetCurrentDir(), "bufstack_tree.txt"), buf.StringTree());
    }

    public static void WriteHexDump(string filename, byte[] data, int offset, int length)
    {
        if (!IsEnabled) return;
        EnsureCurrentDir();
        var sb = new StringBuilder();
        int end = Math.Min(offset + length, data.Length);
        for (int i = offset; i < end; i += 16)
        {
            sb.Append($"{i:X8}: ");
            // Hex bytes
            for (int j = 0; j < 16; j++)
            {
                if (i + j < end)
                    sb.Append($"{data[i + j]:X2} ");
                else
                    sb.Append("   ");
                if (j == 7) sb.Append(' ');
            }
            sb.Append(" |");
            // ASCII
            for (int j = 0; j < 16 && i + j < end; j++)
            {
                byte b = data[i + j];
                sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
            }
            sb.AppendLine("|");
        }
        File.WriteAllText(Path.Combine(GetCurrentDir(), SanitizeName(filename)), sb.ToString());
    }

    public static void WriteLogToWadDir(string filename, string content)
    {
        if (!IsEnabled) return;
        var wadDir = GetWadDir();
        Directory.CreateDirectory(wadDir);
        File.WriteAllText(Path.Combine(wadDir, SanitizeName(filename)), content);
    }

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
