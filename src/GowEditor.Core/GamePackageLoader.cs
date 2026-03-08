using GowEditor.Serialization;

namespace GowEditor.Core;

public abstract class GamePackageLoader
{
    public abstract IEnumerable<PackageFile> EnumerateFiles();

    public static GamePackageLoader FromPath(string path)
    {
        if (Directory.Exists(path))
        {
            var tocPath = FindTocInDirectory(path);
            if (tocPath != null)
                return new TocPackageLoader(new DiskFileSystem(), tocPath);
            return new DirectoryPackageLoader(path);
        }

        if (File.Exists(path))
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".wad" => new SingleFilePackageLoader(path),
                ".toc" or ".bin" => new TocPackageLoader(new DiskFileSystem(), path),
                ".iso" => throw new NotImplementedException("ISO loading not implemented"),
                _ => throw new ArgumentException($"Unknown file extension: {ext}")
            };
        }

        throw new ArgumentException($"Path not found: {path}");
    }

    private static string? FindTocInDirectory(string dir)
    {
        foreach (var name in new[] { "GODOFWAR.TOC", "GODOFWAR.BIN" })
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}

public class DirectoryPackageLoader : GamePackageLoader
{
    private readonly string _path;

    public DirectoryPackageLoader(string path)
    {
        _path = path;
    }

    public override IEnumerable<PackageFile> EnumerateFiles()
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        foreach (var file in Directory.EnumerateFiles(_path, "*.wad", options))
        {
            yield return new DiskPackageFile(file);
        }
    }
}

public class SingleFilePackageLoader : GamePackageLoader
{
    private readonly string _path;

    public SingleFilePackageLoader(string path)
    {
        _path = path;
    }

    public override IEnumerable<PackageFile> EnumerateFiles()
    {
        yield return new DiskPackageFile(_path);
    }
}

public class TocPackageLoader : GamePackageLoader, IDisposable
{
    private readonly TocParseResult _tocResult;
    private readonly PakReader _pakReader;

    public TocPackageLoader(IFileSystem fs, string tocPath)
    {
        var tocData = ReadAllBytes(fs, tocPath);
        _tocResult = TocParser.Parse(tocData);

        Console.WriteLine($"[TOC] Parsed {_tocResult.Version} TOC: {_tocResult.Entries.Count} entries, " +
            $"address mode: {_tocResult.AddressMode}, max PAK index: {_tocResult.MaxPakIndex}");

        var pakPaths = ResolvePakPaths(fs, tocPath);
        var streams = new Stream[pakPaths.Length];
        var sizes = new long[pakPaths.Length];

        for (int i = 0; i < pakPaths.Length; i++)
        {
            streams[i] = fs.OpenRead(pakPaths[i]);
            sizes[i] = fs.GetFileSize(pakPaths[i]);
            Console.WriteLine($"[TOC] Opened PAK: {Path.GetFileName(pakPaths[i])} ({sizes[i]:N0} bytes)");
        }

        _pakReader = new PakReader(streams, sizes, _tocResult.AddressMode);
    }

    public override IEnumerable<PackageFile> EnumerateFiles()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _tocResult.Entries)
        {
            if (seen.Add(entry.Name))
            {
                yield return new TocPackageFile(
                    entry.Name, _pakReader, entry.PakIndex, entry.ByteOffset, entry.Size);
            }
        }
    }

    public void Dispose() => _pakReader.Dispose();

    private static byte[] ReadAllBytes(IFileSystem fs, string path)
    {
        using var stream = fs.OpenRead(path);
        var data = new byte[fs.GetFileSize(path)];
        stream.ReadExactly(data);
        return data;
    }

    private string[] ResolvePakPaths(IFileSystem fs, string tocPath)
    {
        var dir = Path.GetDirectoryName(tocPath) ?? ".";
        var tocName = Path.GetFileName(tocPath).ToUpperInvariant();

        var policies = GetNamingPolicies(tocName);

        foreach (var (prefix, suffix, useIndexing) in policies)
        {
            if (useIndexing)
            {
                var paths = new List<string>();
                for (int i = 1; ; i++)
                {
                    var pakName = $"{prefix}{i}{suffix}";
                    var pakPath = ResolvePathCaseInsensitive(dir, pakName);
                    if (pakPath == null || !fs.FileExists(pakPath))
                        break;
                    paths.Add(pakPath);
                }

                if (paths.Count > 0 && paths.Count > _tocResult.MaxPakIndex)
                {
                    Console.WriteLine($"[TOC] Using naming policy: {prefix}N{suffix} ({paths.Count} PAK files)");
                    return paths.ToArray();
                }
            }
            else
            {
                var pakName = $"{prefix}{suffix}";
                var pakPath = ResolvePathCaseInsensitive(dir, pakName);
                if (pakPath != null && fs.FileExists(pakPath))
                {
                    Console.WriteLine($"[TOC] Using naming policy: {pakName} (single PAK)");
                    return [pakPath];
                }
            }
        }

        throw new FileNotFoundException(
            $"Could not find PAK files for TOC at '{tocPath}'. " +
            $"Expected PART1.PAK or DATA1.BIN in '{dir}'");
    }

    private static string? ResolvePathCaseInsensitive(string dir, string fileName)
    {
        var exact = Path.Combine(dir, fileName);
        if (File.Exists(exact))
            return exact;
        // On case-sensitive filesystems (Linux), try a case-insensitive directory scan
        try
        {
            var match = Directory.EnumerateFiles(dir)
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));
            return match;
        }
        catch { return null; }
    }

    private static List<(string Prefix, string Suffix, bool UseIndexing)> GetNamingPolicies(string tocName)
    {
        return tocName switch
        {
            "GODOFWAR.TOC" =>
            [
                ("PART", ".PAK", true),
            ],
            "GODOFWAR.BIN" =>
            [
                ("DATA", ".BIN", true),
                ("GOW", ".DAT", false),
                ("GOW2", ".DAT", false),
            ],
            _ => throw new ArgumentException($"Unknown TOC filename: {tocName}")
        };
    }
}
