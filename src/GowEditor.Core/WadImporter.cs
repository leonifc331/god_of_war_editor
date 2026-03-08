using System.Text;
using GowEditor.Serialization;
using GowEditor.Core.Resources;

namespace GowEditor.Core;

public class WadImporter
{
    private readonly LogContext _log;
    private readonly WadFile _wad;
    private readonly List<(List<Resource> DirectResources, List<string> UnresolvedNames)> _deferredGroups = [];

    public WadImporter(LogContext log, PackageFile file)
    {
        _log = log.Sub(file.Name);
        _wad = new WadFile(file.Name);

        using var stream = file.OpenRead();
        var data = new byte[stream.Length];
        stream.ReadExactly(data);

        var buf = new BufStack(data);
        _wad.RootTags.AddRange(ParseTags(buf));
    }

    public WadFile Import()
    {
        if (ParseLog.IsEnabled)
        {
            ParseLog.SetWadContext(_wad.Name);
            Directory.CreateDirectory(ParseLog.GetCurrentDir());
        }

        _log.Info("Creating resources");
        ProcessTags(_wad.RootTags);
        ResolveDeferredGroupDependencies();

        _log.Info("Resolving cross-resource references");
        ResolveAllNameReferences();

        if (ParseLog.IsEnabled)
        {
            WriteWadTagsDump();
            WriteWadHierarchy();
        }

        _log.Info("Import complete: {0} resources in namespace", _wad.NamespaceCount);
        return _wad;
    }

    private void WriteWadTagsDump()
    {
        var sb = new StringBuilder();
        sb.AppendLine("offset   | tag | flags  | size     | name                     | hex (first 0x10 bytes)");
        sb.AppendLine("-------- | --- | ------ | -------- | ------------------------ | ----------------------");
        WriteTagsDumpFlat(sb, _wad.RootTags);
        ParseLog.WriteLogToWadDir("wad_tags.md", sb.ToString());
    }

    private static void WriteTagsDumpFlat(StringBuilder sb, List<WadTag> tags)
    {
        foreach (var tag in tags)
        {
            var data = GetTagData(tag);
            var hex = FormatHexBytes(data, 16);
            sb.AppendLine($"0x{tag.FileOffset:X6} | {tag.Tag,3} | 0x{tag.Flags:X4} | 0x{tag.OriginalSize:X6} | {tag.Name,-24} | {hex}");

            if (tag is WadTagGroup group)
                WriteTagsDumpFlat(sb, group.Children);
        }
    }

    private void WriteWadHierarchy()
    {
        var sb = new StringBuilder();
        WriteHierarchyRecursive(sb, _wad.RootTags, 0);
        ParseLog.WriteLogToWadDir("wad_hierarchy.md", sb.ToString());
    }

    private static void WriteHierarchyRecursive(StringBuilder sb, List<WadTag> tags, int depth)
    {
        var indent = new string(' ', depth * 2);
        foreach (var tag in tags)
        {
            var data = GetTagData(tag);
            var hex = data.Length > 0 ? $" hex:{FormatHexBytes(data, 8)}" : "";
            sb.AppendLine($"{indent}- [{tag.Tag}] {tag.Name} sz:0x{tag.OriginalSize:X} f:0x{tag.Flags:X}{hex}");

            if (tag is WadTagGroup group)
                WriteHierarchyRecursive(sb, group.Children, depth + 1);
        }
    }

    private static byte[] GetTagData(WadTag tag) => tag switch
    {
        WadTagGroup g => g.GroupData,
        WadTagResource r => r.OriginalData,
        WadTagRaw r => r.Data,
        _ => []
    };

    private static string FormatHexBytes(byte[] data, int maxBytes)
    {
        if (data.Length == 0) return "";
        var count = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(count * 3);
        for (int i = 0; i < count; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append($"{data[i]:X2}");
        }
        return sb.ToString();
    }

    private void ResolveAllNameReferences()
    {
        foreach (var resource in _wad.NamespaceResources)
        {
            switch (resource)
            {
                case GowTexture tex:
                    tex.Gfx.Value = _wad.LookupByNameNearIndex<GowGfx>(tex.TxrData.GfxName, tex.Metadata.TagIndex);
                    tex.Pal.Value = _wad.LookupByNameNearIndex<GowGfx>(tex.TxrData.PalName, tex.Metadata.TagIndex);
                    tex.LodTexture.Value = _wad.LookupByNameNearIndex<GowTexture>(tex.TxrData.SubTxrName, tex.Metadata.TagIndex);
                    break;

                case GowMaterial mat:
                    mat.Textures.Clear();
                    foreach (var layer in mat.MatData.Layers)
                    {
                        var texture = _wad.LookupByNameNearIndex<GowTexture>(layer.Texture, mat.Metadata.TagIndex)
                                   ?? (!string.IsNullOrEmpty(layer.Texture) ? _wad.LookupByNameNearIndex<GowTexture>("TXR_" + layer.Texture, mat.Metadata.TagIndex) : null);
                        mat.Textures.Add(texture);
                    }
                    break;

                case GowGameObjectInstance inst:
                    if (inst.Prototype.Value == null)
                    {
                        inst.Prototype.Value = _wad.LookupByNameNearIndex<GowGameObjectPrototype>(
                            inst.InstanceData.ObjectName, inst.Metadata.TagIndex);
                        inst.UpdateTransform();
                    }
                    break;
            }
        }
    }

    private List<WadTag> ParseTags(BufStack buf)
    {
        var result = new List<WadTag>();
        var stack = new Stack<List<WadTag>>();
        var groupStack = new Stack<WadTagGroup>();
        stack.Push(result);
        int tagIndex = 0;

        while (buf.Remaining >= WadTagHeader.HeaderSize)
        {
            int tagFileOffset = buf.Position;
            var header = WadTagHeader.Read(buf);
            var kind = (WadTagKind)header.Tag;

            if (kind == WadTagKind.GroupEnd50)
            {
                if (groupStack.Count > 0)
                {
                    var closingGroup = groupStack.Pop();
                    closingGroup.GroupEndName = header.Name;
                }
                if (stack.Count > 1)
                    stack.Pop();
                continue;
            }

            bool isZeroSized = kind == WadTagKind.Variable24;
            uint dataSize = isZeroSized ? 0 : header.Size;

            if (dataSize > buf.Remaining)
                throw new InvalidDataException($"Tag size {dataSize} exceeds remaining buffer");

            byte[] data = dataSize > 0 ? buf.ReadBytes((int)dataSize) : [];

            AlignTo16(buf);

            WadTag tag = kind switch
            {
                WadTagKind.GroupStart40 or WadTagKind.Header888 => new WadTagGroup
                {
                    Name = header.Name,
                    Tag = header.Tag,
                    Flags = header.Flags,
                    OriginalSize = header.Size,
                    GroupData = data,
                },
                WadTagKind.Inst30 or WadTagKind.Twk113 or WadTagKind.TwkCombat114 => new WadTagResource
                {
                    Name = header.Name,
                    Tag = header.Tag,
                    Flags = header.Flags,
                    OriginalSize = header.Size,
                    OriginalData = data,
                },
                _ => new WadTagRaw
                {
                    Name = header.Name,
                    Tag = header.Tag,
                    Flags = header.Flags,
                    OriginalSize = header.Size,
                    Data = data,
                }
            };

            tag.TagIndex = tagIndex++;
            tag.FileOffset = tagFileOffset;
            stack.Peek().Add(tag);

            if (tag is WadTagGroup group)
            {
                stack.Push(group.Children);
                groupStack.Push(group);
            }
        }

        return result;
    }

    private static void AlignTo16(BufStack buf)
    {
        var pos = buf.Position;
        var aligned = ((pos + 15) / 16) * 16;
        if (aligned != pos)
            buf.Seek(aligned);
    }

    /// Process tags at the top level or within a group.
    /// Groups are isolated - they don't inherit parent deps and don't propagate to siblings.
    private void ProcessTags(List<WadTag> tags)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagGroup group)
            {
                ProcessGroup(group);
            }
            else if (tag is WadTagResource resourceTag)
            {
                // Top-level resource outside any group - no dependencies
                CreateResourceWithDeps(resourceTag, []);
                // Name references are resolved in second pass after all resources are created
            }
        }
    }

    /// Process a group: resources that want group deps get ALL sibling resources
    /// This is a two-pass approach:
    /// 1. Create all resources (recursive into nested groups first)
    /// 2. Collect all DIRECT children and call SetGroupDependencies on those that want it
    private void ProcessGroup(WadTagGroup group)
    {
        // First: recursively process nested groups
        foreach (var tag in group.Children)
        {
            if (tag is WadTagGroup nestedGroup)
            {
                ProcessGroup(nestedGroup);
            }
        }

        // Collect DIRECT resource children and name references (not from nested groups)
        var resourceTags = new List<WadTagResource>();
        var nameReferences = new List<string>();
        foreach (var tag in group.Children)
        {
            if (tag is WadTagResource resourceTag)
                resourceTags.Add(resourceTag);
            else if (tag is WadTagRaw { Kind: WadTagKind.Variable24 } rawTag)
                nameReferences.Add(rawTag.Name);
        }

        if (resourceTags.Count == 0 && nameReferences.Count == 0)
            return;

        // Create all direct resources and collect additional references from zero-sized resource tags
        var directResources = new List<Resource>();

        foreach (var resourceTag in resourceTags)
        {
            if (resourceTag.OriginalSize > 0)
            {
                var resource = CreateResourceWithDeps(resourceTag, []);
                if (resource != null)
                    directResources.Add(resource);
            }
            else
            {
                nameReferences.Add(resourceTag.Name);
            }
        }

        // Resolve name references to actual resources from WAD namespace
        // For group dependencies, we use a high index to get the LAST matching resource,
        // since group deps need to resolve to already-created resources
        var referencedResources = new List<Resource>();
        var unresolvedNames = new List<string>();
        foreach (var name in nameReferences)
        {
            var refResource = _wad.LookupByNameNearIndex<Resource>(name, int.MaxValue);
            if (refResource != null)
                referencedResources.Add(refResource);
            else
                unresolvedNames.Add(name);
        }

        // ALL resources in this group = direct + referenced
        var allGroupResources = directResources.Concat(referencedResources).ToList();

        // Give ALL sibling resources as dependencies to each resource
        if (allGroupResources.Count > 1)
        {
            foreach (var resource in directResources)
            {
                var deps = allGroupResources.Where(r => r != resource).ToList();
                resource.SetGroupDependencies(deps);
            }
        }

        // Defer unresolved references for second pass after all resources are created
        if (unresolvedNames.Count > 0 && directResources.Count > 0)
            _deferredGroups.Add((directResources, unresolvedNames));
    }

    private void ResolveDeferredGroupDependencies()
    {
        foreach (var (directResources, unresolvedNames) in _deferredGroups)
        {
            var lateResolved = new List<Resource>();
            foreach (var name in unresolvedNames)
            {
                var refResource = _wad.LookupByNameNearIndex<Resource>(name, int.MaxValue);
                if (refResource != null)
                    lateResolved.Add(refResource);
            }

            if (lateResolved.Count > 0)
            {
                foreach (var resource in directResources)
                    resource.SetGroupDependencies(lateResolved);
            }
        }
        _deferredGroups.Clear();
    }

    /// Create a resource and register it in the namespace
    private Resource? CreateResourceWithDeps(WadTagResource resourceTag, List<Resource> deps)
    {
        var tagLog = _log.Sub(resourceTag.Name);
        var ctx = new WadImportContext
        {
            Log = tagLog,
            Wad = _wad,
            Tag = resourceTag,
            GroupDependencies = deps,
        };

        if (ParseLog.IsEnabled && resourceTag.OriginalData.Length > 0)
        {
            ParseLog.SetResourceContext(resourceTag.Name, resourceTag.TagIndex);
        }

        try
        {
            var resource = CreateResource(ctx);
            if (resource != null)
            {
                resourceTag.Resource = resource;
                resource.Path = resourceTag.Name;
                resource.Metadata.Name = resourceTag.Name;
                resource.Metadata.TagIndex = resourceTag.TagIndex;

                // Add to namespace with tag index for proper duplicate name resolution
                if (!resourceTag.Name.StartsWith(" "))
                {
                    _wad.RegisterResource(resourceTag.Name, resourceTag.TagIndex, resource);
                }

                // Register entities with the WAD's EntityContext
                if (resource is Resources.GowEntity entityResource)
                {
                    entityResource.RegisterWithContext(_wad.EntityContext);
                }

                if (ParseLog.IsEnabled && resourceTag.OriginalData.Length > 0)
                {
                    ParseLog.WriteHexDump("tag_data.hex", resourceTag.OriginalData, 0, resourceTag.OriginalData.Length);
                }
            }
            return resource;
        }
        catch (Exception ex)
        {
            tagLog.Error("Failed to create resource: {0}", ex.Message);
            if (ParseLog.IsEnabled && resourceTag.OriginalData.Length > 0)
            {
                ParseLog.WriteHexDump("tag_data.hex", resourceTag.OriginalData, 0, resourceTag.OriginalData.Length);
            }
            return null;
        }
    }

    private Resource? CreateResource(WadImportContext ctx)
    {
        var data = ctx.Tag.OriginalData;
        if (data.Length < 4)
            return null;

        var kind = ctx.Tag.Kind;

        if (kind == WadTagKind.Twk113)
            return GowTweak.CreateFromWad(ctx);

        if (kind == WadTagKind.TwkCombat114)
        {
            uint magic = BitConverter.ToUInt32(data, 0);
            if (magic == 1 && data.Length > 4)
            {
                int nullIdx = Array.IndexOf(data, (byte)0, 4, Math.Min(128, data.Length - 4));
                if (nullIdx > 4)
                {
                    var path = System.Text.Encoding.ASCII.GetString(data, 4, nullIdx - 4);
                    if (path.Contains("CombatFile"))
                        return GowCombatFile.CreateFromWad(ctx);
                }
            }
            return GowTweak.CreateFromWad(ctx);
        }

        if (kind == WadTagKind.Inst30)
        {
            uint magic = BitConverter.ToUInt32(data, 0);
            return magic switch
            {
                Gfx.GFX_MAGIC => GowGfx.CreateFromWad(ctx),
                Txr.TXR_MAGIC => GowTexture.CreateFromWad(ctx),
                Mat.MAT_MAGIC => GowMaterial.CreateFromWad(ctx),
                Mesh.MESH_MAGIC => GowMesh.CreateFromWad(ctx),
                Mdl.MAGIC => GowModel.CreateFromWad(ctx),
                GoPrototype.MAGIC => GowGameObjectPrototype.CreateFromWad(ctx),
                GoInstance.MAGIC => GowGameObjectInstance.CreateFromWad(ctx),
                Cxt.MAGIC => GowContext.CreateFromWad(ctx),
                GowCollision.COLLISION_MAGIC => GowCollision.CreateFromWad(ctx),
                Anm.MAGIC or Anm.EXT_MAGIC => GowAnimation.CreateFromWad(ctx),
                GowEntity.SCRIPT_MAGIC => CreateScriptResource(ctx),
                GowSoundBank.SBK_SBLK_MAGIC or GowSoundBank.SBK_VAG_MAGIC or GowSoundBank.GOW2_SBP_MAGIC => GowSoundBank.CreateFromWad(ctx),
                _ when ServerContextParm.IsServerContextMagic(magic) => GowServerContext.CreateFromWad(ctx),
                _ => null
            };
        }

        return null;
    }


    private Resource? CreateScriptResource(WadImportContext ctx)
    {
        var data = ctx.Tag.OriginalData;
        if (data.Length < 0x20)
            return null;

        var targetName = System.Text.Encoding.ASCII.GetString(data, 0x04, 16).TrimEnd('\0');

        if (targetName == GowEntity.TARGET_NAME)
            return GowEntity.CreateFromWad(ctx);

        return GowScript.CreateFromWad(ctx);
    }
}
