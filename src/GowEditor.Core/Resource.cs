using System.Collections;

namespace GowEditor.Core;

public class ResourceDependencyRef : IntrusiveListNode<ResourceDependencyRef>
{
    public Resource Target { get; }
    public Resource Owner { get; }

    public ResourceDependencyRef(Resource target, Resource owner)
    {
        Target = target;
        Owner = owner;
    }
}

public class ResourceRef<T> where T : Resource
{
    private readonly Resource _owner;
    private T? _value;

    public ResourceRef(Resource owner) { _owner = owner; }

    public T? Value
    {
        get => _value;
        set
        {
            if (ReferenceEquals(_value, value)) return;
            if (_value != null) _owner.RemoveDependency(_value);
            _value = value;
            if (_value != null) _owner.AddDependency(_value);
        }
    }
}

public class ResourceRefList<T> : IReadOnlyList<T?> where T : Resource
{
    private readonly Resource _owner;
    private readonly List<T?> _items = [];

    public ResourceRefList(Resource owner) { _owner = owner; }

    public void Add(T? item)
    {
        _items.Add(item);
        if (item != null) _owner.AddDependency(item);
    }

    public bool Remove(T item)
    {
        bool removed = _items.Remove(item);
        if (removed) _owner.RemoveDependency(item);
        return removed;
    }

    public void Clear()
    {
        foreach (var item in _items)
            if (item != null) _owner.RemoveDependency(item);
        _items.Clear();
    }

    public T? this[int index] => _items[index];
    public int Count => _items.Count;
    public IEnumerator<T?> GetEnumerator() => _items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public abstract class Resource
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Path { get; set; } = string.Empty;
    public ResourceMetadata Metadata { get; set; } = new();

    // Who depends on ME (reverse dependency tracking)
    public IntrusiveLinkedList<ResourceDependencyRef> DependencyRefs { get; } = new();

    // What I depend on (forward dependency tracking)
    private readonly List<ResourceDependencyRef> _dependencies = new();

    public void AddDependency(Resource? target)
    {
        if (target == null) return;
        var depRef = new ResourceDependencyRef(target, this);
        target.DependencyRefs.AddLast(depRef);
        _dependencies.Add(depRef);
    }

    public void RemoveDependency(Resource? target)
    {
        if (target == null) return;
        var dep = _dependencies.FirstOrDefault(d => d.Target == target);
        if (dep != null)
        {
            target.DependencyRefs.Remove(dep);
            _dependencies.Remove(dep);
        }
    }

    public IEnumerable<Resource> GetDependencies() => _dependencies.Select(d => d.Target);

    public virtual void SetGroupDependencies(List<Resource> deps) { }
}

public class ResourceMetadata
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool IsDirty { get; set; }
    public int TagIndex { get; set; } = -1;
}

public class ResourcesManager
{
    private readonly Dictionary<Guid, Resource> _resources = [];

    public void Add(Resource r) => _resources[r.Id] = r;

    public bool Get<T>(Guid id, out T? r) where T : Resource
    {
        if (!_resources.TryGetValue(id, out Resource? tmp))
        {
            r = null;
            return false;
        }

        r = tmp as T;
        return true;
    }

    public IEnumerable<Resource> GetAll() => _resources.Values;
}
