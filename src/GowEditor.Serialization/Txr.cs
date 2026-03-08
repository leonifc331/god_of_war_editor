namespace GowEditor.Serialization;

/// TXR (Texture) file - references GFX (texture data) and PAL (palette) resources
public class Txr
{
    public const uint TXR_MAGIC = 0x00000007;
    public const int FILE_SIZE = 0x58; // 88 bytes

    public uint Magic { get; set; }
    public string GfxName { get; set; } = string.Empty;
    public string PalName { get; set; } = string.Empty;
    public string SubTxrName { get; set; } = string.Empty;
    public int LODParamK { get; set; }
    public float LODMultiplier { get; set; }
    public uint Flags { get; set; }

    // Flag interpretation from original code:
    // 0x010000 - 3d usual/additive/alpha
    // 0x018000 - 3d usual/alpha
    // 0x510000 - 3d additive? billboard?
    // 0x510000 - 2d nontransparent (except for fonts)
    // 0x5d0000 - 2d transparent

    public bool FilterReducedNearest => ((Flags >> 15) & 1) != 0;
    public bool FilterExpandedNearest => ((Flags >> 16) & 1) != 0;
    public bool ClampHorizontal => ((Flags >> 20) & 3) == 1;
    public bool ClampVertical => ((Flags >> 22) & 3) == 1;

    public static Txr Parse(BufStack buf)
    {
        var txrBuf = buf.SubBuf("TXR", 0).SetSize(FILE_SIZE);

        var txr = new Txr
        {
            Magic = txrBuf.ReadU32(),
            GfxName = txrBuf.ReadFixedString(24),
            PalName = txrBuf.ReadFixedString(24),
            SubTxrName = txrBuf.ReadFixedString(24),
            LODParamK = txrBuf.ReadI32(),
            LODMultiplier = txrBuf.ReadF32(),
            Flags = txrBuf.ReadU32()
        };

        if (txr.Magic != TXR_MAGIC)
        {
            throw new InvalidDataException($"Invalid TXR magic: 0x{txr.Magic:X8}, expected 0x{TXR_MAGIC:X8}");
        }

        // Validate flags (from original code)
        var flags1 = txr.Flags & 0xffff;
        if (flags1 != 0 && flags1 != 0x8000)
        {
            throw new InvalidDataException($"Unknown flags1: 0x{flags1:X4} (expected 0 or 0x8000)");
        }

        var flags2 = txr.Flags >> 16;
        if (flags2 != 1 && flags2 != 0x41 && flags2 != 0x5d && flags2 != 0x51 && flags2 != 0x11)
        {
            throw new InvalidDataException($"Unknown flags2: 0x{flags2:X4} (expected 0x1, 0x41, 0x5d, 0x51, or 0x11)");
        }

        return txr;
    }

    public byte[] Marshal()
    {
        var result = new byte[FILE_SIZE];
        var ms = new MemoryStream(result);
        var writer = new BinaryWriter(ms);

        writer.Write(Magic);
        WriteFixedString(writer, GfxName, 24);
        WriteFixedString(writer, PalName, 24);
        WriteFixedString(writer, SubTxrName, 24);
        writer.Write(LODParamK);
        writer.Write(LODMultiplier);
        writer.Write(Flags);

        return result;
    }

    private static void WriteFixedString(BinaryWriter writer, string str, int length)
    {
        var bytes = new byte[length];
        if (!string.IsNullOrEmpty(str))
        {
            var strBytes = System.Text.Encoding.ASCII.GetBytes(str);
            var copyLen = Math.Min(strBytes.Length, length - 1); // Leave room for null terminator
            Array.Copy(strBytes, bytes, copyLen);
        }
        writer.Write(bytes);
    }

    /// Convert texture to RGBA pixel data using GFX and palette
    public byte[][] GetPixels(Gfx gfx, Gfx pal)
    {
        var pixels = new List<byte[]>();

        for (int iGfx = 0; iGfx < gfx.Data.Length; iGfx++)
        {
            for (int iPal = 0; iPal < pal.Data.Length; iPal++)
            {
                var gfxIndexes = gfx.AsPaletteIndexes(iGfx);
                var palData = pal.AsRawPalette(iPal);

                var width = (int)gfx.Width;
                var height = (int)gfx.RealHeight;
                var pixelData = new byte[width * height * 4]; // RGBA

                for (int i = 0; i < gfxIndexes.Length; i++)
                {
                    var paletteIndex = gfxIndexes[i];
                    if (paletteIndex < palData.Length)
                    {
                        var color = palData[paletteIndex];
                        pixelData[i * 4 + 0] = color[0]; // R
                        pixelData[i * 4 + 1] = color[1]; // G
                        pixelData[i * 4 + 2] = color[2]; // B
                        pixelData[i * 4 + 3] = color[3]; // A
                    }
                }

                pixels.Add(pixelData);
            }
        }

        return pixels.ToArray();
    }

    public override string ToString()
    {
        return $"TXR: gfx={GfxName}, pal={PalName}, flags=0x{Flags:X8}";
    }
}
