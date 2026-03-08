using System.Text;

namespace GowEditor.Core;

/// Exports a WadFile back to binary WAD format
public class WadExporter
{
    private readonly LogContext _log;
    private readonly WadExportContext _ctx;
    private MemoryStream? _stream;
    private BinaryWriter? _writer;

    public WadExporter(WadExportContext ctx)
    {
        _ctx = ctx;
        _log = ctx.Log;
    }

    /// Export the WAD to a file
    public void ExportToFile(string path)
    {
        using var stream = File.Create(path);
        ExportToStream(stream);
    }

    /// Export the WAD to a stream
    public void ExportToStream(Stream output)
    {
        _stream = new MemoryStream();
        _writer = new BinaryWriter(_stream, Encoding.ASCII, leaveOpen: true);

        try
        {
            WriteTagsRecursive(_ctx.Wad.RootTags);
            _stream.Position = 0;
            _stream.CopyTo(output);
        }
        finally
        {
            _writer.Dispose();
            _stream.Dispose();
        }
    }

    /// Export to byte array
    public byte[] ExportToBytes()
    {
        using var ms = new MemoryStream();
        ExportToStream(ms);
        return ms.ToArray();
    }

    private void WriteTagsRecursive(List<WadTag> tags)
    {
        foreach (var tag in tags)
        {
            WriteTag(tag);
        }
    }

    private void WriteTag(WadTag tag)
    {
        if (_writer == null || _stream == null)
            throw new InvalidOperationException("Writer not initialized");

        byte[] data;
        bool isGroup = false;

        switch (tag)
        {
            case WadTagGroup group:
                // For groups, we need to write the group start, then children, then group end
                isGroup = true;
                data = group.GroupData;
                break;

            case WadTagResource resourceTag:
                // For resources, export the current state or use original data
                data = GetResourceData(resourceTag);
                break;

            case WadTagRaw rawTag:
                data = rawTag.Data;
                break;

            default:
                throw new InvalidOperationException($"Unknown tag type: {tag.GetType().Name}");
        }

        // Determine the size to write in header
        // For Variable24 tags, the size field is non-zero but we don't store/write the data
        // Use OriginalSize if data is empty but original had a size
        uint headerSize = data.Length > 0 ? (uint)data.Length : tag.OriginalSize;

        // Write tag header
        WriteTagHeader(tag.Tag, tag.Flags, headerSize, tag.Name);

        // Write tag data
        if (data.Length > 0)
        {
            _writer.Write(data);
        }

        // Align to 16 bytes
        AlignTo16();

        // For groups, write children then GroupEnd (if present in original)
        if (isGroup && tag is WadTagGroup grp)
        {
            WriteTagsRecursive(grp.Children);

            // Only write GroupEnd if one was present in the original (indicated by non-empty GroupEndName)
            // Header888 groups typically don't have a closing GroupEnd tag
            if (!string.IsNullOrEmpty(grp.GroupEndName))
            {
                WriteTagHeader((ushort)WadTagKind.GroupEnd50, 0, 0, grp.GroupEndName);
                AlignTo16();
            }
        }
    }

    private void WriteTagHeader(ushort tagType, ushort flags, uint size, string name)
    {
        if (_writer == null)
            throw new InvalidOperationException("Writer not initialized");

        _writer.Write(tagType);
        _writer.Write(flags);
        _writer.Write(size);

        // Write name (24 bytes, null-padded)
        var nameBytes = Encoding.ASCII.GetBytes(name ?? "");
        var paddedName = new byte[24];
        Array.Copy(nameBytes, paddedName, Math.Min(nameBytes.Length, 23)); // Leave room for null
        _writer.Write(paddedName);
    }

    private byte[] GetResourceData(WadTagResource resourceTag)
    {
        if (resourceTag.Resource == null)
        {
            // No resource - use original data
            return resourceTag.OriginalData;
        }

        var resource = resourceTag.Resource;

        // Check if resource has been modified
        if (!resource.Metadata.IsDirty)
        {
            // Use original data for unmodified resources (byte-perfect)
            return resourceTag.OriginalData;
        }

        // Resource is dirty - need to serialize it
        return SerializeResource(resource);
    }

    private byte[] SerializeResource(Resource resource)
    {
        return resource switch
        {
            Resources.GowMaterial mat => mat.MatData.Marshal(),
            Resources.GowTexture tex => tex.TxrData.Marshal(),
            Resources.GowModel mdl => mdl.MdlData.Marshal(),
            Resources.GowGfx gfx => gfx.GfxData.Marshal(),
            Resources.GowGameObjectInstance inst => inst.InstanceData.Marshal(),
            Resources.GowGameObjectPrototype proto => proto.PrototypeData.Marshal(),
            Resources.GowContext cxt => cxt.CxtData.Marshal(),
            Resources.GowMesh mesh => mesh.MeshData.Marshal(mesh.DmaBuilder ?? Serialization.DmaVifBuilder.Default),
            Resources.GowAnimation anim => anim.AnmData.Marshal(),
            Resources.GowEntity entity => entity.Marshal(),
            Resources.GowScript script => script.Marshal(),
            Resources.GowCollision coll => SerializeCollision(coll),
            Resources.GowTweak tweak => tweak.TwkData.Marshal(),
            Resources.GowServerContext svrCtx => svrCtx.ParmData.Marshal(),
            _ => FallbackToOriginal(resource)
        };
    }

    private byte[] SerializeCollision(Resources.GowCollision collision)
    {
        return collision.Marshal();
    }

    private byte[] FallbackToOriginal(Resource resource)
    {
        _log.Warn("Resource serialization not implemented for {0}, using original data", resource.GetType().Name);
        var tag = _ctx.FindTagForResource(resource);
        if (tag != null)
            return tag.OriginalData;
        throw new InvalidOperationException($"Cannot serialize resource '{resource.Metadata.Name}'");
    }

    private void AlignTo16()
    {
        if (_stream == null)
            return;

        var pos = _stream.Position;
        var aligned = ((pos + 15) / 16) * 16;
        if (aligned != pos)
        {
            var padding = (int)(aligned - pos);
            _stream.Write(new byte[padding]);
        }
    }
}
