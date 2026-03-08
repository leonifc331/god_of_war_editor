using System.Text;

namespace GowEditor.Serialization;

/// TWK (Tweak) file parser for God of War 1
/// TWK files store game configuration data as a hierarchical tree structure
public class Twk
{
    // Buffer size lookup table for data commands (0x20 | sizeIndex)
    private static readonly int[] BufferSizes = { 4, 0x20, 0x40, 0x100, 0x200, 0x400, 0x800, 0x1000 };

    public string Name { get; set; } = "";
    public bool MagicHeaderPresent { get; set; }
    public uint HeaderMagicUid { get; set; }
    public bool IsCombatFile { get; set; }
    public TwkNode Root { get; set; } = new TwkNode("/");

    public static Twk Parse(BufStack buf)
    {
        var twk = new Twk();

        // Check for magic header (0xfedcba98)
        if (buf.ReadU32(0) == 0xfedcba98)
        {
            twk.MagicHeaderPresent = true;
            twk.HeaderMagicUid = buf.ReadU32(4);
            buf.Seek(8);
        }

        ParseCommands(buf, twk);
        return twk;
    }

    public byte[] Marshal()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms, Encoding.ASCII);

        if (IsCombatFile)
        {
            writer.Write(HeaderMagicUid);
            var nameBytes = Encoding.ASCII.GetBytes(Name.PadRight(128, '\0'));
            writer.Write(nameBytes, 0, 128);

            var rootNode = GetOrCreatePath(Name);
            if (rootNode.Value != null)
            {
                writer.Write(rootNode.Value);
            }
            return ms.ToArray();
        }

        if (MagicHeaderPresent)
        {
            writer.Write(0xfedcba98u);
            writer.Write(HeaderMagicUid);
        }

        MarshalCommands(writer);
        return ms.ToArray();
    }

    private void MarshalCommands(BinaryWriter writer)
    {
        if (!string.IsNullOrEmpty(Name))
        {
            writer.Write((byte)0x80);
            WriteCString(writer, "/" + Name.TrimStart('/'));
        }

        var rootNode = GetOrCreatePath(Name);
        MarshalNode(writer, rootNode);

        writer.Write((byte)0x00);
    }

    private void MarshalNode(BinaryWriter writer, TwkNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Value != null)
            {
                int sizeIndex = GetSizeIndex(child.Value.Length);
                writer.Write((byte)(0x20 | sizeIndex));
                writer.Write(child.NameHash);
                writer.Write(child.Value);

                int expectedSize = BufferSizes[sizeIndex];
                int padding = expectedSize - child.Value.Length;
                if (padding > 0)
                {
                    writer.Write(new byte[padding]);
                }
            }
            else if (child.Children.Count > 0)
            {
                writer.Write((byte)0x10);
                WriteCString(writer, child.Name);
                MarshalNode(writer, child);
                writer.Write((byte)0x40);
            }
        }
    }

    private static int GetSizeIndex(int dataLength)
    {
        for (int i = 0; i < BufferSizes.Length; i++)
        {
            if (BufferSizes[i] >= dataLength)
                return i;
        }
        throw new InvalidOperationException($"Data length {dataLength} exceeds max buffer size");
    }

    private static void WriteCString(BinaryWriter writer, string s)
    {
        var bytes = Encoding.ASCII.GetBytes(s);
        writer.Write(bytes);
        writer.Write((byte)0);
    }

    private static void ParseCommands(BufStack buf, Twk twk)
    {
        var dirStack = new Stack<TwkNode>();
        TwkNode? directory = null;
        bool createdNode = false;

        while (buf.Remaining > 0)
        {
            byte cmd = buf.ReadU8();
            byte cmdFlags = (byte)(cmd & 0xF0);

            switch (cmdFlags)
            {
                case 0x00:
                    // End command
                    if (dirStack.Count != 0)
                    {
                        throw new InvalidDataException($"Non-empty directory stack on end: {dirStack.Count} items remaining");
                    }
                    return;

                case 0x80:
                    // Root path command - sets TWK name
                    if (twk.Name != "")
                    {
                        throw new InvalidDataException("Multiple root paths in TWK");
                    }
                    twk.Name = buf.ReadCString(0x100);
                    if (string.IsNullOrEmpty(twk.Name))
                    {
                        throw new InvalidDataException("Empty TWK root");
                    }
                    directory = twk.GetOrCreatePath(twk.Name);
                    createdNode = true;
                    break;

                case 0x10:
                    // Enter subdirectory
                    var subPath = buf.ReadCString(0x100);
                    if (directory == null)
                    {
                        throw new InvalidDataException("Subdirectory command before root path");
                    }
                    dirStack.Push(directory);
                    directory = directory.GetOrCreateChild(subPath);
                    break;

                case 0x40:
                    // Exit subdirectory (go to parent)
                    if (dirStack.Count == 0)
                    {
                        throw new InvalidDataException("Directory stack underflow");
                    }
                    directory = dirStack.Pop();
                    break;

                case 0x20:
                    // Data field command
                    if (!createdNode || directory == null)
                    {
                        throw new InvalidDataException("Data command without node");
                    }

                    uint nameHash = buf.ReadU32();
                    int sizeIndex = cmd & 0x0F;
                    int dataSize = BufferSizes[sizeIndex];

                    string unhashedName = TwkHasher.UnhashNodeName(nameHash);
                    var dataBuf = buf.SubBuf(unhashedName, buf.Position, dataSize);
                    byte[] data = buf.ReadBytes(dataSize);

                    var fieldNode = new TwkNode(unhashedName)
                    {
                        Value = data,
                        NameHash = nameHash,
                        ValueBuf = dataBuf
                    };
                    directory.Children.Add(fieldNode);
                    break;

                default:
                    throw new InvalidDataException($"Unknown TWK command: 0x{cmd:X2} at position 0x{buf.Position - 1:X}");
            }
        }
    }

    private TwkNode GetOrCreatePath(string path)
    {
        path = path.TrimStart('/').TrimEnd('/');
        if (string.IsNullOrEmpty(path))
        {
            return Root;
        }

        var parts = path.Split('/');
        var node = Root;
        foreach (var part in parts)
        {
            node = node.GetOrCreateChild(part);
        }
        return node;
    }
}

/// Hash/Unhash utility for TWK node names.
/// Uses the same algorithm as God of War game: hash = hash * 127 + byte(c)
public static class TwkHasher
{
    private static readonly Dictionary<uint, string> _knownHashes = new();
    private static readonly HashSet<uint> _preloadedHashes = new();  // Hashes loaded from dump files
    private static bool _initialized = false;
    private static string? _stringsFilePath = null;  // Path to strings.dump.txt for saving dirty file

    /// Compute hash for a string using GoW algorithm
    /// hash = hash * 127 + byte(c) for each character
    public static uint HashNodeName(string str, uint initial = 0)
    {
        // Handle @hash(XXXXXXXX) format
        if (initial == 0 && str.StartsWith("@hash(") && str.EndsWith(")"))
        {
            var hexPart = str.Substring(6, str.Length - 7);
            if (uint.TryParse(hexPart, System.Globalization.NumberStyles.HexNumber, null, out var hash))
            {
                return hash;
            }
        }

        uint h = initial;
        foreach (char c in str)
        {
            h = h * 127 + (byte)c;
        }
        return h;
    }

    /// Try to reverse hash to string.
    /// First checks known hashes, then tries to generate if result is printable ASCII.
    public static string UnhashNodeName(uint hash)
    {
        if (hash == 0)
        {
            return "";
        }

        // Check known hashes first
        if (_knownHashes.TryGetValue(hash, out var known))
        {
            return known;
        }

        // Try to generate unhash
        var unhashed = UnhashGenerate(hash);

        // Check if result is printable ASCII
        foreach (char c in unhashed)
        {
            if (c < 0x20 || c >= 0x80)
            {
                return $"@hash({hash:x8})";
            }
        }

        return unhashed;
    }

    /// Generate reverse hash by dividing by 127
    private static string UnhashGenerate(uint hash)
    {
        var sb = new StringBuilder();
        while (hash != 0)
        {
            sb.Insert(0, (char)(hash % 127));
            hash /= 127;
        }
        return sb.ToString();
    }

    /// Remember a string's hash for future lookups
    public static void RememberHash(string str)
    {
        if (str.StartsWith("@hash("))
        {
            return;
        }
        _knownHashes[HashNodeName(str, 0)] = str;
    }

    /// Load hashes from a dump file in format: hash:initial:string
    public static void LoadHashesDump(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#"))
            {
                continue;
            }

            var parts = line.Split(':', 3);
            if (parts.Length != 3)
            {
                continue;
            }

            if (!uint.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out var hash))
            {
                continue;
            }

            if (!uint.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out var init))
            {
                continue;
            }

            var str = parts[2];

            // Only store if initial is 0 (primary hash)
            if (init == 0)
            {
                _knownHashes[hash] = str;
                _preloadedHashes.Add(hash);  // Mark as preloaded
            }
        }
    }

    /// Load strings from a file, one per line, and remember their hashes
    public static void LoadStringsDump(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        // Store path for later dirty file saving
        _stringsFilePath = path;

        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#"))
            {
                continue;
            }

            var str = line.TrimEnd('\r', '\n');
            var hash = HashNodeName(str, 0);
            _knownHashes[hash] = str;
            _preloadedHashes.Add(hash);  // Mark as preloaded

            var upperHash = HashNodeName(str.ToUpper(), 0);
            _knownHashes[upperHash] = str.ToUpper();
            _preloadedHashes.Add(upperHash);  // Mark as preloaded
        }
    }

    /// Initialize hash tables from default locations.
    /// Throws if hash files are not found.
    public static void Initialize(string? basePath = null)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        var searchPaths = new List<string>();

        if (!string.IsNullOrEmpty(basePath))
        {
            searchPaths.Add(basePath);
        }

        // Packaged location (next to executable)
        searchPaths.Add(Path.Combine(AppContext.BaseDirectory, "Data"));

        // Development: current directory and parent directories
        var currentDir = Directory.GetCurrentDirectory();
        searchPaths.Add(currentDir);

        for (int i = 0; i < 8; i++)
        {
            var parentDir = Path.GetDirectoryName(currentDir);
            if (parentDir != null && parentDir != currentDir)
            {
                currentDir = parentDir;
                searchPaths.Add(currentDir);
            }
        }

        string? foundHashesPath = null;
        string? foundStringsPath = null;

        foreach (var searchPath in searchPaths)
        {
            var hashesPath = Path.Combine(searchPath, "hashes.dump.txt");
            var stringsPath = Path.Combine(searchPath, "strings.dump.txt");

            if (foundHashesPath == null && File.Exists(hashesPath))
            {
                foundHashesPath = hashesPath;
            }

            if (foundStringsPath == null && File.Exists(stringsPath))
            {
                foundStringsPath = stringsPath;
            }

            if (foundHashesPath != null && foundStringsPath != null)
            {
                break;
            }
        }

        // Require at least one hash file
        if (foundHashesPath == null && foundStringsPath == null)
        {
            var searchedPaths = string.Join("\n  ", searchPaths);
            throw new FileNotFoundException(
                $"[TWK] ERROR: Could not find hashes.dump.txt or strings.dump.txt in any of:\n  {searchedPaths}");
        }

        if (foundHashesPath != null)
        {
            LoadHashesDump(foundHashesPath);
        }

        if (foundStringsPath != null)
        {
            LoadStringsDump(foundStringsPath);
        }

        if (_knownHashes.Count == 0)
        {
            throw new InvalidOperationException("[TWK] ERROR: Hash files loaded but no hashes were parsed!");
        }
    }

    /// Try to lookup a hash, returns null if not found
    public static string? TryUnhash(uint hash)
    {
        if (hash == 0) return null;
        if (_knownHashes.TryGetValue(hash, out var known))
            return known;
        return null;
    }

    /// Register multiple strings from game data (animation clips, joint names, etc.)
    /// Used by parsers to auto-populate the hash table with known strings.
    public static void RegisterStringsFromGameData(IEnumerable<string> strings)
    {
        foreach (var str in strings)
        {
            if (string.IsNullOrEmpty(str) || str.StartsWith("@hash("))
                continue;

            var trimmed = str.Trim('\0', ' ');
            if (trimmed.Length == 0)
                continue;

            // Register original and uppercase
            RememberHash(trimmed);
        }
    }

    /// Save NEW strings discovered during import to strings.dirty.txt.
    /// Only includes strings that weren't in the original strings.dump.txt.
    /// Saves next to the strings.dump.txt file. Does nothing if no new strings.
    public static void SaveNewStrings()
    {
        // Get only NEW strings (not in preloaded set)
        var newStrings = _knownHashes
            .Where(kv => !_preloadedHashes.Contains(kv.Key))
            .Select(kv => kv.Value)
            .Where(s => !string.IsNullOrEmpty(s) && !s.StartsWith("@hash("))
            .Distinct()
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (newStrings.Count == 0)
        {
            Console.WriteLine("[TwkHasher] No new strings discovered during import");
            return;
        }

        // Determine output path - next to strings.dump.txt
        string outputPath;
        if (!string.IsNullOrEmpty(_stringsFilePath))
        {
            var dir = Path.GetDirectoryName(_stringsFilePath) ?? ".";
            outputPath = Path.Combine(dir, "strings.dirty.txt");
        }
        else
        {
            outputPath = "strings.dirty.txt";
        }

        using var writer = new StreamWriter(outputPath, false, Encoding.UTF8);
        writer.WriteLine($"# New strings discovered during import ({newStrings.Count} entries)");
        writer.WriteLine($"# Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        writer.WriteLine($"# Merge these into strings.dump.txt to improve hash resolution");
        writer.WriteLine();

        foreach (var str in newStrings)
        {
            writer.WriteLine(str);
        }

        Console.WriteLine($"[TwkHasher] Saved {newStrings.Count} new strings to {outputPath}");
    }
}

/// A node in the TWK tree structure
public class TwkNode
{
    public string Name { get; set; }
    public uint NameHash { get; set; }
    public byte[]? Value { get; set; }
    public BufStack? ValueBuf { get; set; }
    public List<TwkNode> Children { get; set; } = new();

    public TwkNode(string name)
    {
        Name = name;
        NameHash = TwkHasher.HashNodeName(name);
    }

    public TwkNode GetOrCreateChild(string name)
    {
        var existing = Children.FirstOrDefault(c => c.Name == name);
        if (existing != null)
        {
            return existing;
        }

        var child = new TwkNode(name);
        Children.Add(child);
        return child;
    }

    public TwkNode? FindChild(string name)
    {
        return Children.FirstOrDefault(c => c.Name == name);
    }

    public bool IsDirectory => Value == null && Children.Count > 0;
    public bool IsValue => Value != null;

    // Value interpretation helpers
    public int GetInt32() => Value != null && Value.Length >= 4
        ? BitConverter.ToInt32(Value, 0) : 0;

    public float GetFloat() => Value != null && Value.Length >= 4
        ? BitConverter.ToSingle(Value, 0) : 0f;

    public bool GetBool() => Value != null && Value.Length >= 1 && Value[0] != 0;

    public string GetString()
    {
        if (Value == null) return "";
        var nullIndex = Array.IndexOf(Value, (byte)0);
        var length = nullIndex >= 0 ? nullIndex : Value.Length;
        return Encoding.ASCII.GetString(Value, 0, length);
    }

    /// Recursively counts all nodes
    public int CountAll()
    {
        int count = 1;
        foreach (var child in Children)
        {
            count += child.CountAll();
        }
        return count;
    }

    /// Recursively counts value nodes (leaf nodes with data)
    public int CountValues()
    {
        int count = IsValue ? 1 : 0;
        foreach (var child in Children)
        {
            count += child.CountValues();
        }
        return count;
    }
}
