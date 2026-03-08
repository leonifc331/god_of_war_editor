using GowEditor.Core.Resources;

namespace GowEditor.Editors.Inspector;

public enum SelectionTarget
{
    Instance,
    Joint,
    MeshPart,
    LodGroup,
    Primitive,
    CollisionBall,
    CollisionMesh,
    Entity,
    Script,
    Context
}

public enum CollisionElementType
{
    None,
    Ball,
    Mesh,
    Triangle,
    Quad
}

public class SelectionState
{
    public Guid? ContextId { get; set; }
    public GowContext? Context { get; set; }
    public Guid? InstanceId { get; set; }
    public GowGameObjectInstance? Instance { get; set; }
    public GowGameObjectPrototype? Object { get; set; }

    public SelectionTarget Target { get; set; } = SelectionTarget.Instance;

    public int? JointIndex { get; set; }

    public Guid? MeshId { get; set; }
    public int? PartIndex { get; set; }
    public int? GroupIndex { get; set; }
    public int? PrimitiveIndex { get; set; }

    public Guid? CollisionId { get; set; }
    public int? CollisionElementIndex { get; set; }
    public CollisionElementType CollisionType { get; set; }

    public int? ScriptIndex { get; set; }

    public int? EntityIndex { get; set; }
    public GowEntityData? SelectedEntity { get; set; }

    public Bone? Joint { get; set; }
    public GowMesh? Mesh { get; set; }
    public GowCollision? Collision { get; set; }
    public GowScript? Script { get; set; }

    public void SelectContext(GowContext context)
    {
        Clear();
        Target = SelectionTarget.Context;
        ContextId = context.Id;
        Context = context;
    }

    public void SelectInstance(GowGameObjectInstance inst, Guid? contextId = null)
    {
        ContextId = contextId;
        Context = null;
        InstanceId = inst.Id;
        Instance = inst;
        Object = inst.Prototype.Value;
        ClearSubSelection();
    }

    public void SelectJoint(int index)
    {
        if (Object?.Skeleton == null || index < 0 || index >= Object.Skeleton.Bones.Count)
            return;

        Target = SelectionTarget.Joint;
        JointIndex = index;
        Joint = Object.Skeleton.Bones[index];

        MeshId = null;
        PartIndex = null;
        GroupIndex = null;
        PrimitiveIndex = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Mesh = null;
        Collision = null;
        ScriptIndex = null;
        Script = null;
        EntityIndex = null;
        SelectedEntity = null;
    }

    public void SelectMeshPart(Guid meshId, int partIndex)
    {
        Target = SelectionTarget.MeshPart;
        MeshId = meshId;
        PartIndex = partIndex;
        GroupIndex = null;
        PrimitiveIndex = null;

        if (Object?.Model.Value != null)
        {
            Mesh = Object.Model.Value.Meshes.FirstOrDefault(m => m?.Id == meshId);
        }

        JointIndex = null;
        Joint = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Collision = null;
        ScriptIndex = null;
        Script = null;
        EntityIndex = null;
        SelectedEntity = null;
    }

    public void SelectLodGroup(Guid meshId, int partIndex, int groupIndex)
    {
        Target = SelectionTarget.LodGroup;
        MeshId = meshId;
        PartIndex = partIndex;
        GroupIndex = groupIndex;
        PrimitiveIndex = null;

        if (Object?.Model.Value != null)
        {
            Mesh = Object.Model.Value.Meshes.FirstOrDefault(m => m?.Id == meshId);
        }

        JointIndex = null;
        Joint = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Collision = null;
        ScriptIndex = null;
        Script = null;
    }

    public void SelectPrimitive(Guid meshId, int partIndex, int groupIndex, int primitiveIndex)
    {
        Target = SelectionTarget.Primitive;
        MeshId = meshId;
        PartIndex = partIndex;
        GroupIndex = groupIndex;
        PrimitiveIndex = primitiveIndex;

        if (Object?.Model.Value != null)
        {
            Mesh = Object.Model.Value.Meshes.FirstOrDefault(m => m?.Id == meshId);
        }

        JointIndex = null;
        Joint = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Collision = null;
        ScriptIndex = null;
        Script = null;
        EntityIndex = null;
        SelectedEntity = null;
    }

    public void SelectCollisionElement(Guid collisionId, CollisionElementType type, int index)
    {
        Target = type switch
        {
            CollisionElementType.Ball => SelectionTarget.CollisionBall,
            CollisionElementType.Mesh => SelectionTarget.CollisionMesh,
            _ => SelectionTarget.Instance
        };

        CollisionId = collisionId;
        CollisionType = type;
        CollisionElementIndex = index;

        if (Object != null)
        {
            Collision = Object.Collisions.FirstOrDefault(c => c?.Id == collisionId);
        }

        JointIndex = null;
        Joint = null;
        MeshId = null;
        PartIndex = null;
        GroupIndex = null;
        PrimitiveIndex = null;
        Mesh = null;
        ScriptIndex = null;
        Script = null;
        EntityIndex = null;
        SelectedEntity = null;
    }

    public void SelectScript(int scriptIndex)
    {
        if (Instance == null || scriptIndex < 0 || scriptIndex >= Instance.Scripts.Count)
            return;

        Target = SelectionTarget.Script;
        ScriptIndex = scriptIndex;
        Script = Instance.Scripts[scriptIndex];

        JointIndex = null;
        Joint = null;
        MeshId = null;
        PartIndex = null;
        GroupIndex = null;
        PrimitiveIndex = null;
        Mesh = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Collision = null;
        EntityIndex = null;
        SelectedEntity = null;
    }

    public void SelectEntity(int entityIndex, GowEntityData entity)
    {
        Target = SelectionTarget.Entity;
        EntityIndex = entityIndex;
        SelectedEntity = entity;

        JointIndex = null;
        Joint = null;
        MeshId = null;
        PartIndex = null;
        GroupIndex = null;
        PrimitiveIndex = null;
        Mesh = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Collision = null;
        ScriptIndex = null;
        Script = null;
    }

    public void ClearSubSelection()
    {
        Target = SelectionTarget.Instance;
        JointIndex = null;
        Joint = null;
        MeshId = null;
        PartIndex = null;
        GroupIndex = null;
        PrimitiveIndex = null;
        Mesh = null;
        CollisionId = null;
        CollisionElementIndex = null;
        CollisionType = CollisionElementType.None;
        Collision = null;
        ScriptIndex = null;
        Script = null;
        EntityIndex = null;
        SelectedEntity = null;
    }

    public void Clear()
    {
        ContextId = null;
        Context = null;
        InstanceId = null;
        Instance = null;
        Object = null;
        ClearSubSelection();
    }

    public bool HasSelection => InstanceId.HasValue || Instance != null || Context != null;

}
