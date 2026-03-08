using GowEditor.Serialization;

namespace GowEditor.UI;

public static class BlendModeHelper
{
    public static string GetIcon(BlendMode mode) => mode switch
    {
        BlendMode.Opaque => "[O]",
        BlendMode.AlphaBlend => "[A]",
        BlendMode.Additive => "[+]",
        BlendMode.Subtractive => "[-]",
        BlendMode.EnvMap => "[E]",
        _ => "[?]"
    };
}
