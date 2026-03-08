using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowMaterial : Resource
{
    public Mat MatData { get; set; } = new();
    public ResourceRefList<GowTexture> Textures { get; }
    public ResourceRefList<GowAnimation> Animations { get; }

    public GowMaterial()
    {
        Textures = new(this);
        Animations = new(this);
    }

    public static GowMaterial CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "MAT");
        var matData = Mat.Parse(buf);

        var material = new GowMaterial
        {
            MatData = matData,
            // Texture lookups resolved by WadImporter after all resources created
        };

        // Animations come via SetGroupDependencies later

        matData.CalculateSortKey();
        matData.CalculateSubLayer();

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            var layers = matData.Layers.Select((layer, i) => new
            {
                index = i,
                texture = layer.Texture,
                flags = $"0x{layer._Flags:X16}",
                flagsMask = $"0x{layer._FlagsMask:X16}",
                flagsDwords = layer.Flags.Select(f => $"0x{f:X8}").ToArray(),
                colorOffset = new { layer.m_NormalisedColorOffset.X, layer.m_NormalisedColorOffset.Y, layer.m_NormalisedColorOffset.Z, layer.m_NormalisedColorOffset.W },
                alpha = layer.m_fAlpha,
                defaultRenderFlags = $"0x{layer._uFlags:X8}",
                parsedFlags = new
                {
                    layer.MatFlagClipping,
                    layer.MatFlagAlphaCutout,
                    layer.MatFlagMaybeVertexColors,
                    layer.MatFlagHaveTexture,
                    layer.MatFlagUnk8,
                    layer.MatFlagUnk9,
                    layer.MatFlagUnk10,
                    layer.MatFlagDynamicLight,
                    layer.MatFlagForceTransparency,
                    layer.MatFlagFilterLinear,
                    layer.MatFlagMaybeAlphaBlendEnable,
                    layer.MatFlagMaybeAdditiveEnable,
                    layer.MatFlagDisableDepthWrite,
                    layer.MatFlagKeyNotSortedAlphaBlend,
                    layer.MatFlagKeyNotSortedSubAlpha,
                    layer.MatFlagKeyNotSortedAddAlpha,
                    layer.MatFlagKeyNotSubAlpha2,
                    layer.MatFlagBlendStrange,
                    layer.MatFlagBlendSubtract,
                    layer.MatFlagBlendAlpha,
                    layer.MatFlagBlendAdditive,
                    gsAlphaRegister = $"0x{layer.MatFlagGSAlphaRegister:X2}",
                    layerSelection = $"0x{layer.MatFlagLayerSelection:X2}",
                    layer.MatFlagUnkSortSpecial44,
                    layer.MatFlagUnkSortSpecial50,
                    layer.MatFlagBillboard,
                    layer.MatFlagUnkSortSpecial56,
                    layer.MatFlagMirrorViewOnly,
                    layer.MatFlagSortSecond,
                    layer.MatFlagSortFirst,
                    layer.MatFlagBothViews,
                    layer.MatFlagFaceCamera,
                    layer.MatFlagZBias,
                    layer.FlagAnimationUVEnabled,
                    layer.FlagAnimationColorEnabled,
                },
            }).ToArray();

            ParseLog.WriteYaml("data.yaml", new
            {
                unk0x04 = $"0x{matData.Unk0x04:X8}",
                ambientDiffuseSpecCoeff = new { matData.m_AmbientDiffuseSpecCoeff.X, matData.m_AmbientDiffuseSpecCoeff.Y, matData.m_AmbientDiffuseSpecCoeff.Z },
                specularFocusCoeff = matData.m_fSpecularFocusCoeff,
                emissiveColor = new { matData.m_EmissiveColor.X, matData.m_EmissiveColor.Y, matData.m_EmissiveColor.Z },
                alpha = matData.m_fAlpha,
                defaultAlpha = matData.m_fDefaultAlpha,
                unk0x2c = matData.Unk0x2c,
                unk0x30 = $"0x{matData.Unk0x30:X8}",
                layerCount = matData.Layers.Length,
                calculatedSubLayer = matData.m_uTransparencySubLayer.ToString(),
                calculatedBlendMode = matData.BlendMode.ToString(),
                layers = layers,
            });
        }

        material.Metadata.Type = "GowMaterial";
        return material;
    }

    public override void SetGroupDependencies(List<Resource> deps)
    {
        foreach (var dep in deps)
        {
            if (dep is GowAnimation anim)
                Animations.Add(anim);
        }
    }
}
