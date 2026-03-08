using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowAnimation : Resource
{
    public Anm AnmData { get; set; } = new();

    public static GowAnimation CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "ANM");
        var anim = new GowAnimation
        {
            AnmData = Anm.Parse(buf),
        };

        TwkHasher.RegisterStringsFromGameData(anim.AnmData.CollectNamesForHashing());

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            AnimationLogger.LogAnimation(ParseLog.GetCurrentDir(), anim.AnmData);
        }

        anim.Metadata.Type = "GowAnimation";
        return anim;
    }
}
