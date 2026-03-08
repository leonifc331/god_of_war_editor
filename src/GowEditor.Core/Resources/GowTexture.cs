using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowTexture : Resource
{
    public Txr TxrData { get; set; } = new();
    public ResourceRef<GowGfx> Gfx { get; }
    public ResourceRef<GowGfx> Pal { get; }
    public ResourceRef<GowTexture> LodTexture { get; }

    public GowTexture()
    {
        Gfx = new(this);
        Pal = new(this);
        LodTexture = new(this);
    }

    public static GowTexture CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "TXR");
        var txrData = Txr.Parse(buf);

        var texture = new GowTexture
        {
            TxrData = txrData,
            // Name-based lookups resolved by WadImporter after all resources created
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            ParseLog.WriteYaml("data.yaml", new
            {
                gfxName = txrData.GfxName,
                palName = txrData.PalName,
                subTxrName = txrData.SubTxrName,
                flags = $"0x{txrData.Flags:X8}",
                lodParamK = txrData.LODParamK,
                lodMultiplier = txrData.LODMultiplier,
            });
        }

        texture.Metadata.Type = "GowTexture";
        return texture;
    }

    public byte[][]? GetPixelData()
    {
        if (Gfx.Value == null || Pal.Value == null)
            return null;

        return TxrData.GetPixels(Gfx.Value.GfxData, Pal.Value.GfxData);
    }

    public void ResetTransparencyCache() => _hasTransparentPixels = null;

    private bool? _hasTransparentPixels;

    public bool HasTransparentPixels()
    {
        if (_hasTransparentPixels.HasValue)
            return _hasTransparentPixels.Value;

        if (Pal.Value?.GfxData?.Data == null)
        {
            _hasTransparentPixels = false;
            return false;
        }

        foreach (var palData in Pal.Value.GfxData.Data)
        {
            for (int i = 0; i + 3 < palData.Length; i += 4)
            {
                byte alpha = palData[i + 3];
                if (alpha < 0x80)
                {
                    _hasTransparentPixels = true;
                    return true;
                }
            }
        }

        _hasTransparentPixels = false;
        return false;
    }
}
