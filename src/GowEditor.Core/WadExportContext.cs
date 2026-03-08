namespace GowEditor.Core;

/// Context for exporting resources back to WAD format.
/// Tracks dependencies and provides ID resolution for cross-references.
public class WadExportContext
{
    public required LogContext Log { get; init; }
    public required WadFile Wad { get; init; }

    // Resources that will be exported, in dependency order
    private readonly List<Resource> _exportOrder = [];
    private readonly HashSet<Guid> _includedResources = [];

    // Validation state
    private readonly List<WadExportIssue> _issues = [];

    public IReadOnlyList<WadExportIssue> Issues => _issues;
    public bool HasErrors => _issues.Any(i => i.Severity == WadExportIssueSeverity.Error);

    /// Collect all dependencies for the given root resources
    public void CollectDependencies(IEnumerable<Resource> rootResources)
    {
        foreach (var resource in rootResources)
        {
            CollectDependenciesRecursive(resource);
        }
    }

    private void CollectDependenciesRecursive(Resource resource)
    {
        if (resource == null || _includedResources.Contains(resource.Id))
            return;

        // First collect dependencies
        foreach (var dep in GetDirectDependencies(resource))
        {
            CollectDependenciesRecursive(dep);
        }

        // Then add this resource (dependencies come first in export order)
        _includedResources.Add(resource.Id);
        _exportOrder.Add(resource);
    }

    public static IEnumerable<Resource> GetDirectDependencies(Resource resource)
    {
        return resource.GetDependencies();
    }

    /// Validate that all resources have corresponding WadTags
    public void ValidateAgainstWad()
    {
        _issues.Clear();

        foreach (var resource in _exportOrder)
        {
            var tag = FindTagForResource(resource);
            if (tag == null)
            {
                _issues.Add(new WadExportIssue
                {
                    Severity = WadExportIssueSeverity.Error,
                    Resource = resource,
                    Message = $"No WAD tag found for resource '{resource.Metadata.Name}'"
                });
            }
        }

        // Check for resources in WAD that are not included but are dependencies
        var missingDeps = new HashSet<Resource>();
        foreach (var resource in _exportOrder)
        {
            foreach (var dep in GetDirectDependencies(resource))
            {
                if (!_includedResources.Contains(dep.Id) && !missingDeps.Contains(dep))
                {
                    missingDeps.Add(dep);
                    _issues.Add(new WadExportIssue
                    {
                        Severity = WadExportIssueSeverity.Warning,
                        Resource = resource,
                        Message = $"Dependency '{dep.Metadata.Name}' is not included in export"
                    });
                }
            }
        }
    }

    /// Find the WadTagResource for a given resource
    public WadTagResource? FindTagForResource(Resource resource)
    {
        return FindTagForResourceRecursive(Wad.RootTags, resource);
    }

    private WadTagResource? FindTagForResourceRecursive(List<WadTag> tags, Resource resource)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagResource rt && rt.Resource?.Id == resource.Id)
                return rt;
            if (tag is WadTagGroup group)
            {
                var found = FindTagForResourceRecursive(group.Children, resource);
                if (found != null) return found;
            }
        }
        return null;
    }

}

public enum WadExportIssueSeverity
{
    Info,
    Warning,
    Error
}

public class WadExportIssue
{
    public WadExportIssueSeverity Severity { get; init; }
    public Resource? Resource { get; init; }
    public string Message { get; init; } = "";
}
