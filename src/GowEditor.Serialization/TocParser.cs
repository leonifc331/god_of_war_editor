using System.Buffers.Binary;
using System.Text;

namespace GowEditor.Serialization;

public enum GowVersion { Unknown, GOW1, GOW2 }

public enum PakAddressMode { Index, Absolute }

public record TocEntry(string Name, long Size, int PakIndex, long ByteOffset);

public class TocParseResult
{
    public GowVersion Version { get; init; }
    public PakAddressMode AddressMode { get; init; }
    public List<TocEntry> Entries { get; init; } = [];
    public int MaxPakIndex { get; init; }
}

public static class TocParser
{
    private const int Gow1EntrySize = 24;
    private const int Gow2EntrySize = 36;
    private const long SectorSize = 0x800;
    private const long Gow2DvdDlSplitline = 10_000_000;

    public static TocParseResult Parse(byte[] data)
    {
        if (data.Length < 4)
            throw new InvalidDataException("TOC file too small");

        var version = data[2] != 0 ? GowVersion.GOW1 : GowVersion.GOW2;
        return version switch
        {
            GowVersion.GOW1 => ParseGow1(data),
            GowVersion.GOW2 => ParseGow2(data),
            _ => throw new InvalidDataException("Unknown GOW version")
        };
    }

    private static TocParseResult ParseGow1(byte[] data)
    {
        var entries = new List<TocEntry>();
        int maxPakIndex = 0;
        int pos = 0;

        while (pos + Gow1EntrySize <= data.Length)
        {
            if (data[pos] == 0)
                break;

            var name = ReadNullTerminatedString(data, pos, 12);
            var pakIndex = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 12));
            var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 16));
            var sectorOffset = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 20));
            var byteOffset = sectorOffset * SectorSize;

            if (pakIndex < 0 || pakIndex > 16)
                throw new InvalidDataException($"Unexpected PAK index {pakIndex} for entry '{name}' at offset 0x{pos:X}");

            entries.Add(new TocEntry(name, size, pakIndex, byteOffset));

            if (pakIndex > maxPakIndex)
                maxPakIndex = pakIndex;

            pos += Gow1EntrySize;
        }

        return new TocParseResult
        {
            Version = GowVersion.GOW1,
            AddressMode = PakAddressMode.Index,
            Entries = entries,
            MaxPakIndex = maxPakIndex,
        };
    }

    private static TocParseResult ParseGow2(byte[] data)
    {
        var fileCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0));

        if (fileCount > 100_000)
            throw new InvalidDataException($"Unreasonable GOW2 file count: {fileCount}");

        var entriesStart = 4;
        var entriesEnd = entriesStart + (int)(fileCount * Gow2EntrySize);
        if (entriesEnd > data.Length)
            throw new InvalidDataException("TOC file too small for declared entry count");

        // First pass: read entries and raw offsets
        var rawFiles = new List<(string Name, long Size, uint EntriesCount, uint EntriesStart)>();
        for (uint i = 0; i < fileCount; i++)
        {
            int entryPos = entriesStart + (int)(i * Gow2EntrySize);
            var name = ReadNullTerminatedString(data, entryPos, 24);
            var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entryPos + 24));
            var entriesCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entryPos + 28));
            var fileEntriesStart = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entryPos + 32));
            rawFiles.Add((name, size, entriesCount, fileEntriesStart));
        }

        // Read offsets array
        var offsetsArrayStart = entriesEnd;
        var allOffsets = new List<(string Name, long Size, long RawOffset)>();
        bool hasBigOffset = false;

        foreach (var (name, size, entriesCount, fileEntriesStartIdx) in rawFiles)
        {
            for (uint j = 0; j < entriesCount; j++)
            {
                int offsetPos = offsetsArrayStart + (int)(fileEntriesStartIdx + j) * 4;
                if (offsetPos + 4 > data.Length)
                    throw new InvalidDataException($"Offset array out of bounds for '{name}'");

                var rawOffset = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offsetPos));
                allOffsets.Add((name, size, rawOffset));

                if (rawOffset >= Gow2DvdDlSplitline)
                    hasBigOffset = true;
            }
        }

        var addressMode = hasBigOffset ? PakAddressMode.Index : PakAddressMode.Absolute;
        var entries = new List<TocEntry>();
        int maxPakIndex = 0;

        foreach (var (name, size, rawOffset) in allOffsets)
        {
            int pakIndex = (int)(rawOffset / Gow2DvdDlSplitline);
            long sectorOffset = rawOffset % Gow2DvdDlSplitline;
            long byteOffset = sectorOffset * SectorSize;

            entries.Add(new TocEntry(name, size, pakIndex, byteOffset));

            if (pakIndex > maxPakIndex)
                maxPakIndex = pakIndex;
        }

        return new TocParseResult
        {
            Version = GowVersion.GOW2,
            AddressMode = addressMode,
            Entries = entries,
            MaxPakIndex = maxPakIndex,
        };
    }

    private static string ReadNullTerminatedString(byte[] data, int offset, int maxLength)
    {
        int end = offset + maxLength;
        if (end > data.Length)
            end = data.Length;

        int len = 0;
        for (int i = offset; i < end; i++)
        {
            if (data[i] == 0)
                break;
            len++;
        }

        return Encoding.ASCII.GetString(data, offset, len);
    }
}
