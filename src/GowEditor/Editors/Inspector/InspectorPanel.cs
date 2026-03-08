using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Rendering;
using GowEditor.Serialization;
using ImGuiNET;
using OpenTK.Mathematics;
using System.Numerics;

namespace GowEditor.Editors.Inspector;

public class InspectorPanel
{
    private readonly CommandManager _commands;

    private SelectionState? _selection;
    private JointTreeNode? _jointTree;
    private List<AttachedScript> _scripts = new();
    private readonly JointTreeBuilder _treeBuilder = new();

    private bool _instanceExpanded = true;
    private bool _objectExpanded = true;
    private bool _scriptsExpanded = true;
    private bool _detailExpanded = true;

    private bool _useWorldTransform = false;
    private bool _contextAttachedExpanded = true;
    private bool _contextUnattachedExpanded = true;
    private bool _serverContextsExpanded = false;
    private bool _materialExpanded = false;
    private int _selectedEntityIndex = -1;
    private string _targetSearchFilter = "";
    private int _manualTargetId = 0;
    private int _newEntityTypeIndex = 0;
    private string _newEntityName = "";
    private bool _confirmDeleteEntity = false;
    private int _deleteEntityIndex = -1;
    private int _createEntityJointId = -1;
    private bool _openCreateEntityPopup = false;
    private int _editingHandlerEntityUid = -1;
    private ushort _editingHandlerId = 0;
    private string _handlerAsmText = "";
    private string? _handlerAsmError;

    private InstanceTransformSnapshot? _instanceDragSnapshot;
    private BoneTransformSnapshot? _boneDragSnapshot;
    private Core.EntitySnapshot? _entityDragSnapshot;
    private System.Numerics.Vector3? _cachedRotationEuler;

    private List<GowGameObjectInstance>? _unattachedInstances;

    public Action<SelectionState>? OnSelectionChanged { get; set; }
    public Action<Resource>? OnResourceDoubleClicked { get; set; }
    public Action<GowContext, GowGameObjectInstance>? OnAttachRequested { get; set; }
    public Action<GowContext, GowGameObjectInstance>? OnDetachRequested { get; set; }
    public Action<GowGameObjectInstance>? OnDeleteRequested { get; set; }
    public Action<GowGameObjectInstance>? OnExportGltfRequested { get; set; }
    public Action<GowGameObjectInstance>? OnReplaceGltfRequested { get; set; }
    public Action<GowGameObjectPrototype>? OnExportCollisionGltfRequested { get; set; }
    public Action<GowGameObjectPrototype>? OnReplaceCollisionGltfRequested { get; set; }
    public Action<ushort>? OnNavigateToEntity { get; set; }

    public TextureManager? TextureManager { get; set; }
    public EntityContext? EntityContext { get; set; }

    public InspectorPanel(CommandManager commands)
    {
        _commands = commands;
    }

    public void SetSelection(SelectionState? selection)
    {
        _selection = selection;
        _materialExpanded = false;
        _cachedRotationEuler = null;

        if (selection?.Object != null)
        {
            var allEntities = CollectAllEntities(selection);
            _jointTree = _treeBuilder.BuildTree(selection.Object, selection.Object.Model.Value, allEntities);
        }
        else
        {
            _jointTree = null;
        }

        _scripts.Clear();
        if (selection?.Instance != null)
        {
            for (int i = 0; i < selection.Instance.Scripts.Count; i++)
            {
                var script = selection.Instance.Scripts[i];
                if (script != null)
                {
                    _scripts.Add(new AttachedScript
                    {
                        Script = script,
                        ScriptIndex = i
                    });
                }
            }
        }
    }

    public void SetUnattachedInstances(List<GowGameObjectInstance>? instances)
    {
        _unattachedInstances = instances;
    }

    public void Render()
    {
        var avail = ImGui.GetContentRegionAvail();
        ImGui.BeginChild("InspectorScroll", avail, ImGuiChildFlags.None, ImGuiWindowFlags.None);

        if (_selection == null || !_selection.HasSelection)
        {
            RenderEmptyState();
            ImGui.EndChild();
            return;
        }

        if (_selection.Target == SelectionTarget.Context && _selection.Context != null && _selection.Instance == null)
        {
            RenderContextSection();
            ImGui.EndChild();
            return;
        }

        RenderInstanceSection();
        RenderActionsSection();
        RenderObjectHierarchySection();
        RenderScriptsSection();
        RenderEntityDeleteConfirmation();
        if (_openCreateEntityPopup)
        {
            ImGui.OpenPopup("CreateEntityPopup");
            _openCreateEntityPopup = false;
        }
        RenderCreateEntityPopup();
        RenderDetailSection();
        ImGui.EndChild();
    }

    private void RenderEmptyState()
    {
        ImGui.TextDisabled("No instance selected");
        ImGui.Spacing();
        ImGui.TextDisabled("Select an instance from");
        ImGui.TextDisabled("the tree to edit properties.");
    }

    private void RenderContextSection()
    {
        var ctx = _selection!.Context!;
        var cxt = ctx.CxtData;

        ImGui.TextColored(new System.Numerics.Vector4(0.5f, 1f, 0.5f, 1f),
            $"Context: {ctx.Metadata.Name}");
        ImGui.SameLine();
        if (cxt.IsRoot)
            ImGui.TextColored(new System.Numerics.Vector4(1f, 1f, 0.5f, 1f), "(Root)");
        else
            ImGui.TextColored(new System.Numerics.Vector4(0.7f, 0.7f, 1f, 1f), $"(#{cxt.ContextIndex})");

        ImGui.Separator();

        if (ImGui.CollapsingHeader("CXT Fields", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Indent();

            int maxClients = (int)cxt.MaxClients;
            if (ImGui.InputInt("MaxClients", ref maxClients))
            {
                if (maxClients >= 0)
                {
                    var oldMax = cxt.MaxClients;
                    cxt.MaxClients = (uint)maxClients;
                    cxt.MaxConnections = (uint)maxClients;
                    ctx.Metadata.IsDirty = true;
                    _commands.Push("Edit MaxClients", () =>
                    {
                        cxt.MaxClients = oldMax;
                        cxt.MaxConnections = oldMax;
                        ctx.Metadata.IsDirty = true;
                    });
                }
            }
            ImGui.SameLine();
            ImGui.TextDisabled("(MaxConnections auto-synced)");

            ImGui.Text($"Priority: {cxt.Priority}");
            ImGui.Text($"Field18: {cxt.Field18}");
            ImGui.Text($"ContextIndex: {cxt.ContextIndex}");

            int usedSlots = ctx.GameObjects.Count;
            int available = (int)cxt.MaxClients - usedSlots;
            ImGui.Text($"Clients: {usedSlots}/{cxt.MaxClients}");
            ImGui.SameLine();
            if (available < 0)
                ImGui.TextColored(new System.Numerics.Vector4(1f, 0.3f, 0.3f, 1f),
                    $"(overflow by {-available}!)");
            else if (available < 10)
                ImGui.TextColored(new System.Numerics.Vector4(1f, 1f, 0.3f, 1f),
                    $"({available} free)");
            else
                ImGui.TextDisabled($"({available} free)");

            ImGui.Unindent();
        }

        if (ctx.ServerContexts.Count > 0)
        {
            ImGui.SetNextItemOpen(_serverContextsExpanded, ImGuiCond.Once);
            _serverContextsExpanded = ImGui.CollapsingHeader(
                $"Server Contexts ({ctx.ServerContexts.Count})##serverctx");

            if (_serverContextsExpanded)
            {
                RenderServerContextsTable(ctx.ServerContexts.ToList());
            }
        }

        ImGui.Separator();

        var avail = ImGui.GetContentRegionAvail();
        ImGui.BeginChild("ContextInspectorScroll", avail, ImGuiChildFlags.None, ImGuiWindowFlags.None);

        ImGui.SetNextItemOpen(_contextAttachedExpanded, ImGuiCond.Once);
        _contextAttachedExpanded = ImGui.CollapsingHeader(
            $"Attached Instances ({ctx.GameObjects.Count})##attached", ImGuiTreeNodeFlags.DefaultOpen);

        if (_contextAttachedExpanded)
        {
            ImGui.Indent();
            foreach (var inst in ctx.GameObjects.ToList())
            {
                if (inst == null) continue;
                ImGui.Text(inst.Metadata.Name);
                ImGui.SameLine();
                if (ImGui.SmallButton($"Detach##{inst.Id}"))
                {
                    OnDetachRequested?.Invoke(ctx, inst);
                }
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.4f, 0.4f, 1f));
                if (ImGui.SmallButton($"Delete##{inst.Id}"))
                {
                    OnDeleteRequested?.Invoke(inst);
                }
                ImGui.PopStyleColor();
            }
            ImGui.Unindent();
        }

        ImGui.Separator();

        if (_unattachedInstances != null && _unattachedInstances.Count > 0)
        {
            ImGui.SetNextItemOpen(_contextUnattachedExpanded, ImGuiCond.Once);
            _contextUnattachedExpanded = ImGui.CollapsingHeader(
                $"Unattached Instances ({_unattachedInstances.Count})##unattached", ImGuiTreeNodeFlags.DefaultOpen);

            if (_contextUnattachedExpanded)
            {
                ImGui.Indent();
                foreach (var inst in _unattachedInstances.ToList())
                {
                    ImGui.Text(inst.Metadata.Name);
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Attach##{inst.Id}"))
                    {
                        OnAttachRequested?.Invoke(ctx, inst);
                    }
                    ImGui.SameLine();
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.4f, 0.4f, 1f));
                    if (ImGui.SmallButton($"Delete##unatt_{inst.Id}"))
                    {
                        OnDeleteRequested?.Invoke(inst);
                    }
                    ImGui.PopStyleColor();
                }
                ImGui.Unindent();
            }
        }
        else
        {
            ImGui.TextDisabled("No unattached instances");
        }

        ImGui.EndChild();
    }

    private void RenderInstanceSection()
    {
        if (_selection?.Instance == null) return;

        var instance = _selection.Instance;
        var inst = instance.InstanceData;

        ImGui.SetNextItemOpen(_instanceExpanded, ImGuiCond.Once);
        _instanceExpanded = ImGui.CollapsingHeader($"Instance: {instance.Metadata.Name}", ImGuiTreeNodeFlags.DefaultOpen);

        if (!_instanceExpanded) return;

        ImGui.Indent();

        var pos = new System.Numerics.Vector3(
            inst.LocalPosition.X,
            inst.LocalPosition.Y,
            inst.LocalPosition.Z);

        if (ImGui.DragFloat3("Position", ref pos, 0.1f))
        {
            inst.LocalPosition = new System.Numerics.Vector4(pos.X, pos.Y, pos.Z, inst.LocalPosition.W);
            instance.UpdateTransform();
            instance.Metadata.IsDirty = true;
        }
        if (ImGui.IsItemActivated())
            _instanceDragSnapshot = new InstanceTransformSnapshot(instance);
        if (ImGui.IsItemDeactivatedAfterEdit() && _instanceDragSnapshot.HasValue)
        {
            var snap = _instanceDragSnapshot.Value;
            if (!snap.Equals(new InstanceTransformSnapshot(instance)))
                _commands.Push("Edit Position", () => snap.Apply(instance));
            _instanceDragSnapshot = null;
        }

        var rotDeg = new System.Numerics.Vector3(
            MathHelper.RadiansToDegrees(inst.Rotation.X),
            MathHelper.RadiansToDegrees(inst.Rotation.Y),
            MathHelper.RadiansToDegrees(inst.Rotation.Z));

        if (ImGui.DragFloat3("Rotation", ref rotDeg, 1.0f))
        {
            inst.Rotation = new System.Numerics.Vector4(
                MathHelper.DegreesToRadians(rotDeg.X),
                MathHelper.DegreesToRadians(rotDeg.Y),
                MathHelper.DegreesToRadians(rotDeg.Z),
                inst.Rotation.W);
            instance.UpdateTransform();
            instance.Metadata.IsDirty = true;
        }
        if (ImGui.IsItemActivated())
            _instanceDragSnapshot = new InstanceTransformSnapshot(instance);
        if (ImGui.IsItemDeactivatedAfterEdit() && _instanceDragSnapshot.HasValue)
        {
            var snap = _instanceDragSnapshot.Value;
            if (!snap.Equals(new InstanceTransformSnapshot(instance)))
                _commands.Push("Edit Rotation", () => snap.Apply(instance));
            _instanceDragSnapshot = null;
        }

        float scale = inst.Rotation.W;
        if (scale == 0) scale = 1.0f;

        if (ImGui.DragFloat("Scale", ref scale, 0.01f, 0.001f, 100f))
        {
            inst.Rotation = new System.Numerics.Vector4(
                inst.Rotation.X,
                inst.Rotation.Y,
                inst.Rotation.Z,
                scale);
            instance.UpdateTransform();
            instance.Metadata.IsDirty = true;
        }
        if (ImGui.IsItemActivated())
            _instanceDragSnapshot = new InstanceTransformSnapshot(instance);
        if (ImGui.IsItemDeactivatedAfterEdit() && _instanceDragSnapshot.HasValue)
        {
            var snap = _instanceDragSnapshot.Value;
            if (!snap.Equals(new InstanceTransformSnapshot(instance)))
                _commands.Push("Edit Scale", () => snap.Apply(instance));
            _instanceDragSnapshot = null;
        }

        ImGui.Separator();

        var flagsList = new List<string>();
        if (instance.HasScript("SCR_Sky")) flagsList.Add("SKY");
        if (instance.IsMirror()) flagsList.Add("MIRROR");
        if (inst.Flags != 0) flagsList.Add($"0x{inst.Flags:X4}");

        if (flagsList.Count > 0)
        {
            ImGui.Text("Flags:");
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(0.7f, 0.7f, 1f, 1f),
                string.Join(" | ", flagsList));
        }

        var worldPos = new System.Numerics.Vector3(
            inst.WorldPosition.X,
            inst.WorldPosition.Y,
            inst.WorldPosition.Z);

        if (ImGui.DragFloat3("World Position", ref worldPos, 0.1f))
        {
            inst.WorldPosition = new System.Numerics.Vector4(worldPos.X, worldPos.Y, worldPos.Z, inst.WorldPosition.W);
            instance.Metadata.IsDirty = true;
        }
        if (ImGui.IsItemActivated())
            _instanceDragSnapshot = new InstanceTransformSnapshot(instance);
        if (ImGui.IsItemDeactivatedAfterEdit() && _instanceDragSnapshot.HasValue)
        {
            var snap = _instanceDragSnapshot.Value;
            if (!snap.Equals(new InstanceTransformSnapshot(instance)))
                _commands.Push("Edit World Position", () => snap.Apply(instance));
            _instanceDragSnapshot = null;
        }

        ImGui.Unindent();
    }

    private void RenderActionsSection()
    {
        if (_selection?.Instance == null) return;

        var actionProto = _selection.Object;
        var model = actionProto?.Model.Value;
        bool hasMeshes = model != null && model.Meshes.Count > 0;
        bool hasCollisions = actionProto != null && actionProto.Collisions.Any(c => c?.Shape is CollisionBallHull);

        if (!hasMeshes && !hasCollisions) return;

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (hasMeshes)
        {
            if (ImGui.Button("Export GLTF"))
            {
                OnExportGltfRequested?.Invoke(_selection.Instance);
            }

            ImGui.SameLine();

            if (ImGui.Button("Replace from GLTF"))
            {
                OnReplaceGltfRequested?.Invoke(_selection.Instance);
            }
        }

        if (hasCollisions && !hasMeshes)
        {
            if (ImGui.Button("Export Collision GLTF"))
            {
                OnExportCollisionGltfRequested?.Invoke(actionProto!);
            }

            ImGui.SameLine();

            if (ImGui.Button("Replace Collision from GLTF"))
            {
                OnReplaceCollisionGltfRequested?.Invoke(actionProto!);
            }
        }

        // Rebake STROW for meshes with static prims (0x1D)
        if (model == null) return;
        var meshesWithStaticPrims = model.Meshes.Where(m => m != null && m.HasStaticPrims()).Select(m => m!).ToList();
        if (meshesWithStaticPrims.Count > 0)
        {
            var skeleton = _selection.Object?.Skeleton;
            var instance = _selection.Instance;

            ImGui.Spacing();

            if (skeleton != null)
            {
                // Find joint scale from first static part
                var firstStaticPart = meshesWithStaticPrims[0].MeshData.Parts
                    .FirstOrDefault(p => p.Groups.Any(g => g.Primitives.Any(pr => pr.m_uID == 0x1D)));
                if (firstStaticPart != null)
                {
                    int jointId = firstStaticPart.JointId;
                    var jointWorldMat = jointId < skeleton.CurrentWorldMat.Length
                        ? skeleton.CurrentWorldMat[jointId]
                        : System.Numerics.Matrix4x4.Identity;
                    var combined = jointWorldMat * instance.Transform;

                    // Extract scale from combined matrix (joint * instance)
                    float scaleX = new System.Numerics.Vector3(combined.M11, combined.M12, combined.M13).Length();
                    float scaleY = new System.Numerics.Vector3(combined.M21, combined.M22, combined.M23).Length();
                    float scaleZ = new System.Numerics.Vector3(combined.M31, combined.M32, combined.M33).Length();

                    var currentStrow = meshesWithStaticPrims[0].GetCurrentStrow();
                    if (currentStrow.HasValue)
                    {
                        var curWorld = new System.Numerics.Vector3(
                            FixedPoint.StrowToWorld(currentStrow.Value.X, scaleX),
                            FixedPoint.StrowToWorld(currentStrow.Value.Y, scaleY),
                            FixedPoint.StrowToWorld(currentStrow.Value.Z, scaleZ));
                        ImGui.TextDisabled($"STROW world: ({curWorld.X:F1}, {curWorld.Y:F1}, {curWorld.Z:F1})");
                    }
                    else
                    {
                        ImGui.TextDisabled("STROW: none (static prims without STROW)");
                    }

                    if (ImGui.Button("Rebake STROW"))
                    {
                        var bone = skeleton.Bones[jointId];
                        var parentWorldMat = (bone.ParentIndex >= 0 && bone.ParentIndex < skeleton.CurrentWorldMat.Length)
                            ? skeleton.CurrentWorldMat[bone.ParentIndex]
                            : System.Numerics.Matrix4x4.Identity;

                        var (newStrow, bonePositionNew) = FixedPoint.ComputeStrowConsistent(
                            combined, instance.Transform, parentWorldMat, bone.LocalPosition);

                        // Update joint position to absorb STROW quantization error
                        bone.LocalPosition = bonePositionNew;

                        // Rebuild BindPose for this bone and propagate
                        skeleton.BindPose[jointId] =
                            System.Numerics.Matrix4x4.CreateScale(bone.LocalScale) *
                            System.Numerics.Matrix4x4.CreateFromQuaternion(bone.LocalRotation) *
                            System.Numerics.Matrix4x4.CreateTranslation(bone.LocalPosition);
                        skeleton.UpdatePose();

                        // Recompute combined matrix with updated bone
                        var updatedCombined = skeleton.CurrentWorldMat[jointId] * instance.Transform;

                        foreach (var mesh in meshesWithStaticPrims)
                        {
                            mesh.UpdateStrow(newStrow, updatedCombined);
                            mesh.Metadata.IsDirty = true;
                        }

                        // Persist bone changes to prototype
                        var proto = _selection.Object;
                        proto?.MarkBonesDirty();
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Update STROW values in DMA and adjust joint position to maintain\nconsistency between static (0x1D) and dynamic (0x0E) world positions.");
                }
            }
        }
    }

    private void RenderObjectHierarchySection()
    {
        if (_selection?.Object == null)
        {
            if (_selection?.Instance != null)
            {
                ImGui.TextColored(new System.Numerics.Vector4(1, 0.7f, 0.7f, 1),
                    "No linked object");
            }
            return;
        }

        var obj = _selection.Object;

        ImGui.Separator();
        ImGui.SetNextItemOpen(_objectExpanded, ImGuiCond.Once);
        _objectExpanded = ImGui.CollapsingHeader($"Object: {obj.Metadata.Name}", ImGuiTreeNodeFlags.DefaultOpen);

        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            OnResourceDoubleClicked?.Invoke(obj);
        }

        if (!_objectExpanded) return;

        ImGui.Indent();

        if (_jointTree != null)
        {
            RenderJointTree(_jointTree);
        }
        else if (obj.Skeleton != null && obj.Skeleton.Bones.Count > 0)
        {
            if (ImGui.TreeNode($"Skeleton ({obj.Skeleton.Bones.Count} bones)"))
            {
                ResourceInspectorRenderer.RenderSkeletonTree(obj.Skeleton);
                ImGui.TreePop();
            }
        }

        if (obj.Model.Value != null)
        {
            RenderModelInfo(obj.Model.Value);
        }

        if (obj.Collisions.Count > 0 && obj.Skeleton == null)
        {
            RenderCollisionInfo(obj.Collisions.ToList());
        }

        ImGui.Unindent();
    }

    private void RenderScriptsSection()
    {
        if (_scripts.Count == 0) return;

        ImGui.Separator();
        ImGui.SetNextItemOpen(_scriptsExpanded, ImGuiCond.Once);
        _scriptsExpanded = ImGui.CollapsingHeader($"Scripts ({_scripts.Count})", ImGuiTreeNodeFlags.DefaultOpen);

        if (!_scriptsExpanded) return;

        ImGui.Indent();

        foreach (var script in _scripts)
        {
            RenderAttachedScript(script);
        }

        ImGui.Unindent();
    }

    private void RenderAttachedScript(AttachedScript script)
    {
        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (_selection?.Target == SelectionTarget.Script &&
            _selection.ScriptIndex == script.ScriptIndex)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }

        System.Numerics.Vector4 color;
        string prefix;
        if (script.IsMirror)
        {
            color = new System.Numerics.Vector4(0.5f, 1f, 1f, 1f);
            prefix = "[MIR]";
        }
        else if (script.IsSky)
        {
            color = new System.Numerics.Vector4(0.5f, 0.7f, 1f, 1f);
            prefix = "[SKY]";
        }
        else if (script.IsFog)
        {
            color = new System.Numerics.Vector4(0.7f, 0.7f, 0.7f, 1f);
            prefix = "[FOG]";
        }
        else
        {
            color = new System.Numerics.Vector4(1f, 0.8f, 0.5f, 1f);
            prefix = "[SCR]";
        }

        ImGui.PushStyleColor(ImGuiCol.Text, color);
        bool open = ImGui.TreeNodeEx($"{prefix} {script.Label}##script_{script.ScriptIndex}", flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectScript(script.ScriptIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.Text($"Script: {script.Label}");
            if (!string.IsNullOrEmpty(script.TargetName))
                ImGui.Text($"Type: {script.TargetName}");
            ImGui.EndTooltip();
        }

        if (open) ImGui.TreePop();
    }

    private ResourceRefList<GowEntity>? GetEntityResources()
    {
        var proto = _selection?.Object;
        if (proto != null && proto.EntityResources.Any(r => r != null))
            return proto.EntityResources;
        var inst = _selection?.Instance;
        if (inst != null && inst.EntityResources.Any(r => r != null))
            return inst.EntityResources;
        return null;
    }

    private static List<GowEntityData> CollectAllEntities(SelectionState? selection)
    {
        var result = new List<GowEntityData>();
        ResourceRefList<GowEntity>? entityResources = null;

        var proto = selection?.Object;
        if (proto != null && proto.EntityResources.Any(r => r != null))
            entityResources = proto.EntityResources;
        else
        {
            var inst = selection?.Instance;
            if (inst != null && inst.EntityResources.Any(r => r != null))
                entityResources = inst.EntityResources;
        }

        if (entityResources != null)
            foreach (var entityRes in entityResources)
                if (entityRes != null) result.AddRange(entityRes.Entities);

        return result;
    }

    private void RenderEntityDeleteConfirmation()
    {
        var allEntities = CollectAllEntities(_selection);
        var entityResources = GetEntityResources();

        if (_confirmDeleteEntity && _deleteEntityIndex >= 0 && _deleteEntityIndex < allEntities.Count)
        {
            ImGui.OpenPopup("Delete Entity?");
            _confirmDeleteEntity = false;
        }

        if (ImGui.BeginPopupModal("Delete Entity?", ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (_deleteEntityIndex >= 0 && _deleteEntityIndex < allEntities.Count)
            {
                var delEntity = allEntities[_deleteEntityIndex];
                ImGui.Text($"Delete entity '{delEntity.Name}' (uid:{delEntity.UniqueId})?");
                ImGui.Spacing();

                if (ImGui.Button("Delete", new System.Numerics.Vector2(80, 0)))
                {
                    ExecuteDeleteEntity(delEntity, allEntities, entityResources);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel", new System.Numerics.Vector2(80, 0)))
                {
                    _deleteEntityIndex = -1;
                    ImGui.CloseCurrentPopup();
                }
            }
            else
            {
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
    }

    private void ExecuteDeleteEntity(GowEntityData delEntity, List<GowEntityData> allEntities,
        ResourceRefList<GowEntity>? entityResources)
    {
        GowEntity? ownerRes = null;
        int entityIndexInRes = -1;
        foreach (var entityRes in entityResources ?? Enumerable.Empty<GowEntity?>())
        {
            if (entityRes != null && entityRes.Entities.Contains(delEntity))
            {
                ownerRes = entityRes;
                entityIndexInRes = entityRes.Entities.IndexOf(delEntity);
                break;
            }
        }

        if (ownerRes != null && EntityContext != null)
        {
            var capturedOwner = ownerRes;
            var capturedIndex = entityIndexInRes;
            var capturedContext = EntityContext;

            capturedOwner.RemoveEntity(delEntity, capturedContext);

            _commands.Push($"Delete Entity {delEntity.Name}", () =>
            {
                if (capturedIndex >= 0 && capturedIndex <= capturedOwner.Entities.Count)
                    capturedOwner.Entities.Insert(capturedIndex, delEntity);
                else
                    capturedOwner.Entities.Add(delEntity);
                capturedContext.RegisterEntity(delEntity);
                capturedOwner.Metadata.IsDirty = true;
                RebuildEntityTree();
            });
        }

        if (_selectedEntityIndex >= allEntities.Count - 1)
            _selectedEntityIndex = Math.Max(-1, allEntities.Count - 2);
        _deleteEntityIndex = -1;
        RebuildEntityTree();
    }

    private void RenderCreateEntityPopup()
    {
        if (!ImGui.BeginPopup("CreateEntityPopup"))
            return;

        var instance = _selection?.Instance;
        if (instance == null || EntityContext == null)
        {
            ImGui.EndPopup();
            return;
        }

        ImGui.Text("Create Entity");
        ImGui.Separator();

        var entityTypes = Enum.GetValues<GowEditor.Core.Resources.EntityType>();
        var typeNames = entityTypes.Select(t => EntityTypeRegistry.GetDefinition(t).Name).ToArray();

        ImGui.SetNextItemWidth(150);
        ImGui.Combo("Type", ref _newEntityTypeIndex, typeNames, typeNames.Length);

        ImGui.SetNextItemWidth(150);
        ImGui.InputTextWithHint("##newEntityName", "Entity name", ref _newEntityName, 64);

        ImGui.Spacing();
        if (ImGui.Button("Create", new System.Numerics.Vector2(80, 0)))
        {
            var type = entityTypes[_newEntityTypeIndex];
            var name = string.IsNullOrWhiteSpace(_newEntityName)
                ? $"new_{EntityTypeRegistry.GetDefinition(type).Name}" : _newEntityName;
            var pos = new System.Numerics.Vector3(
                instance.Transform.M41,
                instance.Transform.M42,
                instance.Transform.M43);

            var firstEntityRes = GetEntityResources()?.FirstOrDefault(r => r != null);
            if (firstEntityRes != null)
            {
                var newEntity = firstEntityRes.CreateEntity(type, name, pos, EntityContext);
                // Set JointID to the joint from which the context menu was opened
                if (_createEntityJointId >= 0)
                    newEntity.JointID = (ushort)_createEntityJointId;
                _newEntityName = "";
                RebuildEntityTree();
                var capturedRes = firstEntityRes;
                var capturedCtx = EntityContext;
                _commands.Push("Create Entity", () =>
                {
                    capturedRes.RemoveEntity(newEntity, capturedCtx);
                    RebuildEntityTree();
                });
            }
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new System.Numerics.Vector2(80, 0)))
        {
            _newEntityName = "";
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void RenderEntityDetails(GowEntityData entity, EntityTypeDefinition typeDef, int entityIndex = -1)
    {
        // Transform
        if (ImGui.TreeNodeEx("Transform##entTransform", ImGuiTreeNodeFlags.DefaultOpen))
        {
            var pos = new System.Numerics.Vector3(entity.Matrix.M41, entity.Matrix.M42, entity.Matrix.M43);
            if (ImGui.DragFloat3("Position##entPos", ref pos, 0.1f))
            {
                var m = entity.Matrix;
                m.M41 = pos.X; m.M42 = pos.Y; m.M43 = pos.Z;
                entity.Matrix = m;
                MarkEntityDirty(entity);
            }
            if (ImGui.IsItemActivated())
                _entityDragSnapshot = new Core.EntitySnapshot(entity);
            if (ImGui.IsItemDeactivatedAfterEdit() && _entityDragSnapshot.HasValue)
            {
                var snap = _entityDragSnapshot.Value;
                _commands.Push("Edit Entity Position", () => { snap.Apply(entity); MarkEntityDirty(entity); });
                _entityDragSnapshot = null;
            }

            if (Matrix4x4.Decompose(entity.Matrix, out _, out var rot, out _))
            {
                var euler = QuaternionToEuler(rot);
                ImGui.InputFloat3("Rotation (deg)##entRot", ref euler, "%.1f", ImGuiInputTextFlags.ReadOnly);
            }

            ImGui.TreePop();
        }

        // Properties table
        if (ImGui.TreeNodeEx("Properties##entProps", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("EntityProps", 3,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthFixed, 100);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 40);

                // Type (read-only)
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text("Type");
                ImGui.TableNextColumn();
                ImGui.Text(typeDef.Name);
                if (!string.IsNullOrEmpty(typeDef.Description) && ImGui.IsItemHovered())
                    ImGui.SetTooltip(typeDef.Description);
                ImGui.TableNextColumn();

                // UniqueId (read-only)
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text("UniqueId");
                ImGui.TableNextColumn();
                ImGui.Text($"{entity.UniqueId}");
                ImGui.TableNextColumn();

                // VolumeID
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text("VolumeID");
                ImGui.TableNextColumn();
                int volumeId = entity.VolumeID;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt("##volumeId", ref volumeId))
                {
                    var oldVal = entity.VolumeID;
                    entity.VolumeID = (short)Math.Clamp(volumeId, short.MinValue, short.MaxValue);
                    MarkEntityDirty(entity);
                    var capturedOld = oldVal;
                    _commands.Push("Edit VolumeID", () => { entity.VolumeID = capturedOld; MarkEntityDirty(entity); });
                }
                ImGui.TableNextColumn();
                if (entity.VolumeID != 0)
                {
                    if (ImGui.SmallButton("R##rvol"))
                    {
                        var oldVal = entity.VolumeID;
                        entity.VolumeID = 0;
                        MarkEntityDirty(entity);
                        _commands.Push("Reset VolumeID", () => { entity.VolumeID = oldVal; MarkEntityDirty(entity); });
                    }
                }

                // Policy
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text("Policy");
                if (typeDef.PolicyDescription != null && ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.Text(typeDef.PolicyDescription);
                    foreach (var pv in typeDef.PolicyValues)
                        ImGui.Text($"  {pv.Value}: {pv.Description}");
                    ImGui.EndTooltip();
                }
                ImGui.TableNextColumn();
                int policy = entity.Policy;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt("##policy", ref policy))
                {
                    var oldVal = entity.Policy;
                    entity.Policy = (ushort)Math.Clamp(policy, 0, ushort.MaxValue);
                    MarkEntityDirty(entity);
                    var capturedOld = oldVal;
                    _commands.Push("Edit Policy", () => { entity.Policy = capturedOld; MarkEntityDirty(entity); });
                }
                ImGui.TableNextColumn();
                if (entity.Policy != 0)
                {
                    if (ImGui.SmallButton("R##rpol"))
                    {
                        var oldVal = entity.Policy;
                        entity.Policy = 0;
                        MarkEntityDirty(entity);
                        _commands.Push("Reset Policy", () => { entity.Policy = oldVal; MarkEntityDirty(entity); });
                    }
                }

                // JointID
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text("JointID");
                ImGui.TableNextColumn();
                int jointId = entity.JointID;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt("##jointId", ref jointId))
                {
                    var oldVal = entity.JointID;
                    entity.JointID = (ushort)Math.Clamp(jointId, 0, ushort.MaxValue);
                    MarkEntityDirty(entity);
                    RebuildEntityTree();
                    var capturedOld = oldVal;
                    _commands.Push("Edit JointID", () =>
                    {
                        entity.JointID = capturedOld;
                        MarkEntityDirty(entity);
                        RebuildEntityTree();
                    });
                }
                ImGui.TableNextColumn();
                if (entity.JointID != 0)
                {
                    if (ImGui.SmallButton("R##rjnt"))
                    {
                        var oldVal = entity.JointID;
                        entity.JointID = 0;
                        MarkEntityDirty(entity);
                        RebuildEntityTree();
                        _commands.Push("Reset JointID", () =>
                        {
                            entity.JointID = oldVal;
                            MarkEntityDirty(entity);
                            RebuildEntityTree();
                        });
                    }
                }

                ImGui.EndTable();
            }
            ImGui.TreePop();
        }

        // Handlers table
        if (typeDef.Handlers.Length > 0 && ImGui.TreeNodeEx($"Handlers ({entity.Handlers.Length})##entHandlers",
                ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("EntityHandlers", 4,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            {
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 24);
                ImGui.TableSetupColumn("Handler", ImGuiTableColumnFlags.WidthFixed, 120);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 40);

                foreach (var handlerDef in typeDef.Handlers)
                {
                    var (value, isDefault, isScript, handler) = entity.GetHandlerDisplayValue(handlerDef);
                    bool isEnabled = !isDefault;

                    ImGui.TableNextRow();

                    // Checkbox column - enables/disables handler
                    ImGui.TableNextColumn();
                    if (ImGui.Checkbox($"##en_{handlerDef.Id}", ref isEnabled))
                    {
                        var oldHandlers = entity.Handlers.Select(h => h.Clone()).ToArray();
                        if (isEnabled && isDefault)
                        {
                            // Enable: create handler with default value
                            var newHandler = new EntityHandler
                            {
                                Id = (ushort)handlerDef.Id,
                                IsConstant = true,
                                ConstantType = handlerDef.ValueType,
                                ConstantValue = handlerDef.DefaultValue,
                                Instructions = Array.Empty<ScriptInstruction>(),
                                Decompiled = Array.Empty<string>()
                            };
                            var list = entity.Handlers.ToList();
                            list.Add(newHandler);
                            entity.Handlers = list.ToArray();
                        }
                        else if (!isEnabled && !isDefault)
                        {
                            // Disable: remove handler
                            entity.Handlers = entity.Handlers.Where(h => h.Id != handlerDef.Id).ToArray();
                        }
                        MarkEntityDirty(entity);
                        _commands.Push(isEnabled ? "Enable Handler" : "Disable Handler", () =>
                        {
                            entity.Handlers = oldHandlers;
                            MarkEntityDirty(entity);
                        });
                    }

                    // Name column
                    ImGui.TableNextColumn();
                    if (isDefault)
                        ImGui.TextDisabled(handlerDef.Name);
                    else
                        ImGui.Text(handlerDef.Name);

                    // Value column
                    ImGui.TableNextColumn();
                    if (isDefault)
                    {
                        ImGui.TextDisabled(FormatHandlerValue(value, handlerDef.ValueType));
                    }
                    else if (isScript)
                    {
                        ImGui.TextDisabled("[script]");
                    }
                    else
                    {
                        RenderEditableHandlerInTable(entity, handlerDef, handler!, value);
                    }

                    // Actions column (only for enabled handlers)
                    ImGui.TableNextColumn();
                    if (isScript)
                    {
                        if (ImGui.SmallButton($"Edit##edit_{handlerDef.Id}"))
                        {
                            _editingHandlerEntityUid = (int)entity.UniqueId;
                            _editingHandlerId = handler!.Id;
                            _handlerAsmText = string.Join("\n", handler.Decompiled);
                            _handlerAsmError = null;
                        }
                    }
                    else if (!isDefault && handler != null)
                    {
                        if (ImGui.SmallButton($"Scr##scr_{handlerDef.Id}"))
                        {
                            var oldConst = handler.IsConstant;
                            handler.IsConstant = false;
                            MarkEntityDirty(entity);
                            _commands.Push("To Script", () =>
                            {
                                handler.IsConstant = oldConst;
                                MarkEntityDirty(entity);
                            });
                        }
                    }
                }

                ImGui.EndTable();
            }

            // Script editor (outside table)
            if (_editingHandlerEntityUid == (int)entity.UniqueId)
            {
                var editHandler = entity.Handlers.FirstOrDefault(h => h.Id == _editingHandlerId);
                if (editHandler != null)
                {
                    var editHandlerDef = typeDef.Handlers.FirstOrDefault(h => h.Id == _editingHandlerId);
                    ImGui.Separator();
                    ImGui.Text($"Editing: {editHandlerDef?.Name ?? $"Handler {_editingHandlerId}"}");
                    ImGui.InputTextMultiline($"##asmEdit", ref _handlerAsmText, 4096,
                        new System.Numerics.Vector2(-1, 150));
                    if (_handlerAsmError != null)
                        ImGui.TextColored(new System.Numerics.Vector4(1f, 0.3f, 0.3f, 1f), _handlerAsmError);

                    if (ImGui.Button("Save"))
                    {
                        var (instructions, error) = EntityHandler.ParseAssemblerText(_handlerAsmText);
                        if (instructions != null)
                        {
                            var oldHandler = editHandler.Clone();
                            editHandler.UpdateFromAssembler(instructions);
                            MarkEntityDirty(entity);
                            _editingHandlerEntityUid = -1;
                            _handlerAsmError = null;
                            var captured = oldHandler;
                            _commands.Push("Edit Script", () =>
                            {
                                editHandler.Instructions = captured.Instructions;
                                editHandler.Decompiled = captured.Decompiled;
                                editHandler.IsConstant = captured.IsConstant;
                                editHandler.ConstantType = captured.ConstantType;
                                editHandler.ConstantValue = captured.ConstantValue;
                                MarkEntityDirty(entity);
                            });
                        }
                        else
                        {
                            _handlerAsmError = error;
                        }
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Cancel"))
                    {
                        _editingHandlerEntityUid = -1;
                        _handlerAsmError = null;
                    }
                }
            }

            ImGui.TreePop();
        }

        // Targets table
        if (ImGui.TreeNodeEx($"Targets ({entity.TargetEntityIds.Length})##entTargets"))
        {
            if (entity.TargetEntityIds.Length > 0)
            {
                ushort? removeTargetId = null;
                if (ImGui.BeginTable("EntityTargets", 3,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg))
                {
                    ImGui.TableSetupColumn("Target", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 40);
                    ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 30);

                    for (int i = 0; i < entity.TargetEntityIds.Length; i++)
                    {
                        var targetId = entity.TargetEntityIds[i];
                        var targetName = ResolveEntityName(targetId);
                        var targetEntity = EntityContext?.Entities.FirstOrDefault(e => e.UniqueId == targetId);
                        var typeName = targetEntity != null ? EntityTypeRegistry.GetDefinition(targetEntity.Type).Name : "?";

                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGui.Text($"[{typeName}] {targetName} (uid:{targetId})");
                        ImGui.TableNextColumn();
                        if (ImGui.SmallButton($"Go##go_{i}"))
                            OnNavigateToEntity?.Invoke(targetId);
                        ImGui.TableNextColumn();
                        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new System.Numerics.Vector4(0.8f, 0.2f, 0.2f, 1f));
                        if (ImGui.SmallButton($"X##rm_{i}"))
                            removeTargetId = targetId;
                        ImGui.PopStyleColor();
                    }

                    ImGui.EndTable();
                }

                if (removeTargetId.HasValue)
                {
                    var oldTargets = entity.TargetEntityIds.ToArray();
                    entity.RemoveTarget(removeTargetId.Value);
                    EntityContext?.UpdateEntityReferences(entity, oldTargets);
                    MarkEntityDirty(entity);
                    var capturedOld = oldTargets;
                    var capturedCtx = EntityContext;
                    _commands.Push("Remove Target", () =>
                    {
                        entity.TargetEntityIds = capturedOld;
                        capturedCtx?.UpdateEntityReferences(entity, entity.TargetEntityIds);
                        MarkEntityDirty(entity);
                    });
                }
            }

            ImGui.Spacing();
            RenderAddTargetWidget(entity);

            ImGui.TreePop();
        }

        // Incoming references
        if (EntityContext != null)
        {
            var refs = EntityContext.GetReferencingEntities(entity.UniqueId);
            if (refs.Count > 0 && ImGui.TreeNodeEx($"Referenced by ({refs.Count})##entRefs"))
            {
                foreach (var refId in refs)
                {
                    var refName = ResolveEntityName(refId);
                    ImGui.Text($"{refName} (uid:{refId})");
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Go##ref_{refId}"))
                        OnNavigateToEntity?.Invoke(refId);
                }
                ImGui.TreePop();
            }
        }

        // Variables table (for DATA types)
        bool isDataType = entity.Type == GowEditor.Core.Resources.EntityType.GlobalData
                       || entity.Type == GowEditor.Core.Resources.EntityType.LevelData;
        if (isDataType && ImGui.TreeNodeEx($"Variables ({entity.Variables.Length})##entVars"))
        {
            int removeIdx = -1;
            var varTypeNames = Enum.GetNames<ScriptVariableType>();

            if (entity.Variables.Length > 0)
            {
                if (ImGui.BeginTable("EntityVars", 4,
                    ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg))
                {
                    ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 80);
                    ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                    ImGui.TableSetupColumn("Idx", ImGuiTableColumnFlags.WidthFixed, 40);
                    ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 30);

                    for (int i = 0; i < entity.Variables.Length; i++)
                    {
                        var v = entity.Variables[i];
                        ImGui.PushID($"var_{i}");

                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        int typeIdx = (int)v.Type;
                        ImGui.SetNextItemWidth(-1);
                        if (ImGui.Combo("##type", ref typeIdx, varTypeNames, varTypeNames.Length))
                        {
                            var oldType = v.Type;
                            v.Type = (ScriptVariableType)typeIdx;
                            MarkEntityDirty(entity);
                            var capturedV = v;
                            var capturedOld = oldType;
                            _commands.Push("Edit Variable Type", () =>
                            {
                                capturedV.Type = capturedOld;
                                MarkEntityDirty(entity);
                            });
                        }

                        ImGui.TableNextColumn();
                        var varName = v.Name;
                        ImGui.SetNextItemWidth(-1);
                        if (ImGui.InputText("##name", ref varName, 64))
                        {
                            var oldName = v.Name;
                            v.Name = varName;
                            MarkEntityDirty(entity);
                            var capturedV = v;
                            var capturedOld = oldName;
                            _commands.Push("Edit Variable Name", () =>
                            {
                                capturedV.Name = capturedOld;
                                MarkEntityDirty(entity);
                            });
                        }

                        ImGui.TableNextColumn();
                        ImGui.TextDisabled($"[{entity.VolumeID + i}]");

                        ImGui.TableNextColumn();
                        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new System.Numerics.Vector4(0.8f, 0.2f, 0.2f, 1f));
                        if (ImGui.SmallButton("X"))
                            removeIdx = i;
                        ImGui.PopStyleColor();

                        ImGui.PopID();
                    }

                    ImGui.EndTable();
                }
            }

            if (removeIdx >= 0)
            {
                var oldVars = entity.Variables.Select(v => new ScriptVariable { Type = v.Type, Name = v.Name }).ToArray();
                var oldPolicy = entity.Policy;
                var list = entity.Variables.ToList();
                list.RemoveAt(removeIdx);
                entity.Variables = list.ToArray();
                entity.Policy = (ushort)entity.Variables.Length;
                MarkEntityDirty(entity);
                _commands.Push("Remove Variable", () =>
                {
                    entity.Variables = oldVars;
                    entity.Policy = oldPolicy;
                    MarkEntityDirty(entity);
                });
            }

            ImGui.Spacing();
            if (ImGui.Button("+ Add Variable"))
            {
                var oldVars = entity.Variables.Select(v => new ScriptVariable { Type = v.Type, Name = v.Name }).ToArray();
                var oldPolicy = entity.Policy;
                var list = entity.Variables.ToList();
                list.Add(new ScriptVariable { Type = ScriptVariableType.Int, Name = $"var_{list.Count}" });
                entity.Variables = list.ToArray();
                entity.Policy = (ushort)entity.Variables.Length;
                MarkEntityDirty(entity);
                _commands.Push("Add Variable", () =>
                {
                    entity.Variables = oldVars;
                    entity.Policy = oldPolicy;
                    MarkEntityDirty(entity);
                });
            }

            ImGui.TreePop();
        }
    }

    private void RenderEditableHandlerInTable(GowEntityData entity, HandlerDefinition handlerDef,
        EntityHandler handler, object? value)
    {
        switch (handlerDef.ValueType)
        {
            case HandlerValueType.Float:
                float fVal = value is float f ? f : 0f;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.DragFloat($"##h{handlerDef.Id}", ref fVal, 0.01f))
                {
                    var oldVal = handler.ConstantValue;
                    handler.ConstantValue = fVal;
                    MarkEntityDirty(entity);
                    _commands.Push($"Edit {handlerDef.Name}", () =>
                    {
                        handler.ConstantValue = oldVal;
                        MarkEntityDirty(entity);
                    });
                }
                break;

            case HandlerValueType.Int:
                int iVal = value is int iv ? iv : 0;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt($"##h{handlerDef.Id}", ref iVal))
                {
                    var oldVal = handler.ConstantValue;
                    handler.ConstantValue = iVal;
                    MarkEntityDirty(entity);
                    _commands.Push($"Edit {handlerDef.Name}", () =>
                    {
                        handler.ConstantValue = oldVal;
                        MarkEntityDirty(entity);
                    });
                }
                break;

            case HandlerValueType.Bool:
                bool bVal = value is bool bv && bv;
                if (ImGui.Checkbox($"##h{handlerDef.Id}", ref bVal))
                {
                    var oldVal = handler.ConstantValue;
                    handler.ConstantValue = bVal;
                    MarkEntityDirty(entity);
                    _commands.Push($"Edit {handlerDef.Name}", () =>
                    {
                        handler.ConstantValue = oldVal;
                        MarkEntityDirty(entity);
                    });
                }
                break;

            case HandlerValueType.String:
                string sVal = value as string ?? "";
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputText($"##h{handlerDef.Id}", ref sVal, 256))
                {
                    var oldVal = handler.ConstantValue;
                    handler.ConstantValue = sVal;
                    MarkEntityDirty(entity);
                    _commands.Push($"Edit {handlerDef.Name}", () =>
                    {
                        handler.ConstantValue = oldVal;
                        MarkEntityDirty(entity);
                    });
                }
                break;

            default:
                ImGui.Text(FormatHandlerValue(value, handlerDef.ValueType));
                break;
        }
    }

    private void RenderAddTargetWidget(GowEntityData entity)
    {
        ImGui.Text("Add target:");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##targetSearch", "Search entity by name...", ref _targetSearchFilter, 256);

        if (!string.IsNullOrEmpty(_targetSearchFilter) && EntityContext != null)
        {
            var results = EntityContext.Entities
                .Where(e => e.UniqueId != entity.UniqueId
                    && !entity.TargetEntityIds.Contains(e.UniqueId)
                    && (e.Name.Contains(_targetSearchFilter, StringComparison.OrdinalIgnoreCase)
                        || e.UniqueId.ToString().Contains(_targetSearchFilter)))
                .Take(10)
                .ToList();

            if (results.Count > 0)
            {
                ImGui.BeginChild("##targetResults", new System.Numerics.Vector2(0, Math.Min(results.Count * 20 + 4, 160)),
                    ImGuiChildFlags.Borders);
                foreach (var candidate in results)
                {
                    var typeName = EntityTypeRegistry.GetDefinition(candidate.Type).Name;
                    if (ImGui.Selectable($"[{typeName}] {candidate.Name} (uid:{candidate.UniqueId})"))
                    {
                        var oldTargets = entity.TargetEntityIds.ToArray();
                        entity.AddTarget(candidate.UniqueId);
                        EntityContext.UpdateEntityReferences(entity, oldTargets);
                        MarkEntityDirty(entity);
                        _targetSearchFilter = "";
                        var capturedOld = oldTargets;
                        var capturedCtx = EntityContext;
                        _commands.Push("Add Target", () =>
                        {
                            entity.TargetEntityIds = capturedOld;
                            capturedCtx?.UpdateEntityReferences(entity, entity.TargetEntityIds);
                            MarkEntityDirty(entity);
                        });
                    }
                }
                ImGui.EndChild();
            }
            else
            {
                ImGui.TextDisabled("No matching entities");
            }
        }

        ImGui.SetNextItemWidth(80);
        ImGui.InputInt("##manualUid", ref _manualTargetId, 0);
        ImGui.SameLine();
        if (ImGui.SmallButton("Add by ID") && _manualTargetId > 0 && _manualTargetId <= ushort.MaxValue)
        {
            var uid = (ushort)_manualTargetId;
            if (!entity.TargetEntityIds.Contains(uid))
            {
                var oldTargets = entity.TargetEntityIds.ToArray();
                entity.AddTarget(uid);
                EntityContext?.UpdateEntityReferences(entity, oldTargets);
                MarkEntityDirty(entity);
                _manualTargetId = 0;
                var capturedOld = oldTargets;
                var capturedCtx = EntityContext;
                _commands.Push("Add Target by ID", () =>
                {
                    entity.TargetEntityIds = capturedOld;
                    capturedCtx?.UpdateEntityReferences(entity, entity.TargetEntityIds);
                    MarkEntityDirty(entity);
                });
            }
        }
    }

    private static string FormatHandlerValue(object? value, HandlerValueType type)
    {
        if (value == null) return "(none)";
        return type switch
        {
            HandlerValueType.Float => $"{value:F4}",
            HandlerValueType.Bool => (bool)value ? "true" : "false",
            HandlerValueType.String => $"\"{value}\"",
            _ => value.ToString() ?? "(null)"
        };
    }

    private void MarkEntityDirty(GowEntityData entity)
    {
        var entityResources = GetEntityResources();
        if (entityResources == null) return;
        foreach (var entityRes in entityResources)
        {
            if (entityRes != null && entityRes.Entities.Contains(entity))
            {
                entityRes.Metadata.IsDirty = true;
                return;
            }
        }
    }

    private void RebuildEntityTree()
    {
        if (_selection?.Object != null)
        {
            var allEntities = CollectAllEntities(_selection);
            _jointTree = _treeBuilder.BuildTree(_selection.Object, _selection.Object.Model.Value, allEntities);
        }
    }

    private string ResolveEntityName(ushort entityId)
    {
        var entityResources = GetEntityResources();
        if (entityResources == null) return $"Entity_{entityId}";

        foreach (var entityRes in entityResources)
        {
            if (entityRes == null) continue;
            var found = entityRes.Entities.FirstOrDefault(e => e.UniqueId == entityId);
            if (found != null) return found.Name;
        }

        return $"Entity_{entityId}";
    }

    private static System.Numerics.Vector4 GetEntityTypeColor(GowEditor.Core.Resources.EntityType type)
    {
        return type switch
        {
            GowEditor.Core.Resources.EntityType.EntrySensor or GowEditor.Core.Resources.EntityType.ExitSensor => new(0.3f, 1f, 0.3f, 1f),
            GowEditor.Core.Resources.EntityType.CreationSensor or GowEditor.Core.Resources.EntityType.DestructionSensor => new(0.5f, 0.8f, 1f, 1f),
            GowEditor.Core.Resources.EntityType.EventSensor => new(1f, 1f, 0.3f, 1f),
            GowEditor.Core.Resources.EntityType.Animator => new(1f, 0.5f, 1f, 1f),
            GowEditor.Core.Resources.EntityType.VisController => new(0.8f, 0.8f, 1f, 1f),
            GowEditor.Core.Resources.EntityType.EventTransmitter => new(1f, 0.7f, 0.3f, 1f),
            GowEditor.Core.Resources.EntityType.Start => new(0.3f, 1f, 0.5f, 1f),
            GowEditor.Core.Resources.EntityType.SpawnEnemy or GowEditor.Core.Resources.EntityType.Creator => new(1f, 0.3f, 0.3f, 1f),
            GowEditor.Core.Resources.EntityType.GlobalData or GowEditor.Core.Resources.EntityType.LevelData => new(0.7f, 0.7f, 0.7f, 1f),
            GowEditor.Core.Resources.EntityType.Marker => new(1f, 1f, 1f, 1f),
            GowEditor.Core.Resources.EntityType.SoundController => new(0.5f, 1f, 1f, 1f),
            _ => new(1f, 1f, 1f, 1f),
        };
    }

    private void RenderJointTree(JointTreeNode node, int depth = 0)
    {
        bool hasChildren = node.Children.Count > 0 || node.HasAttachments;

        var joint = node.Joint;
        string typeInfo = "";
        if (joint.IsQuaternion) typeInfo += "Q";
        if (joint.IsSkinned) typeInfo += "S";
        if (!string.IsNullOrEmpty(typeInfo)) typeInfo = $" ({typeInfo})";

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.DefaultOpen;
        if (!hasChildren)
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (_selection?.Target == SelectionTarget.Joint && _selection.JointIndex == node.JointIndex)
            flags |= ImGuiTreeNodeFlags.Selected;

        bool open = ImGui.TreeNodeEx($"[J] {joint.Name}{typeInfo}##joint_{node.JointIndex}", flags);

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectJoint(node.JointIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Joint {node.JointIndex}\nFlags: 0x{joint.Flags:X8}");
        }

        if (ImGui.BeginPopupContextItem($"jointCtx_{node.JointIndex}"))
        {
            if (GetEntityResources() != null && EntityContext != null)
            {
                if (ImGui.MenuItem("Create Entity"))
                {
                    _createEntityJointId = node.JointIndex;
                    _newEntityName = "";
                    _openCreateEntityPopup = true;
                }
            }
            ImGui.EndPopup();
        }

        if (open)
        {
            foreach (var meshPart in node.MeshParts)
            {
                RenderAttachedMeshPart(meshPart);
            }

            foreach (var ball in node.CollisionBalls)
            {
                RenderAttachedCollisionBall(ball);
            }

            foreach (var mesh in node.CollisionMeshes)
            {
                RenderAttachedCollisionMesh(mesh);
            }

            if (node.HasEmitter)
            {
                ImGui.TextColored(new System.Numerics.Vector4(1f, 0.8f, 0.5f, 1f),
                    "  [P] Particle Emitter");
            }

            foreach (var attached in node.Entities)
            {
                RenderAttachedEntity(attached);
            }

            foreach (var child in node.Children)
            {
                RenderJointTree(child, depth + 1);
            }

            ImGui.TreePop();
        }
    }

    private void RenderAttachedMeshPart(AttachedMeshPart meshPart)
    {
        var meshData = meshPart.Mesh.MeshData;
        bool hasParts = meshData != null && meshPart.PartIndex >= 0 && meshPart.PartIndex < meshData.Parts.Length;
        bool hasGroups = hasParts && meshData!.Parts[meshPart.PartIndex].Groups.Length > 0;

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.OpenOnArrow;
        if (!hasGroups)
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (_selection?.Target == SelectionTarget.MeshPart &&
            _selection.MeshId == meshPart.Mesh.Id &&
            _selection.PartIndex == meshPart.PartIndex)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.5f, 0.8f, 1f, 1f));
        bool open = ImGui.TreeNodeEx($"[M] {meshPart.Label}##meshpart_{meshPart.Mesh.Id}_{meshPart.PartIndex}", flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectMeshPart(meshPart.Mesh.Id, meshPart.PartIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            OnResourceDoubleClicked?.Invoke(meshPart.Mesh);
        }

        if (open)
        {
            if (hasParts)
            {
                var part = meshData!.Parts[meshPart.PartIndex];
                for (int gi = 0; gi < part.Groups.Length; gi++)
                {
                    RenderLodGroupNode(meshPart, part.Groups[gi], gi);
                }
            }
            ImGui.TreePop();
        }
    }

    private void RenderLodGroupNode(AttachedMeshPart meshPart, RenPartDetailSet group, int groupIndex)
    {
        bool hasPrimitives = group.Primitives.Length > 0;

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.DefaultOpen;
        if (!hasPrimitives)
            flags |= ImGuiTreeNodeFlags.Leaf;
        if (_selection?.Target == SelectionTarget.LodGroup &&
            _selection.MeshId == meshPart.Mesh.Id &&
            _selection.PartIndex == meshPart.PartIndex &&
            _selection.GroupIndex == groupIndex)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }

        string bboxTag = group.HasBbox ? " [BB]" : "";
        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.6f, 0.9f, 0.6f, 1f));
        bool open = ImGui.TreeNodeEx(
            $"LOD#{groupIndex} maxZ={group._fMaxZ:F1} prims={group._uNumPrims}{bboxTag}##lod_{meshPart.Mesh.Id}_{meshPart.PartIndex}_{groupIndex}",
            flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectLodGroup(meshPart.Mesh.Id, meshPart.PartIndex, groupIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (open)
        {
            for (int pi = 0; pi < group.Primitives.Length; pi++)
            {
                RenderPrimitiveNode(meshPart, groupIndex, group.Primitives[pi], pi);
            }
            ImGui.TreePop();
        }
    }

    private void RenderPrimitiveNode(AttachedMeshPart meshPart, int groupIndex, RenTriParm prim, int primIndex)
    {
        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (_selection?.Target == SelectionTarget.Primitive &&
            _selection.MeshId == meshPart.Mesh.Id &&
            _selection.PartIndex == meshPart.PartIndex &&
            _selection.GroupIndex == groupIndex &&
            _selection.PrimitiveIndex == primIndex)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }

        string serverType = prim.m_uID switch
        {
            0x1D => "Tri",
            0x0E => "STri",
            _ => $"0x{prim.m_uID:X2}"
        };
        bool hasStrow = prim.StrowBlocks != null && prim.StrowBlocks.Count > 0;
        string strowTag = hasStrow ? " [STROW]" : "";

        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.9f, 0.7f, 0.5f, 1f));
        bool open = ImGui.TreeNodeEx(
            $"Prim#{primIndex} {serverType} mat={prim._uMaterialID} v={prim._uNumVertices}{strowTag}##prim_{meshPart.Mesh.Id}_{meshPart.PartIndex}_{groupIndex}_{primIndex}",
            flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectPrimitive(meshPart.Mesh.Id, meshPart.PartIndex, groupIndex, primIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (open) ImGui.TreePop();
    }

    private void RenderAttachedCollisionBall(AttachedCollisionBall ball)
    {
        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (_selection?.Target == SelectionTarget.CollisionBall &&
            _selection.CollisionId == ball.Collision.Id &&
            _selection.CollisionElementIndex == ball.BallIndex)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.5f, 1f, 1f));
        bool open = ImGui.TreeNodeEx($"[C] {ball.Label}##collball_{ball.Collision.Id}_{ball.BallIndex}", flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectCollisionElement(ball.Collision.Id, CollisionElementType.Ball, ball.BallIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Radius: {ball.Radius:F2}\nPos: ({ball.Position.X:F2}, {ball.Position.Y:F2}, {ball.Position.Z:F2})");
        }

        if (open) ImGui.TreePop();
    }

    private void RenderAttachedCollisionMesh(AttachedCollisionMesh mesh)
    {
        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (_selection?.Target == SelectionTarget.CollisionMesh &&
            _selection.CollisionId == mesh.Collision.Id &&
            _selection.CollisionElementIndex == mesh.MeshIndex)
        {
            flags |= ImGuiTreeNodeFlags.Selected;
        }

        ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 1f, 0.5f, 1f));
        bool open = ImGui.TreeNodeEx($"[C] {mesh.Label}##collmesh_{mesh.Collision.Id}_{mesh.MeshIndex}", flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selection?.SelectCollisionElement(mesh.Collision.Id, CollisionElementType.Mesh, mesh.MeshIndex);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Planes: {mesh.PlaneCount}");
        }

        if (open) ImGui.TreePop();
    }

    private void RenderAttachedEntity(AttachedEntity attached)
    {
        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (_selection?.Target == SelectionTarget.Entity &&
            _selection.EntityIndex == attached.EntityIndex)
            flags |= ImGuiTreeNodeFlags.Selected;

        var entity = attached.Entity;
        var typeDef = EntityTypeRegistry.GetDefinition(entity.Type);
        var typeColor = GetEntityTypeColor(entity.Type);

        ImGui.PushStyleColor(ImGuiCol.Text, typeColor);
        bool open = ImGui.TreeNodeEx(
            $"[E] [{typeDef.Name}] {entity.Name}##entity_tree_{attached.EntityIndex}", flags);
        ImGui.PopStyleColor();

        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
        {
            _selectedEntityIndex = attached.EntityIndex;
            _selection?.SelectEntity(attached.EntityIndex, entity);
            OnSelectionChanged?.Invoke(_selection!);
        }

        if (ImGui.BeginPopupContextItem($"entityTreeCtx_{attached.EntityIndex}"))
        {
            if (ImGui.MenuItem("Delete"))
            {
                _deleteEntityIndex = attached.EntityIndex;
                _confirmDeleteEntity = true;
            }
            ImGui.EndPopup();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"uid:{entity.UniqueId}\nType: {typeDef.Name}\nJoint: {entity.JointID}");
        }

        if (open) ImGui.TreePop();
    }

    private void RenderModelInfo(GowModel model)
    {
        if (ImGui.TreeNode($"Model: {model.Metadata.Name}##model_{model.Id}"))
        {
            ResourceInspectorRenderer.RenderMdlFlags(model.MdlData, compact: false);
            ImGui.TextDisabled($"Meshes: {model.Meshes.Count}, Materials: {model.Materials.Count}");

            foreach (var mesh in model.Meshes)
            {
                if (mesh?.MeshData == null) continue;
                var md = mesh.MeshData;

                if (ImGui.TreeNode($"MESH: {mesh.Metadata.Name}##meshinfo_{mesh.Id}"))
                {
                    ImGui.Text($"Flags: 0x{md.Flags:X2}");
                    ImGui.Text($"Parts: {md.PartsCount}");
                    ImGui.Text($"Skeleton Joints: {md.SkeletonJointsCount}, Blend Joints: {md.BlendJointsCount}");
                    ImGui.Text($"Base Bone: {md.BaseBoneIndex}");
                    if (!string.IsNullOrEmpty(md.RootJointName))
                        ImGui.Text($"Root Joint: {md.RootJointName}");
                    ImGui.TextDisabled($"Totals: {md.TotalVertices} verts, {md.TotalTriangles} tris, {md.TotalStrips} strips");
                    if (md.CustomAttributes.Count > 0)
                        ImGui.TextDisabled($"Attributes: {string.Join(", ", md.CustomAttributes)}");
                    ImGui.TreePop();
                }
            }

            ImGui.TreePop();
        }

        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            OnResourceDoubleClicked?.Invoke(model);
        }
    }

    private void RenderCollisionInfo(List<GowCollision?> collisions)
    {
        if (ImGui.TreeNode($"Collision ({collisions.Count})##collision"))
        {
            foreach (var col in collisions)
            {
                if (col == null) continue;
                ImGui.BulletText($"{col.Metadata.Name} ({col.ShapeName})");
            }
            ImGui.TreePop();
        }
    }

    private void RenderDetailSection()
    {
        if (_selection == null || _selection.Target == SelectionTarget.Instance) return;

        ImGui.Separator();
        ImGui.SetNextItemOpen(_detailExpanded, ImGuiCond.Once);

        string detailTitle = _selection.Target switch
        {
            SelectionTarget.Joint => $"Joint: {_selection.Joint?.Name ?? "?"}",
            SelectionTarget.MeshPart => $"Mesh Part #{_selection.PartIndex}",
            SelectionTarget.LodGroup => $"LOD Group #{_selection.GroupIndex}",
            SelectionTarget.Primitive => $"Primitive #{_selection.PrimitiveIndex}",
            SelectionTarget.CollisionBall => $"Collision Ball #{_selection.CollisionElementIndex}",
            SelectionTarget.CollisionMesh => $"Collision Mesh #{_selection.CollisionElementIndex}",
            SelectionTarget.Script => $"Script: {_selection.Script?.Metadata.Name ?? "?"}",
            SelectionTarget.Entity => $"Entity: {_selection.SelectedEntity?.Name ?? "?"}",
            _ => "Detail"
        };

        _detailExpanded = ImGui.CollapsingHeader(detailTitle, ImGuiTreeNodeFlags.DefaultOpen);

        if (_selection.Target == SelectionTarget.Joint && _selection.Joint is { IsModified: true } &&
            _selection.Object?.Skeleton != null)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Reset##joint_reset"))
            {
                var bone = _selection.Joint;
                var skeleton = _selection.Object.Skeleton;
                var proto = _selection.Object;
                var snap = new BoneTransformSnapshot(bone);
                bone.ResetToIdle();
                skeleton.UpdateAnimatedPose();
                proto.MarkBonesDirty();
                if (!snap.Equals(new BoneTransformSnapshot(bone)))
                    _commands.Push($"Reset Joint {bone.Name}", () =>
                    {
                        snap.Apply(bone);
                        skeleton.UpdateAnimatedPose();
                        proto.MarkBonesDirty();
                    });
            }
        }

        if (!_detailExpanded) return;

        ImGui.Indent();

        switch (_selection.Target)
        {
            case SelectionTarget.Joint:
                RenderJointDetail();
                break;
            case SelectionTarget.MeshPart:
                RenderMeshPartDetail();
                break;
            case SelectionTarget.LodGroup:
                RenderLodGroupDetail();
                break;
            case SelectionTarget.Primitive:
                RenderPrimitiveDetail();
                break;
            case SelectionTarget.CollisionBall:
                RenderCollisionBallDetail();
                break;
            case SelectionTarget.CollisionMesh:
                RenderCollisionMeshDetail();
                break;
            case SelectionTarget.Script:
                RenderScriptDetail();
                break;
            case SelectionTarget.Entity:
                RenderEntityDetail();
                break;
        }

        ImGui.Unindent();
    }

    private void RenderEntityDetail()
    {
        if (_selection?.SelectedEntity == null) return;
        var entity = _selection.SelectedEntity;
        var typeDef = EntityTypeRegistry.GetDefinition(entity.Type);
        RenderEntityDetails(entity, typeDef, _selection.EntityIndex ?? -1);
    }

    private void RenderJointDetail()
    {
        if (_selection?.Joint == null) return;

        var joint = _selection.Joint;
        var skeleton = _selection.Object?.Skeleton;

        ImGui.Text($"Index: {joint.Index}");
        ImGui.Text($"Parent: {joint.ParentIndex}");
        ImGui.Text($"Flags: 0x{joint.Flags:X8}");
        ImGui.Text($"InvId: {joint.InvId}");

        if (joint.IsSkinned)
        {
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(0.5f, 0.8f, 1f, 1f), "[SKINNED]");
        }
        if (joint.IsQuaternion)
        {
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(1f, 1f, 0.5f, 1f), "[QUAT]");
        }
        if ((joint.Flags & 0x1000) != 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(1f, 0.7f, 0.5f, 1f), "[EMITTER]");
        }

        ImGui.Separator();

        ImGui.Checkbox("World Transform", ref _useWorldTransform);
        ImGui.SameLine();
        ImGui.TextDisabled(_useWorldTransform ? "(editing world space)" : "(editing local space)");

        if (_useWorldTransform && skeleton != null)
        {
            var skeletonWorldMat = ComputeJointWorldMatrix(joint, skeleton);

            var instanceTransform = _selection.Instance?.Transform ?? Matrix4x4.Identity;
            var worldMat = skeletonWorldMat * instanceTransform;

            Matrix4x4.Decompose(worldMat, out var worldScale, out var worldRotation, out var worldPosition);

            var pos = new System.Numerics.Vector3(worldPosition.X, worldPosition.Y, worldPosition.Z);
            if (ImGui.DragFloat3("Position##joint", ref pos, 0.01f))
            {
                SetJointWorldPosition(joint, skeleton, pos, instanceTransform);
                _selection.Object?.MarkBonesDirty();
            }
            if (ImGui.IsItemActivated())
                _boneDragSnapshot = new BoneTransformSnapshot(joint);
            if (ImGui.IsItemDeactivatedAfterEdit() && _boneDragSnapshot.HasValue)
            {
                PushBoneDragCommand(joint, "Edit Joint World Position");
            }

            var euler = _cachedRotationEuler ?? QuaternionToEuler(worldRotation);
            if (ImGui.DragFloat3("Rotation##joint", ref euler, 1.0f))
            {
                _cachedRotationEuler = euler;
                SetJointWorldRotation(joint, skeleton, EulerToQuaternion(euler), instanceTransform);
                _selection.Object?.MarkBonesDirty();
            }
            if (ImGui.IsItemActivated())
            {
                _cachedRotationEuler = QuaternionToEuler(worldRotation);
                _boneDragSnapshot = new BoneTransformSnapshot(joint);
            }
            if (ImGui.IsItemDeactivatedAfterEdit() && _boneDragSnapshot.HasValue)
            {
                _cachedRotationEuler = null;
                PushBoneDragCommand(joint, "Edit Joint World Rotation");
            }

            var scaleVec = new System.Numerics.Vector3(worldScale.X, worldScale.Y, worldScale.Z);
            ImGui.BeginDisabled();
            ImGui.DragFloat3("Scale##joint", ref scaleVec, 0.01f);
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled("(read-only)");
        }
        else
        {
            var pos = new System.Numerics.Vector3(joint.LocalPosition.X, joint.LocalPosition.Y, joint.LocalPosition.Z);
            if (ImGui.DragFloat3("Position##joint", ref pos, 0.01f))
            {
                joint.LocalPosition = new System.Numerics.Vector3(pos.X, pos.Y, pos.Z);
                skeleton?.UpdateAnimatedPose();
                _selection.Object?.MarkBonesDirty();
            }
            if (ImGui.IsItemActivated())
                _boneDragSnapshot = new BoneTransformSnapshot(joint);
            if (ImGui.IsItemDeactivatedAfterEdit() && _boneDragSnapshot.HasValue)
            {
                PushBoneDragCommand(joint, "Edit Joint Position");
            }

            var euler = _cachedRotationEuler ?? QuaternionToEuler(joint.LocalRotation);
            if (ImGui.DragFloat3("Rotation##joint", ref euler, 1.0f))
            {
                _cachedRotationEuler = euler;
                joint.LocalRotation = EulerToQuaternion(euler);
                skeleton?.UpdateAnimatedPose();
                _selection.Object?.MarkBonesDirty();
            }
            if (ImGui.IsItemActivated())
            {
                _cachedRotationEuler = QuaternionToEuler(joint.LocalRotation);
                _boneDragSnapshot = new BoneTransformSnapshot(joint);
            }
            if (ImGui.IsItemDeactivatedAfterEdit() && _boneDragSnapshot.HasValue)
            {
                _cachedRotationEuler = null;
                PushBoneDragCommand(joint, "Edit Joint Rotation");
            }

            var scale = new System.Numerics.Vector3(joint.LocalScale.X, joint.LocalScale.Y, joint.LocalScale.Z);
            if (ImGui.DragFloat3("Scale##joint", ref scale, 0.01f))
            {
                joint.LocalScale = new System.Numerics.Vector3(scale.X, scale.Y, scale.Z);
                skeleton?.UpdateAnimatedPose();
                _selection.Object?.MarkBonesDirty();
            }
            if (ImGui.IsItemActivated())
                _boneDragSnapshot = new BoneTransformSnapshot(joint);
            if (ImGui.IsItemDeactivatedAfterEdit() && _boneDragSnapshot.HasValue)
            {
                PushBoneDragCommand(joint, "Edit Joint Scale");
            }
        }
    }

    private void PushBoneDragCommand(Bone bone, string description)
    {
        if (_boneDragSnapshot == null || _selection?.Object?.Skeleton == null) return;
        var snap = _boneDragSnapshot.Value;
        var skeleton = _selection.Object.Skeleton;
        var proto = _selection.Object;
        if (!snap.Equals(new BoneTransformSnapshot(bone)))
            _commands.Push(description, () =>
            {
                snap.Apply(bone);
                skeleton.UpdateAnimatedPose();
                proto.MarkBonesDirty();
            });
        _boneDragSnapshot = null;
    }

    private Matrix4x4 ComputeJointLocalMatrix(Bone bone)
    {
        return Matrix4x4.CreateScale(bone.LocalScale) *
               Matrix4x4.CreateFromQuaternion(bone.LocalRotation) *
               Matrix4x4.CreateTranslation(bone.LocalPosition);
    }

    private Matrix4x4 ComputeJointWorldMatrix(Bone joint, Skeleton skeleton)
    {
        var localMat = ComputeJointLocalMatrix(joint);

        if (joint.ParentIndex >= 0 && joint.ParentIndex < skeleton.Bones.Count)
        {
            var parentBone = skeleton.Bones[joint.ParentIndex];
            var parentWorld = ComputeJointWorldMatrix(parentBone, skeleton);
            return localMat * parentWorld;
        }

        return localMat;
    }

    private void SetJointWorldPosition(Bone joint, Skeleton skeleton, System.Numerics.Vector3 worldPos, Matrix4x4 instanceTransform)
    {
        Matrix4x4.Invert(instanceTransform, out var invInstance);
        var skeletonPos = System.Numerics.Vector3.Transform(worldPos, invInstance);

        if (joint.ParentIndex >= 0 && joint.ParentIndex < skeleton.Bones.Count)
        {
            var parentBone = skeleton.Bones[joint.ParentIndex];
            var parentWorld = ComputeJointWorldMatrix(parentBone, skeleton);
            Matrix4x4.Invert(parentWorld, out var invParent);

            joint.LocalPosition = System.Numerics.Vector3.Transform(skeletonPos, invParent);
        }
        else
        {
            joint.LocalPosition = skeletonPos;
        }
        skeleton.UpdateAnimatedPose();
    }

    private void SetJointWorldRotation(Bone joint, Skeleton skeleton, System.Numerics.Quaternion worldRot, Matrix4x4 instanceTransform)
    {
        Matrix4x4.Decompose(instanceTransform, out _, out var instanceRot, out _);
        var invInstanceRot = System.Numerics.Quaternion.Inverse(instanceRot);
        var skeletonRot = System.Numerics.Quaternion.Normalize(
            System.Numerics.Quaternion.Multiply(invInstanceRot, worldRot));

        if (joint.ParentIndex >= 0 && joint.ParentIndex < skeleton.Bones.Count)
        {
            var parentBone = skeleton.Bones[joint.ParentIndex];
            var parentWorld = ComputeJointWorldMatrix(parentBone, skeleton);
            Matrix4x4.Decompose(parentWorld, out _, out var parentRot, out _);

            var invParentRot = System.Numerics.Quaternion.Inverse(parentRot);
            joint.LocalRotation = System.Numerics.Quaternion.Normalize(
                System.Numerics.Quaternion.Multiply(invParentRot, skeletonRot));
        }
        else
        {
            joint.LocalRotation = skeletonRot;
        }
        skeleton.UpdateAnimatedPose();
    }

    private void RenderMeshPartDetail()
    {
        if (_selection?.Mesh == null) return;

        var mesh = _selection.Mesh;
        var partIndex = _selection.PartIndex ?? -1;
        var meshData = mesh.MeshData;

        ImGui.Text($"Mesh: {mesh.Metadata.Name}");
        ImGui.Text($"Part Index: {partIndex}");

        if (meshData != null)
        {
            ResourceInspectorRenderer.RenderMeshFlags(meshData, compact: false);
            ImGui.Separator();

            ImGui.Text($"Skeleton Joints: {meshData.SkeletonJointsCount}");
            ImGui.Text($"Blend Joints: {meshData.BlendJointsCount}");
            ImGui.Text($"Base Bone: {meshData.BaseBoneIndex}");
            if (!string.IsNullOrEmpty(meshData.RootJointName))
                ImGui.Text($"Root Joint: {meshData.RootJointName}");
            ImGui.TextDisabled($"Header Stats: tris={meshData.TotalTriangles} verts={meshData.TotalVertices} strips={meshData.TotalStrips}");

            ResourceInspectorRenderer.RenderMeshStats(mesh);

            if (partIndex >= 0 && partIndex < meshData.Parts.Length)
            {
                var part = meshData.Parts[partIndex];
                ImGui.Separator();
                ImGui.Text($"Joint ID: {part.JointId}");
                ImGui.Text($"Groups (LODs): {part.Groups.Length}");
                ImGui.Text($"NumParents: {part._uNumParents}");

                int partVerts = part.Groups.SelectMany(g => g.Primitives).Sum(p => p.Vertices.Length);
                int partTris = part.Groups.SelectMany(g => g.Primitives).Sum(p => p.Indices.Length / 3);
                ImGui.TextDisabled($"Vertices: {partVerts}, Triangles: {partTris}");
            }

            if (meshData.CustomAttributes.Count > 0)
            {
                ImGui.Separator();
                ImGui.TextDisabled($"Attributes: {string.Join(", ", meshData.CustomAttributes)}");
            }
        }
    }

    private RenPartDetailSet? GetSelectedGroup()
    {
        if (_selection?.Mesh?.MeshData == null) return null;
        var meshData = _selection.Mesh.MeshData;
        int partIdx = _selection.PartIndex ?? -1;
        int groupIdx = _selection.GroupIndex ?? -1;
        if (partIdx < 0 || partIdx >= meshData.Parts.Length) return null;
        var groups = meshData.Parts[partIdx].Groups;
        if (groupIdx < 0 || groupIdx >= groups.Length) return null;
        return groups[groupIdx];
    }

    private RenTriParm? GetSelectedPrimitive()
    {
        var group = GetSelectedGroup();
        if (group == null) return null;
        int primIdx = _selection?.PrimitiveIndex ?? -1;
        if (primIdx < 0 || primIdx >= group.Primitives.Length) return null;
        return group.Primitives[primIdx];
    }

    private void RenderLodGroupDetail()
    {
        if (_selection?.Mesh == null) return;

        var mesh = _selection.Mesh;
        var group = GetSelectedGroup();
        if (group == null) return;

        ImGui.Text($"Mesh: {mesh.Metadata.Name}");
        ImGui.Text($"Part #{_selection.PartIndex}, LOD Group #{_selection.GroupIndex}");
        ImGui.Separator();

        ImGui.Text($"MaxZ: {group._fMaxZ:F2}");
        ImGui.Text($"Flags: 0x{group._uFlags:X4}");
        ImGui.Text($"Primitives: {group._uNumPrims}");
        ImGui.Text($"HasBbox: {group.HasBbox}");

        if (group.HasBbox && group.BoundingBoxes.Length > 0)
        {
            ImGui.Separator();
            ImGui.TextDisabled("Bounding Boxes:");
            for (int i = 0; i < group.BoundingBoxes.Length; i++)
            {
                var bb = group.BoundingBoxes[i];
                ImGui.Text($"  [{i}] pos=({bb.Pos.X:F2}, {bb.Pos.Y:F2}, {bb.Pos.Z:F2}) size={bb.Size:F2}");
            }
        }
    }

    private void RenderPrimitiveDetail()
    {
        if (_selection?.Mesh == null) return;

        var mesh = _selection.Mesh;
        var prim = GetSelectedPrimitive();
        if (prim == null) return;

        ImGui.Text($"Mesh: {mesh.Metadata.Name}");
        ImGui.Text($"Part #{_selection.PartIndex}, LOD #{_selection.GroupIndex}, Primitive #{_selection.PrimitiveIndex}");
        ImGui.Separator();

        int serverTypeIndex = prim.m_uID switch
        {
            0x1D => 0,
            0x0E => 1,
            _ => -1
        };
        string[] serverTypeLabels = ["0x1D Static (Tri)", "0x0E Dynamic (STri)"];

        if (serverTypeIndex >= 0)
        {
            ImGui.SetNextItemWidth(200);
            if (ImGui.Combo("Server Type", ref serverTypeIndex, serverTypeLabels, serverTypeLabels.Length))
            {
                ushort newId = serverTypeIndex == 0 ? (ushort)0x1D : (ushort)0x0E;
                if (newId != prim.m_uID)
                {
                    var before = prim.m_uID;
                    _commands.Do("Change primitive type",
                        () => { prim.m_uID = newId; mesh.Metadata.IsDirty = true; mesh.GeometryDirty = true; },
                        () => { prim.m_uID = before; mesh.Metadata.IsDirty = true; mesh.GeometryDirty = true; });
                }
            }
        }
        else
        {
            ImGui.Text($"Server ID: 0x{prim.m_uID:X2} (Unknown)");
        }
        ImGui.Text($"Material ID: {prim._uMaterialID}");

        // Resolve and show material editor
        var model = _selection?.Object?.Model.Value;
        if (model != null && prim._uMaterialID < model.Materials.Count)
        {
            var material = model.Materials[prim._uMaterialID];
            if (material != null)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(material.Metadata.Name);
                ImGui.SameLine();
                if (ImGui.SmallButton(_materialExpanded ? "Hide##matexp" : "Edit##matexp"))
                    _materialExpanded = !_materialExpanded;

                if (_materialExpanded)
                {
                    ImGui.Indent();
                    MaterialInspector.Render(material, _commands, texMgr: null);
                    ImGui.Unindent();
                }
            }
        }

        ImGui.Text($"Vertices: {prim._uNumVertices}");
        ImGui.Text($"Strips: {prim._uNumStrips}");
        ImGui.Text($"Instances: {prim._uNumInstances}");
        ImGui.Text($"Transforms: {prim._uNumTransforms}");

        ImGui.Separator();
        ImGui.Text($"Flags: 0x{prim._Flags:X8}");
        ImGui.Text($"FlagsMask: 0x{prim._FlagsMask:X8}");
        if (prim.UseInvertedMatrix)
        {
            ImGui.SameLine();
            ImGui.TextColored(new System.Numerics.Vector4(1f, 1f, 0.5f, 1f), "[INVERTED]");
        }

        ImGui.Separator();
        ImGui.Text($"ChunkSets (UV layers): {prim._uNumChunkSets}");
        ImGui.Text($"ChunksPerVU1Buff: {prim._uChunksPerVU1Buff}");
        ImGui.Text($"NextFreeVuBufferId: {prim._uNextFreeVuBufferId}");
        ImGui.Text($"DMA Chunks: {prim._uNumDMAChunks}");

        ImGui.Separator();
        ImGui.TextDisabled($"Parsed: {prim.Vertices.Length} verts, {prim.Normals.Length} normals, {prim.UVs.Length} UV layers, {prim.Colors.Length} color layers");
        ImGui.TextDisabled($"Indices: {prim.Indices.Length} ({prim.Indices.Length / 3} tris)");

        if (prim.JointMaps.Length > 0)
        {
            ImGui.Separator();
            ImGui.TextDisabled("Joint Maps:");
            for (int i = 0; i < prim.JointMaps.Length; i++)
            {
                ImGui.Text($"  Instance {i}: [{string.Join(", ", prim.JointMaps[i])}]");
            }
        }

        ImGui.Separator();
        bool hasStrow = prim.StrowBlocks != null && prim.StrowBlocks.Count > 0;
        if (hasStrow)
        {
            ImGui.TextColored(new System.Numerics.Vector4(0.5f, 1f, 0.5f, 1f),
                $"STROW: {prim.StrowBlocks!.Count} block(s)");
            bool allSame = prim.StrowBlocks.Count > 1 &&
                prim.StrowBlocks.All(b => b.SequenceEqual(prim.StrowBlocks[0]));
            if (allSame)
                ImGui.TextDisabled("(all blocks identical)");

            for (int i = 0; i < prim.StrowBlocks.Count; i++)
            {
                var block = prim.StrowBlocks[i];
                int v0 = BitConverter.ToInt32(block, 0);
                int v1 = BitConverter.ToInt32(block, 4);
                int v2 = BitConverter.ToInt32(block, 8);
                int v3 = BitConverter.ToInt32(block, 12);
                ImGui.Text($"  [{i}] {v0}, {v1}, {v2}, {v3}");
                if (allSame && i == 0)
                {
                    ImGui.TextDisabled($"  ... ({prim.StrowBlocks.Count - 1} more identical)");
                    break;
                }
            }
        }
        else
        {
            ImGui.TextDisabled("STROW: none");
        }

        ImGui.Text($"Stage->UV: [{prim.StageToUVLayerMapping[0]}, {prim.StageToUVLayerMapping[1]}, {prim.StageToUVLayerMapping[2]}, {prim.StageToUVLayerMapping[3]}]");
    }

    private void RenderCollisionBallDetail()
    {
        if (_selection?.Collision == null) return;

        var collision = _selection.Collision;
        var ballIndex = _selection.CollisionElementIndex ?? -1;

        ImGui.Text($"Collision: {collision.Metadata.Name}");
        ImGui.Text($"Ball Index: {ballIndex}");

        if (collision.Shape is CollisionBallHull ballHull && ballIndex >= 0 && ballIndex < ballHull.Balls.Length)
        {
            var ball = ballHull.Balls[ballIndex];

            ImGui.Separator();
            ImGui.Text($"Joint: {ball.Joint}");
            ImGui.Text($"Material: {ball.Material}");

            var pos = new System.Numerics.Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z);
            ImGui.DragFloat3("Position##ball", ref pos, 0.01f);
            ImGui.Text($"Radius: {ball.Coord.W:F3}");
        }
    }

    private void RenderCollisionMeshDetail()
    {
        if (_selection?.Collision == null) return;

        var collision = _selection.Collision;
        var meshIndex = _selection.CollisionElementIndex ?? -1;

        ImGui.Text($"Collision: {collision.Metadata.Name}");
        ImGui.Text($"Mesh Index: {meshIndex}");

        if (collision.Shape is CollisionBallHull ballHull && meshIndex >= 0 && meshIndex < ballHull.Meshes.Length)
        {
            var mesh = ballHull.Meshes[meshIndex];

            ImGui.Separator();
            ImGui.Text($"Joint: {mesh.Joint}");
            ImGui.Text($"Planes: {mesh.Planes.Length}");
        }
    }

    private void RenderScriptDetail()
    {
        if (_selection?.Script == null) return;

        var script = _selection.Script;

        ImGui.Text($"Name: {script.Metadata.Name}");
        ImGui.Text($"Type: {script.TargetName}");
        ImGui.Text($"Index: {_selection.ScriptIndex}");

        ImGui.Separator();

        var flagsList = new List<string>();
        if (script.IsMirror) flagsList.Add("MIRROR");
        if (script.IsSky) flagsList.Add("SKY");
        if (script.IsFog) flagsList.Add("FOG");

        if (flagsList.Count > 0)
        {
            ImGui.TextColored(new System.Numerics.Vector4(0.5f, 1f, 1f, 1f),
                string.Join(" | ", flagsList));
        }

        ImGui.Text($"Unk0x1C: 0x{script.Unk0x1C:X4}");
        ImGui.Text($"Unk0x1E: 0x{script.Unk0x1E:X4}");
        ImGui.Text($"Data Size: {script.ScriptData.Length} bytes");

        if (script.IsMirror)
        {
            var mirrorData = script.GetMirrorData();
            if (mirrorData != null)
            {
                ImGui.Separator();
                ImGui.Text("Mirror Data:");
                ImGui.Indent();

                if (mirrorData.IsInstance)
                {
                    ImGui.Text($"Flags: 0x{mirrorData.Flags:X8}");
                    ImGui.Text($"Type: {mirrorData.Type}");
                    ImGui.TextColored(
                        new System.Numerics.Vector4(0.7f, 1f, 0.7f, 1f),
                        mirrorData.IsMirrorSurface ? "Mirror Surface" : "Instance");
                }
                else
                {
                    ImGui.Text($"Target Count: {mirrorData.TargetCount}");
                    ImGui.Text($"Sublayer: {mirrorData.SublayerIndex}");
                    if (mirrorData.TargetInstanceNames.Count > 0)
                    {
                        ImGui.Text("Targets:");
                        foreach (var target in mirrorData.TargetInstanceNames)
                        {
                            ImGui.BulletText(target);
                        }
                    }
                    ImGui.TextColored(
                        new System.Numerics.Vector4(0.7f, 1f, 0.7f, 1f),
                        mirrorData.IsReflectionContent ? "Reflection Content" : "Mirror Config");
                }

                ImGui.Unindent();
            }
        }
    }


    private void RenderServerContextsTable(List<GowServerContext?> serverContexts)
    {
        ImGui.Indent();
        if (ImGui.BeginTable("ServerContexts", 3,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Server", ImGuiTableColumnFlags.None, 0.5f);
            ImGui.TableSetupColumn("MaxClients", ImGuiTableColumnFlags.None, 0.3f);
            ImGui.TableSetupColumn("Default", ImGuiTableColumnFlags.None, 0.2f);
            ImGui.TableHeadersRow();

            foreach (var svrCtx in serverContexts.OrderBy(s => s?.ParmData.ServerIndex ?? 0))
            {
                if (svrCtx == null) continue;
                var parm = svrCtx.ParmData;
                uint defaultMc = ServerRegistry.GetDefaultMaxClients(parm.ServerIndex);
                bool isNonDefault = parm.MaxClients != defaultMc;

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text($"0x{parm.ServerIndex:X2} {svrCtx.ServerName}");

                ImGui.TableNextColumn();
                int mc = (int)parm.MaxClients;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputInt($"##mc_{parm.ServerIndex:X2}", ref mc, 0, 0))
                {
                    if (mc >= 0)
                    {
                        var oldMc = parm.MaxClients;
                        parm.MaxClients = (uint)mc;
                        parm.MaxConnections = (uint)mc;
                        svrCtx.Metadata.IsDirty = true;
                        _commands.Push("Edit ServerContext MaxClients", () =>
                        {
                            parm.MaxClients = oldMc;
                            parm.MaxConnections = oldMc;
                            svrCtx.Metadata.IsDirty = true;
                        });
                    }
                }

                ImGui.TableNextColumn();
                if (isNonDefault)
                    ImGui.TextColored(new System.Numerics.Vector4(1f, 1f, 0.5f, 1f), $"{defaultMc}");
                else
                    ImGui.TextDisabled($"{defaultMc}");
            }
            ImGui.EndTable();
        }
        ImGui.Unindent();
    }

    private static System.Numerics.Vector3 QuaternionToEuler(System.Numerics.Quaternion q)
    {
        q = System.Numerics.Quaternion.Normalize(q);

        float sinr_cosp = 2.0f * (q.W * q.X + q.Y * q.Z);
        float cosr_cosp = 1.0f - 2.0f * (q.X * q.X + q.Y * q.Y);
        float roll = MathF.Atan2(sinr_cosp, cosr_cosp);

        float sinp = 2.0f * (q.W * q.Y - q.Z * q.X);
        float pitch = MathF.Abs(sinp) >= 1.0f
            ? MathF.CopySign(MathF.PI / 2.0f, sinp)
            : MathF.Asin(sinp);

        float siny_cosp = 2.0f * (q.W * q.Z + q.X * q.Y);
        float cosy_cosp = 1.0f - 2.0f * (q.Y * q.Y + q.Z * q.Z);
        float yaw = MathF.Atan2(siny_cosp, cosy_cosp);

        return new System.Numerics.Vector3(
            roll * 180.0f / MathF.PI,
            pitch * 180.0f / MathF.PI,
            yaw * 180.0f / MathF.PI);
    }

    private static System.Numerics.Quaternion EulerToQuaternion(System.Numerics.Vector3 euler)
    {
        float radX = euler.X * MathF.PI / 180.0f;
        float radY = euler.Y * MathF.PI / 180.0f;
        float radZ = euler.Z * MathF.PI / 180.0f;

        var qZ = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, radZ);
        var qY = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, radY);
        var qX = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, radX);
        return qZ * qY * qX;
    }
}
