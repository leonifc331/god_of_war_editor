using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowContext : Resource
{
    public Cxt CxtData { get; set; } = new();

    public ResourceRefList<GowGameObjectInstance> GameObjects { get; }
    public ResourceRefList<GowServerContext> ServerContexts { get; }
    public ResourceRefList<Resource> OtherResources { get; }

    public GowContext()
    {
        GameObjects = new(this);
        ServerContexts = new(this);
        OtherResources = new(this);
    }

    public static GowContext CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "CXT");
        var cxt = new GowContext
        {
            CxtData = Cxt.Parse(buf)
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            ParseLog.WriteYaml("data.yaml", new
            {
                magic = $"0x{cxt.CxtData.Magic:X8}",
                isRoot = cxt.CxtData.IsRoot,
                maxClients = cxt.CxtData.MaxClients,
                maxConnections = cxt.CxtData.MaxConnections,
                priority = cxt.CxtData.Priority,
                field18 = cxt.CxtData.Field18,
                contextIndex = cxt.CxtData.ContextIndex,
            });
        }

        cxt.Metadata.Type = "GowContext";
        return cxt;
    }

    public void AddGameObject(GowGameObjectInstance inst)
    {
        GameObjects.Add(inst);
    }

    public void RemoveGameObject(GowGameObjectInstance inst)
    {
        GameObjects.Remove(inst);
    }

    /// Called by WadImporter after all resources in the context's group are created.
    /// The context receives all other resources in its group as dependencies.
    public override void SetGroupDependencies(List<Resource> deps)
    {
        foreach (var dep in deps)
        {
            if (dep is GowGameObjectInstance inst)
            {
                GameObjects.Add(inst);
            }
            else if (dep is GowServerContext svrCtx)
            {
                ServerContexts.Add(svrCtx);
            }
            else
            {
                OtherResources.Add(dep);
            }
        }
    }

    /// Find server contexts belonging to this CXT by searching the WAD namespace.
    /// Server contexts in sub-context CXTs are in nested sub-groups, so they are NOT
    /// populated via SetGroupDependencies. This method uses name suffix matching
    /// (e.g. CXT_default → ANMX_default, MDLX_default, etc.) to find them.
    public List<GowServerContext?> FindServerContexts(WadFile wad)
    {
        if (ServerContexts.Count > 0)
            return ServerContexts.ToList();

        var cxtName = Metadata.Name;
        var suffix = cxtName.StartsWith("CXT_") ? cxtName.Substring(3) : "";
        if (string.IsNullOrEmpty(suffix))
            return [];

        return wad.NamespaceResources.OfType<GowServerContext>()
            .Where(s => s.Metadata.Name.EndsWith(suffix))
            .Cast<GowServerContext?>()
            .ToList();
    }
}
