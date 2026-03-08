using GowEditor.Core.Resources;

namespace GowEditor.Core;

public enum WadTagKind : ushort
{
    Header888 = 888,
    Header999 = 999,
    Data666 = 666,
    Rsrcs500 = 500,
    Variable24 = 24,
    Inst30 = 30,
    GroupStart40 = 40,
    GroupEnd50 = 50,
    Twk113 = 113,
    TwkCombat114 = 114,
}

public abstract class WadTag
{
    public required string Name { get; init; }
    public ushort Tag { get; init; }
    public ushort Flags { get; init; }
    public uint OriginalSize { get; init; }
    public int TagIndex { get; set; }  // Sequential index within WAD for unique identification
    public int FileOffset { get; set; }  // Byte offset in WAD file where tag header starts

    public WadTagKind Kind => (WadTagKind)Tag;
}

public class WadTagRaw : WadTag
{
    public required byte[] Data { get; init; }
}

public class WadTagGroup : WadTag
{
    public List<WadTag> Children { get; init; } = [];
    public string GroupEndName { get; set; } = string.Empty;
    public byte[] GroupData { get; init; } = [];
}

public class WadTagResource : WadTag
{
    public required byte[] OriginalData { get; init; }
    public Resource? Resource { get; set; }
}

public class WadFile : Resource
{
    public string SourcePath { get; init; }
    public List<WadTag> RootTags { get; init; } = [];

    // Index-ordered storage for proper name resolution with duplicates
    private readonly List<(string Name, int TagIndex, Resource Resource)> _namespaceByIndex = [];

    /// Register a resource in the namespace (called by WadImporter)
    public void RegisterResource(string name, int tagIndex, Resource resource)
    {
        _namespaceByIndex.Add((name, tagIndex, resource));
    }

    /// Lookup a resource by name, preferring the one with highest TagIndex <= callerTagIndex.
    /// This handles duplicate names by returning the "nearest" resource that appears before the caller.
    public T? LookupByNameNearIndex<T>(string? name, int callerTagIndex) where T : Resource
    {
        if (string.IsNullOrEmpty(name)) return null;

        T? result = null;
        int bestIndex = -1;

        foreach (var entry in _namespaceByIndex)
        {
            if (entry.Name == name && entry.Resource is T typed && entry.TagIndex <= callerTagIndex)
            {
                if (entry.TagIndex > bestIndex)
                {
                    bestIndex = entry.TagIndex;
                    result = typed;
                }
            }
        }

        return result;
    }

    /// Get all resources in the namespace
    public IEnumerable<Resource> NamespaceResources => _namespaceByIndex.Select(e => e.Resource);

    /// Get the count of resources in the namespace
    public int NamespaceCount => _namespaceByIndex.Count;

    // Cached compatibility properties
    private Dictionary<string, GowTweak>? _tweakStoreCache;
    private Dictionary<string, int>? _resourceCountCache;

    /// Entity context for tracking entity IDs and cross-references within this WAD.
    public EntityContext EntityContext { get; } = new();

    public WadFile(string sourcePath)
    {
        SourcePath = sourcePath;
        Metadata.Name = System.IO.Path.GetFileName(sourcePath);
    }

    public void InvalidateCaches()
    {
        _tweakStoreCache = null;
        _resourceCountCache = null;
    }

    // Compatibility property
    public string Name => Metadata.Name;

    // Get all resource IDs in this WAD
    public IEnumerable<Guid> AllResourceIds => NamespaceResources.Select(r => r.Id);

    // Get resources by type
    public IEnumerable<T> GetResourcesOfType<T>() where T : Resource
    {
        return NamespaceResources.OfType<T>();
    }

    // Get count by group name for UI compatibility (cached)
    public int GetResourceCountByGroup(string groupName)
    {
        _resourceCountCache ??= new Dictionary<string, int>();
        if (_resourceCountCache.TryGetValue(groupName, out int cached))
            return cached;

        var type = GetTypeForGroupName(groupName);
        int count = type == null ? 0 : NamespaceResources.Count(r => r.GetType() == type || r.GetType().IsSubclassOf(type));
        _resourceCountCache[groupName] = count;
        return count;
    }

    // Get resource IDs by group name for UI compatibility
    public List<Guid> GetResourcesByGroup(string groupName)
    {
        var type = GetTypeForGroupName(groupName);
        if (type == null) return [];
        return NamespaceResources.Where(r => r.GetType() == type || r.GetType().IsSubclassOf(type)).Select(r => r.Id).ToList();
    }

    private static Type? GetTypeForGroupName(string groupName)
    {
        return groupName switch
        {
            "Contexts" => typeof(GowContext),
            "Instances" => typeof(GowGameObjectInstance),
            "Objects" => typeof(GowGameObjectPrototype),
            "Models" => typeof(GowModel),
            "Meshes" => typeof(GowMesh),
            "Materials" => typeof(GowMaterial),
            "Textures" => typeof(GowTexture),
            "Graphics" => typeof(GowGfx),
            "Animations" => typeof(GowAnimation),
            "Collision" => typeof(GowCollision),
            "Entities" => typeof(GowEntity),
            "Scripts" => typeof(GowScript),
            "Sound Banks" => typeof(GowSoundBank),
            "Tweaks" => typeof(GowTweak),
            "Combat Files" => typeof(GowCombatFile),
            _ => null
        };
    }

    // Compatibility: TweakStore - map of tweak name to GowTweak resource
    // Uses TwkData.Name as key, falls back to Metadata.Name for empty names
    public Dictionary<string, GowTweak> TweakStore
    {
        get
        {
            if (_tweakStoreCache != null) return _tweakStoreCache;

            var tweaks = NamespaceResources.OfType<GowTweak>().ToList();

            // Use TwkData.Name if available, otherwise fall back to Metadata.Name
            string GetTweakKey(GowTweak t) =>
                string.IsNullOrEmpty(t.TwkData.Name) ? t.Metadata.Name : t.TwkData.Name;

            var grouped = tweaks.GroupBy(GetTweakKey).ToList();

            foreach (var group in grouped.Where(g => g.Count() > 1))
            {
                var names = string.Join(", ", group.Select(t => t.Metadata.Name));
                Console.WriteLine($"WARNING: WAD '{Name}' has {group.Count()} tweaks with key '{group.Key}': [{names}]");
            }

            _tweakStoreCache = grouped.ToDictionary(g => g.Key, g => g.First());
            return _tweakStoreCache;
        }
    }

    // Compatibility: Get available groups (type names)
    public List<string> GetAvailableGroups() => NamespaceResources.Select(r => r.Metadata.Type).Distinct().ToList();

    #region Tag Tree Operations

    public void UnregisterResource(Resource resource)
    {
        _namespaceByIndex.RemoveAll(e => e.Resource.Id == resource.Id);
        InvalidateCaches();
    }

    public int GetMaxTagIndex()
    {
        int max = -1;
        GetMaxTagIndexRecursive(RootTags, ref max);
        return max;
    }

    private static void GetMaxTagIndexRecursive(List<WadTag> tags, ref int max)
    {
        foreach (var tag in tags)
        {
            if (tag.TagIndex > max) max = tag.TagIndex;
            if (tag is WadTagGroup group)
                GetMaxTagIndexRecursive(group.Children, ref max);
        }
    }

    public WadTagResource? FindTagForResource(Resource resource)
    {
        return FindTagForResourceIn(RootTags, resource);
    }

    private static WadTagResource? FindTagForResourceIn(List<WadTag> tags, Resource resource)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagResource rt && rt.Resource?.Id == resource.Id)
                return rt;
            if (tag is WadTagGroup group)
            {
                var result = FindTagForResourceIn(group.Children, resource);
                if (result != null) return result;
            }
        }
        return null;
    }

    public (WadTagGroup? ParentGroup, List<WadTag> ParentList)? FindTagParent(WadTag target)
    {
        return FindTagParentIn(RootTags, null, target);
    }

    private static (WadTagGroup? ParentGroup, List<WadTag> ParentList)? FindTagParentIn(
        List<WadTag> tags, WadTagGroup? parent, WadTag target)
    {
        foreach (var tag in tags)
        {
            if (tag == target)
                return (parent, tags);
            if (tag is WadTagGroup group)
            {
                var result = FindTagParentIn(group.Children, group, target);
                if (result != null) return result;
            }
        }
        return null;
    }

    public WadTagGroup? FindGroupContainingResource(Resource resource)
    {
        return FindGroupContainingResourceIn(RootTags, resource);
    }

    private static WadTagGroup? FindGroupContainingResourceIn(List<WadTag> tags, Resource resource)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagGroup group)
            {
                foreach (var child in group.Children)
                {
                    if (child is WadTagResource rt && rt.Resource?.Id == resource.Id)
                        return group;
                }
                var found = FindGroupContainingResourceIn(group.Children, resource);
                if (found != null) return found;
            }
        }
        return null;
    }

    public WadTagResource? FindNameReferenceInGroup(WadTagGroup group, string name)
    {
        foreach (var child in group.Children)
        {
            if (child is WadTagResource rt && rt.OriginalSize == 0 && rt.Name == name)
                return rt;
        }
        return null;
    }

    public List<Resource> GetGroupResources(WadTagGroup group)
    {
        var resources = new List<Resource>();
        foreach (var child in group.Children)
        {
            if (child is WadTagResource { Resource: not null } rt && rt.OriginalSize > 0)
                resources.Add(rt.Resource);
        }
        return resources;
    }

    #endregion
}
