namespace GowEditor.Serialization;

/// GFX (Graphics) file - stores raw texture/palette data for PS2
public class Gfx
{
    public const uint GFX_MAGIC = 0x0000000c;
    public const int HEADER_SIZE = 0x18;

    public uint Magic { get; set; }
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint RealHeight { get; set; }
    public uint Encoding { get; set; }
    public uint Bpi { get; set; }  // Bits per pixel
    public uint DataSize { get; set; }
    public byte[][] Data { get; set; } = Array.Empty<byte[]>();

    // PS2 Graphics Synthesizer pixel storage modes
    public enum GsPsm
    {
        PSMCT32 = 0x00,   // 32 bits per pixel
        PSMCT24 = 0x01,   // 24 bits per pixel
        PSMCT16 = 0x02,   // 16 bits per pixel
        PSMCT16S = 0x0A,  // 16 bits per pixel
        PSGPU24 = 0x12,   // 24 bits per pixel
        PSMT8 = 0x13,     // 8 bits per pixel, palettized
        PSMT4 = 0x14,     // 4 bits per pixel, palettized
        PSMT8H = 0x1B,    // 8 bits per pixel, 24 to 32
        PSMT4HL = 0x24,   // 4 bits per pixel, 28 to 32
        PSMT4HH = 0x2C,   // 4 bits per pixel, 24 to 27
        PSMZ32 = 0x30,    // 32 bits per pixel
        PSMZ24 = 0x31,    // 24 bits per pixel
        PSMZ16 = 0x32,    // 16 bits per pixel
        PSMZ16S = 0x3A    // 16 bits per pixel
    }

    public static Gfx Parse(BufStack buf)
    {
        var headerBuf = buf.SubBuf("GFX_Header", 0).SetSize(HEADER_SIZE);

        var gfx = new Gfx
        {
            Magic = headerBuf.ReadU32(),
            Width = headerBuf.ReadU32(),
            Height = headerBuf.ReadU32(),
            Encoding = headerBuf.ReadU32(),
            Bpi = headerBuf.ReadU32()
        };

        var dataCount = headerBuf.ReadU32();
        gfx.Data = new byte[dataCount][];
        gfx.RealHeight = gfx.Height / dataCount;

        if (gfx.Magic != GFX_MAGIC)
        {
            throw new InvalidDataException($"Invalid GFX magic: 0x{gfx.Magic:X8}, expected 0x{GFX_MAGIC:X8}");
        }

        // Calculate data size per image
        var bytesPerPixel = gfx.Bpi / 8;
        if (gfx.Bpi == 4) bytesPerPixel = 1; // 4bpp stored as 2 pixels per byte

        var sizePerImage = (int)(gfx.Width * gfx.RealHeight * bytesPerPixel);
        if (gfx.Bpi == 4) sizePerImage /= 2;

        // Read each data block
        for (int i = 0; i < dataCount; i++)
        {
            var dataBuf = buf.SubBuf($"GFX_Data[{i}]", HEADER_SIZE + i * sizePerImage).SetSize(sizePerImage);
            gfx.Data[i] = dataBuf.ReadBytes(sizePerImage);
        }

        gfx.DataSize = (uint)(sizePerImage * dataCount);

        return gfx;
    }

    public byte[] Marshal()
    {
        var headerSize = HEADER_SIZE;
        var totalSize = headerSize + (int)DataSize;
        var result = new byte[totalSize];

        var buf = new BinaryWriter(new MemoryStream(result));

        buf.Write(Magic);
        buf.Write(Width);
        buf.Write(Height);
        buf.Write(Encoding);
        buf.Write(Bpi);
        buf.Write((uint)Data.Length);

        foreach (var data in Data)
        {
            buf.Write(data);
        }

        return result;
    }

    public GsPsm GetPSM()
    {
        return Bpi switch
        {
            32 => GsPsm.PSMCT32,
            24 => GsPsm.PSMCT24,
            16 => GsPsm.PSMCT16,
            8 => (Encoding & 2) == 0 ? GsPsm.PSMT8 : GsPsm.PSMT8H,
            4 => GsPsm.PSMT4,
            _ => throw new InvalidDataException($"Unknown BPI: {Bpi}")
        };
    }

    /// Swizzle palette index for PS2 format
    public static int IndexSwizzlePalette(int i)
    {
        int[] remap = { 0, 2, 1, 3 };
        int blockid = i / 8;
        int blockpos = i % 8;
        return blockpos + (remap[blockid % 4] + (blockid / 4) * 4) * 8;
    }

    /// Unswizzle texture coordinate for PS2 format
    public static uint IndexUnswizzleTexture(uint x, uint y, uint width)
    {
        uint block_location = (y & (~0xfu)) * width + (x & (~0xfu)) * 2;
        uint swap_selector = (((y + 2) >> 2) & 0x1) * 4;
        uint posY = (((y & (~3u)) >> 1) + (y & 1)) & 0x7;
        uint column_location = posY * width * 2 + ((x + swap_selector) & 0x7) * 4;
        uint byte_num = ((y >> 1) & 1) + ((x >> 2) & 2);
        return block_location + column_location + byte_num;
    }

    /// Get raw palette as RGBA bytes
    public byte[][] AsRawPalette(int idx)
    {
        var palbuf = Data[idx];
        var colors = (int)(Width * RealHeight);
        var palette = new byte[colors][];

        for (int i = 0; i < colors; i++)
        {
            var clr = new byte[4];
            Array.Copy(palbuf, i * 4, clr, 0, 4);

            // Convert alpha from PS2 format (0-128) to PC format (0-255)
            clr[3] = (byte)(clr[3] * (255.0f / 128.0f));

            int targetIndex = Height switch
            {
                2 => i,
                16 or 32 => IndexSwizzlePalette(i),
                _ => throw new InvalidDataException($"Unsupported palette height: {Height}")
            };

            palette[targetIndex] = clr;
        }

        return palette;
    }

    /// Get palette indexes from texture data
    public byte[] AsPaletteIndexes(int idx)
    {
        var data = Data[idx];
        var indexes = new byte[Width * RealHeight];
        var psm = GetPSM();

        switch (psm)
        {
            case GsPsm.PSMT8H:
            case GsPsm.PSMT8:
                for (uint y = 0; y < RealHeight; y++)
                {
                    for (uint x = 0; x < Width; x++)
                    {
                        if ((Encoding & 2) == 0)
                        {
                            // Swizzled
                            var pos = IndexUnswizzleTexture(x, y, Width);
                            if (pos < data.Length)
                            {
                                indexes[x + y * Width] = data[pos];
                            }
                        }
                        else
                        {
                            // Linear
                            indexes[x + y * Width] = data[x + y * Width];
                        }
                    }
                }
                break;

            case GsPsm.PSMT4:
                for (uint y = 0; y < RealHeight; y++)
                {
                    for (uint x = 0; x < Width; x++)
                    {
                        var val = data[(x + y * Width) / 2];
                        if ((x & 1) == 0)
                        {
                            indexes[x + y * Width] = (byte)(val & 0xf);
                        }
                        else
                        {
                            indexes[x + y * Width] = (byte)(val >> 4);
                        }
                    }
                }
                break;

            default:
                throw new InvalidDataException($"Unsupported PSM for palette indexes: {psm}");
        }

        return indexes;
    }

    public override string ToString()
    {
        return $"GFX: {Width}x{Height} (real: {RealHeight}), {Bpi}bpp, encoding: {Encoding}, images: {Data.Length}";
    }
}
