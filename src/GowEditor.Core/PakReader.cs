using GowEditor.Serialization;

namespace GowEditor.Core;

public class PakReader : IDisposable
{
    private readonly Stream[] _streams;
    private readonly long[] _sizes;
    private readonly PakAddressMode _addressMode;

    public PakReader(Stream[] streams, long[] sizes, PakAddressMode addressMode)
    {
        _streams = streams;
        _sizes = sizes;
        _addressMode = addressMode;
    }

    public byte[] ReadEntry(int pakIndex, long byteOffset, long length)
    {
        return _addressMode switch
        {
            PakAddressMode.Index => ReadIndexed(pakIndex, byteOffset, length),
            PakAddressMode.Absolute => ReadAbsolute(byteOffset, length),
            _ => throw new InvalidOperationException($"Unknown address mode: {_addressMode}")
        };
    }

    private byte[] ReadIndexed(int pakIndex, long byteOffset, long length)
    {
        if (pakIndex < 0 || pakIndex >= _streams.Length)
            throw new ArgumentOutOfRangeException(nameof(pakIndex),
                $"PAK index {pakIndex} out of range (have {_streams.Length} PAK files)");

        var stream = _streams[pakIndex];
        if (byteOffset + length > _sizes[pakIndex])
            throw new InvalidDataException(
                $"Read past end of PAK{pakIndex + 1}: offset 0x{byteOffset:X} + length 0x{length:X} > size 0x{_sizes[pakIndex]:X}");

        var buffer = new byte[length];
        stream.Seek(byteOffset, SeekOrigin.Begin);
        stream.ReadExactly(buffer);
        return buffer;
    }

    private byte[] ReadAbsolute(long absoluteOffset, long length)
    {
        var buffer = new byte[length];
        int bufferPos = 0;
        long remaining = length;
        long currentOffset = absoluteOffset;

        for (int i = 0; i < _streams.Length && remaining > 0; i++)
        {
            if (currentOffset < _sizes[i])
            {
                long available = _sizes[i] - currentOffset;
                long toRead = Math.Min(remaining, available);

                _streams[i].Seek(currentOffset, SeekOrigin.Begin);
                _streams[i].ReadExactly(buffer, bufferPos, (int)toRead);

                bufferPos += (int)toRead;
                remaining -= toRead;
                currentOffset = 0;
            }
            else
            {
                currentOffset -= _sizes[i];
            }
        }

        if (remaining > 0)
            throw new InvalidDataException(
                $"Read past end of PAK array: offset 0x{absoluteOffset:X} + length 0x{length:X}");

        return buffer;
    }

    public void Dispose()
    {
        foreach (var stream in _streams)
            stream.Dispose();
    }
}
