using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowModel : Resource
{
    public Mdl MdlData { get; set; } = new();

    public ResourceRefList<GowMesh> Meshes { get; }
    public ResourceRefList<GowMaterial> Materials { get; }
    public ResourceRefList<GowAnimation> Animations { get; }
    public ResourceRefList<GowScript> Scripts { get; }

    public GowModel()
    {
        Meshes = new(this);
        Materials = new(this);
        Animations = new(this);
        Scripts = new(this);
    }

    public static GowModel CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "MDL");
        var model = new GowModel
        {
            MdlData = Mdl.Parse(buf)
        };

        // GroupDependencies is empty during initial creation.
        // Dependencies are set later via SetGroupDependencies after all group resources are created.

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            // Dump raw MDL header as hex for investigation
            ParseLog.WriteHexDump("mdl_header.hex", ctx.Data, 0, Math.Min(0x48, ctx.Data.Length));
            var mdl = model.MdlData;
            ParseLog.WriteYaml("data.yaml", new
            {
                magic = $"0x{mdl.Magic:X8}",
                unk04 = $"0x{mdl.Unk04:X8}",
                textureCount = mdl.MaterialCount,
                meshCount = mdl.MeshCount,
                jointsCount = mdl.JointsCount,
                modelFlags = $"0x{mdl.ModelFlags:X8}",
                modelFlagsBreakdown = new
                {
                    isAnimated = mdl.IsAnimated,
                    hasInverseBindMatrices = mdl.HasInverseBindMatrices,
                    hasLayerID = mdl.HasLayerID,
                    isBreakable = mdl.IsBreakable,
                    useDualBlending = mdl.UseDualBlending,
                    hasGroupVisFlags = mdl.HasGroupVisFlags
                },
                layerID = mdl.LayerID,
                grobFlagsLow = $"0x{mdl.GROBFlagsLow:X8}",
                grobFlagsHigh = $"0x{mdl.GROBFlagsHigh:X8}",
                grobFlagsMaskLow = $"0x{mdl.GROBFlagsMaskLow:X8}",
                grobFlagsMaskHigh = $"0x{mdl.GROBFlagsMaskHigh:X8}",
                isMirrorOnly = mdl.IsMirrorOnly,
                isBothViews = mdl.IsBothViews,
                lodRanges = mdl.LodRanges,
                mayaGarbage38 = $"0x{mdl.MayaGarbage38:X8}",
                unk3c = mdl.Unk3c,
                animatedLayerCount = mdl.AnimatedLayerCount,
                mayaGarbage44 = $"0x{mdl.MayaGarbage44:X8}"
            });
        }

        model.Metadata.Type = "GowModel";
        return model;
    }

    /// Called by WadImporter after all resources in the model's group are created.
    /// The model receives all other resources in its group as dependencies.
    public override void SetGroupDependencies(List<Resource> deps)
    {
        foreach (var dep in deps)
        {
            switch (dep)
            {
                case GowMesh mesh:
                    Meshes.Add(mesh);
                    break;
                case GowMaterial mat:
                    Materials.Add(mat);
                    break;
                case GowAnimation anim:
                    Animations.Add(anim);
                    break;
                case GowScript script:
                    Scripts.Add(script);
                    break;
            }
        }
    }

    public bool IsMirror() => Scripts.Any(s => s!.IsMirror && s.GetMirrorData()?.IsReflectionContent == false);

    public bool IsReflectionContent() => MdlData.IsMirrorOnly;

    public bool IsSky() => Scripts.Any(s => s!.IsSky);
    /// SCR_AresSky uses object transform, SCR_Sky ignores it
    public bool IsSkyWithTransform() => Scripts.Any(s => s!.IsSkyWithTransform);

    public List<string> GetMirrorTargetInstanceNames()
    {
        var result = new List<string>();
        foreach (var script in Scripts)
        {
            if (!script!.IsMirror) continue;
            var mirrorData = script.GetMirrorData();
            if (mirrorData is { IsReflectionContent: true })
            {
                result.AddRange(mirrorData.TargetInstanceNames);
            }
        }
        return result;
    }
}
