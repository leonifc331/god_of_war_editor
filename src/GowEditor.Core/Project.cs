namespace GowEditor.Core;

public class Project
{
    public ResourcesManager Resources { get; init; } = new();
    private readonly Dictionary<string, WadFile> _wadFiles = [];
    private readonly Dictionary<string, PackageFile> _pendingWads = new(StringComparer.OrdinalIgnoreCase);

    public CommandManager Commands { get; }

    public Project()
    {
        Commands = new CommandManager();
        Resources = new ResourcesManager();
    }

    public void AddPendingWad(string name, PackageFile file)
    {
        _pendingWads[name] = file;
    }

    public bool IsWadLoaded(string name) => _wadFiles.ContainsKey(name);

    public PackageFile? TakePendingWad(string name)
    {
        if (_pendingWads.Remove(name, out var file))
            return file;
        return null;
    }

    public IEnumerable<string> GetAllWadNames()
    {
        return _wadFiles.Keys.Concat(_pendingWads.Keys)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);
    }

    public long GetPendingWadFileSize(string name)
    {
        return _pendingWads.TryGetValue(name, out var file) ? file.Length : 0;
    }

    public void AddWadFile(WadFile wad)
    {
        var name = wad.Metadata.Name;
        if (_wadFiles.ContainsKey(name))
            throw new Exception($"wad {name} is already in project");

        _pendingWads.Remove(name);
        _wadFiles[name] = wad;

        // Register all resources from this WAD in the global resources manager
        foreach (var resource in wad.NamespaceResources)
        {
            Resources.Add(resource);
        }
    }

    public IEnumerable<WadFile> GetAllWadFiles()
    {
        return _wadFiles.Values;
    }

    public IEnumerable<Resource> GetAllResources()
    {
        return Resources.GetAll();
    }

    public bool TryGetResource<T>(Guid id, out T? resource) where T : Resource
    {
        return Resources.Get(id, out resource);
    }

    // Non-generic version for compatibility
    public bool TryGetResource(Guid id, out Resource? resource)
    {
        return Resources.Get(id, out resource);
    }

    public WadFile? GetWadForResource(Guid resourceId)
    {
        foreach (var wad in _wadFiles.Values)
        {
            if (wad.NamespaceResources.Any(r => r.Id == resourceId))
                return wad;
        }
        return null;
    }
}

