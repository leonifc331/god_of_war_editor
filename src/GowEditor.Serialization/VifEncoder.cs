using System.Numerics;

namespace GowEditor.Serialization;

/// Low-level VIF/UNPACK binary encoder for PS2 VU1 mesh data.
/// Handles fixed-point conversion, VIF command generation, and metadata block construction.
public class VifEncoder
{
    // VIF UNPACK opcodes
    private const byte UNPACK_V2_16 = 0x65; // 2 components, 16-bit signed
    private const byte UNPACK_V2_32 = 0x64; // 2 components, 32-bit signed
    private const byte UNPACK_V3_8  = 0x6A; // 3 components, 8-bit signed
    private const byte UNPACK_V4_32 = 0x6C; // 4 components, 32-bit
    private const byte UNPACK_V4_16 = 0x6D; // 4 components, 16-bit signed
    private const byte UNPACK_V4_8  = 0x6E; // 4 components, 8-bit

    // VIF UNPACK immediate encoding: bits [15]=FLG (add TOPS to ADDR), [14]=USN (unsigned), [9:0]=ADDR
    private const uint VIF_USN = 0x4000;
    private const uint VIF_FLG = 0x8000;
    private const uint VIF_ADDR_MASK = 0x3FF;

    // VIF command bases
    public const uint VIF_NOP   = 0x00000000;
    public const uint VIF_MSCAL = 0x14000000;
    public const uint VIF_STCYCL = 0x01000000;
    public const uint VIF_STMOD = 0x05000000;
    public const uint VIF_STROW = 0x30000000;

    // Metadata block flags
    private const byte META_LAST_BLOCK  = 0x80;
    private const byte META_FIRST_BLOCK = 0x40;
    private const byte META_SINGLE_CHUNK = 0x80;

    // GIF tag configurations: NREG = number of GS register descriptors per vertex
    // CL=4: UV+Normal+Color+Position → textured (NREG=4, PRIM=0x2E)
    // CL=3 with UV: UV+Color+Position → textured (NREG=3, PRIM=0x2E)
    // CL=3 no UV: Normal+Color+Position → untextured (NREG=3, PRIM=0x26)
    // CL=2: Color+Position → untextured (NREG=2, PRIM=0x26)
    private const byte GIF_PRIM_TEXTURED   = 0x2E;
    private const byte GIF_PRIM_UNTEXTURED = 0x26;

    private readonly BinaryWriter _writer;
    private readonly MemoryStream _ms;

    public VifEncoder(BinaryWriter writer, MemoryStream ms)
    {
        _writer = writer;
        _ms = ms;
    }

    public void WriteStcycl(int cl, int wl)
    {
        _writer.Write(VIF_STCYCL | (uint)cl | ((uint)wl << 8));
    }

    public void WriteMscal(uint imm)
    {
        _writer.Write(VIF_MSCAL | imm);
    }

    public void PadTo16ByteAlignment()
    {
        while (_ms.Position % 16 != 0)
            _writer.Write(VIF_NOP);
    }

    public void PadToQwOffset(int targetOffset)
    {
        while (_ms.Position % 16 != targetOffset)
            _writer.Write(VIF_NOP);
    }

    public void WriteStmod(ushort mode)
    {
        _writer.Write(VIF_STMOD | (uint)mode);
    }

    public void WriteStrow(int rx, int ry, int rz, int rw)
    {
        _writer.Write(VIF_STROW);
        _writer.Write(rx);
        _writer.Write(ry);
        _writer.Write(rz);
        _writer.Write(rw);
    }

    // --- Vertex attribute emission ---

    public void EmitUVs(List<Vector2> uvs, int start, int count, uint addr, bool use32bit = false)
    {
        if (use32bit)
        {
            WriteUnpackHeader(UNPACK_V2_32, count, addr, signed_: true);
            for (int i = 0; i < count; i++)
            {
                var uv = uvs[start + i];
                _writer.Write(FloatToUVFixed32(uv.X));
                _writer.Write(FloatToUVFixed32(uv.Y));
            }
        }
        else
        {
            WriteUnpackHeader(UNPACK_V2_16, count, addr, signed_: true);
            for (int i = 0; i < count; i++)
            {
                var uv = uvs[start + i];
                _writer.Write(FloatToUVFixed(uv.X));
                _writer.Write(FloatToUVFixed(uv.Y));
            }
        }
    }

    public void EmitNormals(List<Vector3> normals, int start, int count, uint addr)
    {
        WriteUnpackHeader(UNPACK_V3_8, count, addr, signed_: true);
        for (int i = 0; i < count; i++)
        {
            var n = normals[start + i];
            _writer.Write(FloatToNormalFixed(n.X));
            _writer.Write(FloatToNormalFixed(n.Y));
            _writer.Write(FloatToNormalFixed(n.Z));
        }
        while (_ms.Position % 4 != 0)
            _writer.Write((byte)0);
    }

    public void EmitPositions(List<Vector3> positions, List<float> weights,
        List<bool> skipFlags, int start, int count, uint addr, bool use32bit = false)
    {
        if (use32bit)
        {
            WriteUnpackHeader(UNPACK_V4_32, count, addr, signed_: true);
            for (int i = 0; i < count; i++)
            {
                int idx = start + i;
                var pos = positions[idx];
                _writer.Write(FloatToPositionFixed32(pos.X));
                _writer.Write(FloatToPositionFixed32(pos.Y));
                _writer.Write(FloatToPositionFixed32(pos.Z));
                int w = FloatToWeightFixed32(weights[idx]);
                if (skipFlags[idx])
                    w |= unchecked((int)0x80000000);
                _writer.Write(w);
            }
        }
        else
        {
            WriteUnpackHeader(UNPACK_V4_16, count, addr, signed_: true);
            for (int i = 0; i < count; i++)
            {
                int idx = start + i;
                var pos = positions[idx];
                _writer.Write(FloatToPositionFixed(pos.X));
                _writer.Write(FloatToPositionFixed(pos.Y));
                _writer.Write(FloatToPositionFixed(pos.Z));
                float rawWeight = weights[idx];
                ushort w = FloatToWeightFixed(rawWeight);
                if (skipFlags[idx])
                    w |= 0x8000;
                _writer.Write(w);
            }
        }
    }

    public void EmitColors(List<Vector4> vertexColors, int start, int count, uint addr)
    {
        WriteUnpackHeader(UNPACK_V4_8, count, addr, signed_: false);
        for (int i = 0; i < count; i++)
        {
            var c = vertexColors[start + i];
            _writer.Write(FloatToColorFixed(c.X));
            _writer.Write(FloatToColorFixed(c.Y));
            _writer.Write(FloatToColorFixed(c.Z));
            _writer.Write(FloatToColorFixed(c.W));
        }
    }

    // --- Metadata and boundary ---

    public void EmitMetadata(List<DmaVifBuilder.ChunkBlock> metaBlocks, uint metaBaseAddr, bool hasUV, bool hasNormals, bool isSkinned = false)
    {
        WriteUnpackHeader(UNPACK_V4_32, metaBlocks.Count, metaBaseAddr, signed_: true);

        // Determine GIF configuration based on vertex attributes present
        byte gifNreg;
        byte gifPrim;
        byte gifRegs0, gifRegs1;
        if (hasUV && hasNormals)
        {
            // CL=4: UV+Normal+Color+Position
            gifNreg = 0x04; gifPrim = GIF_PRIM_TEXTURED;
            gifRegs0 = 0xF2; gifRegs1 = 0x51;
        }
        else if (hasUV)
        {
            // CL=3: UV+Color+Position (no normals)
            gifNreg = 0x03; gifPrim = GIF_PRIM_TEXTURED;
            gifRegs0 = 0x12; gifRegs1 = 0x05;
        }
        else if (hasNormals)
        {
            // CL=3: Normal+Color+Position (no UV)
            gifNreg = 0x03; gifPrim = GIF_PRIM_UNTEXTURED;
            gifRegs0 = 0x1F; gifRegs1 = 0x05;
        }
        else
        {
            // CL=2: Color+Position only
            gifNreg = 0x02; gifPrim = GIF_PRIM_UNTEXTURED;
            gifRegs0 = 0x51; gifRegs1 = 0x00;
        }

        for (int ib = 0; ib < metaBlocks.Count; ib++)
        {
            var block = metaBlocks[ib];
            byte[] meta = new byte[16];
            meta[0] = (byte)block.VertexCount;
            meta[1] = block.IsLast ? META_LAST_BLOCK : (byte)0;
            meta[4] = (byte)(gifNreg | (block.StitchFlags == 0x30 ? 0x10 : 0x00));
            bool needsPre = ib == 0 ||
                (ib == 1 && block.StitchFlags == 0x20 && metaBlocks[0].StitchFlags == 0x30);
            meta[5] = (byte)((needsPre ? META_FIRST_BLOCK : 0x00) | block.StitchFlags);
            meta[6] = gifPrim;
            meta[7] = (byte)(gifNreg << 4);
            meta[8] = gifRegs0;
            meta[9] = gifRegs1;
            meta[12] = (byte)(block.LocalJoint2 << 2);
            meta[13] = (byte)(block.LocalJoint1 << 4);
            meta[15] = (metaBlocks.Count == 1 && !isSkinned) ? META_SINGLE_CHUNK : (byte)0x00;

            _writer.Write(meta);
        }
    }

    public void EmitBoundary(List<Vector3> positions, int start, int count, uint addr, StrowData? strow = null)
    {
        // VU1 reads positions as int16 (UNPACK V4-16) then ITOF0 → float.
        // Boundary must match the quantized positions VU1 actually sees.
        // Quantization: short(value * 16) → float = round(value * 16) / 16.
        // VU1 also adds STROW/16 to positions, so boundary is in STROW-shifted space.
        Vector3 strowOffset = strow.HasValue
            ? new Vector3(
                strow.Value.X / FixedPoint.GS_FIXED_POINT_8,
                strow.Value.Y / FixedPoint.GS_FIXED_POINT_8,
                strow.Value.Z / FixedPoint.GS_FIXED_POINT_8)
            : Vector3.Zero;

        var min = QuantizePosition(positions[start]) + strowOffset;
        var max = min;
        for (int i = 1; i < count; i++)
        {
            var p = QuantizePosition(positions[start + i]) + strowOffset;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var center = (min + max) * 0.5f;
        float radiusSq = 0;
        for (int i = 0; i < count; i++)
        {
            float distSq = Vector3.DistanceSquared(QuantizePosition(positions[start + i]) + strowOffset, center);
            if (distSq > radiusSq) radiusSq = distSq;
        }
        float radius = MathF.Sqrt(radiusSq);

        WriteUnpackHeader(UNPACK_V4_32, 1, addr, signed_: true);
        _writer.Write(center.X);
        _writer.Write(center.Y);
        _writer.Write(center.Z);
        _writer.Write(radius);
    }

    private static Vector3 QuantizePosition(Vector3 pos)
    {
        return new Vector3(
            FloatToPositionFixed(pos.X) / FixedPoint.GS_FIXED_POINT_8,
            FloatToPositionFixed(pos.Y) / FixedPoint.GS_FIXED_POINT_8,
            FloatToPositionFixed(pos.Z) / FixedPoint.GS_FIXED_POINT_8);
    }

    // --- Helpers ---

    private void WriteUnpackHeader(byte opcode, int count, uint addr, bool signed_)
    {
        uint flags = VIF_FLG;
        if (!signed_) flags |= VIF_USN;
        uint code = ((uint)opcode << 24) | ((uint)count << 16) | flags | (addr & VIF_ADDR_MASK);
        _writer.Write(code);
    }

    // --- Fixed-point conversions ---

    public static short FloatToPositionFixed(float value)
    {
        return (short)Math.Clamp(value * FixedPoint.GS_FIXED_POINT_8, short.MinValue, short.MaxValue);
    }

    public static int FloatToPositionFixed32(float value)
    {
        return (int)Math.Clamp(value * FixedPoint.GS_FIXED_POINT_8, int.MinValue, int.MaxValue);
    }

    public static int FloatToWeightFixed32(float value)
    {
        return (int)Math.Clamp(value * FixedPoint.GS_FIXED_POINT_24, 0, 0x7FFFFFFF);
    }

    public static sbyte FloatToNormalFixed(float value)
    {
        return (sbyte)Math.Clamp(value * 127.0f, -127, 127);
    }

    public static short FloatToUVFixed(float value)
    {
        return (short)Math.Clamp(value * FixedPoint.GS_FIXED_POINT_24, short.MinValue, short.MaxValue);
    }

    public static int FloatToUVFixed32(float value)
    {
        return (int)Math.Clamp(value * FixedPoint.GS_FIXED_POINT_24, int.MinValue, int.MaxValue);
    }

    /// Check if any UV in the range exceeds the 16-bit fixed-point range [-8.0, ~7.999].
    public static bool NeedsUV32(List<Vector2> uvs, int start, int count)
    {
        float maxVal = short.MaxValue / FixedPoint.GS_FIXED_POINT_24; // ~7.999
        float minVal = short.MinValue / FixedPoint.GS_FIXED_POINT_24; // -8.0
        for (int i = start; i < start + count; i++)
        {
            var uv = uvs[i];
            if (uv.X < minVal || uv.X > maxVal || uv.Y < minVal || uv.Y > maxVal)
                return true;
        }
        return false;
    }

    /// Check if any position in the range exceeds the 16-bit fixed-point range [-2048, ~2047.9].
    public static bool NeedsPosition32(List<Vector3> positions, int start, int count)
    {
        float maxVal = short.MaxValue / FixedPoint.GS_FIXED_POINT_8; // ~2047.9
        float minVal = short.MinValue / FixedPoint.GS_FIXED_POINT_8; // -2048.0
        for (int i = start; i < start + count; i++)
        {
            var p = positions[i];
            if (p.X < minVal || p.X > maxVal || p.Y < minVal || p.Y > maxVal || p.Z < minVal || p.Z > maxVal)
                return true;
        }
        return false;
    }

    public static byte FloatToColorFixed(float value)
    {
        return (byte)Math.Clamp(MathF.Round(value * 128.0f), 0, 128);
    }

    public static ushort FloatToWeightFixed(float value)
    {
        return (ushort)Math.Clamp(value * FixedPoint.GS_FIXED_POINT_24, 0, 0x7FFF);
    }
}
