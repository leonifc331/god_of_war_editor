using GowEditor.Core.Resources;

namespace GowEditor.Core.Scene;

public abstract class SceneNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public SceneNode? Parent { get; set; }
    public List<SceneNode> Children { get; } = new();

    public bool IsSelected { get; set; }
    public bool IsExpanded { get; set; } = true;

    public abstract string Icon { get; }

    public void AddChild(SceneNode child)
    {
        child.Parent = this;
        Children.Add(child);
    }

    public IEnumerable<SceneNode> GetDescendants()
    {
        foreach (var child in Children)
        {
            yield return child;
            foreach (var desc in child.GetDescendants())
                yield return desc;
        }
    }

    public IEnumerable<T> GetDescendantsOfType<T>() where T : SceneNode
    {
        foreach (var child in Children)
        {
            if (child is T typed)
                yield return typed;
            foreach (var desc in child.GetDescendantsOfType<T>())
                yield return desc;
        }
    }

    public IEnumerable<SceneNode> FindAll(Func<SceneNode, bool> predicate)
    {
        if (predicate(this))
            yield return this;
        foreach (var child in Children)
            foreach (var found in child.FindAll(predicate))
                yield return found;
    }

    public T? FindAncestor<T>() where T : SceneNode
    {
        var current = Parent;
        while (current != null)
        {
            if (current is T typed)
                return typed;
            current = current.Parent;
        }
        return null;
    }

    public int CountNodes() => 1 + Children.Sum(c => c.CountNodes());
}

public class ContextNode : SceneNode
{
    public GowContext Context { get; }
    public override string Icon => "[C]";

    public ContextNode(GowContext context)
    {
        Context = context;
        Id = context.Id;
        Name = context.Metadata.Name;
    }

    public int InstanceCount => Children.Count(c => c is InstanceNode);
}

public class InstanceNode : SceneNode
{
    public GowGameObjectInstance Instance { get; }
    public GowGameObjectPrototype? Prototype => Instance.Prototype.Value;
    public override string Icon => "[I]";

    public InstanceNode(GowGameObjectInstance instance)
    {
        Instance = instance;
        Id = instance.Id;
        Name = instance.Metadata.Name;
    }

}

public class JointNode : SceneNode
{
    public Bone Joint { get; }
    public int JointIndex { get; }
    public override string Icon => "[J]";

    public JointNode(Bone joint, int index)
    {
        Joint = joint;
        JointIndex = index;
        Name = joint.Name;
    }
}

public class CollisionBallNode : SceneNode
{
    public GowCollision Collision { get; }
    public int BallIndex { get; }
    public override string Icon => "[b]";

    public CollisionBallNode(GowCollision collision, int ballIndex, string name)
    {
        Collision = collision;
        BallIndex = ballIndex;
        Name = name;
    }
}

public class CollisionMeshNode : SceneNode
{
    public GowCollision Collision { get; }
    public int MeshIndex { get; }
    public override string Icon => "[c]";

    public CollisionMeshNode(GowCollision collision, int meshIndex, string name)
    {
        Collision = collision;
        MeshIndex = meshIndex;
        Name = name;
    }
}

public class EmitterNode : SceneNode
{
    public override string Icon => "[E]";

    public EmitterNode(string name)
    {
        Name = name;
    }
}

public class ScriptNode : SceneNode
{
    public GowScript Script { get; }
    public override string Icon => "[s]";

    public ScriptNode(GowScript script)
    {
        Script = script;
        Id = script.Id;
        Name = script.Metadata.Name;
    }
}

public class LevelCollisionNode : SceneNode
{
    public GowCollision Collision { get; }
    public override string Icon => "[L]";

    public LevelCollisionNode(GowCollision collision)
    {
        Collision = collision;
        Id = collision.Id;
        Name = collision.Metadata.Name;
    }
}

public class ZoneNode : SceneNode
{
    public GowCollision Collision { get; }
    public CollisionRibSheet RibSheet { get; }
    public int ZoneIndex { get; }
    public override string Icon => "[Z]";

    public ZoneNode(GowCollision collision, CollisionRibSheet ribSheet, int zoneIndex)
    {
        Collision = collision;
        RibSheet = ribSheet;
        ZoneIndex = zoneIndex;

        var zone = ribSheet.Zones[zoneIndex];
        var label = zone.ResolvedContextNames.Length > 0
            ? string.Join(", ", zone.ResolvedContextNames)
            : $"ref={zone.ContextZoneRef}";
        Name = $"Zone {zoneIndex} ({label})";
    }
}
