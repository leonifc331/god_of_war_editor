namespace GowEditor.Core.Import;

/// Builds the WAD tag structure for an imported game object.
/// Produces tags matching real game WAD layout:
/// - GFX/PAL as flat Inst30 tags (texture pixel data, palette data)
/// - TXR as flat Inst30 tags (references GFX name internally in data)
/// - MAT in individual GroupStart40 groups
/// - MDL group: MDL data + MAT name refs + MESH data
/// - GoPrototype group: GOP data + MDL name ref
/// - GoInstance group: instance data
public static class WadTagBuilder
{
    /// Get the correct WAD tag flags for a resource based on its name prefix.
    /// These flags control memory allocation behavior on PS2.
    public static ushort GetTagFlags(string tagName, WadTagKind kind)
    {
        if (kind == WadTagKind.Variable24 || kind == WadTagKind.GroupStart40)
            return 0x0000;

        if (tagName.StartsWith("GFX_") || tagName.StartsWith("PAL_"))
            return 0x0003; // VRAM allocation
        if (tagName.StartsWith("TXR_"))
            return 0x0000;
        if (tagName.StartsWith("MAT_"))
            return 0x0006;
        if (tagName.StartsWith("MESH_"))
            return 0x0019; // DMA-aligned
        if (tagName.StartsWith("MDL_"))
            return 0x0016;

        // GoPrototype and GoInstance (Inst30 without standard prefix)
        return 0x0006;
    }

    /// Build the structured WAD tag list matching real game WAD layout.
    /// Returns a flat list of WadTag objects (mix of direct tags and GroupStart40 groups)
    /// that should be inserted into the WAD's root tag list.
    public static List<WadTag> BuildStructuredTags(
        string objectName,
        List<(string gfxName, byte[] gfxData)> textureGfxEntries,
        List<(string palName, byte[] palData)> paletteGfxEntries,
        List<(string txrName, byte[] txrData, string gfxRefName)> txrEntries,
        List<(string matName, byte[] matData, string texRefName)> matEntries,
        string meshName, byte[] meshData,
        string mdlName, byte[] mdlData,
        string objName, byte[] objData,
        string instName, byte[] instData,
        ref int tagIndex)
    {
        var result = new List<WadTag>();

        // 1. GFX texture pixel data as flat Inst30
        foreach (var (name, data) in textureGfxEntries)
        {
            result.Add(MakeResourceTag("GFX_" + name, data, ref tagIndex));
        }

        // 2. GFX palette data as flat Inst30
        foreach (var (name, data) in paletteGfxEntries)
        {
            result.Add(MakeResourceTag("PAL_" + name, data, ref tagIndex));
        }

        // 3. TXR as flat Inst30 (GFX name is stored inside TXR data, no group/ref needed)
        foreach (var (name, data, _) in txrEntries)
        {
            result.Add(MakeResourceTag("TXR_" + name, data, ref tagIndex));
        }

        // 4. Each MAT in its own GroupStart40 (matches original game structure)
        foreach (var (name, data, _) in matEntries)
        {
            var matGroup = MakeGroup(TruncateName("MAT_" + name, 24), ref tagIndex);
            matGroup.Children.Add(MakeResourceTag("MAT_" + name, data, ref tagIndex));
            result.Add(matGroup);
        }

        // 5. MDL group: MDL data + MAT name refs + MESH data (no MESH name ref)
        {
            var mdlGroup = MakeGroup(TruncateName("MDL_" + objectName, 24), ref tagIndex);
            mdlGroup.Children.Add(MakeResourceTag("MDL_" + objectName, mdlData, ref tagIndex));
            foreach (var (name, _, _) in matEntries)
            {
                mdlGroup.Children.Add(MakeNameRef("MAT_" + name, 0, ref tagIndex));
            }
            mdlGroup.Children.Add(MakeResourceTag("MESH_" + meshName, meshData, ref tagIndex));
            result.Add(mdlGroup);
        }

        // 6. GoPrototype + MDL ref in a GroupStart40
        {
            var objGroup = MakeGroup(TruncateName(objName, 24), ref tagIndex);
            objGroup.Children.Add(MakeResourceTag(objName, objData, ref tagIndex));
            objGroup.Children.Add(MakeNameRef("MDL_" + objectName, (uint)mdlData.Length, ref tagIndex));
            result.Add(objGroup);
        }

        // 7. GoInstance in a GroupStart40
        {
            var instGroup = MakeGroup(TruncateName(instName, 24), ref tagIndex);
            instGroup.Children.Add(MakeResourceTag(instName, instData, ref tagIndex));
            result.Add(instGroup);
        }

        return result;
    }

    private static WadTagGroup MakeGroup(string name, ref int tagIndex)
    {
        var group = new WadTagGroup
        {
            Name = TruncateName(name, 24),
            Tag = (ushort)WadTagKind.GroupStart40,
            Flags = 0,
            OriginalSize = 0,
        };
        group.TagIndex = tagIndex++;
        group.GroupEndName = group.Name;
        return group;
    }

    private static WadTagResource MakeResourceTag(string name, byte[] data, ref int tagIndex)
    {
        var tagName = TruncateName(name, 24);
        var tag = new WadTagResource
        {
            Name = tagName,
            Tag = (ushort)WadTagKind.Inst30,
            Flags = GetTagFlags(tagName, WadTagKind.Inst30),
            OriginalSize = (uint)data.Length,
            OriginalData = data,
        };
        tag.TagIndex = tagIndex++;
        return tag;
    }

    private static WadTagResource MakeNameRef(string name, uint metadataSize, ref int tagIndex)
    {
        var tag = new WadTagResource
        {
            Name = TruncateName(name, 24),
            Tag = (ushort)WadTagKind.Inst30,
            Flags = 0,
            OriginalSize = 0,
            OriginalData = Array.Empty<byte>(),
        };
        tag.TagIndex = tagIndex++;
        return tag;
    }

    private static string TruncateName(string name, int maxLen)
    {
        if (name.Length >= maxLen)
            return name.Substring(0, maxLen - 1);
        return name;
    }
}
