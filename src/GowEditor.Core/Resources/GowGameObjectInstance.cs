using System.Numerics;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowGameObjectInstance : Resource
{
    public GoInstance InstanceData { get; set; } = new();
    public Matrix4x4 Transform { get; private set; } = Matrix4x4.Identity;

    public ResourceRef<GowGameObjectPrototype> Prototype { get; }
    public ResourceRefList<GowScript> Scripts { get; }
    public ResourceRefList<GowEntity> EntityResources { get; }

    public GowGameObjectInstance()
    {
        Prototype = new(this);
        Scripts = new(this);
        EntityResources = new(this);
    }

    public static GowGameObjectInstance CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "INST");
        var instData = GoInstance.Parse(buf);

        var inst = new GowGameObjectInstance
        {
            InstanceData = instData,
        };

        // Prototype resolution moved to WadImporter.ResolveAllNameReferences

        inst.Transform = instData.CalculateTransform();

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            // Dump raw INST data as hex for investigation
            ParseLog.WriteHexDump("inst_header.hex", ctx.Data, 0, Math.Min(0x5C, ctx.Data.Length));
            ParseLog.WriteYaml("data.yaml", new
            {
                objectName = instData.ObjectName,
                id = instData.Id,
                flags = $"0x{instData.Flags:X4}",
                localPosition = new { instData.LocalPosition.X, instData.LocalPosition.Y, instData.LocalPosition.Z, instData.LocalPosition.W },
                rotation = new { instData.Rotation.X, instData.Rotation.Y, instData.Rotation.Z, instData.Rotation.W },
                worldPosition = new { instData.WorldPosition.X, instData.WorldPosition.Y, instData.WorldPosition.Z, instData.WorldPosition.W },
                instData.fAnimStartTimeMaybe,
                uAnimStartFileMaybe = $"0x{instData.uAnimStartFileMaybe:X4}",
                uInstNum = $"0x{instData.uInstNum:X4}",
                parentGOID = $"0x{instData.parentGOID:X4}",
                parentJointID = $"0x{instData.parentJointID:X4}",
                resolvedPrototype = inst.Prototype.Value?.Metadata.Name
            });
        }

        inst.Metadata.Type = "GowGameObjectInstance";
        return inst;
    }

    /// Called by WadImporter after all resources in the instance's group are created.
    public override void SetGroupDependencies(List<Resource> deps)
    {
        foreach (var dep in deps)
        {
            if (dep is GowScript script)
                Scripts.Add(script);
            else if (dep is GowEntity entity)
                EntityResources.Add(entity);
        }
    }

    public void UpdateTransform()
    {
        Transform = InstanceData.CalculateTransform();
    }

    public bool HasScript(string targetName) => Scripts.Any(s => s!.TargetName == targetName);
    public bool IsMirror() => Scripts.Any(s => s!.IsMirror);
    public bool IsSky() => Scripts.Any(s => s!.IsSky);
    /// SCR_AresSky uses object transform, SCR_Sky ignores it
    public bool IsSkyWithTransform() => Scripts.Any(s => s!.IsSkyWithTransform);
}
