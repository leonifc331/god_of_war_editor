using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowCombatFile : Resource
{
    public CombatFileData Data { get; private set; } = new();

    public static GowCombatFile CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "CombatFile");
        var combat = new GowCombatFile
        {
            Data = CombatFileData.Parse(buf)
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
        }

        combat.Metadata.Type = "GowCombatFile";
        return combat;
    }

    public string InternalPath => Data.Name.TrimEnd('/');
}
