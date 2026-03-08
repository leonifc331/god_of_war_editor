namespace GowEditor.Core;

public class WadImportContext
{
    public required LogContext Log { get; init; }
    public required WadFile Wad { get; init; }
    public required WadTagResource Tag { get; init; }

    public List<Resource> GroupDependencies { get; init; } = [];

    public byte[] Data => Tag.OriginalData;
}
