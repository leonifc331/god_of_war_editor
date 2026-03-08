using System.Text;

namespace GowEditor.Serialization;

/// Hierarchical buffer stack for parsing and visualization.
/// Tracks parent-child relationships between parsed regions.
public class BufStack
{
    private readonly byte[] _data;
    private readonly BufStack? _parent;
    private readonly int _relativeOffset;  // Offset relative to parent
    private readonly int _absoluteOffset;  // Offset in root buffer
    private int _size;  // Size of this buffer region (0 = not set yet)
    private int _position;  // Current read position (relative to this buffer's start)
    private readonly List<BufStack> _children = new();
    private readonly string _kind;

    public int Position => _position;
    public int Length => _size;  // Length is the size of THIS buffer, not root
    public int Remaining => _size - _position;
    public int Size => _size;
    public int RelativeOffset => _relativeOffset;
    public int AbsoluteOffset => _absoluteOffset;
    public BufStack? Parent => _parent;
    public string Kind => _kind;
    public IReadOnlyList<BufStack> Children => _children;

    // Root constructor
    public BufStack(byte[] data, string kind = "Root")
    {
        _data = data;
        _parent = null;
        _relativeOffset = 0;
        _absoluteOffset = 0;
        _size = data.Length;
        _position = 0;
        _kind = kind;
    }

    public BufStack(ReadOnlySpan<byte> data, string kind = "Root")
    {
        _data = data.ToArray();
        _parent = null;
        _relativeOffset = 0;
        _absoluteOffset = 0;
        _size = _data.Length;
        _position = 0;
        _kind = kind;
    }

    // Private constructor for sub-buffers
    private BufStack(byte[] data, BufStack parent, int relativeOffset, int absoluteOffset, string kind)
    {
        _data = data;
        _parent = parent;
        _relativeOffset = relativeOffset;
        _absoluteOffset = absoluteOffset;
        _size = 0;  // Not set yet - call SetSize() or Expand()
        _position = 0;
        _kind = kind;
    }

    /// Create a sub-buffer at a specific offset relative to this buffer's start
    public BufStack SubBuf(string kind, int offset, int size = 0)
    {
        if (_size == 0)
            throw new InvalidOperationException($"Cannot create sub-buffer from buffer '{_kind}' with size == 0");

        if (offset < 0 || offset > _size)
            throw new ArgumentOutOfRangeException(nameof(offset),
                $"Sub-buffer offset {offset} out of range [0, {_size}] for buffer '{_kind}'");

        var absoluteOffset = _absoluteOffset + offset;
        var child = new BufStack(_data, this, offset, absoluteOffset, kind);
        if (size > 0)
            child.SetSize(size);
        _children.Add(child);
        return child;
    }

    /// Set or change the name/kind of this buffer
    public void SetName(string name)
    {
        // This is a hack to modify the readonly field, but it's necessary for compatibility
        // In the future, we should refactor to make _kind mutable
        var field = typeof(BufStack).GetField("_kind", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        field?.SetValue(this, name);
    }

    /// Set explicit size for this buffer region
    public BufStack SetSize(int size)
    {
        if (size < 0)
            throw new ArgumentOutOfRangeException(nameof(size));

        if (_parent != null && _relativeOffset + size > _parent._size)
            throw new ArgumentOutOfRangeException(nameof(size),
                $"Size {size} at offset {_relativeOffset} exceeds parent size {_parent._size} for buffer '{_kind}'");

        _size = size;
        return this;
    }

    /// Expand this buffer to fill parent's remaining space
    public BufStack Expand()
    {
        if (_parent == null)
            throw new InvalidOperationException("Cannot expand root buffer");

        if (_parent._size == 0)
            throw new InvalidOperationException($"Cannot expand buffer '{_kind}': parent '{_parent._kind}' has size == 0");

        _size = _parent._size - _relativeOffset;
        return this;
    }

    /// Seek to absolute position within this buffer
    public void Seek(int position)
    {
        if (position < 0 || position > _size)
            throw new ArgumentOutOfRangeException(nameof(position),
                $"Position {position} out of range [0, {_size}] for buffer '{_kind}'");
        _position = position;
    }

    /// Skip bytes relative to current position
    public void Skip(int count)
    {
        _position += count;
        if (_position > _size)
            throw new EndOfStreamException($"Tried to skip past end of buffer '{_kind}' (pos={_position}, size={_size})");
    }

    // Read primitives
    public byte ReadU8()
    {
        if (_position >= _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (pos={_position}, size={_size})");
        return _data[_absoluteOffset + _position++];
    }

    public byte ReadU8(int offset)
    {
        if (offset >= _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (offset={offset}, size={_size})");
        return _data[_absoluteOffset + offset];
    }

    public sbyte ReadI8()
    {
        return (sbyte)ReadU8();
    }

    public ushort ReadU16()
    {
        if (_position + 2 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (pos={_position}, size={_size})");
        var value = BitConverter.ToUInt16(_data, _absoluteOffset + _position);
        _position += 2;
        return value;
    }

    public ushort ReadU16(int offset)
    {
        if (offset + 2 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (offset={offset}, size={_size})");
        return BitConverter.ToUInt16(_data, _absoluteOffset + offset);
    }

    public short ReadI16()
    {
        return (short)ReadU16();
    }

    public short ReadI16(int offset)
    {
        return (short)ReadU16(offset);
    }

    public uint ReadU32()
    {
        if (_position + 4 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (pos={_position}, size={_size})");
        var value = BitConverter.ToUInt32(_data, _absoluteOffset + _position);
        _position += 4;
        return value;
    }

    public uint ReadU32(int offset)
    {
        if (offset + 4 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (offset={offset}, size={_size})");
        return BitConverter.ToUInt32(_data, _absoluteOffset + offset);
    }

    public int ReadI32()
    {
        return (int)ReadU32();
    }

    public int ReadI32(int offset)
    {
        return (int)ReadU32(offset);
    }

    public ulong ReadU64()
    {
        if (_position + 8 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (pos={_position}, size={_size})");
        var value = BitConverter.ToUInt64(_data, _absoluteOffset + _position);
        _position += 8;
        return value;
    }

    public float ReadF32()
    {
        if (_position + 4 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (pos={_position}, size={_size})");
        var value = BitConverter.ToSingle(_data, _absoluteOffset + _position);
        _position += 4;
        return value;
    }

    public float ReadF32(int offset)
    {
        if (offset + 4 > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (offset={offset}, size={_size})");
        return BitConverter.ToSingle(_data, _absoluteOffset + offset);
    }

    public System.Numerics.Vector4 ReadVec4()
    {
        return new System.Numerics.Vector4(ReadF32(), ReadF32(), ReadF32(), ReadF32());
    }

    public System.Numerics.Vector4 ReadVec4(int offset)
    {
        var saved = _position;
        Seek(offset);
        var result = ReadVec4();
        Seek(saved);
        return result;
    }

    public byte[] ReadBytes(int offset, int count)
    {
        if (offset + count > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (offset={offset}, count={count}, size={_size})");
        var result = new byte[count];
        Array.Copy(_data, _absoluteOffset + offset, result, 0, count);
        return result;
    }

    public string ReadString(int length)
    {
        return ReadFixedString(length);
    }

    /// Read fixed-size byte array
    public byte[] ReadBytes(int count)
    {
        if (_position + count > _size)
            throw new EndOfStreamException($"Buffer '{_kind}': tried to read past end (pos={_position}, size={_size})");
        var result = new byte[count];
        Array.Copy(_data, _absoluteOffset + _position, result, 0, count);
        _position += count;
        return result;
    }

    /// Read null-terminated string
    public string ReadCString(int maxLength = 256)
    {
        var start = _absoluteOffset + _position;
        var end = start;
        var limit = _absoluteOffset + Math.Min(_size, _position + maxLength);
        while (end < _data.Length && end < limit && _data[end] != 0)
        {
            end++;
        }
        var str = Encoding.ASCII.GetString(_data, start, end - start);
        _position += (end - start) + 1; // Skip null terminator
        return str;
    }

    /// Read fixed-size string (null-padded)
    public string ReadFixedString(int length)
    {
        var bytes = ReadBytes(length);
        var nullIndex = Array.IndexOf(bytes, (byte)0);
        if (nullIndex >= 0)
        {
            return Encoding.ASCII.GetString(bytes, 0, nullIndex);
        }
        return Encoding.ASCII.GetString(bytes);
    }


    /// Generate hierarchical buffer visualization
    public string StringTree()
    {
        return StringTreeRecursive(0);
    }

    private string StringTreeRecursive(int pad)
    {
        var sPad = new string(' ', pad * 3);
        var sb = new StringBuilder();

        // Print this buffer
        sb.AppendLine($"{sPad}{this}");

        if (_children.Count == 0)
            return sb.ToString();

        int pos = 0;
        for (int i = 0; i < _children.Count; i++)
        {
            var child = _children[i];

            // Check for gap before this child
            if (pos >= 0 && child._relativeOffset > pos)
            {
                var gapSize = child._relativeOffset - pos;
                sb.AppendLine($"{sPad}.  gap [o:0x{pos:X},s:0x{gapSize:X},ao:0x{_absoluteOffset + pos:X},ae:0x{child._absoluteOffset:X}]");
            }

            // Recursively print child
            sb.Append(child.StringTreeRecursive(pad + 1));

            // Update position
            if (child._size != 0)
            {
                pos = child._relativeOffset + child._size;
            }
            else
            {
                sb.AppendLine($"{sPad}.  !! no size child broke flow");
                pos = -1;
            }

            // Check for overlap or overflow
            if (child._size > 0)
            {
                int end = child._relativeOffset + child._size;
                if (i == _children.Count - 1)
                {
                    // Last child - check overflow
                    if (_size > 0 && end > _size)
                    {
                        sb.AppendLine($"{sPad}. [OVERGROW]");
                    }
                }
                else
                {
                    // Not last child - check overlap with next
                    if (end > _children[i + 1]._relativeOffset)
                    {
                        sb.AppendLine($"{sPad}. [OVERLAP]");
                    }
                }
            }
        }

        // Check for gap at end
        if (pos >= 0 && pos < _size)
        {
            var gapSize = _size - pos;
            sb.AppendLine($"{sPad}.  gap [o:0x{pos:X},s:0x{gapSize:X},ao:0x{_absoluteOffset + pos:X},ae:0x{_absoluteOffset + _size:X}]");
        }

        return sb.ToString();
    }

    public override string ToString()
    {
        // Get first 8 bytes as hex preview
        var hexPreview = "";
        if (_absoluteOffset < _data.Length)
        {
            var previewLen = Math.Min(8, Math.Min(_size, _data.Length - _absoluteOffset));
            if (previewLen > 0)
            {
                var bytes = new byte[previewLen];
                Array.Copy(_data, _absoluteOffset, bytes, 0, previewLen);
                hexPreview = " [" + string.Join(" ", bytes.Select(b => $"{b:X2}")) + "]";
            }
        }

        return $"{_kind} [o:0x{_relativeOffset:X},s:0x{_size:X},ao:0x{_absoluteOffset:X},ae:0x{_absoluteOffset + _size:X}]{hexPreview}";
    }
}
