namespace GowEditor.Serialization;

using System;
using System.Collections.Generic;
using System.IO;

/// WAD tag types used in God of War files
public enum WadTagType : ushort
{
    // --- GoW 1 Tags ---
    // Archive structure tags
    Header888 = 888,    // 0x0378 - Archive header start
    Header999 = 999,    // 0x03E7 - Archive header end
    Data666 = 666,      // 0x029A - Data section start

    // Metadata tags
    Rsrcs500 = 500,     // 0x01F4 - Resources list
    Variable24 = 24,    // 0x0018 - Variable data (EntityCount in GoW1)
    Inst30 = 30,        // 0x001E - Instance data (server kind data)
    GroupStart40 = 40,  // 0x0028 - Group start
    GroupEnd50 = 50,    // 0x0032 - Group end

    // TWK (Tweak) tags
    Twk113 = 113,       // 0x0071 - TWK configuration data
    TwkCombat114 = 114, // 0x0072 - TWK combat file

    // --- GoW 2 Tags ---
    Gow2EntityCount0 = 0,     // 0x0000 - Entity Count (Equivalent to GoW1's Variable24)
    Gow2ServerInstance1 = 1,  // 0x0001 - File data packet / Server instance
    Gow2GroupStart2 = 2,      // 0x0002 - File group start
    Gow2GroupEnd3 = 3,        // 0x0003 - File group end
    
    Gow2Twk11 = 11,           // 0x000B - Tweak tag (unk 4 bytes)
    Gow2Twk12 = 12,           // 0x000C - Tweak templates
    Gow2Twk13 = 13,           // 0x000D - Map string to tweak template offset
    Gow2Twk14 = 14,           // 0x000E - Map string to tweak template offset / import-export
    Gow2Twk15 = 15,           // 0x000F - Map hash to string
    Gow2Twk16 = 16,           // 0x0010 - Description of tweak template fields
    
    Gow2HeaderPop19 = 19,     // 0x0013 - Header pop
    Gow2HeaderStart21 = 21,   // 0x0015 - Header start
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

        // Special handling for zero-sized tags
        // The Size field contains metadata (heap size) but there's no actual data to read
        // GoW1 uses 24, GoW2 uses 0
        bool isZeroSizedTag = header.Tag == (ushort)WadTagType.Variable24 || 
                              header.Tag == (ushort)WadTagType.Gow2EntityCount0;
        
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

        // Align to 16-byte boundary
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

                // Recursively parse certain tag types (Added Gow2GroupStart2)
                if (child.Header.TagType == WadTagType.GroupStart40 ||
                    child.Header.TagType == WadTagType.Gow2GroupStart2 ||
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
