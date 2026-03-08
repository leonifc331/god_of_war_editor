using System.Numerics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Core;

public interface ICommand
{
    string Description { get; }
    void Undo();
}

public class CommandManager
{
    private const int MaxHistory = 100;

    private readonly List<ICommand> _history = new();

    public IReadOnlyList<ICommand> History => _history;
    public bool CanUndo => _history.Count > 0;

    public event Action? OnHistoryChanged;

    public void Do(string description, Action execute, Action undo)
    {
        execute();
        _history.Add(new LambdaCommand(description, undo));
        TrimHistory();
        OnHistoryChanged?.Invoke();
    }

    public void Push(string description, Action undo)
    {
        _history.Add(new LambdaCommand(description, undo));
        TrimHistory();
        OnHistoryChanged?.Invoke();
    }

    public void Push(ICommand command)
    {
        _history.Add(command);
        TrimHistory();
        OnHistoryChanged?.Invoke();
    }

    public void Undo()
    {
        if (_history.Count == 0) return;
        var cmd = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        cmd.Undo();
        OnHistoryChanged?.Invoke();
    }

    private void TrimHistory()
    {
        while (_history.Count > MaxHistory)
            _history.RemoveAt(0);
    }

    private class LambdaCommand : ICommand
    {
        public string Description { get; }
        private readonly Action _undo;

        public LambdaCommand(string description, Action undo)
        {
            Description = description;
            _undo = undo;
        }

        public void Undo() => _undo();
    }
}

public readonly struct InstanceTransformSnapshot : IEquatable<InstanceTransformSnapshot>
{
    public readonly Vector4 LocalPosition;
    public readonly Vector4 Rotation;
    public readonly Vector4 WorldPosition;

    public InstanceTransformSnapshot(GowGameObjectInstance instance)
    {
        var inst = instance.InstanceData;
        LocalPosition = inst.LocalPosition;
        Rotation = inst.Rotation;
        WorldPosition = inst.WorldPosition;
    }

    public void Apply(GowGameObjectInstance instance)
    {
        var inst = instance.InstanceData;
        inst.LocalPosition = LocalPosition;
        inst.Rotation = Rotation;
        inst.WorldPosition = WorldPosition;
        instance.UpdateTransform();
        instance.Metadata.IsDirty = true;
    }

    public bool Equals(InstanceTransformSnapshot other) =>
        LocalPosition == other.LocalPosition &&
        Rotation == other.Rotation &&
        WorldPosition == other.WorldPosition;

    public override bool Equals(object? obj) => obj is InstanceTransformSnapshot s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(LocalPosition, Rotation, WorldPosition);
}

public readonly struct BoneTransformSnapshot : IEquatable<BoneTransformSnapshot>
{
    public readonly Vector3 LocalPosition;
    public readonly Quaternion LocalRotation;
    public readonly Vector3 LocalScale;

    public BoneTransformSnapshot(Bone bone)
    {
        LocalPosition = bone.LocalPosition;
        LocalRotation = bone.LocalRotation;
        LocalScale = bone.LocalScale;
    }

    public void Apply(Bone bone)
    {
        bone.LocalPosition = LocalPosition;
        bone.LocalRotation = LocalRotation;
        bone.LocalScale = LocalScale;
    }

    public bool Equals(BoneTransformSnapshot other) =>
        LocalPosition == other.LocalPosition &&
        LocalRotation == other.LocalRotation &&
        LocalScale == other.LocalScale;

    public override bool Equals(object? obj) => obj is BoneTransformSnapshot s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(LocalPosition, LocalRotation, LocalScale);
}

public class AttachInstanceToContextCommand : ICommand
{
    private readonly WadFile _wad;
    private readonly GowContext _context;
    private readonly GowGameObjectInstance _instance;
    private readonly Action _onSceneChanged;

    private WadTagResource? _createdRefTag;

    public string Description => $"Attach {_instance.Metadata.Name}";

    public AttachInstanceToContextCommand(
        WadFile wad, GowContext context,
        GowGameObjectInstance instance, Action onSceneChanged)
    {
        _wad = wad;
        _context = context;
        _instance = instance;
        _onSceneChanged = onSceneChanged;
    }

    public void Run()
    {
        _context.AddGameObject(_instance);

        _context.CxtData.MaxClients++;
        _context.CxtData.MaxConnections++;
        _context.Metadata.IsDirty = true;

        foreach (var svrCtx in _context.FindServerContexts(_wad))
        {
            if (svrCtx == null) continue;
            svrCtx.ParmData.MaxClients = _context.CxtData.MaxClients;
            svrCtx.ParmData.MaxConnections = _context.CxtData.MaxClients;
            svrCtx.Metadata.IsDirty = true;
        }

        var contextGroup = _wad.FindGroupContainingResource(_context);
        if (contextGroup != null)
        {
            if (_createdRefTag == null)
            {
                _createdRefTag = new WadTagResource
                {
                    Name = _instance.Metadata.Name,
                    Tag = (ushort)WadTagKind.Inst30,
                    Flags = 0,
                    OriginalSize = 0,
                    OriginalData = [],
                    TagIndex = _wad.GetMaxTagIndex() + 1
                };
            }
            contextGroup.Children.Add(_createdRefTag);
        }

        _wad.InvalidateCaches();
        _onSceneChanged();
    }

    public void Undo()
    {
        _context.RemoveGameObject(_instance);

        _context.CxtData.MaxClients--;
        _context.CxtData.MaxConnections--;
        _context.Metadata.IsDirty = true;

        foreach (var svrCtx in _context.FindServerContexts(_wad))
        {
            if (svrCtx == null) continue;
            svrCtx.ParmData.MaxClients = _context.CxtData.MaxClients;
            svrCtx.ParmData.MaxConnections = _context.CxtData.MaxClients;
            svrCtx.Metadata.IsDirty = true;
        }

        if (_createdRefTag != null)
        {
            var contextGroup = _wad.FindGroupContainingResource(_context);
            contextGroup?.Children.Remove(_createdRefTag);
        }

        _wad.InvalidateCaches();
        _onSceneChanged();
    }
}

public class DetachInstanceFromContextCommand : ICommand
{
    private readonly WadFile _wad;
    private readonly GowContext _context;
    private readonly GowGameObjectInstance _instance;
    private readonly Action _onSceneChanged;

    private WadTagResource? _removedRefTag;
    private int _removedRefIndex = -1;
    private WadTagGroup? _contextGroup;

    public string Description => $"Detach {_instance.Metadata.Name}";

    public DetachInstanceFromContextCommand(
        WadFile wad, GowContext context,
        GowGameObjectInstance instance, Action onSceneChanged)
    {
        _wad = wad;
        _context = context;
        _instance = instance;
        _onSceneChanged = onSceneChanged;
    }

    public void Run()
    {
        _context.RemoveGameObject(_instance);

        _context.CxtData.MaxClients--;
        _context.CxtData.MaxConnections--;
        _context.Metadata.IsDirty = true;

        foreach (var svrCtx in _context.FindServerContexts(_wad))
        {
            if (svrCtx == null) continue;
            svrCtx.ParmData.MaxClients = _context.CxtData.MaxClients;
            svrCtx.ParmData.MaxConnections = _context.CxtData.MaxClients;
            svrCtx.Metadata.IsDirty = true;
        }

        _contextGroup = _wad.FindGroupContainingResource(_context);
        if (_contextGroup != null)
        {
            _removedRefTag = _wad.FindNameReferenceInGroup(_contextGroup, _instance.Metadata.Name);
            if (_removedRefTag != null)
            {
                _removedRefIndex = _contextGroup.Children.IndexOf(_removedRefTag);
                _contextGroup.Children.Remove(_removedRefTag);
            }
        }

        _wad.InvalidateCaches();
        _onSceneChanged();
    }

    public void Undo()
    {
        _context.AddGameObject(_instance);

        _context.CxtData.MaxClients++;
        _context.CxtData.MaxConnections++;
        _context.Metadata.IsDirty = true;

        foreach (var svrCtx in _context.FindServerContexts(_wad))
        {
            if (svrCtx == null) continue;
            svrCtx.ParmData.MaxClients = _context.CxtData.MaxClients;
            svrCtx.ParmData.MaxConnections = _context.CxtData.MaxClients;
            svrCtx.Metadata.IsDirty = true;
        }

        if (_removedRefTag != null && _contextGroup != null)
        {
            if (_removedRefIndex >= 0 && _removedRefIndex <= _contextGroup.Children.Count)
                _contextGroup.Children.Insert(_removedRefIndex, _removedRefTag);
            else
                _contextGroup.Children.Add(_removedRefTag);
        }

        _wad.InvalidateCaches();
        _onSceneChanged();
    }
}

public class DeleteInstanceCommand : ICommand
{
    private readonly WadFile _wad;
    private readonly GowGameObjectInstance _instance;
    private readonly Action _onSceneChanged;

    private readonly List<ContextAttachment> _contextAttachments = [];
    private GroupRemoval? _instanceGroupRemoval;
    private GroupRemoval? _prototypeGroupRemoval;
    private List<(string Name, int TagIndex, Resource Resource)> _unregisteredResources = [];

    public string Description => $"Delete {_instance.Metadata.Name}";

    public DeleteInstanceCommand(WadFile wad, GowGameObjectInstance instance, Action onSceneChanged)
    {
        _wad = wad;
        _instance = instance;
        _onSceneChanged = onSceneChanged;
    }

    public void Run()
    {
        foreach (var ctx in _wad.GetResourcesOfType<GowContext>().ToList())
        {
            if (!ctx.GameObjects.Contains(_instance)) continue;

            var contextGroup = _wad.FindGroupContainingResource(ctx);
            WadTagResource? refTag = null;
            int refIndex = -1;

            if (contextGroup != null)
            {
                refTag = _wad.FindNameReferenceInGroup(contextGroup, _instance.Metadata.Name);
                if (refTag != null)
                {
                    refIndex = contextGroup.Children.IndexOf(refTag);
                    contextGroup.Children.Remove(refTag);
                }
            }

            ctx.RemoveGameObject(_instance);
            _contextAttachments.Add(new ContextAttachment(ctx, contextGroup, refTag, refIndex));
        }

        var instanceTag = _wad.FindTagForResource(_instance);
        if (instanceTag != null)
        {
            var parent = _wad.FindTagParent(instanceTag);
            if (parent != null && parent.Value.ParentGroup != null)
            {
                var group = parent.Value.ParentGroup;
                var grandParent = _wad.FindTagParent(group);
                if (grandParent != null)
                {
                    int idx = grandParent.Value.ParentList.IndexOf(group);
                    grandParent.Value.ParentList.Remove(group);
                    _instanceGroupRemoval = new GroupRemoval(group, grandParent.Value.ParentList, idx);

                    foreach (var res in _wad.GetGroupResources(group))
                    {
                        _unregisteredResources.Add((res.Metadata.Name, res.Metadata.TagIndex, res));
                        _wad.UnregisterResource(res);
                    }
                }
            }
        }

        if (!_unregisteredResources.Any(r => r.Resource.Id == _instance.Id))
        {
            _unregisteredResources.Add((_instance.Metadata.Name, _instance.Metadata.TagIndex, _instance));
            _wad.UnregisterResource(_instance);
        }

        var protoName = _instance.InstanceData.ObjectName;
        bool prototypeShared = _wad.GetResourcesOfType<GowGameObjectInstance>()
            .Any(inst => inst.Id != _instance.Id && inst.InstanceData.ObjectName == protoName);

        if (!prototypeShared && _instance.Prototype.Value != null)
        {
            var protoGroup = _wad.FindGroupContainingResource(_instance.Prototype.Value);
            if (protoGroup != null && _instanceGroupRemoval?.Group != protoGroup)
            {
                var protoParent = _wad.FindTagParent(protoGroup);
                if (protoParent != null)
                {
                    int idx = protoParent.Value.ParentList.IndexOf(protoGroup);
                    protoParent.Value.ParentList.Remove(protoGroup);
                    _prototypeGroupRemoval = new GroupRemoval(protoGroup, protoParent.Value.ParentList, idx);

                    foreach (var res in _wad.GetGroupResources(protoGroup))
                    {
                        if (!_unregisteredResources.Any(r => r.Resource.Id == res.Id))
                        {
                            _unregisteredResources.Add((res.Metadata.Name, res.Metadata.TagIndex, res));
                            _wad.UnregisterResource(res);
                        }
                    }
                }
            }
        }

        _wad.InvalidateCaches();
        _onSceneChanged();
    }

    public void Undo()
    {
        if (_prototypeGroupRemoval != null)
        {
            var r = _prototypeGroupRemoval;
            if (r.Index >= 0 && r.Index <= r.ParentList.Count)
                r.ParentList.Insert(r.Index, r.Group);
            else
                r.ParentList.Add(r.Group);
        }

        if (_instanceGroupRemoval != null)
        {
            var r = _instanceGroupRemoval;
            if (r.Index >= 0 && r.Index <= r.ParentList.Count)
                r.ParentList.Insert(r.Index, r.Group);
            else
                r.ParentList.Add(r.Group);
        }

        foreach (var (name, tagIndex, resource) in _unregisteredResources)
        {
            _wad.RegisterResource(name, tagIndex, resource);
        }
        _unregisteredResources.Clear();

        foreach (var att in _contextAttachments)
        {
            att.Context.AddGameObject(_instance);

            if (att.RefTag != null && att.ContextGroup != null)
            {
                if (att.RefIndex >= 0 && att.RefIndex <= att.ContextGroup.Children.Count)
                    att.ContextGroup.Children.Insert(att.RefIndex, att.RefTag);
                else
                    att.ContextGroup.Children.Add(att.RefTag);
            }
        }
        _contextAttachments.Clear();

        _instanceGroupRemoval = null;
        _prototypeGroupRemoval = null;

        _wad.InvalidateCaches();
        _onSceneChanged();
    }

    private record ContextAttachment(
        GowContext Context, WadTagGroup? ContextGroup,
        WadTagResource? RefTag, int RefIndex);

    private record GroupRemoval(WadTagGroup Group, List<WadTag> ParentList, int Index);
}

public readonly struct ZoneSnapshot : IEquatable<ZoneSnapshot>
{
    public readonly Vector3 Min;
    public readonly Vector3 Max;

    public ZoneSnapshot(Resources.RibZone zone)
    {
        Min = zone.Min;
        Max = zone.Max;
    }

    public void Apply(Resources.RibZone zone)
    {
        zone.Min = Min;
        zone.Max = Max;
    }

    public bool Equals(ZoneSnapshot other) => Min == other.Min && Max == other.Max;
    public override bool Equals(object? obj) => obj is ZoneSnapshot s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(Min, Max);
}

public readonly struct MatLayerSnapshot : IEquatable<MatLayerSnapshot>
{
    public readonly ulong Flags;
    public readonly ulong FlagsMask;
    public readonly Vector4 NormalisedColorOffset;
    public readonly float Alpha;
    public readonly uint UFlags;

    public MatLayerSnapshot(RenMaterialStage layer)
    {
        Flags = layer._Flags;
        FlagsMask = layer._FlagsMask;
        NormalisedColorOffset = layer.m_NormalisedColorOffset;
        Alpha = layer.m_fAlpha;
        UFlags = layer._uFlags;
    }

    public void Apply(RenMaterialStage layer)
    {
        layer._Flags = Flags;
        layer._FlagsMask = FlagsMask;
        layer.m_NormalisedColorOffset = NormalisedColorOffset;
        layer.m_fAlpha = Alpha;
        layer._uFlags = UFlags;
        layer.ParseFlags();
    }

    public bool Equals(MatLayerSnapshot other) =>
        Flags == other.Flags && FlagsMask == other.FlagsMask &&
        NormalisedColorOffset == other.NormalisedColorOffset &&
        Alpha == other.Alpha && UFlags == other.UFlags;

    public override bool Equals(object? obj) => obj is MatLayerSnapshot s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(Flags, FlagsMask, NormalisedColorOffset, Alpha, UFlags);
}

public readonly struct MatSnapshot : IEquatable<MatSnapshot>
{
    public readonly uint Unk0x04;
    public readonly Vector3 AmbientDiffuseSpecCoeff;
    public readonly float SpecularFocusCoeff;
    public readonly Vector3 EmissiveColor;
    public readonly float Alpha;
    public readonly float DefaultAlpha;
    public readonly float Unk0x2c;
    public readonly uint Unk0x30;
    public readonly MatLayerSnapshot[] Layers;

    public MatSnapshot(Mat mat)
    {
        Unk0x04 = mat.Unk0x04;
        AmbientDiffuseSpecCoeff = mat.m_AmbientDiffuseSpecCoeff;
        SpecularFocusCoeff = mat.m_fSpecularFocusCoeff;
        EmissiveColor = mat.m_EmissiveColor;
        Alpha = mat.m_fAlpha;
        DefaultAlpha = mat.m_fDefaultAlpha;
        Unk0x2c = mat.Unk0x2c;
        Unk0x30 = mat.Unk0x30;
        Layers = new MatLayerSnapshot[mat.Layers.Length];
        for (int i = 0; i < mat.Layers.Length; i++)
            Layers[i] = new MatLayerSnapshot(mat.Layers[i]);
    }

    public void Apply(Mat mat)
    {
        mat.Unk0x04 = Unk0x04;
        mat.m_AmbientDiffuseSpecCoeff = AmbientDiffuseSpecCoeff;
        mat.m_fSpecularFocusCoeff = SpecularFocusCoeff;
        mat.m_EmissiveColor = EmissiveColor;
        mat.m_fAlpha = Alpha;
        mat.m_fDefaultAlpha = DefaultAlpha;
        mat.Unk0x2c = Unk0x2c;
        mat.Unk0x30 = Unk0x30;
        for (int i = 0; i < Layers.Length && i < mat.Layers.Length; i++)
            Layers[i].Apply(mat.Layers[i]);
        mat.CalculateSubLayer();
        mat.CalculateLayerFromFlags();
        mat.CalculateSortKey();
    }

    public bool Equals(MatSnapshot other)
    {
        if (Unk0x04 != other.Unk0x04 || AmbientDiffuseSpecCoeff != other.AmbientDiffuseSpecCoeff ||
            SpecularFocusCoeff != other.SpecularFocusCoeff || EmissiveColor != other.EmissiveColor ||
            Alpha != other.Alpha || DefaultAlpha != other.DefaultAlpha ||
            Unk0x2c != other.Unk0x2c || Unk0x30 != other.Unk0x30)
            return false;
        if (Layers.Length != other.Layers.Length) return false;
        for (int i = 0; i < Layers.Length; i++)
            if (!Layers[i].Equals(other.Layers[i])) return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is MatSnapshot s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(Unk0x04, AmbientDiffuseSpecCoeff, Alpha, Layers.Length);
}

public readonly struct EntitySnapshot : IEquatable<EntitySnapshot>
{
    public readonly System.Numerics.Matrix4x4 Matrix;
    public readonly ushort JointID;
    public readonly ushort Padding0x42;
    public readonly short VolumeID;
    public readonly ushort Policy;
    public readonly ushort[] TargetEntityIds;
    public readonly EntityHandler[] Handlers;
    public readonly ScriptVariable[] Variables;

    public EntitySnapshot(GowEntityData entity)
    {
        Matrix = entity.Matrix;
        JointID = entity.JointID;
        Padding0x42 = entity.Padding0x42;
        VolumeID = entity.VolumeID;
        Policy = entity.Policy;
        TargetEntityIds = entity.TargetEntityIds.ToArray();
        Handlers = entity.Handlers.Select(h => h.Clone()).ToArray();
        Variables = entity.Variables.Select(v => new ScriptVariable { Type = v.Type, Name = v.Name }).ToArray();
    }

    public void Apply(GowEntityData entity)
    {
        entity.Matrix = Matrix;
        entity.JointID = JointID;
        entity.Padding0x42 = Padding0x42;
        entity.VolumeID = VolumeID;
        entity.Policy = Policy;
        entity.TargetEntityIds = TargetEntityIds.ToArray();
        entity.Handlers = Handlers.Select(h => h.Clone()).ToArray();
        entity.Variables = Variables.Select(v => new ScriptVariable { Type = v.Type, Name = v.Name }).ToArray();
    }

    public bool Equals(EntitySnapshot other) =>
        Matrix == other.Matrix && JointID == other.JointID &&
        VolumeID == other.VolumeID && Policy == other.Policy;

    public override bool Equals(object? obj) => obj is EntitySnapshot s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(Matrix, JointID, VolumeID, Policy);
}
