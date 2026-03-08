namespace GowEditor.Serialization;

/// WAD tag types used in God of War files
public enum WadTagType : ushort
{
    // Archive structure tags
    Header888 = 888,    // 0x0378 - Archive header start
    Header999 = 999,    // 0x03E7 - Archive header end
    Data666 = 666,      // 0x029A - Data section start

    // Metadata tags
    Rsrcs500 = 500,     // 0x01F4 - Resources list
    Variable24 = 24,    // 0x0018 - Variable data
    Inst30 = 30,        // 0x001E - Instance data (server kind data)
    GroupStart40 = 40,  // 0x0028 - Group start
    GroupEnd50 = 50,    // 0x0032 - Group end

    // TWK (Tweak) tags
    Twk113 = 113,       // 0x0071 - TWK configuration data
    TwkCombat114 = 114, // 0x0072 - TWK combat file
}

/// WAD tag header (32 bytes)
public struct WadTagHeader
{
    public ushort Tag;          // Tag ID
    public ushort Flags;        // Various flags
    public uint Size;           // Size of tag data (excluding header)
    public string Name;         // Resource name (24 bytes, null-terminated)

    public const int HeaderSize = 32;

    public static WadTagHeader Read(BufStack buf)
    {
        var header = new WadTagHeader
        {
            Tag = buf.ReadU16(),
            Flags = buf.ReadU16(),
            Size = buf.ReadU32(),
            Name = buf.ReadFixedString(24)
        };

        return header;
    }

    public WadTagType TagType => (WadTagType)Tag;

    public override string ToString()
    {
        return $"Tag[{Tag}(0x{Tag:X4})] Size={Size} Name={Name}";
    }
}

/// Represents a complete WAD tag with header and data (low-level parsing)
public class WadTagParsed
{
    public WadTagHeader Header { get; set; }
    public byte[] Data { get; set; } = Array.Empty<byte>();
    public List<WadTagParsed> Children { get; set; } = new();
    public string Name { get; set; } = string.Empty;
    public string? GroupEndName { get; set; }  // For GroupStart containers: name of the closing GroupEnd tag

    public static WadTagParsed Read(BufStack buf)
    {
        var startPos = buf.Position;
        DebugFlags.Write("WAD", DebugFlags.WadLoading, $"Reading tag at position 0x{startPos:X}");
        var header = WadTagHeader.Read(buf);
        DebugFlags.Write("WAD", DebugFlags.WadLoading, $"  Tag={header.Tag}(0x{header.Tag:X4}) Size={header.Size} Name={header.Name}");

        // Validate tag size to prevent overflow
        if (header.Size > int.MaxValue)
        {
            throw new InvalidDataException($"Tag size {header.Size} exceeds maximum allowed size ({int.MaxValue})");
        }

        // Special handling for zero-sized tags (EntityCount in GoW1, tag 24)
        // The Size field contains metadata (heap size) but there's no actual data to read
        bool isZeroSizedTag = header.Tag == (ushort)WadTagType.Variable24; // EntityCount in GoW1
        uint actualDataSize = isZeroSizedTag ? 0 : header.Size;

        if (isZeroSizedTag)
        {
            DebugFlags.Write("WAD", DebugFlags.WadLoading, $"  Zero-sized tag (EntityCount): size field={header.Size} is metadata, no data to read");
        }

        // Validate tag size doesn't exceed remaining buffer
        if (actualDataSize > buf.Remaining)
        {
            throw new InvalidDataException($"Tag size {actualDataSize} exceeds remaining buffer size ({buf.Remaining})");
        }

        var tag = new WadTagParsed
        {
            Header = header,
            Name = header.Name,
            Data = actualDataSize > 0 ? buf.ReadBytes((int)actualDataSize) : Array.Empty<byte>()
        };

        // Align to 16-byte boundary (from original Go code: alignToWadTag)
        // Go code: ((pos + 15) / 16) * 16
        // This rounds UP to the next 16-byte boundary
        var currentPos = buf.Position;
        var alignedPos = ((currentPos + 15) / 16) * 16;

        if (alignedPos != currentPos)
        {
            var padding = alignedPos - currentPos;
            DebugFlags.Write("WAD", DebugFlags.WadLoading, $"  Aligning: pos=0x{currentPos:X} → aligned=0x{alignedPos:X} (padding={padding})");
            buf.Seek(alignedPos);
        }
        else
        {
            DebugFlags.Write("WAD", DebugFlags.WadLoading, $"  Already aligned at 0x{currentPos:X}");
        }

        return tag;
    }

    /// Parse tag data recursively (for nested structures)
    public void ParseChildren()
    {
        if (Data.Length == 0)
            return;

        var buf = new BufStack(Data);

        try
        {
            while (buf.Remaining >= WadTagHeader.HeaderSize)
            {
                var child = WadTagParsed.Read(buf);
                Children.Add(child);

                // Recursively parse certain tag types
                if (child.Header.TagType == WadTagType.GroupStart40 ||
                    child.Header.TagType == WadTagType.Rsrcs500)
                {
                    child.ParseChildren();
                }
            }
        }
        catch (EndOfStreamException)
        {
            // Normal end of data
        }
    }

    public override string ToString()
    {
        return $"{Header} Name={Name} Children={Children.Count}";
    }
}
