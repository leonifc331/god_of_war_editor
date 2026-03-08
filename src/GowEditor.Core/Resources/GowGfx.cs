using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowGfx : Resource
{
    public Gfx GfxData { get; set; } = new();
    public byte[] RawData { get; set; } = [];

    public static GowGfx CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "GFX");
        var gfx = new GowGfx
        {
            GfxData = Gfx.Parse(buf),
            RawData = ctx.Data.ToArray()
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            LogGfxData(gfx.GfxData);
        }

        gfx.Metadata.Type = "GowGfx";
        return gfx;
    }

    private static void LogGfxData(Gfx gfxData)
    {
        var psmName = gfxData.Bpi switch
        {
            32 => "PSMCT32",
            24 => "PSMCT24",
            16 => "PSMCT16",
            8 => (gfxData.Encoding & 2) == 0 ? "PSMT8" : "PSMT8H",
            4 => "PSMT4",
            _ => "Unknown"
        };

        var encodingFlags = new List<string>();
        if ((gfxData.Encoding & 1) != 0) encodingFlags.Add("flag_0x01");
        if ((gfxData.Encoding & 2) != 0) encodingFlags.Add("linear_8bpp");
        if ((gfxData.Encoding & 4) != 0) encodingFlags.Add("flag_0x04");
        if ((gfxData.Encoding & 8) != 0) encodingFlags.Add("flag_0x08");

        ParseLog.WriteYaml("data.yaml", new
        {
            magic = $"0x{gfxData.Magic:X8}",
            width = gfxData.Width,
            height = gfxData.Height,
            realHeight = gfxData.RealHeight,
            encoding = $"0x{gfxData.Encoding:X2}",
            encodingFlags = encodingFlags.Count > 0 ? encodingFlags : null,
            bitsPerPixel = gfxData.Bpi,
            pixelStorageMode = psmName,
            dataCount = gfxData.Data.Length,
            dataSize = gfxData.DataSize,
            dataSizes = gfxData.Data.Select(d => d.Length).ToArray()
        });
    }
}
