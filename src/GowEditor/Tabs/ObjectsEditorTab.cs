using GowEditor.Core;
using GowEditor.Core.Animation;
using GowEditor.Core.Resources;
using GowEditor.Core.Scene;
using GowEditor.Editors;
using GowEditor.Editors.Inspector;
using GowEditor.Rendering;
using GowEditor.Rendering.Core;
using GowEditor.SceneTree;
using GowEditor.Serialization;
using GowEditor.Systems;
using GowEditor.UI;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
namespace GowEditor.Tabs;

/// Mode for the ObjectsEditorTab
public enum ObjectsEditorMode
{
    Level,   // Show full level with all contexts/instances
    Objects  // Show single object/instance preview
}

/// Editor tab for viewing and editing game objects in a WAD.
/// Supports two modes: Level (full scene with contexts) and Objects (single instance preview).
public class ObjectsEditorTab : EditorTabBase
{
    public override string TabName => Mode == ObjectsEditorMode.Level ? "Level" : "Objects";
    public override string TabIcon => Mode == ObjectsEditorMode.Level ? "[L]" : "[O]";

    public ObjectsEditorMode Mode { get; set; } = ObjectsEditorMode.Level;

    #region Renderers

    private LineBatcher? _lineBatcher;
    private GizmoController? _gizmoController;
    private OutlineRenderer? _outlineRenderer;
    private CollisionRenderer? _collisionRenderer;
    private LineBatcher? _collisionBatcher;
    private DrawCallCollector? _drawCallCollector;
    private EntityIconRenderer? _entityIconRenderer;

    #endregion

    #region Shared State

    private InspectorPanel? _inspectorPanel;
    private SelectionState _selectionState = new();

    public static readonly string[] DebugModeNames = { "Normal", "Joint Index", "Blend Weight", "Blend Joints", "Stitch Vertices" };
    public static readonly int[] DebugModeToShader = { 0, 1, 2, 3, 5 };


    public Action<Resource>? OnResourceDoubleClicked { get; set; }
    public Action<GowGameObjectInstance>? OnExportGltfRequested { get; set; }
    public Action<GowGameObjectInstance>? OnReplaceGltfRequested { get; set; }
    public Action? OnImportGltfRequested { get; set; }
    public Action<GowCollision>? OnExportCollisionGltfRequested { get; set; }
    public Action<GowCollision>? OnReplaceCollisionGltfRequested { get; set; }
    public Action<GowGameObjectPrototype>? OnExportBallHullGltfRequested { get; set; }
    public Action<GowGameObjectPrototype>? OnReplaceBallHullGltfRequested { get; set; }

    #endregion

    #region Level Mode State

    private List<ContextData> _contexts = new();
    private List<GowCollision> _levelCollisions = new();
    private List<MirrorPair> _mirrorPairs = new();

    private readonly SceneBuilder _sceneBuilder = new();
    private List<ContextNode> _sceneTree = new();
    private List<LevelCollisionNode> _levelCollisionNodes = new();
    private SceneTreeRenderer? _sceneTreeRenderer;
    private SceneNode? _selectedNode;

    private Guid? _selectedContextId;
    private Guid? _selectedInstanceId;
    private Guid? _selectedObjectId;
    private Guid? _selectedMeshId;
    private int? _selectedPartIndex;
    private int? _selectedGroupIndex;
    private int? _selectedPrimitiveIndex;
    private TriangleHitInfo? _selectedTriangle;
    private SelectionTarget _highlightTarget = SelectionTarget.Instance;
    private Guid? _selectedCollisionId;
    private int? _selectedCollisionIndex;
    private CollisionElementType _selectedCollisionType;

    private Guid? _selectedZoneCollisionId;
    private int _selectedZoneIndex = -1;

    private int _highlightMaterialIndex = -1;
    private int _kdPage;
    private int _polyPage;
    private int _triPage;
    private int _quadPage;

    private Guid? _focusedContextId;
    private Guid? _focusedInstanceId;
    private string _searchFilter = "";

    private HashSet<Guid> _hiddenContexts = new();
    private HashSet<Guid> _hiddenInstances = new();

    public SceneFilter ActiveFilter { get; set; } = SceneFilter.Models | SceneFilter.Entities;

    // Picking debug
    private Vector3? _lastPickerRayOrigin;
    private Vector3? _lastPickerRayDirection;
    private List<(Vector3 min, Vector3 max, bool hit)> _debugBounds = new();

    public bool ShowModels
    {
        get => Mode == ObjectsEditorMode.Objects ? _showObjModel : (ActiveFilter & SceneFilter.Models) != 0;
        set
        {
            if (Mode == ObjectsEditorMode.Objects) _showObjModel = value;
            else { ActiveFilter = value ? (ActiveFilter | SceneFilter.Models) : (ActiveFilter & ~SceneFilter.Models); Config.LevelEditor.ShowModels = value; }
        }
    }
    public bool ShowCollision
    {
        get => Mode == ObjectsEditorMode.Objects ? _showObjCollision : (ActiveFilter & SceneFilter.Collision) != 0;
        set
        {
            if (Mode == ObjectsEditorMode.Objects) _showObjCollision = value;
            else { ActiveFilter = value ? (ActiveFilter | SceneFilter.Collision) : (ActiveFilter & ~SceneFilter.Collision); Config.LevelEditor.ShowCollision = value; }
        }
    }
    public bool ShowEntities
    {
        get => (ActiveFilter & SceneFilter.Entities) != 0;
        set { ActiveFilter = value ? (ActiveFilter | SceneFilter.Entities) : (ActiveFilter & ~SceneFilter.Entities); Config.LevelEditor.ShowEntities = value; }
    }
    public bool ShowZones
    {
        get => (ActiveFilter & SceneFilter.Zones) != 0;
        set { ActiveFilter = value ? (ActiveFilter | SceneFilter.Zones) : (ActiveFilter & ~SceneFilter.Zones); Config.LevelEditor.ShowZones = value; }
    }
    public bool ShowSkeleton
    {
        get => _showSkeleton;
        set => _showSkeleton = value;
    }

    public LayerVisibilitySettings LayerVisibility { get; } = new();

    private AnimationManager? _animationManager;
    public bool AnimationsEnabled { get; set; } = true;

    public SelectionManager SelectionManager { get; } = new();
    private GizmoMode _gizmoMode = GizmoMode.Translate;
    public GizmoMode GizmoMode
    {
        get => _gizmoMode;
        set { _gizmoMode = value; if (_gizmoController != null) _gizmoController.Mode = value; }
    }

    #endregion

    #region Objects Mode State

    private List<GowGameObjectInstance> _allInstances = new();
    private GowGameObjectInstance? _objSelectedInstance;
    private bool _showSelectedIn3D = true;

    private GowGameObjectPrototype? _objObject;
    private GowModel? _objModel;

    private string _instanceListFilter = "";

    private bool _showSkeleton = true;
    private bool _showObjModel = true;
    private bool _showObjCollision = true;
    private bool _enableSkinning = true;
    private int _selectedJointIndex = -1;
    private Guid? _objSelectedMeshId;
    private int? _objSelectedPartIndex;
    private Guid? _objSelectedCollisionId;
    private int? _objSelectedCollisionIndex;
    private CollisionElementType _objSelectedCollisionType;

    private List<GowCollision> _objCollisions = new();

    private Vector3 _position = Vector3.Zero;
    private Quaternion _rotation = Quaternion.Identity;
    private Vector3 _scale = Vector3.One;

    private const float JOINT_SPHERE_RADIUS = 0.05f;

    public InstanceAnimationState? ObjAnimationState { get; set; }
    private AnimationManager? _objAnimationManager;
    private InspectorPanel? _objPreviewPanel;
    private SelectionState _objSelectionState = new();

    private List<InstanceNode> _objSceneTree = new();
    private SceneTreeRenderer? _objSceneTreeRenderer;

    private InstanceTransformSnapshot? _gizmoDragInstanceSnapshot;
    private BoneTransformSnapshot? _gizmoDragBoneSnapshot;
    private EntitySnapshot? _gizmoDragEntitySnapshot;
    private GowEntityData? _gizmoDragEntity;

    #endregion

    #region Internal Data Classes

    private class ContextData
    {
        public GowContext Context { get; set; } = null!;
        public List<InstanceData> Instances { get; set; } = new();
    }

    private class InstanceData
    {
        public GowGameObjectInstance GameObject { get; set; } = null!;
        public GowGameObjectPrototype? Object { get; set; }
        public GowModel? Model { get; set; }
        public List<GowCollision> Collisions { get; set; } = new();
    }

    private class MirrorPair
    {
        public InstanceData ReflectionContent { get; set; } = null!;
        public List<InstanceData> MirrorSurfaces { get; set; } = new();
    }

    #endregion

    public ObjectsEditorTab(Project project, EditorConfig config, SharedRenderResources shared) : base(project, config, shared)
    {
        var s = Config.LevelEditor;
        ActiveFilter = SceneFilter.None;
        if (s.ShowModels) ActiveFilter |= SceneFilter.Models;
        if (s.ShowCollision) ActiveFilter |= SceneFilter.Collision;
        if (s.ShowZones) ActiveFilter |= SceneFilter.Zones;
        if (s.ShowEntities) ActiveFilter |= SceneFilter.Entities;
        LayerVisibility.UseSkyRendering = s.UseSkyRendering;
        LayerVisibility.UseReflections = s.UseReflections;
    }

    #region Activation / Deactivation

    protected override void OnWadActivated(WadFile wad)
    {
        InitializeRenderers();
        Scene?.AddEditorGrid();
        LoadWadContextsFromWad(wad);
        LoadInstancesFromWad(wad);

        // Mode is set externally by EditorWindow before OnActivate
    }

    protected override void OnWadDeactivated(WadFile wad)
    {
        DisposeRenderers();
        ClearLevelState();
        ClearObjectsState();
    }

    private void InitializeRenderers()
    {
        _lineBatcher = new LineBatcher();
        _gizmoController = new GizmoController();
        _collisionBatcher = new LineBatcher();
        _collisionRenderer = new CollisionRenderer(_collisionBatcher);
        _drawCallCollector = new DrawCallCollector();
        _entityIconRenderer = new EntityIconRenderer();
        _sceneTreeRenderer = CreateSceneTreeRenderer();
        _objSceneTreeRenderer = CreateObjSceneTreeRenderer();

        if (Shared != null && Rendering != null)
        {
            _outlineRenderer = new OutlineRenderer(Shared.MeshRenderer);
        }
    }

    private void DisposeRenderers()
    {
        _lineBatcher?.Dispose();
        _lineBatcher = null;
        _gizmoController?.Dispose();
        _gizmoController = null;
        _outlineRenderer?.Dispose();
        _outlineRenderer = null;
        _collisionBatcher?.Dispose();
        _collisionBatcher = null;
        _entityIconRenderer?.Dispose();
        _entityIconRenderer = null;
        _drawCallCollector?.Dispose();
        _drawCallCollector = null;
    }

    private void ClearLevelState()
    {
        _animationManager?.Clear();
        _animationManager = null;
        _contexts.Clear();
        _levelCollisions.Clear();
        _mirrorPairs.Clear();
        _sceneTree.Clear();
        _levelCollisionNodes.Clear();
        _selectedContextId = null;
        _selectedInstanceId = null;
        _selectedObjectId = null;
        _selectedMeshId = null;
        _selectedPartIndex = null;
        _selectedGroupIndex = null;
        _selectedPrimitiveIndex = null;
        _highlightTarget = SelectionTarget.Instance;
        _focusedContextId = null;
        _focusedInstanceId = null;
        _hiddenContexts.Clear();
        _hiddenInstances.Clear();
        SelectionManager.Clear();
    }

    private void ClearObjectsState()
    {
        _objAnimationManager?.Clear();
        _objAnimationManager = null;
        ObjAnimationState = null;
        _objCollisions.Clear();
        _allInstances.Clear();
        _objSelectedInstance = null;
        _objObject = null;
        _objModel = null;
        _selectedJointIndex = -1;
        _objSelectedMeshId = null;
        _objSelectedPartIndex = null;
        _objSelectedCollisionId = null;
        _objSelectedCollisionIndex = null;
        _showSelectedIn3D = true;
        _objSceneTree.Clear();
        _objSceneTreeRenderer = null;
    }

    #endregion

    #region Data Loading

    private void LoadWadContextsFromWad(WadFile wad)
    {
        _contexts.Clear();
        _levelCollisions.Clear();

        foreach (var col in wad.GetResourcesOfType<GowCollision>())
        {
            if (col.Shape is CollisionRibSheet)
            {
                _levelCollisions.Add(col);
            }
        }

        var allContexts = wad.GetResourcesOfType<GowContext>().ToList();
        var seenInstanceIds = new HashSet<Guid>();

        foreach (var ctx in allContexts)
        {
            var contextData = new ContextData { Context = ctx };

            foreach (var goRef in ctx.GameObjects)
            {
                var gameObject = goRef;
                if (gameObject == null) continue;

                if (!wad.NamespaceResources.Any(r => r.Id == gameObject.Id))
                    continue;

                if (!seenInstanceIds.Add(gameObject.Id))
                    continue;

                var instanceData = new InstanceData { GameObject = gameObject };

                if (gameObject.Prototype.Value != null)
                {
                    instanceData.Object = gameObject.Prototype.Value;

                    if (instanceData.Object?.Model.Value != null)
                    {
                        instanceData.Model = instanceData.Object.Model.Value;
                    }

                    if (instanceData.Object?.Skeleton != null)
                    {
                        instanceData.Object.Skeleton.UpdatePose();
                    }

                    if (instanceData.Object != null)
                    {
                        foreach (var colRef in instanceData.Object.Collisions)
                        {
                            var col = colRef;
                            if (col != null) instanceData.Collisions.Add(col);
                        }
                    }
                }

                contextData.Instances.Add(instanceData);
            }

            _contexts.Add(contextData);
        }

        InitializeAnimations();
        BuildMirrorPairs(wad);
        BuildSceneTree();
    }

    private void LoadInstancesFromWad(WadFile wad)
    {
        _allInstances.Clear();
        var instanceIds = wad.GetResourcesByGroup("Instances");
        foreach (var instId in instanceIds)
        {
            if (Project.TryGetResource<GowGameObjectInstance>(instId, out var inst) && inst != null)
            {
                _allInstances.Add(inst);
            }
        }

        _allInstances.Sort((a, b) => string.Compare(a.Metadata.Name, b.Metadata.Name, StringComparison.OrdinalIgnoreCase));

        _objSelectedInstance = null;
        _showSelectedIn3D = true;
        _objObject = null;
        _objModel = null;

        _position = Vector3.Zero;
        _rotation = Quaternion.Identity;
        _scale = Vector3.One;

        BuildObjectsSceneTree();
    }

    private void BuildObjectsSceneTree()
    {
        _objSceneTree.Clear();
        foreach (var inst in _allInstances)
            _objSceneTree.Add(_sceneBuilder.BuildInstanceNode(inst));
    }

    private void InitializeAnimations()
    {
        _animationManager = new AnimationManager();

        var seenInstances = new HashSet<Guid>();
        var instances = new List<(Guid instanceId, GowGameObjectPrototype? obj, GowModel? model)>();

        foreach (var contextData in _contexts)
        {
            foreach (var instanceData in contextData.Instances)
            {
                if (!seenInstances.Add(instanceData.GameObject.Id)) continue;

                instances.Add((
                    instanceData.GameObject.Id,
                    instanceData.Object,
                    instanceData.Model
                ));
            }
        }

        _animationManager.InitializeForInstances(instances, Project, autoPlay: true);
    }

    private void BuildSceneTree()
    {
        _sceneTree.Clear();
        _levelCollisionNodes.Clear();

        foreach (var levelCol in _levelCollisions)
        {
            var colNode = new LevelCollisionNode(levelCol);
            if (levelCol.Shape is CollisionRibSheet ribSheet)
            {
                for (int i = 0; i < ribSheet.Zones.Length; i++)
                    colNode.AddChild(new ZoneNode(levelCol, ribSheet, i));
            }
            _levelCollisionNodes.Add(colNode);
        }

        foreach (var contextData in _contexts)
        {
            var filteredInstances = contextData.Instances.Select(i => i.GameObject);
            var contextNode = _sceneBuilder.BuildContextTree(contextData.Context, filteredInstances);
            _sceneTree.Add(contextNode);
        }
    }

    private void HandleSceneChanged()
    {
        if (CurrentWad == null) return;
        ReloadContextData(CurrentWad);
        BuildSceneTree();
        LoadInstancesFromWad(CurrentWad);
    }

    private void ReloadContextData(WadFile wad)
    {
        _contexts.Clear();
        var allContexts = wad.GetResourcesOfType<GowContext>().ToList();
        var seenInstanceIds = new HashSet<Guid>();

        foreach (var ctx in allContexts)
        {
            var contextData = new ContextData { Context = ctx };

            foreach (var gameObject in ctx.GameObjects)
            {
                if (gameObject == null) continue;
                if (!seenInstanceIds.Add(gameObject.Id)) continue;

                var instanceData = new InstanceData { GameObject = gameObject };

                if (gameObject.Prototype.Value != null)
                {
                    instanceData.Object = gameObject.Prototype.Value;
                    if (instanceData.Object?.Model.Value != null)
                        instanceData.Model = instanceData.Object.Model.Value;
                    if (instanceData.Object != null)
                    {
                        foreach (var colRef in instanceData.Object.Collisions)
                        {
                            if (colRef != null) instanceData.Collisions.Add(colRef);
                        }
                    }
                }

                contextData.Instances.Add(instanceData);
            }

            _contexts.Add(contextData);
        }
    }

    private List<GowGameObjectInstance> GetUnattachedInstances()
    {
        var attachedIds = new HashSet<Guid>();
        if (CurrentWad != null)
        {
            foreach (var ctx in CurrentWad.GetResourcesOfType<GowContext>())
            {
                foreach (var inst in ctx.GameObjects)
                {
                    if (inst != null) attachedIds.Add(inst.Id);
                }
            }
        }

        return _allInstances
            .Where(inst => !attachedIds.Contains(inst.Id))
            .ToList();
    }

    private void BuildMirrorPairs(WadFile ownerWad)
    {
        _mirrorPairs.Clear();

        var uniqueInstances = new List<InstanceData>();
        var seenIds = new HashSet<Guid>();
        foreach (var contextData in _contexts)
        {
            foreach (var instanceData in contextData.Instances)
            {
                if (seenIds.Add(instanceData.GameObject.Id))
                    uniqueInstances.Add(instanceData);
            }
        }

        var instanceByNameSuffix = new Dictionary<string, InstanceData>(StringComparer.OrdinalIgnoreCase);

        foreach (var instanceData in uniqueInstances)
        {
            var name = instanceData.GameObject.Metadata.Name;
            if (name.StartsWith("go", StringComparison.OrdinalIgnoreCase))
            {
                var suffix = name.Substring(2);
                instanceByNameSuffix[suffix] = instanceData;
            }
        }

        foreach (var instanceData in uniqueInstances)
        {
            if (instanceData.Model == null) continue;

            var targetNames = instanceData.Model.GetMirrorTargetInstanceNames();
            if (targetNames.Count == 0) continue;

            var pair = new MirrorPair
            {
                ReflectionContent = instanceData
            };

            foreach (var targetName in targetNames)
            {
                if (instanceByNameSuffix.TryGetValue(targetName, out var targetInstance))
                {
                    pair.MirrorSurfaces.Add(targetInstance);
                }
            }

            if (pair.MirrorSurfaces.Count > 0)
            {
                _mirrorPairs.Add(pair);
            }
        }
    }

    private SceneTreeRenderer CreateSceneTreeRenderer()
    {
        var renderer = new SceneTreeRenderer();
        renderer.OnNodeSelected = (node) =>
        {
            _selectedNode = node;
            _selectedContextId = renderer.SelectedContextId;
            _selectedInstanceId = renderer.SelectedInstanceId;
            _selectedObjectId = renderer.SelectedObjectId;
            SyncSubNodeSelection(node);
        };
        renderer.OnDetachInstanceRequested = (contextNode, instanceNode) =>
        {
            if (CurrentWad == null) return;
            var cmd = new DetachInstanceFromContextCommand(
                CurrentWad, contextNode.Context, instanceNode.Instance, HandleSceneChanged);
            cmd.Run();
            Project.Commands.Push(cmd);
        };
        renderer.OnDeleteInstanceRequested = (instanceNode) =>
        {
            if (CurrentWad == null) return;
            var cmd = new DeleteInstanceCommand(CurrentWad, instanceNode.Instance, HandleSceneChanged);
            cmd.Run();
            Project.Commands.Push(cmd);
        };
        return renderer;
    }

    private SceneTreeRenderer CreateObjSceneTreeRenderer()
    {
        var renderer = new SceneTreeRenderer();
        renderer.OnNodeSelected = (node) =>
        {
            // Find the parent instance for any sub-node selection
            InstanceNode? instNode = node as InstanceNode ?? node.FindAncestor<InstanceNode>();
            if (instNode != null)
            {
                var inst = _allInstances.FirstOrDefault(i => i.Id == instNode.Instance.Id);
                if (inst != null && inst != _objSelectedInstance)
                    SelectObjectsInstance(inst);
            }
            SyncSubNodeSelection(node);
        };
        return renderer;
    }

    private void SyncSubNodeSelection(SceneNode node)
    {
        switch (node)
        {
            case JointNode j:
                _selectedJointIndex = j.JointIndex;
                ClearMeshPartSelection();
                _selectedZoneCollisionId = null;
                _selectedZoneIndex = -1;
                break;
            case CollisionBallNode cb:
                _selectedCollisionId = cb.Collision.Id;
                _selectedCollisionIndex = cb.BallIndex;
                _selectedCollisionType = CollisionElementType.Ball;
                _highlightTarget = SelectionTarget.CollisionBall;
                _selectedJointIndex = -1;
                _selectedMeshId = null;
                _selectedPartIndex = null;
                _selectedGroupIndex = null;
                _selectedPrimitiveIndex = null;
                _selectedZoneCollisionId = null;
                _selectedZoneIndex = -1;
                break;
            case CollisionMeshNode cm:
                _selectedCollisionId = cm.Collision.Id;
                _selectedCollisionIndex = cm.MeshIndex;
                _selectedCollisionType = CollisionElementType.Mesh;
                _highlightTarget = SelectionTarget.CollisionMesh;
                _selectedJointIndex = -1;
                _selectedMeshId = null;
                _selectedPartIndex = null;
                _selectedGroupIndex = null;
                _selectedPrimitiveIndex = null;
                _selectedZoneCollisionId = null;
                _selectedZoneIndex = -1;
                break;
            case ZoneNode zn:
                _selectedZoneCollisionId = zn.Collision.Id;
                _selectedZoneIndex = zn.ZoneIndex;
                _selectedJointIndex = -1;
                ClearMeshPartSelection();
                _selectedCollisionId = null;
                _selectedCollisionIndex = null;
                break;
            case LevelCollisionNode:
                _selectedJointIndex = -1;
                ClearMeshPartSelection();
                _selectedZoneCollisionId = null;
                _selectedZoneIndex = -1;
                _selectedCollisionId = null;
                _selectedCollisionIndex = null;
                break;
            default:
                _selectedJointIndex = -1;
                ClearMeshPartSelection();
                _selectedZoneCollisionId = null;
                _selectedZoneIndex = -1;
                break;
        }
    }

    #endregion

    #region UI Rendering

    public override void OnRenderUI()
    {
        if (SplitPanel.StartFixed("objList", Config.PanelSizes, SplitSide.Left, 250))
            RenderLeftPanel();
        SplitPanel.End();

        if (SplitPanel.StartFixed("objViewport", Config.PanelSizes, SplitSide.Left, 600, minSize: 200,
                childFlags: ImGuiChildFlags.None, windowFlags: ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            RenderViewportWithToolbar(ImGui.GetContentRegionAvail().Y);
        SplitPanel.End();

        if (SplitPanel.StartFill("objInspector"))
        {
            ImGui.Text("Inspector");
            ImGui.Separator();
            var inspectorAvail = ImGui.GetContentRegionAvail();
            ImGui.BeginChild("InspectorScrollRegion", inspectorAvail);
            RenderInspector();
            ImGui.EndChild();
        }
        SplitPanel.End();
    }

    private void RenderLeftPanel()
    {
        float buttonHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        var avail = ImGui.GetContentRegionAvail();
        ImGui.BeginChild("ObjListContent", new System.Numerics.Vector2(0, avail.Y - buttonHeight),
            ImGuiChildFlags.None, ImGuiWindowFlags.None);

        if (Mode == ObjectsEditorMode.Level)
            RenderLevelLeftPanel();
        else
            RenderObjectsLeftPanel();

        ImGui.EndChild();

        if (ImGui.Button("Import GLTF...", new System.Numerics.Vector2(-1, 0)))
        {
            OnImportGltfRequested?.Invoke();
        }
    }

    private void RenderLevelLeftPanel()
    {
        if (_sceneTreeRenderer == null) return;

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##levelFilter", "Filter...", ref _searchFilter, 256);
        ImGui.Separator();

        _sceneTreeRenderer.SearchFilter = _searchFilter;

        if (_selectedInstanceId.HasValue && _selectedInstanceId != _sceneTreeRenderer.SelectedInstanceId)
        {
            _sceneTreeRenderer.SelectInstance(_selectedInstanceId.Value, _selectedContextId, _selectedObjectId);
        }

        var roots = new List<SceneNode>();
        roots.AddRange(_levelCollisionNodes);
        roots.AddRange(_sceneTree);
        _sceneTreeRenderer.Render(roots);

        _selectedContextId = _sceneTreeRenderer.SelectedContextId;
        _selectedInstanceId = _sceneTreeRenderer.SelectedInstanceId;
        _selectedObjectId = _sceneTreeRenderer.SelectedObjectId;
    }

    private void RenderObjectsLeftPanel()
    {
        if (_objSceneTreeRenderer == null) return;

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##instFilter", "Filter...", ref _instanceListFilter, 256);
        ImGui.Separator();

        _objSceneTreeRenderer.SearchFilter = _instanceListFilter;

        if (_objSelectedInstance != null && _objSelectedInstance.Id != _objSceneTreeRenderer.SelectedInstanceId)
            _objSceneTreeRenderer.SelectInstance(_objSelectedInstance.Id);

        _objSceneTreeRenderer.Render(_objSceneTree.Cast<SceneNode>().ToList());

        if (_allInstances.Count == 0)
        {
            ImGui.TextDisabled("No instances in WAD");
        }
    }

    protected override RenderOptions GetRenderOptions()
    {
        var options = base.GetRenderOptions();
        if (Mode == ObjectsEditorMode.Level)
            options.ShowGrid = false; // Grid rendered manually after sky/reflections
        return options;
    }

    private new void RenderViewportWithToolbar(float totalHeight)
    {
        float toolbarHeight = RenderToolbar();
        float pathBarHeight = 22f;

        var viewportSize = new System.Numerics.Vector2(ImGui.GetContentRegionAvail().X, totalHeight - toolbarHeight - pathBarHeight);
        RenderViewport(viewportSize, () => RenderViewportContent());

        RenderSelectionPathBar();
    }

    private void RenderSelectionPathBar()
    {
        ImGui.BeginChild("SelectionPathBar", new System.Numerics.Vector2(0, 22), ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);

        string path = GetSelectionPath();
        if (!string.IsNullOrEmpty(path))
        {
            ImGui.TextColored(new System.Numerics.Vector4(0.8f, 0.9f, 1.0f, 1.0f), path);
        }
        else
        {
            ImGui.TextDisabled("No selection");
        }

        ImGui.EndChild();
    }

    private string GetSelectionPath()
    {
        if (Mode == ObjectsEditorMode.Objects)
        {
            if (_objSelectedInstance == null) return "";
            var parts = new List<string>();
            parts.Add(_objSelectedInstance.Metadata.Name);
            if (_objSelectedInstance.Prototype.Value != null)
                parts.Add(_objSelectedInstance.Prototype.Value.Metadata.Name);
            if (_objSelectedMeshId.HasValue && _objSelectedPartIndex.HasValue)
                parts.Add($"Part[{_objSelectedPartIndex.Value}]");
            else if (_selectedJointIndex >= 0 && _objSelectedInstance.Prototype.Value?.Skeleton != null)
            {
                var skeleton = _objSelectedInstance.Prototype.Value.Skeleton;
                if (_selectedJointIndex < skeleton.Bones.Count)
                {
                    var bone = skeleton.Bones[_selectedJointIndex];
                    parts.Add($"Joint[{_selectedJointIndex}:{bone.Name}]");
                }
            }
            return string.Join(" / ", parts);
        }

        var selectedInstance = GetSelectedInstance();
        if (selectedInstance == null) return "";

        var pathParts = new List<string>();

        // Context
        foreach (var contextData in _contexts)
        {
            if (contextData.Instances.Any(i => i.GameObject.Id == selectedInstance.Id))
            {
                pathParts.Add(contextData.Context.Metadata.Name);
                break;
            }
        }

        // Instance
        pathParts.Add(selectedInstance.Metadata.Name);

        // Prototype
        if (selectedInstance.Prototype.Value != null)
            pathParts.Add(selectedInstance.Prototype.Value.Metadata.Name);

        // Mesh part selection
        if (_selectedMeshId.HasValue && _selectedPartIndex.HasValue)
        {
            var model = selectedInstance.Prototype.Value?.Model.Value;
            if (model != null)
            {
                var mesh = model.Meshes.FirstOrDefault(m => m?.Id == _selectedMeshId.Value);
                if (mesh != null)
                    pathParts.Add(mesh.Metadata.Name);
            }
            pathParts.Add($"Part[{_selectedPartIndex.Value}]");
        }

        return string.Join(" / ", pathParts);
    }

    private float RenderToolbar()
    {
        float toolbarHeight = 28;

        ImGui.BeginChild("ObjectsViewportToolbar", new System.Numerics.Vector2(0, toolbarHeight), ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);

        ImGui.Text("View:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(130);
        int debugMode = Config.LevelEditor.DebugMode;
        if (ImGui.Combo("##debugMode", ref debugMode, DebugModeNames, DebugModeNames.Length))
            Config.LevelEditor.DebugMode = debugMode;
        ImGui.SameLine();

        ImGui.Text("|");
        ImGui.SameLine();

        if (ImGui.Button("Options"))
        {
            ImGui.OpenPopup("ViewportOptionsPopup");
        }

        if (ImGui.BeginPopup("ViewportOptionsPopup"))
        {
            ImGui.Text("Visibility");
            ImGui.Separator();

            bool showModels = ShowModels;
            if (ImGui.Checkbox("Models", ref showModels))
                ShowModels = showModels;

            bool showCollision = ShowCollision;
            if (ImGui.Checkbox("Collision", ref showCollision))
                ShowCollision = showCollision;

            if (showCollision)
            {
                ImGui.Indent();
                ImGui.Checkbox("Object (Physics)", ref Config.LevelEditor.ShowCollisionObject);
                ImGui.Checkbox("Camera", ref Config.LevelEditor.ShowCollisionCamera);
                ImGui.Checkbox("Sensor", ref Config.LevelEditor.ShowCollisionSensor);
                ImGui.Checkbox("Sound Emitter", ref Config.LevelEditor.ShowCollisionSoundEmitter);
                ImGui.Checkbox("RibSheet (Level)", ref Config.LevelEditor.ShowCollisionRibSheet);
                ImGui.Checkbox("DbgHdr (Debug)", ref Config.LevelEditor.ShowCollisionDbgHdr);
                ImGui.Unindent();
            }

            if (Mode == ObjectsEditorMode.Level)
            {
                bool showZones = ShowZones;
                if (ImGui.Checkbox("Zones", ref showZones))
                    ShowZones = showZones;
            }

            if (Mode == ObjectsEditorMode.Objects)
            {
                bool showSkeleton = ShowSkeleton;
                if (ImGui.Checkbox("Skeleton", ref showSkeleton))
                    ShowSkeleton = showSkeleton;
            }

            if (Mode == ObjectsEditorMode.Level)
            {
                bool showEntities = ShowEntities;
                if (ImGui.Checkbox("Entities", ref showEntities))
                    ShowEntities = showEntities;

                ImGui.Separator();
                ImGui.Text("Rendering");
                ImGui.Separator();

                bool useSky = LayerVisibility.UseSkyRendering;
                if (ImGui.Checkbox("Sky", ref useSky))
                {
                    LayerVisibility.UseSkyRendering = useSky;
                    Config.LevelEditor.UseSkyRendering = useSky;
                }

                bool useReflections = LayerVisibility.UseReflections;
                if (ImGui.Checkbox("Reflections", ref useReflections))
                {
                    LayerVisibility.UseReflections = useReflections;
                    Config.LevelEditor.UseReflections = useReflections;
                }

                ImGui.Checkbox("Grid", ref Config.LevelEditor.ShowGrid);
            }

            ImGui.Separator();
            ImGui.Text("Gizmo");
            ImGui.Separator();
            ImGui.Checkbox("Center on Bounds", ref Config.LevelEditor.GizmoCenterOnBounds);

            ImGui.EndPopup();
        }
        ImGui.SameLine();

        ImGui.Text("|");
        ImGui.SameLine();

        ImGui.TextDisabled("RMB: Orbit | MMB: Pan | Wheel: Zoom | F: Focus");

        ImGui.EndChild();

        return toolbarHeight;
    }

    private void RenderViewportContent()
    {
        if (Rendering == null || Camera == null || Viewport == null) return;

        var shader = Rendering.Shader;
        if (shader == null || Shared!.MeshRenderer == null) return;

        if (Mode == ObjectsEditorMode.Level)
        {
            RenderLevelViewport(shader);
        }
        else
        {
            RenderObjectsViewport(shader);
        }
    }

    private void RenderInspector()
    {
        if (Mode == ObjectsEditorMode.Level)
        {
            RenderLevelInspector();
        }
        else
        {
            RenderObjectsInspector();
        }
    }

    private void RenderLevelInspector()
    {
        var selectedInstance = GetSelectedInstance();

        if (_inspectorPanel == null)
        {
            _inspectorPanel = new InspectorPanel(Project.Commands);
            _inspectorPanel.TextureManager = Rendering?.TextureManager;
            _inspectorPanel.OnResourceDoubleClicked = (resource) => OnResourceDoubleClicked?.Invoke(resource);
            _inspectorPanel.OnSelectionChanged = (state) =>
            {
                _highlightTarget = state.Target;
                if ((state.Target == SelectionTarget.MeshPart ||
                     state.Target == SelectionTarget.LodGroup ||
                     state.Target == SelectionTarget.Primitive) &&
                    state.MeshId.HasValue && state.PartIndex.HasValue)
                {
                    _selectedMeshId = state.MeshId;
                    _selectedPartIndex = state.PartIndex;
                    _selectedGroupIndex = state.GroupIndex;
                    _selectedPrimitiveIndex = state.PrimitiveIndex;
                    _selectedCollisionId = null;
                    _selectedCollisionIndex = null;
                    _selectedJointIndex = -1;
                }
                else if ((state.Target == SelectionTarget.CollisionBall ||
                          state.Target == SelectionTarget.CollisionMesh) &&
                         state.CollisionId.HasValue && state.CollisionElementIndex.HasValue)
                {
                    _selectedCollisionId = state.CollisionId;
                    _selectedCollisionIndex = state.CollisionElementIndex;
                    _selectedCollisionType = state.CollisionType;
                    ClearMeshPartSelection();
                    _selectedJointIndex = -1;
                }
                else if (state.Target == SelectionTarget.Joint && state.JointIndex.HasValue)
                {
                    _selectedJointIndex = state.JointIndex.Value;
                    ClearMeshPartSelection();
                    _selectedCollisionId = null;
                    _selectedCollisionIndex = null;
                }
                else if (state.Target == SelectionTarget.Entity)
                {
                    _selectedJointIndex = -1;
                    ClearMeshPartSelection();
                    _selectedCollisionId = null;
                    _selectedCollisionIndex = null;
                }
                else
                {
                    _selectedJointIndex = -1;
                    ClearMeshPartSelection();
                    _selectedCollisionId = null;
                    _selectedCollisionIndex = null;
                }
            };
            _inspectorPanel.OnAttachRequested = (ctx, inst) =>
            {
                if (CurrentWad == null) return;
                var cmd = new AttachInstanceToContextCommand(CurrentWad, ctx, inst, HandleSceneChanged);
                cmd.Run();
                Project.Commands.Push(cmd);
            };
            _inspectorPanel.OnDetachRequested = (ctx, inst) =>
            {
                if (CurrentWad == null) return;
                var cmd = new DetachInstanceFromContextCommand(CurrentWad, ctx, inst, HandleSceneChanged);
                cmd.Run();
                Project.Commands.Push(cmd);
            };
            _inspectorPanel.OnDeleteRequested = (inst) =>
            {
                if (CurrentWad == null) return;
                var cmd = new DeleteInstanceCommand(CurrentWad, inst, HandleSceneChanged);
                cmd.Run();
                Project.Commands.Push(cmd);
            };
            _inspectorPanel.OnExportGltfRequested = (inst) => OnExportGltfRequested?.Invoke(inst);
            _inspectorPanel.OnReplaceGltfRequested = (inst) => OnReplaceGltfRequested?.Invoke(inst);
            _inspectorPanel.OnExportCollisionGltfRequested = (proto) => OnExportBallHullGltfRequested?.Invoke(proto);
            _inspectorPanel.OnReplaceCollisionGltfRequested = (proto) => OnReplaceBallHullGltfRequested?.Invoke(proto);
            _inspectorPanel.OnNavigateToEntity = (entityUid) => NavigateToEntity(entityUid);
        }

        _inspectorPanel.EntityContext = CurrentWad?.EntityContext;

        if (selectedInstance == null)
        {
            // Check for collision node selection
            if (_selectedNode is LevelCollisionNode lcNode)
            {
                RenderLevelCollisionInspector(lcNode);
                return;
            }

            // Check for zone selection
            if (_selectedNode is ZoneNode zoneNode)
            {
                RenderZoneInspector(zoneNode);
                return;
            }

            // Check for context-only selection
            if (_selectedContextId.HasValue && _selectedInstanceId == null)
            {
                var selectedContext = _contexts.FirstOrDefault(c => c.Context.Id == _selectedContextId.Value);
                if (selectedContext != null)
                {
                    if (_selectionState.Context?.Id != selectedContext.Context.Id)
                    {
                        _selectionState.SelectContext(selectedContext.Context);
                        _inspectorPanel.SetSelection(_selectionState);
                    }
                    _inspectorPanel.SetUnattachedInstances(GetUnattachedInstances());
                    RenderTriangleInfo();
                    _inspectorPanel.Render();
                    return;
                }
            }

            if (_selectionState.HasSelection)
            {
                _selectionState.Clear();
                _inspectorPanel.SetSelection(null);
                ClearMeshPartSelection();
            }
            RenderTriangleInfo();
            _inspectorPanel.Render();
            return;
        }

        if (_selectionState.InstanceId != selectedInstance.Id)
        {
            _selectionState.SelectInstance(selectedInstance, _selectedContextId);
            _inspectorPanel.SetSelection(_selectionState);
            ClearMeshPartSelection();
        }

        RenderTriangleInfo();
        _inspectorPanel.Render();
    }

    private void RenderTriangleInfo()
    {
        if (!Config.LevelEditor.ShowTriangleHitInfo) return;
        ImGui.Separator();

        if (!_selectedTriangle.HasValue)
        {
            ImGui.TextDisabled("Click on mesh to select triangle");
            return;
        }
        var tri = _selectedTriangle.Value;

        if (ImGui.CollapsingHeader("Selected Triangle", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Text($"Part[{tri.PartIndex}] Group[{tri.GroupIndex}] Prim[{tri.PrimitiveIndex}]");
            ImGui.Text($"Triangle #{tri.TriangleIndex}");
            ImGui.Text($"Vertex indices: [{tri.VertexIndex0}, {tri.VertexIndex1}, {tri.VertexIndex2}]");
            ImGui.Text($"Strip offsets: [{tri.StripVertexOffset0}, {tri.StripVertexOffset1}, {tri.StripVertexOffset2}]");

            // Map to VIF chunks if we have the mesh data
            var instance = GetSelectedInstance();
            var gowModel = instance?.Prototype.Value?.Model.Value;
            if (gowModel != null)
            {
                foreach (var mesh in gowModel.Meshes)
                {
                    if (mesh?.MeshData == null) continue;
                    var meshData = mesh.MeshData;
                    if (tri.PartIndex < meshData.Parts.Length)
                    {
                        var part = meshData.Parts[tri.PartIndex];
                        if (tri.GroupIndex < part.Groups.Length)
                        {
                            var group = part.Groups[tri.GroupIndex];
                            if (tri.PrimitiveIndex < group.Primitives.Length)
                            {
                                var prim = group.Primitives[tri.PrimitiveIndex];
                                ImGui.Separator();
                                ImGui.Text($"Prim: mat={prim._uMaterialID} type=0x{prim.m_uID:X4} flags=0x{prim._Flags:X8}");
                                ImGui.Text($"Vertices={prim._uNumVertices} Strips={prim._uNumStrips} Chunks={prim._uNumDMAChunks}");

                                foreach (int vi in new[] { tri.VertexIndex0, tri.VertexIndex1, tri.VertexIndex2 })
                                {
                                    var mapping = prim.MapVertexToVifChunk(vi);
                                    if (mapping.HasValue)
                                    {
                                        int chunk = mapping.Value.chunkIndex;
                                        int offsetInChunk = mapping.Value.offsetInChunk;
                                        int metaBlock = mapping.Value.metaBlockIndex;
                                        int offsetInBlock = mapping.Value.offsetInBlock;
                                        var v = prim.Vertices[vi];
                                        ImGui.Text($"  v{vi}: chunk={chunk} +{offsetInChunk} meta[{metaBlock}]+{offsetInBlock}" +
                                            $" j[{v.JointIndex1},{v.JointIndex2}] w={v.Weight:F3}" +
                                            $" skip={v.Skip} pos=({v.Position.X:F2},{v.Position.Y:F2},{v.Position.Z:F2})");
                                    }
                                    else
                                    {
                                        ImGui.Text($"  v{vi}: (no VIF mapping)");
                                    }
                                }
                            }
                        }
                    }
                    break; // First mesh only
                }
            }
        }
    }

    private void RenderLevelCollisionInspector(LevelCollisionNode node)
    {
        ImGui.Text($"Collision: {node.Collision.Metadata.Name}");
        ImGui.Text($"Shape: {node.Collision.ShapeName}");
        ImGui.Separator();

        if (node.Collision.Shape is CollisionRibSheet ribSheet)
            RenderCollisionRibSheetUI(ribSheet, node.Collision);
        else if (node.Collision.Shape is CollisionBallHull ballHull)
            RenderCollisionBallHullUI(ballHull);
        else if (node.Collision.Shape is CollisionDbgHdr dbgHdr)
            RenderCollisionDbgHdrUI(dbgHdr);
    }

    private void RenderCollisionRibSheetUI(CollisionRibSheet ribSheet, GowCollision collision)
    {
        _highlightMaterialIndex = -1;

        ImGui.Text($"KD-Tree Nodes: {ribSheet.KdTreeNodes.Length}");
        ImGui.Text($"Triangles: {ribSheet.Triangles.Length}");
        ImGui.Text($"Quads: {ribSheet.Quads.Length}");
        ImGui.Text($"Vertices: {ribSheet.Vertices.Length}");
        ImGui.Text($"Materials: {ribSheet.Materials.Length}");
        ImGui.Text($"Zones: {ribSheet.Zones.Length}");
        ImGui.Text($"Polygons: {ribSheet.Polygons.Length}");

        var min = ribSheet.LevelBBox[0];
        var max = ribSheet.LevelBBox[1];
        ImGui.Text($"BBox Min: [{min.X:F1}, {min.Y:F1}, {min.Z:F1}]");
        ImGui.Text($"BBox Max: [{max.X:F1}, {max.Y:F1}, {max.Z:F1}]");

        ImGui.Separator();
        if (ImGui.Button("Export GLTF"))
            OnExportCollisionGltfRequested?.Invoke(collision);
        ImGui.SameLine();
        if (ImGui.Button("Replace from GLTF"))
            OnReplaceCollisionGltfRequested?.Invoke(collision);
        ImGui.Separator();

        RenderCollisionHeaderFields(ribSheet);
        RenderCollisionContextNames(ribSheet);
        RenderCollisionMaterialFieldDefs(ribSheet);
        RenderCollisionMaterials(ribSheet, collision);
        RenderCollisionKdTree(ribSheet);
        RenderCollisionPolygons(ribSheet);
        RenderCollisionTriangles(ribSheet);
        RenderCollisionQuads(ribSheet);
        RenderCollisionZones(ribSheet, collision);
    }

    private static void RenderCollisionHeaderFields(CollisionRibSheet ribSheet)
    {
        if (!ImGui.CollapsingHeader("Header Fields")) return;

        ImGui.Text($"AtrVersion: 0x{ribSheet.AtrVersion:X8}");
        ImGui.Text($"SheetVersion: 0x{ribSheet.SheetVersion:X8}");
        ImGui.Text($"Height: {ribSheet.Height}");
        ImGui.Text($"FirstLeafDepth: {ribSheet.FirstLeafDepth}");
        ImGui.Text($"NumLeaves: {ribSheet.NumLeaves}");
        ImGui.Text($"NumTotalLeafPrims: {ribSheet.NumTotalLeafPrims}");
        ImGui.Text($"MaxLeafPrims: {ribSheet.MaxLeafPrims}");
        ImGui.Text($"SizeofPropMat: {ribSheet.SizeofPropMat}");
        ImGui.Text($"SizeofPropMatEntry: {ribSheet.SizeofPropMatEntry}");
        ImGui.Text($"NumTotalOccluders: {ribSheet.NumTotalOccluders}");
        ImGui.Text($"Unk0x5E: {BitConverter.ToString(ribSheet.Unk0x5E)}");
    }

    private static void RenderCollisionContextNames(CollisionRibSheet ribSheet)
    {
        if (ribSheet.ContextNames.Length == 0) return;
        if (!ImGui.CollapsingHeader($"Context Names ({ribSheet.ContextNames.Length})")) return;

        for (int i = 0; i < ribSheet.ContextNames.Length; i++)
            ImGui.Text($"  [{i}] {ribSheet.ContextNames[i]}");
    }

    private static void RenderCollisionMaterialFieldDefs(CollisionRibSheet ribSheet)
    {
        if (ribSheet.MaterialFields.Length == 0) return;
        if (!ImGui.CollapsingHeader($"Material Field Definitions ({ribSheet.MaterialFields.Length})")) return;

        if (ImGui.BeginTable("matFieldDefs", 7, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable))
        {
            ImGui.TableSetupColumn("Name");
            ImGui.TableSetupColumn("Type");
            ImGui.TableSetupColumn("Max");
            ImGui.TableSetupColumn("Default");
            ImGui.TableSetupColumn("OffBytes");
            ImGui.TableSetupColumn("OffBits");
            ImGui.TableSetupColumn("Unk");
            ImGui.TableHeadersRow();

            foreach (var f in ribSheet.MaterialFields)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text(f.Name);
                ImGui.TableNextColumn(); ImGui.Text(f.Type switch { 0 => "uint", 1 => "float", 2 => "bit", _ => $"?{f.Type}" });
                ImGui.TableNextColumn(); ImGui.Text(f.Type == 1 ? $"{BitConverter.Int32BitsToSingle((int)f.MaxValue):F2}" : $"{f.MaxValue}");
                ImGui.TableNextColumn(); ImGui.Text(f.Type == 1 ? $"{BitConverter.Int32BitsToSingle((int)f.DefaultValue):F2}" : $"{f.DefaultValue}");
                ImGui.TableNextColumn(); ImGui.Text($"0x{f.OffsetBytes:X}");
                ImGui.TableNextColumn(); ImGui.Text($"0x{f.OffsetBits:X}");
                ImGui.TableNextColumn(); ImGui.TextDisabled($"0x24={f.Unk0x24:X} 0x30={f.Unk0x30:X} 0x34={f.Unk0x34:X} 0x38={f.Unk0x38:X} 0x3a={f.Unk0x3a:X}");
            }

            ImGui.EndTable();
        }
    }

    private void RenderCollisionMaterials(CollisionRibSheet ribSheet, GowCollision collision)
    {
        if (!ImGui.CollapsingHeader($"Materials ({ribSheet.Materials.Length})")) return;

        int matCount = ribSheet.Materials.Length;
        if (matCount == 0) return;

        var triCounts = new int[matCount];
        var quadCounts = new int[matCount];
        var flagCounts = new Dictionary<ushort, int[]>();
        foreach (var tri in ribSheet.Triangles)
        {
            if (tri.MaterialIndex < matCount)
            {
                triCounts[tri.MaterialIndex]++;
                if (!flagCounts.TryGetValue(tri.Flags, out var arr))
                    flagCounts[tri.Flags] = arr = new int[matCount];
                arr[tri.MaterialIndex]++;
            }
        }
        foreach (var quad in ribSheet.Quads)
        {
            if (quad.MaterialIndex < matCount)
            {
                quadCounts[quad.MaterialIndex]++;
                if (!flagCounts.TryGetValue(quad.Flags, out var arr))
                    flagCounts[quad.Flags] = arr = new int[matCount];
                arr[quad.MaterialIndex]++;
            }
        }

        int colCount = 1 + matCount;

        if (ImGui.BeginTable("matProps", colCount,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollX))
        {
            ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthFixed, 160);
            for (int i = 0; i < matCount; i++)
                ImGui.TableSetupColumn(ribSheet.Materials[i].Name, ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableHeadersRow();

            for (int i = 0; i < matCount; i++)
            {
                if (ImGui.TableGetColumnFlags(1 + i).HasFlag(ImGuiTableColumnFlags.IsHovered))
                    _highlightMaterialIndex = i;
            }

            foreach (var field in ribSheet.MaterialFields)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                string typeTag = field.Type switch { 0 => "int", 1 => "float", 2 => "bit", _ => "?" };
                ImGui.Text($"{field.Name} ({typeTag})");

                for (int i = 0; i < matCount; i++)
                {
                    ImGui.TableNextColumn();
                    var mat = ribSheet.Materials[i];
                    if (!mat.Values.TryGetValue(field.Name, out var val)) continue;

                    ImGui.PushItemWidth(-1);
                    string label = $"##{field.Name}_m{i}";
                    switch (field.Type)
                    {
                        case 1:
                        {
                            var fv = val is float f ? f : Convert.ToSingle(val);
                            if (ImGui.InputFloat(label, ref fv))
                            {
                                var oldVal = val;
                                var capturedName = field.Name;
                                mat.Values[field.Name] = fv;
                                collision.Metadata.IsDirty = true;
                                Project.Commands.Push($"Edit collision {capturedName}", () =>
                                {
                                    mat.Values[capturedName] = oldVal;
                                    collision.Metadata.IsDirty = true;
                                });
                            }
                            break;
                        }
                        case 2:
                        {
                            var bv = Convert.ToUInt32(val) != 0;
                            if (ImGui.Checkbox(label, ref bv))
                            {
                                var oldVal = val;
                                var capturedName = field.Name;
                                mat.Values[field.Name] = bv ? 1u : 0u;
                                collision.Metadata.IsDirty = true;
                                Project.Commands.Push($"Edit collision {capturedName}", () =>
                                {
                                    mat.Values[capturedName] = oldVal;
                                    collision.Metadata.IsDirty = true;
                                });
                            }
                            break;
                        }
                        default:
                        {
                            var iv = (int)Convert.ToUInt32(val);
                            if (ImGui.InputInt(label, ref iv))
                            {
                                var oldVal = val;
                                var capturedName = field.Name;
                                mat.Values[field.Name] = (uint)Math.Max(0, iv);
                                collision.Metadata.IsDirty = true;
                                Project.Commands.Push($"Edit collision {capturedName}", () =>
                                {
                                    mat.Values[capturedName] = oldVal;
                                    collision.Metadata.IsDirty = true;
                                });
                            }
                            break;
                        }
                    }
                    ImGui.PopItemWidth();
                }
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();

        var sortedFlags = flagCounts.Keys.OrderBy(f => f).ToList();
        int statsRows = 3 + sortedFlags.Count;
        if (statsRows > 0 && ImGui.BeginTable("matStats", colCount,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollX))
        {
            ImGui.TableSetupColumn("Stat", ImGuiTableColumnFlags.WidthFixed, 160);
            for (int i = 0; i < matCount; i++)
                ImGui.TableSetupColumn(ribSheet.Materials[i].Name, ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableHeadersRow();

            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.Text("Triangles");
            for (int i = 0; i < matCount; i++)
            { ImGui.TableNextColumn(); ImGui.Text($"{triCounts[i]}"); }

            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.Text("Quads");
            for (int i = 0; i < matCount; i++)
            { ImGui.TableNextColumn(); ImGui.Text($"{quadCounts[i]}"); }

            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.Text("Total");
            for (int i = 0; i < matCount; i++)
            { ImGui.TableNextColumn(); ImGui.Text($"{triCounts[i] + quadCounts[i]}"); }

            foreach (var flag in sortedFlags)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text($"Flag 0x{flag:X4}");
                var counts = flagCounts[flag];
                for (int i = 0; i < matCount; i++)
                { ImGui.TableNextColumn(); if (counts[i] > 0) ImGui.Text($"{counts[i]}"); }
            }

            ImGui.EndTable();
        }
    }

    private void RenderCollisionKdTree(CollisionRibSheet ribSheet)
    {
        if (ribSheet.KdTreeNodes.Length == 0) return;
        if (!ImGui.CollapsingHeader($"KD-Tree ({ribSheet.KdTreeNodes.Length} nodes)")) return;

        int planeCount = 0, leafCount = 0;
        int[] axisCounts = new int[3];
        foreach (var node in ribSheet.KdTreeNodes)
        {
            if (node.IsPolygon) { leafCount++; }
            else
            {
                planeCount++;
                if (node.PlaneAxis < 3) axisCounts[node.PlaneAxis]++;
            }
        }

        ImGui.Text($"Plane nodes: {planeCount}  Leaf nodes: {leafCount}");
        ImGui.Text($"Splits: X={axisCounts[0]}  Y={axisCounts[1]}  Z={axisCounts[2]}");
        ImGui.Separator();

        RenderCollisionPaginatedList("kd", ribSheet.KdTreeNodes.Length, ref _kdPage, 100, (start, end) =>
        {
            for (int i = start; i < end; i++)
            {
                var node = ribSheet.KdTreeNodes[i];
                if (node.IsPolygon)
                    ImGui.Text($"  [{i}] LEAF polyIdx={node.PolygonIndex} count={node.PolygonsCount} flag=0x{node.PolygonFlag:X2} unk0x6=0x{node.PolygonUnk0x6:X4}");
                else
                {
                    string axis = node.PlaneAxis switch { 0 => "X", 1 => "Y", 2 => "Z", _ => "?" };
                    ImGui.Text($"  [{i}] PLANE axis={axis} coord={node.PlaneCoordinate:F2} highChild={node.PlaneSubNodeHigher}");
                }
            }
        });
    }

    private void RenderCollisionPolygons(CollisionRibSheet ribSheet)
    {
        if (ribSheet.Polygons.Length == 0) return;
        if (!ImGui.CollapsingHeader($"Polygons ({ribSheet.Polygons.Length})")) return;

        RenderCollisionPaginatedList("poly", ribSheet.Polygons.Length, ref _polyPage, 100, (start, end) =>
        {
            for (int i = start; i < end; i++)
            {
                var poly = ribSheet.Polygons[i];
                ImGui.Text($"  [{i}] {(poly.IsQuad ? "Quad" : "Tri")} idx={poly.QuadOrTriangleIndex}");
            }
        });
    }

    private void RenderCollisionTriangles(CollisionRibSheet ribSheet)
    {
        if (ribSheet.Triangles.Length == 0) return;
        if (!ImGui.CollapsingHeader($"Triangles ({ribSheet.Triangles.Length})")) return;

        RenderCollisionPaginatedList("tri", ribSheet.Triangles.Length, ref _triPage, 100, (start, end) =>
        {
            if (ImGui.BeginTable("triTable", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn("Index", ImGuiTableColumnFlags.WidthFixed, 50);
                ImGui.TableSetupColumn("Flags");
                ImGui.TableSetupColumn("Material");
                ImGui.TableSetupColumn("Vertices");
                ImGui.TableHeadersRow();

                for (int i = start; i < end; i++)
                {
                    var tri = ribSheet.Triangles[i];
                    string matName = tri.MaterialIndex < ribSheet.Materials.Length ? ribSheet.Materials[tri.MaterialIndex].Name : "?";

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text($"{i}");
                    ImGui.TableNextColumn(); ImGui.Text($"0x{tri.Flags:X4}");
                    ImGui.TableNextColumn(); ImGui.Text($"[{tri.MaterialIndex}] {matName}");
                    ImGui.TableNextColumn(); ImGui.Text($"{tri.Indexes[0]}, {tri.Indexes[1]}, {tri.Indexes[2]}");

                    if (ImGui.IsItemHovered())
                        _highlightMaterialIndex = tri.MaterialIndex;
                }

                ImGui.EndTable();
            }
        });
    }

    private void RenderCollisionQuads(CollisionRibSheet ribSheet)
    {
        if (ribSheet.Quads.Length == 0) return;
        if (!ImGui.CollapsingHeader($"Quads ({ribSheet.Quads.Length})")) return;

        RenderCollisionPaginatedList("quad", ribSheet.Quads.Length, ref _quadPage, 100, (start, end) =>
        {
            if (ImGui.BeginTable("quadTable", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
            {
                ImGui.TableSetupColumn("Index", ImGuiTableColumnFlags.WidthFixed, 50);
                ImGui.TableSetupColumn("Flags");
                ImGui.TableSetupColumn("Material");
                ImGui.TableSetupColumn("Vertices");
                ImGui.TableHeadersRow();

                for (int i = start; i < end; i++)
                {
                    var quad = ribSheet.Quads[i];
                    string matName = quad.MaterialIndex < ribSheet.Materials.Length ? ribSheet.Materials[quad.MaterialIndex].Name : "?";

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text($"{i}");
                    ImGui.TableNextColumn(); ImGui.Text($"0x{quad.Flags:X4}");
                    ImGui.TableNextColumn(); ImGui.Text($"[{quad.MaterialIndex}] {matName}");
                    ImGui.TableNextColumn(); ImGui.Text($"{quad.Indexes[0]}, {quad.Indexes[1]}, {quad.Indexes[2]}, {quad.Indexes[3]}");

                    if (ImGui.IsItemHovered())
                        _highlightMaterialIndex = quad.MaterialIndex;
                }

                ImGui.EndTable();
            }
        });
    }

    private System.Numerics.Vector3? _collisionZoneDragMin;
    private System.Numerics.Vector3? _collisionZoneDragMax;

    private void RenderCollisionZones(CollisionRibSheet ribSheet, GowCollision collision)
    {
        if (ribSheet.Zones.Length == 0) return;
        if (!ImGui.CollapsingHeader($"Zones ({ribSheet.Zones.Length})")) return;

        for (int i = 0; i < ribSheet.Zones.Length; i++)
        {
            var zone = ribSheet.Zones[i];
            string contextNames = zone.ResolvedContextNames.Length > 0
                ? string.Join(", ", zone.ResolvedContextNames)
                : "(none)";

            if (ImGui.TreeNode($"[{i}] [{contextNames}]##zone{i}"))
            {
                var zMin = new System.Numerics.Vector3(zone.Min.X, zone.Min.Y, zone.Min.Z);
                if (ImGui.DragFloat3($"Min##zMin{i}", ref zMin, 1.0f))
                {
                    zone.Min = zMin;
                    collision.Metadata.IsDirty = true;
                }
                if (ImGui.IsItemActivated())
                    _collisionZoneDragMin = zone.Min;
                if (ImGui.IsItemDeactivatedAfterEdit() && _collisionZoneDragMin.HasValue)
                {
                    var oldMin = _collisionZoneDragMin.Value;
                    if (oldMin != zone.Min)
                        Project.Commands.Push("Edit collision zone Min", () => { zone.Min = oldMin; collision.Metadata.IsDirty = true; });
                    _collisionZoneDragMin = null;
                }

                var zMax = new System.Numerics.Vector3(zone.Max.X, zone.Max.Y, zone.Max.Z);
                if (ImGui.DragFloat3($"Max##zMax{i}", ref zMax, 1.0f))
                {
                    zone.Max = zMax;
                    collision.Metadata.IsDirty = true;
                }
                if (ImGui.IsItemActivated())
                    _collisionZoneDragMax = zone.Max;
                if (ImGui.IsItemDeactivatedAfterEdit() && _collisionZoneDragMax.HasValue)
                {
                    var oldMax = _collisionZoneDragMax.Value;
                    if (oldMax != zone.Max)
                        Project.Commands.Push("Edit collision zone Max", () => { zone.Max = oldMax; collision.Metadata.IsDirty = true; });
                    _collisionZoneDragMax = null;
                }

                var size = zone.Max - zone.Min;
                ImGui.TextDisabled($"Size: {size.X:F1} x {size.Y:F1} x {size.Z:F1}");
                ImGui.Text($"Context Lookup Index: {zone.ContextZoneRef}");

                if (zone.ResolvedContextNames.Length > 0)
                {
                    ImGui.Text("Contexts:");
                    foreach (var name in zone.ResolvedContextNames)
                        ImGui.BulletText(name);
                }
                else
                {
                    ImGui.TextDisabled("(no contexts resolved)");
                }

                ImGui.TreePop();
            }
        }
    }

    private static void RenderCollisionPaginatedList(string id, int totalCount, ref int page, int pageSize, Action<int, int> renderItems)
    {
        int pageCount = (totalCount + pageSize - 1) / pageSize;
        if (pageCount > 1)
        {
            ImGui.SliderInt($"Page##{id}", ref page, 0, pageCount - 1, $"%d / {pageCount - 1}");
            page = Math.Clamp(page, 0, pageCount - 1);
        }
        else
        {
            page = 0;
        }

        int start = page * pageSize;
        int end = Math.Min(start + pageSize, totalCount);
        renderItems(start, end);
    }

    private void RenderCollisionBallHullUI(CollisionBallHull ballHull)
    {
        ImGui.Text($"Type: {ballHull.Type}");
        ImGui.Text($"Balls: {ballHull.Balls.Length}");
        ImGui.Text($"Meshes: {ballHull.Meshes.Length}");

        switch (ballHull.Type)
        {
            case BallHullType.Sensor:
                ImGui.TextColored(new System.Numerics.Vector4(0, 1, 1, 1), "Sensor collision (trigger)");
                break;
            case BallHullType.SoundEmitter:
                ImGui.TextColored(new System.Numerics.Vector4(1, 0.5f, 0, 1), "Sound emitter");
                break;
            case BallHullType.Camera:
                ImGui.TextColored(new System.Numerics.Vector4(0.5f, 0.5f, 1, 1), "Camera collision");
                break;
        }

        if (ImGui.CollapsingHeader("Balls"))
        {
            for (int i = 0; i < ballHull.Balls.Length; i++)
            {
                var ball = ballHull.Balls[i];
                var scriptMarkInfo = ball.ScriptMark > 0 ? $" scriptMark={ball.ScriptMark}" : "";
                ImGui.Text($"  [{i}] pos=[{ball.Coord.X:F2}, {ball.Coord.Y:F2}, {ball.Coord.Z:F2}] r={ball.Coord.W:F2} joint={ball.Joint} mat={ball.Material}{scriptMarkInfo}");
            }
        }

        if (ImGui.CollapsingHeader("Meshes"))
        {
            for (int i = 0; i < ballHull.Meshes.Length; i++)
            {
                var mesh = ballHull.Meshes[i];
                var scriptMarkInfo = mesh.ScriptMark > 0 ? $" scriptMark={mesh.ScriptMark}" : "";
                ImGui.Text($"  [{i}] bbox=[{mesh.BBox.X:F2}, {mesh.BBox.Y:F2}, {mesh.BBox.Z:F2}] w={mesh.BBox.W:F2} planes={mesh.Planes.Length} joint={mesh.Joint}{scriptMarkInfo}");
            }
        }
    }

    private void RenderCollisionDbgHdrUI(CollisionDbgHdr dbgHdr)
    {
        ImGui.Text($"Meshes: {dbgHdr.Meshes.Length}");
        for (int i = 0; i < dbgHdr.Meshes.Length; i++)
        {
            var mesh = dbgHdr.Meshes[i];
            ImGui.Text($"  [{i}] vertices={mesh.Vertices.Length} edges={mesh.Indices.Length / 2}");
        }
    }

    private ZoneSnapshot? _zoneDragSnapshot;

    private void RenderZoneInspector(ZoneNode zoneNode)
    {
        var zone = zoneNode.RibSheet.Zones[zoneNode.ZoneIndex];

        ImGui.Text($"Zone {zoneNode.ZoneIndex}");
        ImGui.Separator();

        var min = new System.Numerics.Vector3(zone.Min.X, zone.Min.Y, zone.Min.Z);
        if (ImGui.DragFloat3("Min", ref min, 1.0f))
            zone.Min = min;
        if (ImGui.IsItemActivated())
            _zoneDragSnapshot = new ZoneSnapshot(zone);
        if (ImGui.IsItemDeactivatedAfterEdit() && _zoneDragSnapshot.HasValue)
        {
            var snap = _zoneDragSnapshot.Value;
            if (!snap.Equals(new ZoneSnapshot(zone)))
                Project.Commands.Push("Edit Zone Min", () => snap.Apply(zone));
            _zoneDragSnapshot = null;
        }

        var max = new System.Numerics.Vector3(zone.Max.X, zone.Max.Y, zone.Max.Z);
        if (ImGui.DragFloat3("Max", ref max, 1.0f))
            zone.Max = max;
        if (ImGui.IsItemActivated())
            _zoneDragSnapshot = new ZoneSnapshot(zone);
        if (ImGui.IsItemDeactivatedAfterEdit() && _zoneDragSnapshot.HasValue)
        {
            var snap = _zoneDragSnapshot.Value;
            if (!snap.Equals(new ZoneSnapshot(zone)))
                Project.Commands.Push("Edit Zone Max", () => snap.Apply(zone));
            _zoneDragSnapshot = null;
        }

        ImGui.Spacing();

        var size = zone.Max - zone.Min;
        ImGui.TextDisabled($"Size: {size.X:F1} x {size.Y:F1} x {size.Z:F1}");

        ImGui.Spacing();
        ImGui.Text($"ContextZoneRef: {zone.ContextZoneRef}");

        if (zone.ResolvedContextNames.Length > 0)
        {
            ImGui.Spacing();
            ImGui.Text("Context Names:");
            foreach (var name in zone.ResolvedContextNames)
                ImGui.BulletText(name);
        }
    }

    private void RenderObjectsInspector()
    {
        if (_objPreviewPanel == null)
        {
            _objPreviewPanel = new InspectorPanel(Project.Commands);
            _objPreviewPanel.TextureManager = Rendering?.TextureManager;
            _objPreviewPanel.OnSelectionChanged = (state) =>
            {
                if (state.Target == SelectionTarget.Joint && state.JointIndex.HasValue)
                {
                    _selectedJointIndex = state.JointIndex.Value;
                    _objSelectedMeshId = null;
                    _objSelectedPartIndex = null;
                    _objSelectedCollisionId = null;
                    _objSelectedCollisionIndex = null;
                }
                else if (state.Target == SelectionTarget.MeshPart && state.MeshId.HasValue && state.PartIndex.HasValue)
                {
                    _objSelectedMeshId = state.MeshId.Value;
                    _objSelectedPartIndex = state.PartIndex.Value;
                    _selectedJointIndex = -1;
                    _objSelectedCollisionId = null;
                    _objSelectedCollisionIndex = null;
                }
                else if ((state.Target == SelectionTarget.CollisionBall ||
                          state.Target == SelectionTarget.CollisionMesh) &&
                         state.CollisionId.HasValue && state.CollisionElementIndex.HasValue)
                {
                    _objSelectedCollisionId = state.CollisionId;
                    _objSelectedCollisionIndex = state.CollisionElementIndex;
                    _objSelectedCollisionType = state.CollisionType;
                    _selectedJointIndex = -1;
                    _objSelectedMeshId = null;
                    _objSelectedPartIndex = null;
                }
                else if (state.Target == SelectionTarget.Entity)
                {
                    _selectedJointIndex = -1;
                    _objSelectedMeshId = null;
                    _objSelectedPartIndex = null;
                    _objSelectedCollisionId = null;
                    _objSelectedCollisionIndex = null;
                }
                else
                {
                    _selectedJointIndex = -1;
                    _objSelectedMeshId = null;
                    _objSelectedPartIndex = null;
                    _objSelectedCollisionId = null;
                    _objSelectedCollisionIndex = null;
                }
            };
            _objPreviewPanel.OnExportGltfRequested = (inst) => OnExportGltfRequested?.Invoke(inst);
            _objPreviewPanel.OnReplaceGltfRequested = (inst) => OnReplaceGltfRequested?.Invoke(inst);
            _objPreviewPanel.OnExportCollisionGltfRequested = (proto) => OnExportBallHullGltfRequested?.Invoke(proto);
            _objPreviewPanel.OnReplaceCollisionGltfRequested = (proto) => OnReplaceBallHullGltfRequested?.Invoke(proto);
            _objPreviewPanel.OnNavigateToEntity = (entityUid) => NavigateToEntity(entityUid);
        }

        _objPreviewPanel.EntityContext = CurrentWad?.EntityContext;

        if (_objSelectedInstance == null)
        {
            ImGui.TextDisabled("Select an instance from the list to view details.");
            return;
        }



        if (_objSelectionState.InstanceId != _objSelectedInstance.Id)
        {
            _objSelectionState.SelectInstance(_objSelectedInstance);
            _objPreviewPanel.SetSelection(_objSelectionState);
        }

        _objPreviewPanel.Render();
    }

    #endregion

    #region Level Mode Viewport Rendering

    private void RenderLevelViewport(ShaderProgram shader)
    {
        if (Shared!.MeshRenderer == null || _drawCallCollector == null || Rendering?.TextureManager == null || Camera == null || Viewport == null) return;

        if (AnimationsEnabled && _animationManager != null)
        {
            float deltaTime = ImGui.GetIO().DeltaTime;
            _animationManager.Update(deltaTime);
        }

        Shared!.MeshRenderer.BindUBOsToShader(shader);

        var projection = Camera.GetProjectionMatrix(Viewport.Width, Viewport.Height);
        var view = Camera.GetViewMatrix();

        _drawCallCollector.Clear();

        var renderedInstances = new HashSet<Guid>();

        foreach (var contextData in _contexts)
        {
            if (_hiddenContexts.Contains(contextData.Context.Id)) continue;
            if (_focusedContextId.HasValue && contextData.Context.Id != _focusedContextId.Value) continue;

            foreach (var instanceData in contextData.Instances)
            {
                if (!renderedInstances.Add(instanceData.GameObject.Id)) continue;
                if (_hiddenInstances.Contains(instanceData.GameObject.Id)) continue;
                if (_focusedInstanceId.HasValue && instanceData.GameObject.Id != _focusedInstanceId.Value) continue;

                var transform = ConvertToOpenTK(instanceData.GameObject.Transform);
                bool hasModel = instanceData.Model != null;
                bool hasCollision = instanceData.Collisions.Count > 0;
                bool isSelected = _selectedInstanceId == instanceData.GameObject.Id;

                var entityType = EntityIconRenderer.DetermineEntityType(
                    instanceData.GameObject.InstanceData.ObjectName,
                    hasModel,
                    hasCollision);

                if (hasModel && ShowModels)
                {
                    _drawCallCollector.AddModel(
                        Project,
                        instanceData.Model!,
                        instanceData.Object,
                        instanceData.GameObject,
                        transform,
                        Shared!.MeshRenderer,
                        Rendering.TextureManager,
                        _animationManager,
                        LayerVisibility);
                }

                if (hasCollision && ShowCollision && _collisionRenderer != null)
                {
                    foreach (var collision in instanceData.Collisions)
                    {
                        if (!IsCollisionCategoryVisible(collision)) continue;
                        _collisionRenderer.RenderShape(collision, transform, instanceData.Object,
                            _selectedCollisionId, _selectedCollisionIndex, _selectedCollisionType);
                    }
                }

                if (ShowEntities)
                {
                    var entities = CollectEntities(instanceData.Object, instanceData.GameObject);
                    var skeleton = instanceData.Object?.Skeleton;
                    bool isEntitySelected = isSelected && _selectionState.Target == SelectionTarget.Entity;
                    foreach (var entity in entities)
                    {
                        var entityPos = ComputeEntityWorldPosition(entity, transform, skeleton);
                        bool entityHighlighted = isEntitySelected && _selectionState.SelectedEntity == entity;
                        _entityIconRenderer?.AddIcon(entityPos, entity.Type, entityHighlighted);
                    }
                    if (entities.Count == 0 && !hasModel)
                    {
                        var position = transform.ExtractTranslation();
                        _entityIconRenderer?.AddIcon(position, entityType, isSelected);
                    }
                }
            }
        }

        Matrix4? skyView = null;
        if (LayerVisibility.UseSkyRendering && LayerVisibility.IsLayerVisible(1))
        {
            skyView = new Matrix4(
                view.Row0,
                view.Row1,
                view.Row2,
                new Vector4(0, 0, 0, 1));
        }

        shader.Use();
        shader.SetVector3("uLightDir", new Vector3(0.5f, 1.0f, 0.3f));
        shader.SetInt("uDebugMode", DebugModeToShader[Config.LevelEditor.DebugMode]);

        var cameraPosition = Camera.GetPosition();

        if (LayerVisibility.UseReflections)
        {
            _drawCallCollector.ExecuteWithMirrors(Shared!.MeshRenderer, shader, view, projection, LayerVisibility, skyView, cameraPosition);
        }
        else
        {
            _drawCallCollector.Execute(Shared!.MeshRenderer, shader, view, projection, LayerVisibility, skyView, cameraPosition);
        }

        if (Config.LevelEditor.ShowGrid && Scene?.Grid != null)
        {
            Scene.Grid.Render(projection, view);
        }

        if (_entityIconRenderer != null && ShowEntities)
        {
            _entityIconRenderer.Render(LineShaderCache.GetShader(), projection, view);
        }

        if (_collisionRenderer != null && ShowCollision)
        {
            foreach (var levelCol in _levelCollisions)
            {
                if (!IsCollisionCategoryVisible(levelCol)) continue;
                if (levelCol.Shape is CollisionRibSheet ribSheet)
                {
                    _collisionRenderer.RenderRibSheet(ribSheet, Matrix4.Identity, useMaterialColors: true,
                        highlightMaterialIndex: _highlightMaterialIndex);
                }
            }
        }

        if (_collisionRenderer != null && ShowZones)
        {
            foreach (var levelCol in _levelCollisions)
            {
                if (levelCol.Shape is CollisionRibSheet ribSheet)
                {
                    _collisionRenderer.RenderZones(ribSheet, _selectedZoneCollisionId, levelCol.Id, _selectedZoneIndex);
                }
            }
        }

        if (_collisionBatcher != null && _collisionRenderer != null && (ShowCollision || ShowZones))
        {
            _collisionBatcher.Render(projection, view, Matrix4.Identity);
            _collisionBatcher.Clear();
        }

        // Render selection highlight for selected instance
        RenderSelectionHighlight(projection, view);

        // Debug: render pick ray
        if (Config.LevelEditor.ShowDebugRay && _lastPickerRayOrigin.HasValue && _lastPickerRayDirection.HasValue && _lineBatcher != null)
        {
            var rayOrigin = _lastPickerRayOrigin.Value;
            var rayDir = _lastPickerRayDirection.Value;
            float rayLength = 10000f;

            // Draw ray as bright magenta line
            _lineBatcher.AddLine(rayOrigin, rayOrigin + rayDir * rayLength, new Vector4(1, 0, 1, 1));

            // Draw origin point as small cross
            _lineBatcher.AddCross(rayOrigin, 50f, new Vector4(1, 1, 0, 1));

            _lineBatcher.Render(projection, view, Matrix4.Identity);
            _lineBatcher.Clear();
        }

        // Debug: render bounding boxes from last pick
        if (Config.LevelEditor.ShowDebugBounds && _lineBatcher != null)
        {
            foreach (var (min, max, hit) in _debugBounds)
            {
                var color = hit ? new Vector4(0, 1, 0, 1) : new Vector4(1, 0, 0, 0.5f);
                _lineBatcher.AddBox(min, max, color);
            }
            _lineBatcher.Render(projection, view, Matrix4.Identity);
            _lineBatcher.Clear();
        }

        // Render gizmo bound sphere
        if (Config.LevelEditor.ShowGizmoBound && _lineBatcher != null)
        {
            (Vector3 center, float radius)? gizmoBound = null;
            if (Mode == ObjectsEditorMode.Objects)
                gizmoBound = CalculateObjModeBounds();
            else
            {
                var inst = GetSelectedInstance();
                if (inst != null)
                    gizmoBound = CalculateInstanceBounds(inst);
            }

            if (gizmoBound.HasValue)
            {
                var (center, radius) = gizmoBound.Value;
                var sphereColor = new Vector4(0, 1, 1, 1);
                _lineBatcher.AddSphere(center, radius, sphereColor, 32);
                _lineBatcher.AddCross(center, radius * 0.1f, sphereColor);

                _lineBatcher.Render(projection, view, Matrix4.Identity);
                _lineBatcher.Clear();
            }
        }

        // Render gizmo on selected instance/joint
        RenderGizmo(projection, view);

        GL.Disable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.DepthMask(true);
    }

    private void RenderSelectionHighlight(Matrix4 projection, Matrix4 view)
    {
        if (_outlineRenderer == null || Shared!.MeshRenderer == null || Viewport == null) return;

        var selectedInstance = GetSelectedInstance();
        if (selectedInstance == null) return;

        InstanceData? instanceData = null;
        foreach (var contextData in _contexts)
        {
            instanceData = contextData.Instances.FirstOrDefault(i => i.GameObject.Id == selectedInstance.Id);
            if (instanceData != null) break;
        }
        if (instanceData == null) return;

        var instanceTransform = ConvertToOpenTK(selectedInstance.Transform);

        if (instanceData.Model != null && ShowModels)
        {
            var skeleton = instanceData.Object?.Skeleton;
            bool hasSkinning = skeleton != null && skeleton.Bones.Count > 0;

            Viewport.BeginSelectionPass();

            bool filterByMesh = _highlightTarget is SelectionTarget.MeshPart
                or SelectionTarget.LodGroup or SelectionTarget.Primitive;

            foreach (var mesh in instanceData.Model.Meshes)
            {
                if (mesh?.MeshData == null) continue;

                if (filterByMesh && _selectedMeshId.HasValue && mesh.Id != _selectedMeshId.Value)
                    continue;

                var primitiveRanges = Shared!.MeshRenderer.GetPrimitiveRanges(mesh);
                if (primitiveRanges == null || primitiveRanges.Count == 0)
                {
                    Shared!.MeshRenderer.GetOrUploadMesh(mesh);
                    primitiveRanges = Shared!.MeshRenderer.GetPrimitiveRanges(mesh);
                }

                if (primitiveRanges == null) continue;

                foreach (var primitiveRange in primitiveRanges)
                {
                    if (filterByMesh && !ShouldHighlightPrimitive(primitiveRange))
                        continue;

                    if (hasSkinning && primitiveRange.JointMap.Length > 0)
                    {
                        _outlineRenderer.RenderSelectionIdPrimitive(
                            mesh,
                            primitiveRange,
                            instanceTransform,
                            view,
                            projection,
                            skeleton!.CurrentWorldMat,
                            skeleton.InverseBindPose,
                            mesh.MeshData.BlendJoints);
                    }
                    else
                    {
                        _outlineRenderer.ClearSkinningData();
                        _outlineRenderer.RenderSelectionId(mesh, instanceTransform, view, projection, false);
                        if (!filterByMesh)
                            break;
                    }
                }
            }

            Viewport.EndSelectionPass();

            var outlineColor = new Vector4(1.0f, 0.6f, 0.0f, 1.0f);
            _outlineRenderer.ApplyOutlinePostProcess(
                Viewport.MainFramebuffer,
                Viewport.ColorTexture,
                Viewport.SelectionTexture,
                Viewport.Width,
                Viewport.Height,
                outlineColor,
                1.0f);
        }

        if (_lineBatcher != null)
        {
            var position = instanceTransform.ExtractTranslation();
            float markerSize = (instanceData.Model == null || !ShowModels) ? 50f : 30f;

            _lineBatcher.AddLine(position, position + new Vector3(markerSize, 0, 0), new Vector4(1, 0.3f, 0.3f, 1));
            _lineBatcher.AddLine(position, position + new Vector3(0, markerSize, 0), new Vector4(0.3f, 1, 0.3f, 1));
            _lineBatcher.AddLine(position, position + new Vector3(0, 0, markerSize), new Vector4(0.3f, 0.3f, 1, 1));

            _lineBatcher.Render(projection, view, Matrix4.Identity);
            _lineBatcher.Clear();
        }
    }

    private bool ShouldHighlightPrimitive(MeshRenderer.PrimitiveRange range)
    {
        if (_selectedPartIndex.HasValue && range.PartIndex != _selectedPartIndex.Value)
            return false;

        if (_highlightTarget == SelectionTarget.MeshPart)
            return true;

        if (_selectedGroupIndex.HasValue && range.GroupIndex != _selectedGroupIndex.Value)
            return false;

        if (_highlightTarget == SelectionTarget.LodGroup)
            return true;

        if (_selectedPrimitiveIndex.HasValue && range.PrimitiveIndex != _selectedPrimitiveIndex.Value)
            return false;

        return true;
    }

    #endregion

    #region Objects Mode Viewport Rendering

    private void RenderObjectsViewport(ShaderProgram shader)
    {
        if (_objObject == null || !_showSelectedIn3D) return;
        if (Shared!.MeshRenderer == null || _drawCallCollector == null || Rendering?.TextureManager == null || Camera == null || Viewport == null) return;

        if (_objObject.Skeleton != null)
        {
            if (ObjAnimationState != null && ObjAnimationState.IsPlaying)
            {
                ObjAnimationState.ApplyToSkeleton(_objObject.Skeleton);
            }
            else
            {
                _objObject.Skeleton.UpdateAnimatedPose();
            }
        }

        SyncObjectsTransformFromInstance();
        var transform = Matrix4.CreateScale(_scale) *
                       Matrix4.CreateFromQuaternion(_rotation) *
                       Matrix4.CreateTranslation(_position);

        if (_showObjModel && _objModel != null)
        {
            Shared!.MeshRenderer.BindUBOsToShader(shader);

            var projection = Camera.GetProjectionMatrix(Viewport.Width, Viewport.Height);
            var view = Camera.GetViewMatrix();

            _drawCallCollector.Clear();

            var objLayerVisibility = new LayerVisibilitySettings();
            _drawCallCollector.AddModel(
                Project,
                _objModel,
                _objObject,
                _objSelectedInstance,
                transform,
                Shared!.MeshRenderer,
                Rendering.TextureManager,
                _objAnimationManager,
                objLayerVisibility);

            _drawCallCollector.Execute(Shared!.MeshRenderer, shader, view, projection, objLayerVisibility);
        }

        GL.Disable(EnableCap.Blend);
        GL.DepthMask(true);

        if (_showSkeleton && _objObject.Skeleton != null && _lineBatcher != null)
        {
            RenderSkeleton(transform);
        }

        if (_showObjCollision && _lineBatcher != null)
        {
            RenderObjCollision(transform);
        }

        if (Camera != null && Viewport != null)
        {
            var projection = Camera.GetProjectionMatrix(Viewport.Width, Viewport.Height);
            var view = Camera.GetViewMatrix();
            RenderGizmo(projection, view);
        }
    }

    private void RenderGizmo(Matrix4 projection, Matrix4 view)
    {
        if (_gizmoController == null || Camera == null) return;

        var gizmoPos = GetGizmoWorldPosition();
        if (!gizmoPos.HasValue) return;

        _gizmoController.Render(gizmoPos.Value, Camera.GetPosition(), view, projection);
    }

    #endregion

    #region Skeleton Rendering

    private void RenderSkeleton(Matrix4 objectTransform)
    {
        if (_objObject?.Skeleton == null || _lineBatcher == null || Camera == null || Viewport == null) return;

        _lineBatcher.Clear();

        var skeleton = _objObject.Skeleton;

        for (int i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];

            var worldMatrix = ConvertToOpenTK(skeleton.CurrentWorldMat[i]) * objectTransform;
            var jointPos = worldMatrix.ExtractTranslation();

            var color = _selectedJointIndex == i ?
                new Color4(1.0f, 1.0f, 0.0f, 1.0f) :
                new Color4(0.0f, 1.0f, 0.0f, 1.0f);

            _lineBatcher.AddSphere(jointPos, JOINT_SPHERE_RADIUS, color, 8);

            if (bone.ParentIndex >= 0 && bone.ParentIndex < skeleton.Bones.Count)
            {
                var parentMatrix = ConvertToOpenTK(skeleton.CurrentWorldMat[bone.ParentIndex]) * objectTransform;
                var parentPos = parentMatrix.ExtractTranslation();

                _lineBatcher.AddLine(parentPos, jointPos, new Color4(0.8f, 0.8f, 0.8f, 1.0f));
            }

            if (skeleton.Bones.Count == 1 || _selectedJointIndex == i)
            {
                _lineBatcher.AddAxes(worldMatrix, 1.0f);
            }
        }

        var projection = Camera.GetProjectionMatrix(Viewport.Width, Viewport.Height);
        var view = Camera.GetViewMatrix();
        _lineBatcher.Render(projection, view, Matrix4.Identity);
    }

    #endregion

    #region Collision Rendering (Objects Mode)

    private void RenderObjCollision(Matrix4 objectTransform)
    {
        if (_lineBatcher == null || Camera == null || Viewport == null) return;

        _lineBatcher.Clear();

        foreach (var collision in _objCollisions)
        {
            if (!IsCollisionCategoryVisible(collision)) continue;
            if (collision.Shape is CollisionRibSheet ribSheet)
                RenderRibSheetCollision(ribSheet, objectTransform);
            else if (collision.Shape is CollisionBallHull ballHull)
                RenderBallHullCollision(ballHull, objectTransform, collision.Id);
            else if (collision.Shape is CollisionDbgHdr dbgHdr)
                RenderDbgHdrCollision(dbgHdr, objectTransform);
        }

        var projection = Camera.GetProjectionMatrix(Viewport.Width, Viewport.Height);
        var view = Camera.GetViewMatrix();
        _lineBatcher.Render(projection, view, Matrix4.Identity);
    }

    private void RenderRibSheetCollision(CollisionRibSheet ribSheet, Matrix4 objectTransform)
    {
        if (_lineBatcher == null) return;
        var color = new Color4(0.0f, 1.0f, 1.0f, 1.0f);

        foreach (var tri in ribSheet.Triangles)
        {
            if (tri.Indexes[0] >= ribSheet.Vertices.Length ||
                tri.Indexes[1] >= ribSheet.Vertices.Length ||
                tri.Indexes[2] >= ribSheet.Vertices.Length)
                continue;

            var v0 = ConvertVector3(ribSheet.Vertices[tri.Indexes[0]]);
            var v1 = ConvertVector3(ribSheet.Vertices[tri.Indexes[1]]);
            var v2 = ConvertVector3(ribSheet.Vertices[tri.Indexes[2]]);

            v0 = (new Vector4(v0, 1.0f) * objectTransform).Xyz;
            v1 = (new Vector4(v1, 1.0f) * objectTransform).Xyz;
            v2 = (new Vector4(v2, 1.0f) * objectTransform).Xyz;

            _lineBatcher.AddLine(v0, v1, color);
            _lineBatcher.AddLine(v1, v2, color);
            _lineBatcher.AddLine(v2, v0, color);
        }

        foreach (var quad in ribSheet.Quads)
        {
            if (quad.Indexes[0] >= ribSheet.Vertices.Length ||
                quad.Indexes[1] >= ribSheet.Vertices.Length ||
                quad.Indexes[2] >= ribSheet.Vertices.Length ||
                quad.Indexes[3] >= ribSheet.Vertices.Length)
                continue;

            var v0 = ConvertVector3(ribSheet.Vertices[quad.Indexes[0]]);
            var v1 = ConvertVector3(ribSheet.Vertices[quad.Indexes[1]]);
            var v2 = ConvertVector3(ribSheet.Vertices[quad.Indexes[2]]);
            var v3 = ConvertVector3(ribSheet.Vertices[quad.Indexes[3]]);

            v0 = (new Vector4(v0, 1.0f) * objectTransform).Xyz;
            v1 = (new Vector4(v1, 1.0f) * objectTransform).Xyz;
            v2 = (new Vector4(v2, 1.0f) * objectTransform).Xyz;
            v3 = (new Vector4(v3, 1.0f) * objectTransform).Xyz;

            _lineBatcher.AddLine(v0, v1, color);
            _lineBatcher.AddLine(v1, v2, color);
            _lineBatcher.AddLine(v2, v3, color);
            _lineBatcher.AddLine(v3, v0, color);
        }
    }

    private void RenderBallHullCollision(CollisionBallHull ballHull, Matrix4 objectTransform, Guid collisionId)
    {
        if (_lineBatcher == null) return;
        var normalBallColor = new Color4(1.0f, 0.0f, 1.0f, 1.0f);
        var selectedBallColor = new Color4(1.0f, 1.0f, 0.0f, 1.0f);

        for (int bi = 0; bi < ballHull.Balls.Length; bi++)
        {
            var ball = ballHull.Balls[bi];
            Matrix4 jointTransform = Matrix4.Identity;
            if (_objObject?.Skeleton != null && ball.Joint < _objObject.Skeleton.Bones.Count)
            {
                jointTransform = ConvertToOpenTK(_objObject.Skeleton.CurrentWorldMat[ball.Joint]);
            }

            var position = ConvertVector3(new System.Numerics.Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z));
            var radius = ball.Coord.W;

            position = (new Vector4(position, 1.0f) * jointTransform * objectTransform).Xyz;

            bool isSelected = _objSelectedCollisionId == collisionId &&
                              _objSelectedCollisionType == CollisionElementType.Ball &&
                              _objSelectedCollisionIndex == bi;
            _lineBatcher.AddSphere(position, radius, isSelected ? selectedBallColor : normalBallColor);
        }

        var normalMeshColor = new Color4(1.0f, 1.0f, 0.0f, 1.0f);
        var selectedMeshColor = new Color4(0.0f, 1.0f, 1.0f, 1.0f);

        for (int mi = 0; mi < ballHull.Meshes.Length; mi++)
        {
            var mesh = ballHull.Meshes[mi];
            Matrix4 jointTransform = Matrix4.Identity;
            if (_objObject?.Skeleton != null && mesh.Joint >= 0 && mesh.Joint < _objObject.Skeleton.Bones.Count)
            {
                jointTransform = ConvertToOpenTK(_objObject.Skeleton.CurrentWorldMat[mesh.Joint]);
            }

            bool isSelected = _objSelectedCollisionId == collisionId &&
                              _objSelectedCollisionType == CollisionElementType.Mesh &&
                              _objSelectedCollisionIndex == mi;
            var color = isSelected ? selectedMeshColor : normalMeshColor;

            foreach (var plane in mesh.Planes)
            {
                var normal = new Vector3(plane.X, plane.Y, plane.Z);
                var distance = plane.W;
                var center = normal * distance;
                center = (new Vector4(center, 1.0f) * jointTransform * objectTransform).Xyz;

                var tangent = Vector3.Cross(normal, Vector3.UnitY);
                if (tangent.LengthSquared < 0.001f)
                    tangent = Vector3.Cross(normal, Vector3.UnitX);
                tangent = tangent.Normalized();
                var bitangent = Vector3.Cross(normal, tangent).Normalized();

                const float planeSize = 5.0f;
                var p1 = center + (tangent * planeSize + bitangent * planeSize);
                var p2 = center + (tangent * planeSize - bitangent * planeSize);
                var p3 = center + (-tangent * planeSize - bitangent * planeSize);
                var p4 = center + (-tangent * planeSize + bitangent * planeSize);

                _lineBatcher.AddLine(p1, p2, color);
                _lineBatcher.AddLine(p2, p3, color);
                _lineBatcher.AddLine(p3, p4, color);
                _lineBatcher.AddLine(p4, p1, color);
            }
        }
    }

    private void RenderDbgHdrCollision(CollisionDbgHdr dbgHdr, Matrix4 objectTransform)
    {
        if (_lineBatcher == null) return;
        var color = new Color4(1.0f, 0.5f, 0.0f, 1.0f);

        foreach (var mesh in dbgHdr.Meshes)
        {
            for (int i = 0; i < mesh.Indices.Length; i += 2)
            {
                if (i + 1 >= mesh.Indices.Length) break;

                var idx0 = mesh.Indices[i];
                var idx1 = mesh.Indices[i + 1];

                if (idx0 >= mesh.Vertices.Length || idx1 >= mesh.Vertices.Length)
                    continue;

                var v0 = ConvertVector3(new System.Numerics.Vector3(mesh.Vertices[idx0].X, mesh.Vertices[idx0].Y, mesh.Vertices[idx0].Z));
                var v1 = ConvertVector3(new System.Numerics.Vector3(mesh.Vertices[idx1].X, mesh.Vertices[idx1].Y, mesh.Vertices[idx1].Z));

                v0 = (new Vector4(v0, 1.0f) * objectTransform).Xyz;
                v1 = (new Vector4(v1, 1.0f) * objectTransform).Xyz;

                _lineBatcher.AddLine(v0, v1, color);
            }
        }
    }

    #endregion

    #region Gizmo Interaction

    protected override void HandleViewportInput(int viewportWidth, int viewportHeight)
    {
        if (Camera == null) return;

        var io = ImGui.GetIO();
        var mousePos = ImGui.GetMousePos();
        var imageMin = ImGui.GetItemRectMin();
        int screenX = (int)(mousePos.X - imageMin.X);
        int screenY = (int)(mousePos.Y - imageMin.Y);
        var (rayOrigin, rayDir) = Camera.ScreenToRay(screenX, screenY, viewportWidth, viewportHeight);

        var gizmoPos = GetGizmoWorldPosition();

        if (_gizmoController != null && gizmoPos.HasValue)
        {
            var cameraPos = Camera.GetPosition();

            // If dragging, update drag and apply delta
            if (_gizmoController.IsDragging)
            {
                if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                {
                    var dragResult = _gizmoController.UpdateDrag(rayOrigin, rayDir, cameraPos);
                    if (dragResult.IsActive)
                    {
                        ApplyGizmoDelta(dragResult);
                    }
                }
                else
                {
                    _gizmoController.EndDrag();
                    PushGizmoDragCommand();
                }

                // Allow scroll zoom while dragging
                if (io.MouseWheel != 0)
                {
                    Camera.Zoom(io.MouseWheel);
                }
                return;
            }

            // Check for new drag start on left click
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                bool modShift = ImGui.IsKeyDown(ImGuiKey.LeftShift) || ImGui.IsKeyDown(ImGuiKey.RightShift);
                bool modCtrl = ImGui.IsKeyDown(ImGuiKey.LeftCtrl) || ImGui.IsKeyDown(ImGuiKey.RightCtrl);
                bool modAlt = ImGui.IsKeyDown(ImGuiKey.LeftAlt) || ImGui.IsKeyDown(ImGuiKey.RightAlt);

                if (!modShift && !modCtrl && !modAlt)
                {
                    if (_gizmoController.TryBeginDrag(rayOrigin, rayDir, gizmoPos.Value, cameraPos))
                    {
                        CaptureGizmoDragStartSnapshot();
                        return;
                    }
                }
            }

            // Update hover highlight
            _gizmoController.UpdateHover(rayOrigin, rayDir, gizmoPos.Value, cameraPos);
        }

        // Fall through to default camera + picking input
        base.HandleViewportInput(viewportWidth, viewportHeight);
    }

    private Vector3? GetGizmoWorldPosition()
    {
        if (_gizmoMode == GizmoMode.None) return null;

        if (Mode == ObjectsEditorMode.Objects)
        {
            // Entity gizmo in Objects mode
            if (_objSelectionState.Target == SelectionTarget.Entity && _objSelectionState.SelectedEntity != null && _objSelectedInstance != null)
            {
                var objectTransform = Matrix4.CreateScale(_scale) *
                                     Matrix4.CreateFromQuaternion(_rotation) *
                                     Matrix4.CreateTranslation(_position);
                return ComputeEntityWorldPosition(_objSelectionState.SelectedEntity, objectTransform, _objObject?.Skeleton);
            }

            if (_selectedJointIndex >= 0 && _objObject?.Skeleton != null)
            {
                var skeleton = _objObject.Skeleton;
                if (_selectedJointIndex < skeleton.CurrentWorldMat.Length)
                {
                    var objectTransform = Matrix4.CreateScale(_scale) *
                                         Matrix4.CreateFromQuaternion(_rotation) *
                                         Matrix4.CreateTranslation(_position);
                    var worldMatrix = ConvertToOpenTK(skeleton.CurrentWorldMat[_selectedJointIndex]) * objectTransform;
                    return worldMatrix.ExtractTranslation();
                }
            }

            if (_objSelectedInstance != null)
            {
                if (Config.LevelEditor.GizmoCenterOnBounds)
                {
                    var bounds = CalculateObjModeBounds();
                    if (bounds.HasValue)
                        return bounds.Value.center;
                }
                var transform = ConvertToOpenTK(_objSelectedInstance.Transform);
                return transform.ExtractTranslation();
            }
            return null;
        }

        // Level mode
        var selectedInstance = GetSelectedInstance();
        if (selectedInstance == null) return null;

        // Entity gizmo in Level mode
        if (_selectionState.Target == SelectionTarget.Entity && _selectionState.SelectedEntity != null)
        {
            var instanceTransform = ConvertToOpenTK(selectedInstance.Transform);
            return ComputeEntityWorldPosition(_selectionState.SelectedEntity, instanceTransform, selectedInstance.Prototype.Value?.Skeleton);
        }

        if (_selectedJointIndex >= 0 && selectedInstance.Prototype.Value?.Skeleton != null)
        {
            var skeleton = selectedInstance.Prototype.Value.Skeleton;
            if (_selectedJointIndex < skeleton.CurrentWorldMat.Length)
            {
                var instanceTransform = ConvertToOpenTK(selectedInstance.Transform);
                var worldMatrix = ConvertToOpenTK(skeleton.CurrentWorldMat[_selectedJointIndex]) * instanceTransform;
                return worldMatrix.ExtractTranslation();
            }
        }

        if (Config.LevelEditor.GizmoCenterOnBounds)
        {
            var bounds = CalculateInstanceBounds(selectedInstance);
            if (bounds.HasValue)
                return bounds.Value.center;
        }
        var instTransform = ConvertToOpenTK(selectedInstance.Transform);
        return instTransform.ExtractTranslation();
    }

    private void CaptureGizmoDragStartSnapshot()
    {
        _gizmoDragInstanceSnapshot = null;
        _gizmoDragBoneSnapshot = null;
        _gizmoDragEntitySnapshot = null;
        _gizmoDragEntity = null;

        if (Mode == ObjectsEditorMode.Objects)
        {
            if (_objSelectionState.Target == SelectionTarget.Entity && _objSelectionState.SelectedEntity != null)
            {
                _gizmoDragEntity = _objSelectionState.SelectedEntity;
                _gizmoDragEntitySnapshot = new EntitySnapshot(_gizmoDragEntity);
            }
            else if (_selectedJointIndex >= 0 && _objObject?.Skeleton != null &&
                _selectedJointIndex < _objObject.Skeleton.Bones.Count)
            {
                _gizmoDragBoneSnapshot = new BoneTransformSnapshot(_objObject.Skeleton.Bones[_selectedJointIndex]);
            }
            else if (_objSelectedInstance != null)
            {
                _gizmoDragInstanceSnapshot = new InstanceTransformSnapshot(_objSelectedInstance);
            }
        }
        else
        {
            if (_selectionState.Target == SelectionTarget.Entity && _selectionState.SelectedEntity != null)
            {
                _gizmoDragEntity = _selectionState.SelectedEntity;
                _gizmoDragEntitySnapshot = new EntitySnapshot(_gizmoDragEntity);
            }
            else
            {
                var selectedInstance = GetSelectedInstance();
                if (selectedInstance == null) return;

                if (_selectedJointIndex >= 0 && selectedInstance.Prototype.Value?.Skeleton != null &&
                    _selectedJointIndex < selectedInstance.Prototype.Value.Skeleton.Bones.Count)
                {
                    _gizmoDragBoneSnapshot = new BoneTransformSnapshot(selectedInstance.Prototype.Value.Skeleton.Bones[_selectedJointIndex]);
                }
                else
                {
                    _gizmoDragInstanceSnapshot = new InstanceTransformSnapshot(selectedInstance);
                }
            }
        }
    }

    private void PushGizmoDragCommand()
    {
        if (_gizmoDragEntitySnapshot.HasValue && _gizmoDragEntity != null)
        {
            var entity = _gizmoDragEntity;
            var snap = _gizmoDragEntitySnapshot.Value;
            if (!snap.Equals(new EntitySnapshot(entity)))
            {
                Project.Commands.Push($"Gizmo Edit Entity {entity.Name}", () =>
                {
                    snap.Apply(entity);
                    MarkEntityDirtyFromTab(entity);
                });
            }
            _gizmoDragEntitySnapshot = null;
            _gizmoDragEntity = null;
        }
        else if (_gizmoDragBoneSnapshot.HasValue)
        {
            Bone? bone = null;
            Skeleton? skeleton = null;
            GowGameObjectPrototype? proto = null;

            if (Mode == ObjectsEditorMode.Objects)
            {
                if (_objObject?.Skeleton != null && _selectedJointIndex >= 0 &&
                    _selectedJointIndex < _objObject.Skeleton.Bones.Count)
                {
                    bone = _objObject.Skeleton.Bones[_selectedJointIndex];
                    skeleton = _objObject.Skeleton;
                    proto = _objObject;
                }
            }
            else
            {
                var inst = GetSelectedInstance();
                if (inst?.Prototype.Value?.Skeleton != null && _selectedJointIndex >= 0 &&
                    _selectedJointIndex < inst.Prototype.Value.Skeleton.Bones.Count)
                {
                    bone = inst.Prototype.Value.Skeleton.Bones[_selectedJointIndex];
                    skeleton = inst.Prototype.Value.Skeleton;
                    proto = inst.Prototype.Value;
                }
            }

            if (bone != null && skeleton != null && proto != null)
            {
                var snap = _gizmoDragBoneSnapshot.Value;
                if (!snap.Equals(new BoneTransformSnapshot(bone)))
                    Project.Commands.Push($"Gizmo Edit Joint {bone.Name}", () =>
                    {
                        snap.Apply(bone);
                        skeleton.UpdateAnimatedPose();
                        proto.MarkBonesDirty();
                    });
            }
            _gizmoDragBoneSnapshot = null;
        }
        else if (_gizmoDragInstanceSnapshot.HasValue)
        {
            GowGameObjectInstance? instance = Mode == ObjectsEditorMode.Objects
                ? _objSelectedInstance
                : GetSelectedInstance();

            if (instance != null)
            {
                var snap = _gizmoDragInstanceSnapshot.Value;
                if (!snap.Equals(new InstanceTransformSnapshot(instance)))
                    Project.Commands.Push($"Gizmo Edit {instance.Metadata.Name}", () => snap.Apply(instance));
            }
            _gizmoDragInstanceSnapshot = null;
        }
    }

    private void ApplyGizmoDelta(GizmoDragResult dragResult)
    {
        if (Mode == ObjectsEditorMode.Objects)
        {
            ApplyGizmoDeltaObjects(dragResult);
        }
        else
        {
            ApplyGizmoDeltaLevel(dragResult);
        }
    }

    private void ApplyGizmoDeltaLevel(GizmoDragResult dragResult)
    {
        var selectedInstance = GetSelectedInstance();
        if (selectedInstance == null) return;

        // Entity transform
        if (_selectionState.Target == SelectionTarget.Entity && _selectionState.SelectedEntity != null)
        {
            var instanceTransform = ConvertToOpenTK(selectedInstance.Transform);
            ApplyGizmoDeltaToEntity(_selectionState.SelectedEntity, dragResult, instanceTransform, selectedInstance.Prototype.Value?.Skeleton);
            MarkEntityDirtyFromTab(_selectionState.SelectedEntity);
            return;
        }

        var instData = selectedInstance.InstanceData;

        if (_selectedJointIndex >= 0 && selectedInstance.Prototype.Value?.Skeleton != null)
        {
            ApplyGizmoDeltaToBone(selectedInstance.Prototype.Value.Skeleton, _selectedJointIndex, dragResult, ConvertToOpenTK(selectedInstance.Transform));
            selectedInstance.Prototype.Value.MarkBonesDirty();
            return;
        }

        if (dragResult.Mode == GizmoMode.Translate)
        {
            var delta = dragResult.TranslationDelta;
            instData.LocalPosition = new System.Numerics.Vector4(
                instData.LocalPosition.X + delta.X,
                instData.LocalPosition.Y + delta.Y,
                instData.LocalPosition.Z + delta.Z,
                instData.LocalPosition.W);
            selectedInstance.UpdateTransform();
            selectedInstance.Metadata.IsDirty = true;
        }
        else if (dragResult.Mode == GizmoMode.Rotate)
        {
            var axisDir = dragResult.Axis switch
            {
                GizmoAxis.X => new System.Numerics.Vector4(dragResult.RotationDeltaRadians, 0, 0, 0),
                GizmoAxis.Y => new System.Numerics.Vector4(0, dragResult.RotationDeltaRadians, 0, 0),
                GizmoAxis.Z => new System.Numerics.Vector4(0, 0, dragResult.RotationDeltaRadians, 0),
                _ => System.Numerics.Vector4.Zero
            };
            instData.Rotation = new System.Numerics.Vector4(
                instData.Rotation.X + axisDir.X,
                instData.Rotation.Y + axisDir.Y,
                instData.Rotation.Z + axisDir.Z,
                instData.Rotation.W);
            selectedInstance.UpdateTransform();
            selectedInstance.Metadata.IsDirty = true;
        }
    }

    private void ApplyGizmoDeltaObjects(GizmoDragResult dragResult)
    {
        // Entity transform in Objects mode
        if (_objSelectionState.Target == SelectionTarget.Entity && _objSelectionState.SelectedEntity != null)
        {
            var objectTransform = Matrix4.CreateScale(_scale) *
                                 Matrix4.CreateFromQuaternion(_rotation) *
                                 Matrix4.CreateTranslation(_position);
            ApplyGizmoDeltaToEntity(_objSelectionState.SelectedEntity, dragResult, objectTransform, _objObject?.Skeleton);
            MarkEntityDirtyFromTab(_objSelectionState.SelectedEntity);
            return;
        }

        if (_selectedJointIndex >= 0 && _objObject?.Skeleton != null)
        {
            var objectTransform = Matrix4.CreateScale(_scale) *
                                 Matrix4.CreateFromQuaternion(_rotation) *
                                 Matrix4.CreateTranslation(_position);
            ApplyGizmoDeltaToBone(_objObject.Skeleton, _selectedJointIndex, dragResult, objectTransform);
            _objObject.MarkBonesDirty();
            return;
        }

        if (dragResult.Mode == GizmoMode.Translate)
        {
            _position += dragResult.TranslationDelta;
        }
        else if (dragResult.Mode == GizmoMode.Rotate)
        {
            var axis = dragResult.Axis switch
            {
                GizmoAxis.X => Vector3.UnitX,
                GizmoAxis.Y => Vector3.UnitY,
                GizmoAxis.Z => Vector3.UnitZ,
                _ => Vector3.Zero
            };
            var deltaRot = Quaternion.FromAxisAngle(axis, dragResult.RotationDeltaRadians);
            _rotation = deltaRot * _rotation;
        }

        SyncObjectsTransformToInstance();
        if (_objSelectedInstance != null)
            _objSelectedInstance.Metadata.IsDirty = true;
    }

    private void SyncObjectsTransformFromInstance()
    {
        if (_objSelectedInstance == null) return;
        var instData = _objSelectedInstance.InstanceData;
        _position = new Vector3(instData.LocalPosition.X, instData.LocalPosition.Y, instData.LocalPosition.Z);
        _rotation = EulerToQuaternion(new Vector3(
            instData.Rotation.X * 180f / MathF.PI,
            instData.Rotation.Y * 180f / MathF.PI,
            instData.Rotation.Z * 180f / MathF.PI));
        float scaleVal = instData.Rotation.W;
        if (scaleVal == 0) scaleVal = 1.0f;
        _scale = new Vector3(scaleVal, scaleVal, scaleVal);
    }

    private void SyncObjectsTransformToInstance()
    {
        if (_objSelectedInstance == null) return;
        var instData = _objSelectedInstance.InstanceData;
        instData.LocalPosition = new System.Numerics.Vector4(_position.X, _position.Y, _position.Z, instData.LocalPosition.W);
        var euler = _rotation.ToEulerAngles();
        instData.Rotation = new System.Numerics.Vector4(euler.X, euler.Y, euler.Z, _scale.X);
        _objSelectedInstance.UpdateTransform();
    }

    private static void ApplyGizmoDeltaToBone(Skeleton skeleton, int jointIndex, GizmoDragResult dragResult, Matrix4 instanceTransform)
    {
        if (jointIndex < 0 || jointIndex >= skeleton.Bones.Count) return;
        var bone = skeleton.Bones[jointIndex];

        // Get parent world matrix to convert world-space delta to parent-local space
        Matrix4 parentWorldMat = Matrix4.Identity;
        if (bone.ParentIndex >= 0 && bone.ParentIndex < skeleton.Bones.Count)
        {
            parentWorldMat = ConvertToOpenTK(skeleton.CurrentWorldMat[bone.ParentIndex]) * instanceTransform;
        }
        else
        {
            parentWorldMat = instanceTransform;
        }

        Matrix4 inverseParent;
        try
        {
            Matrix4.Invert(in parentWorldMat, out inverseParent);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (dragResult.Mode == GizmoMode.Translate)
        {
            // Transform world-space delta into parent-local space
            var worldDelta = new Vector4(dragResult.TranslationDelta, 0f);
            var localDelta = (worldDelta * inverseParent).Xyz;
            bone.LocalPosition += new System.Numerics.Vector3(localDelta.X, localDelta.Y, localDelta.Z);
            skeleton.UpdateAnimatedPose();
        }
        else if (dragResult.Mode == GizmoMode.Rotate)
        {
            // Transform world axis to parent-local space
            var worldAxis = dragResult.Axis switch
            {
                GizmoAxis.X => Vector3.UnitX,
                GizmoAxis.Y => Vector3.UnitY,
                GizmoAxis.Z => Vector3.UnitZ,
                _ => Vector3.Zero
            };
            var localAxis = (new Vector4(worldAxis, 0f) * inverseParent).Xyz;
            if (localAxis.LengthSquared > 0.001f)
            {
                localAxis.Normalize();
                var deltaQuat = Quaternion.FromAxisAngle(localAxis, dragResult.RotationDeltaRadians);
                var current = bone.LocalRotation;
                var currentOtk = new Quaternion(current.X, current.Y, current.Z, current.W);
                var newRot = deltaQuat * currentOtk;
                bone.LocalRotation = new System.Numerics.Quaternion(newRot.X, newRot.Y, newRot.Z, newRot.W);
                skeleton.UpdateAnimatedPose();
            }
        }
    }

    private static void ApplyGizmoDeltaToEntity(GowEntityData entity, GizmoDragResult dragResult, Matrix4 instanceTransform, Skeleton? skeleton)
    {
        // Compute the parent transform (bone * instance, or just instance)
        Matrix4 parentWorld = instanceTransform;
        if (skeleton != null && entity.JointID >= 0 && entity.JointID < skeleton.CurrentWorldMat.Length)
        {
            parentWorld = ConvertToOpenTK(skeleton.CurrentWorldMat[entity.JointID]) * instanceTransform;
        }

        Matrix4 inverseParent;
        try
        {
            Matrix4.Invert(in parentWorld, out inverseParent);
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (dragResult.Mode == GizmoMode.Translate)
        {
            var worldDelta = new Vector4(dragResult.TranslationDelta, 0f);
            var localDelta = (worldDelta * inverseParent).Xyz;
            var m = entity.Matrix;
            m.M41 += localDelta.X;
            m.M42 += localDelta.Y;
            m.M43 += localDelta.Z;
            entity.Matrix = m;
        }
        else if (dragResult.Mode == GizmoMode.Rotate)
        {
            var worldAxis = dragResult.Axis switch
            {
                GizmoAxis.X => Vector3.UnitX,
                GizmoAxis.Y => Vector3.UnitY,
                GizmoAxis.Z => Vector3.UnitZ,
                _ => Vector3.Zero
            };
            var localAxis = (new Vector4(worldAxis, 0f) * inverseParent).Xyz;
            if (localAxis.LengthSquared > 0.001f)
            {
                localAxis.Normalize();
                var deltaQuat = System.Numerics.Quaternion.CreateFromAxisAngle(
                    new System.Numerics.Vector3(localAxis.X, localAxis.Y, localAxis.Z),
                    dragResult.RotationDeltaRadians);
                var rotMat = System.Numerics.Matrix4x4.CreateFromQuaternion(deltaQuat);
                // Rotate entity matrix: preserve translation, rotate the rest
                var m = entity.Matrix;
                var pos = new System.Numerics.Vector3(m.M41, m.M42, m.M43);
                m.M41 = 0; m.M42 = 0; m.M43 = 0;
                m = m * rotMat;
                m.M41 = pos.X; m.M42 = pos.Y; m.M43 = pos.Z;
                entity.Matrix = m;
            }
        }
    }

    #endregion

    #region Selection & Picking

    protected override void HandlePick(int screenX, int screenY, int viewportWidth, int viewportHeight)
    {
        if (Mode == ObjectsEditorMode.Level)
        {
            HandleLevelPick(screenX, screenY, viewportWidth, viewportHeight);
        }
        else
        {
            // Objects mode uses Scene-based picking from base class
            base.HandlePick(screenX, screenY, viewportWidth, viewportHeight);
        }
    }

    private void HandleLevelPick(int screenX, int screenY, int viewportWidth, int viewportHeight)
    {
        if (Camera == null) return;

        var (rayOrigin, rayDir) = Camera.ScreenToRay(screenX, screenY, viewportWidth, viewportHeight);

        // Store for debug visualization
        _lastPickerRayOrigin = rayOrigin;
        _lastPickerRayDirection = rayDir;

        // Clear debug bounds for this pick
        _debugBounds.Clear();

        // Find closest hit instance by ray-AABB intersection
        float bestDistance = float.MaxValue;
        InstanceData? bestInstance = null;
        Guid? bestContextId = null;
        GowEntityData? bestEntity = null;
        int bestEntityIndex = -1;

        // Collision picking state
        GowCollision? bestCollision = null;
        int bestCollisionElementIndex = -1;
        CollisionElementType bestCollisionElementType = CollisionElementType.None;
        InstanceData? bestCollisionInstance = null;
        Guid? bestCollisionContextId = null;

        foreach (var contextData in _contexts)
        {
            if (_hiddenContexts.Contains(contextData.Context.Id)) continue;
            if (_focusedContextId.HasValue && contextData.Context.Id != _focusedContextId.Value) continue;

            foreach (var instanceData in contextData.Instances)
            {
                if (_hiddenInstances.Contains(instanceData.GameObject.Id)) continue;
                if (_focusedInstanceId.HasValue && instanceData.GameObject.Id != _focusedInstanceId.Value) continue;

                // Skip sky objects when sky rendering is enabled (they're in a different layer)
                if (LayerVisibility.UseSkyRendering && instanceData.GameObject.IsSky()) continue;

                // Skip reflection content (IsMirrorOnly models) when reflections are enabled
                // These models only render in mirror view (view 1), so shouldn't be selectable in main view
                if (LayerVisibility.UseReflections && instanceData.Model?.IsReflectionContent() == true) continue;

                var transform = ConvertToOpenTK(instanceData.GameObject.Transform);
                bool hasModel = instanceData.Model != null;

                // Model picking
                if (hasModel && ShowModels)
                {
                    var skeleton = instanceData.Object?.Skeleton;
                    var modelBounds = BoundsCalculator.CalculateModelBounds(
                        instanceData.Model!,
                        transform,
                        skeleton);

                    if (modelBounds.IsValid)
                    {
                        float? aabbDistance = MeshPicker.RayAABBIntersection(rayOrigin, rayDir, modelBounds.Min, modelBounds.Max);

                        if (Config.LevelEditor.ShowDebugBounds)
                            _debugBounds.Add((modelBounds.Min, modelBounds.Max, aabbDistance.HasValue));

                        if (aabbDistance.HasValue)
                        {
                            var triHit = MeshPicker.RayModelTriangleIntersection(rayOrigin, rayDir, instanceData.Model!, transform, skeleton);
                            if (triHit.HasValue && triHit.Value.Distance < bestDistance)
                            {
                                bestDistance = triHit.Value.Distance;
                                bestInstance = instanceData;
                                bestContextId = contextData.Context.Id;
                                bestEntity = null;
                                bestEntityIndex = -1;
                                _selectedTriangle = triHit;
                            }
                        }
                    }
                }

                // Entity icon picking
                if (ShowEntities)
                {
                    var entities = CollectEntities(instanceData.Object, instanceData.GameObject);
                    var skeleton = instanceData.Object?.Skeleton;
                    float iconSize = 30f;
                    float lineThreshold = 8f;

                    for (int ei = 0; ei < entities.Count; ei++)
                    {
                        var entityPos = ComputeEntityWorldPosition(entities[ei], transform, skeleton);
                        float radius = iconSize * 0.5f;
                        var boundsMin = entityPos - new Vector3(radius);
                        var boundsMax = entityPos + new Vector3(radius);

                        float? aabbDist = MeshPicker.RayAABBIntersection(rayOrigin, rayDir, boundsMin, boundsMax);
                        if (aabbDist.HasValue)
                        {
                            float? lineDist = RayEntityIconIntersection(rayOrigin, rayDir, entityPos, iconSize, lineThreshold);
                            if (lineDist.HasValue && lineDist.Value < bestDistance)
                            {
                                bestDistance = lineDist.Value;
                                bestInstance = instanceData;
                                bestContextId = contextData.Context.Id;
                                bestEntity = entities[ei];
                                bestEntityIndex = ei;
                            }
                        }
                    }

                    // Fallback: non-model instances without entities show at instance position
                    if (entities.Count == 0 && !hasModel)
                    {
                        var pos = transform.ExtractTranslation();
                        float radius = iconSize * 0.5f;
                        var boundsMin = pos - new Vector3(radius);
                        var boundsMax = pos + new Vector3(radius);

                        float? aabbDist = MeshPicker.RayAABBIntersection(rayOrigin, rayDir, boundsMin, boundsMax);
                        if (aabbDist.HasValue)
                        {
                            float? lineDist = RayEntityIconIntersection(rayOrigin, rayDir, pos, iconSize, lineThreshold);
                            if (lineDist.HasValue && lineDist.Value < bestDistance)
                            {
                                bestDistance = lineDist.Value;
                                bestInstance = instanceData;
                                bestContextId = contextData.Context.Id;
                                bestEntity = null;
                                bestEntityIndex = -1;
                            }
                        }
                    }
                }

                // BallHull collision picking (per-instance)
                if (ShowCollision && instanceData.Collisions.Count > 0)
                {
                    foreach (var collision in instanceData.Collisions)
                    {
                        if (!IsCollisionCategoryVisible(collision)) continue;

                        if (collision.Shape is CollisionBallHull ballHull)
                        {
                            var colHit = MeshPicker.RayBallHullIntersection(
                                rayOrigin, rayDir, ballHull, transform,
                                instanceData.Object?.Skeleton);

                            if (colHit.HasValue && colHit.Value.Distance < bestDistance)
                            {
                                bestDistance = colHit.Value.Distance;
                                bestInstance = null;
                                bestContextId = null;
                                bestEntity = null;
                                bestEntityIndex = -1;
                                bestCollision = collision;
                                bestCollisionElementIndex = colHit.Value.ElementIndex;
                                bestCollisionElementType = colHit.Value.IsBall ? CollisionElementType.Ball : CollisionElementType.Mesh;
                                bestCollisionInstance = instanceData;
                                bestCollisionContextId = contextData.Context.Id;
                            }
                        }
                    }
                }
            }
        }

        // Level RibSheet collision picking (not attached to instances)
        if (ShowCollision)
        {
            foreach (var levelCol in _levelCollisions)
            {
                if (!IsCollisionCategoryVisible(levelCol)) continue;

                if (levelCol.Shape is CollisionRibSheet ribSheet)
                {
                    var ribHit = MeshPicker.RayRibSheetIntersection(rayOrigin, rayDir, ribSheet, Matrix4.Identity);
                    if (ribHit.HasValue && ribHit.Value.Distance < bestDistance)
                    {
                        bestDistance = ribHit.Value.Distance;
                        bestInstance = null;
                        bestContextId = null;
                        bestEntity = null;
                        bestEntityIndex = -1;
                        bestCollision = levelCol;
                        bestCollisionElementIndex = ribHit.Value.ElementIndex;
                        bestCollisionElementType = ribHit.Value.IsQuad ? CollisionElementType.Quad : CollisionElementType.Triangle;
                        bestCollisionInstance = null;
                        bestCollisionContextId = null;
                    }
                }
            }
        }

        if (bestCollision != null)
        {
            // Collision element was picked
            _selectedCollisionId = bestCollision.Id;
            _selectedCollisionIndex = bestCollisionElementIndex;
            _selectedCollisionType = bestCollisionElementType;

            if (bestCollisionInstance != null)
            {
                // BallHull collision attached to an instance
                _selectedInstanceId = bestCollisionInstance.GameObject.Id;
                _selectedContextId = bestCollisionContextId;
                _selectedObjectId = bestCollisionInstance.Object?.Id;
                _sceneTreeRenderer?.SelectInstance(_selectedInstanceId.Value, _selectedContextId, _selectedObjectId);
                SelectionManager.Select(_selectedInstanceId.Value, false);

                if (_inspectorPanel != null)
                {
                    _selectionState.SelectInstance(bestCollisionInstance.GameObject, bestCollisionContextId);
                    _selectionState.SelectCollisionElement(bestCollision.Id, bestCollisionElementType, bestCollisionElementIndex);
                    _inspectorPanel.SetSelection(_selectionState);
                    _highlightTarget = bestCollisionElementType == CollisionElementType.Ball
                        ? SelectionTarget.CollisionBall
                        : SelectionTarget.CollisionMesh;
                }
            }
            else
            {
                // Level RibSheet collision (no instance)
                _selectedInstanceId = null;
                _selectedContextId = null;
                _selectedObjectId = null;
            }
        }
        else if (bestInstance != null && bestContextId.HasValue)
        {
            _selectedCollisionId = null;
            _selectedCollisionIndex = null;
            _selectedCollisionType = CollisionElementType.None;

            _selectedInstanceId = bestInstance.GameObject.Id;
            _selectedContextId = bestContextId;
            _selectedObjectId = bestInstance.Object?.Id;

            // Sync selection to scene tree
            _sceneTreeRenderer?.SelectInstance(_selectedInstanceId.Value, _selectedContextId, _selectedObjectId);
            SelectionManager.Select(_selectedInstanceId.Value, false);

            // If an entity was picked, select it in the inspector
            if (bestEntity != null && bestEntityIndex >= 0 && _inspectorPanel != null)
            {
                _selectionState.SelectInstance(bestInstance.GameObject, bestContextId);
                _selectionState.SelectEntity(bestEntityIndex, bestEntity);
                _inspectorPanel.SetSelection(_selectionState);
                _highlightTarget = SelectionTarget.Entity;
            }
        }
        else
        {
            ClearSelection();
        }
    }

    // Ray-entity icon intersection (picks based on lines, not filled area)
    private static float? RayEntityIconIntersection(Vector3 rayOrigin, Vector3 rayDir, Vector3 iconPos, float iconSize, float threshold)
    {
        float? closestHit = null;
        float s = iconSize * 0.5f;

        // Generate common icon lines (cross pattern that all icons roughly follow)
        var lines = new List<(Vector3 start, Vector3 end)>
        {
            // Vertical line
            (iconPos + new Vector3(0, -s, 0), iconPos + new Vector3(0, s, 0)),
            // Horizontal X line
            (iconPos + new Vector3(-s, 0, 0), iconPos + new Vector3(s, 0, 0)),
            // Horizontal Z line
            (iconPos + new Vector3(0, 0, -s), iconPos + new Vector3(0, 0, s)),
            // Diagonal lines for better coverage
            (iconPos + new Vector3(-s * 0.7f, -s * 0.7f, 0), iconPos + new Vector3(s * 0.7f, s * 0.7f, 0)),
            (iconPos + new Vector3(-s * 0.7f, s * 0.7f, 0), iconPos + new Vector3(s * 0.7f, -s * 0.7f, 0)),
        };

        foreach (var (lineStart, lineEnd) in lines)
        {
            float? distance = MeshPicker.RayLineIntersection(rayOrigin, rayDir, lineStart, lineEnd, threshold);
            if (distance.HasValue)
            {
                if (!closestHit.HasValue || distance.Value < closestHit.Value)
                {
                    closestHit = distance.Value;
                }
            }
        }

        return closestHit;
    }

    private static List<GowEntityData> CollectEntities(GowGameObjectPrototype? proto, GowGameObjectInstance? inst)
    {
        var entities = new List<GowEntityData>();
        if (proto != null && proto.EntityResources.Any(r => r != null))
        {
            foreach (var entityRes in proto.EntityResources)
                if (entityRes != null) entities.AddRange(entityRes.Entities);
        }
        else if (inst != null)
        {
            foreach (var entityRes in inst.EntityResources)
                if (entityRes != null) entities.AddRange(entityRes.Entities);
        }
        return entities;
    }

    private void MarkEntityDirtyFromTab(GowEntityData entity)
    {
        var instance = GetSelectedInstance();
        var proto = instance?.Prototype.Value ?? _objObject;
        if (proto != null)
        {
            foreach (var entityRes in proto.EntityResources)
                if (entityRes != null && entityRes.Entities.Contains(entity))
                { entityRes.Metadata.IsDirty = true; return; }
        }
        if (instance != null)
        {
            foreach (var entityRes in instance.EntityResources)
                if (entityRes != null && entityRes.Entities.Contains(entity))
                { entityRes.Metadata.IsDirty = true; return; }
        }
    }

    private static Vector3 ComputeEntityWorldPosition(GowEntityData entity, Matrix4 instanceTransform, Skeleton? skeleton)
    {
        var entityLocal = ConvertToOpenTK(entity.Matrix);
        if (skeleton != null && entity.JointID >= 0 && entity.JointID < skeleton.CurrentWorldMat.Length)
        {
            var boneWorld = ConvertToOpenTK(skeleton.CurrentWorldMat[entity.JointID]);
            return (entityLocal * boneWorld * instanceTransform).ExtractTranslation();
        }
        return (entityLocal * instanceTransform).ExtractTranslation();
    }

    private void SelectObjectsInstance(GowGameObjectInstance instance)
    {
        _objSelectedInstance = instance;
        _showSelectedIn3D = true;

        _objObject = null;
        _objModel = null;
        if (instance.Prototype.Value != null)
        {
            _objObject = instance.Prototype.Value;
        }

        if (_objObject?.Model.Value != null)
        {
            _objModel = _objObject.Model.Value;
        }

        // Bind UBOs to shared shader for Objects mode skinning
        if (_objObject?.Skeleton != null && Shared!.MeshRenderer != null && Rendering?.Shader != null)
        {
            Shared!.MeshRenderer.BindUBOsToShader(Rendering.Shader);
        }

        _objCollisions.Clear();
        if (_objObject != null)
        {
            foreach (var collisionRef in _objObject.Collisions)
            {
                var collision = collisionRef;
                if (collision != null)
                {
                    _objCollisions.Add(collision);
                }
            }
        }

        if (_objSelectedInstance != null)
        {
            var instData = _objSelectedInstance.InstanceData;
            _position = new Vector3(instData.LocalPosition.X, instData.LocalPosition.Y, instData.LocalPosition.Z);
            _rotation = EulerToQuaternion(new Vector3(
                instData.Rotation.X * 180f / MathF.PI,
                instData.Rotation.Y * 180f / MathF.PI,
                instData.Rotation.Z * 180f / MathF.PI));
            float scaleVal = instData.Rotation.W;
            if (scaleVal == 0) scaleVal = 1.0f;
            _scale = new Vector3(scaleVal, scaleVal, scaleVal);
        }

        _selectedJointIndex = -1;
        _objSelectedMeshId = null;
        _objSelectedPartIndex = null;
        _objSelectedCollisionId = null;
        _objSelectedCollisionIndex = null;

        InitializeObjAnimationManager();
    }

    private void InitializeObjAnimationManager()
    {
        _objAnimationManager?.Clear();
        _objAnimationManager = null;
        ObjAnimationState = null;

        if (_objObject == null || _objSelectedInstance == null) return;

        _objAnimationManager = new AnimationManager();

        var instances = new List<(Guid instanceId, GowGameObjectPrototype? obj, GowModel? model)>
        {
            (_objSelectedInstance.Id, _objObject, _objModel)
        };

        _objAnimationManager.InitializeForInstances(instances, Project, autoPlay: true);

        ObjAnimationState = _objAnimationManager.GetState(_objSelectedInstance.Id);
    }

    public GowGameObjectInstance? GetSelectedInstance()
    {
        if (Mode == ObjectsEditorMode.Objects)
        {
            return _objSelectedInstance;
        }

        if (!_selectedInstanceId.HasValue) return null;

        foreach (var contextData in _contexts)
        {
            var instance = contextData.Instances.FirstOrDefault(i => i.GameObject.Id == _selectedInstanceId.Value);
            if (instance != null)
                return instance.GameObject;
        }
        return null;
    }

    public void SelectInstance(GowGameObjectInstance gameObject, bool addToSelection = false)
    {
        _selectedInstanceId = gameObject.Id;
        _selectedObjectId = null;

        SelectionManager.Select(gameObject.Id, addToSelection);

        foreach (var contextData in _contexts)
        {
            if (contextData.Instances.Any(i => i.GameObject.Id == gameObject.Id))
            {
                _selectedContextId = contextData.Context.Id;
                _sceneTreeRenderer?.SelectInstance(gameObject.Id, _selectedContextId, _selectedObjectId);
                break;
            }
        }
    }

    public void ClearSelection()
    {
        _selectedContextId = null;
        _selectedInstanceId = null;
        _selectedObjectId = null;
        _selectedMeshId = null;
        _selectedPartIndex = null;
        _selectedNode = null;
        _selectedTriangle = null;
        _sceneTreeRenderer?.ClearSelection();
        SelectionManager.Clear();
    }

    public void ClearMeshPartSelection()
    {
        _selectedMeshId = null;
        _selectedPartIndex = null;
        _selectedGroupIndex = null;
        _selectedPrimitiveIndex = null;
        _selectedCollisionId = null;
        _selectedCollisionIndex = null;
        _highlightTarget = SelectionTarget.Instance;
    }

    private void NavigateToEntity(ushort entityUid)
    {
        foreach (var contextData in _contexts)
        {
            foreach (var instData in contextData.Instances)
            {
                var inst = instData.GameObject;
                var allEntities = new List<GowEntityData>();
                var proto = inst.Prototype.Value;
                if (proto != null)
                    foreach (var entityRes in proto.EntityResources)
                        if (entityRes != null) allEntities.AddRange(entityRes.Entities);

                for (int i = 0; i < allEntities.Count; i++)
                {
                    if (allEntities[i].UniqueId == entityUid)
                    {
                        SelectInstance(inst);
                        _selectionState.SelectInstance(inst, contextData.Context.Id);
                        _selectionState.SelectEntity(i, allEntities[i]);
                        _inspectorPanel?.SetSelection(_selectionState);
                        return;
                    }
                }
            }
        }
    }

    #endregion

    #region Animation

    public override void OnUpdate(float deltaTime)
    {
        base.OnUpdate(deltaTime);

        if (Mode == ObjectsEditorMode.Objects && _objAnimationManager != null)
        {
            _objAnimationManager.Update(deltaTime);
            if (_objSelectedInstance != null)
            {
                ObjAnimationState = _objAnimationManager.GetState(_objSelectedInstance.Id);
            }
        }
    }

    #endregion

    #region Focus Camera

    private new void FocusOnSelection()
    {
        if (Camera == null) return;

        if (Mode == ObjectsEditorMode.Objects)
        {
            // Focus on selected entity in Objects mode
            if (_objSelectionState.Target == SelectionTarget.Entity && _objSelectionState.SelectedEntity != null && _objSelectedInstance != null)
            {
                var objectTransform = Matrix4.CreateScale(_scale) *
                                     Matrix4.CreateFromQuaternion(_rotation) *
                                     Matrix4.CreateTranslation(_position);
                var entityPos = ComputeEntityWorldPosition(_objSelectionState.SelectedEntity, objectTransform, _objObject?.Skeleton);
                FocusCameraOnBounds(entityPos, 50f);
                return;
            }

            var bounds = CalculateObjModeBounds();
            if (bounds.HasValue)
            {
                FocusCameraOnBounds(bounds.Value.center, bounds.Value.radius);
            }
            return;
        }

        var selectedInstance = GetSelectedInstance();

        // Focus on selected entity in Level mode
        if (_selectionState.Target == SelectionTarget.Entity && _selectionState.SelectedEntity != null && selectedInstance != null)
        {
            var instanceTransform = ConvertToOpenTK(selectedInstance.Transform);
            var entityPos = ComputeEntityWorldPosition(_selectionState.SelectedEntity, instanceTransform, selectedInstance.Prototype.Value?.Skeleton);
            FocusCameraOnBounds(entityPos, 50f);
            return;
        }

        if (selectedInstance != null)
        {
            var bounds = CalculateInstanceBounds(selectedInstance);
            if (bounds.HasValue)
            {
                FocusCameraOnBounds(bounds.Value.center, bounds.Value.radius);
            }
        }
        else
        {
            var allBounds = CalculateAllVisibleBounds();
            if (allBounds.HasValue)
            {
                FocusCameraOnBounds(allBounds.Value.center, allBounds.Value.radius);
            }
        }
    }

    private (Vector3 center, float radius)? CalculateObjModeBounds()
    {
        if (_objSelectedInstance == null) return null;

        var spheres = new List<(Vector3 center, float radius)>();
        var skeleton = _enableSkinning ? _objObject?.Skeleton : null;

        if (_objModel != null && _showObjModel)
        {
            var modelBounds = BoundsCalculator.CalculateModelBounds(_objModel, Matrix4.Identity, skeleton);
            if (modelBounds.IsValid)
            {
                var center = modelBounds.Center;
                float radius = modelBounds.Size.Length * 0.5f;
                spheres.Add((center, radius));
            }
        }

        if (_showObjCollision && _objCollisions.Count > 0)
        {
            foreach (var collision in _objCollisions)
            {
                if (!IsCollisionCategoryVisible(collision)) continue;
                AddCollisionBounds(collision, Matrix4.Identity, spheres);
            }
        }

        if (spheres.Count == 0)
        {
            return (Vector3.Zero, 100f);
        }

        return MergeSpheres(spheres);
    }

    private (Vector3 center, float radius)? CalculateInstanceBounds(GowGameObjectInstance instance)
    {
        InstanceData? instanceData = null;
        foreach (var contextData in _contexts)
        {
            instanceData = contextData.Instances.FirstOrDefault(i => i.GameObject.Id == instance.Id);
            if (instanceData != null) break;
        }
        if (instanceData == null) return null;

        var transform = ConvertToOpenTK(instance.Transform);
        var spheres = new List<(Vector3 center, float radius)>();

        if (instanceData.Model != null && ShowModels)
        {
            var skeleton = instanceData.Object?.Skeleton;
            var modelBounds = BoundsCalculator.CalculateModelBounds(instanceData.Model, transform, skeleton);
            if (modelBounds.IsValid)
            {
                var center = modelBounds.Center;
                float radius = modelBounds.Size.Length * 0.5f;
                spheres.Add((center, radius));
            }
        }

        if (ShowCollision && instanceData.Collisions.Count > 0)
        {
            foreach (var collision in instanceData.Collisions)
            {
                if (!IsCollisionCategoryVisible(collision)) continue;
                AddCollisionBounds(collision, transform, spheres);
            }
        }

        if (spheres.Count == 0)
        {
            var pos = transform.ExtractTranslation();
            return (pos, 100f);
        }

        return MergeSpheres(spheres);
    }

    private (Vector3 center, float radius)? CalculateAllVisibleBounds()
    {
        var spheres = new List<(Vector3 center, float radius)>();
        var seenInstances = new HashSet<Guid>();

        foreach (var contextData in _contexts)
        {
            if (_hiddenContexts.Contains(contextData.Context.Id)) continue;
            if (_focusedContextId.HasValue && contextData.Context.Id != _focusedContextId.Value) continue;

            foreach (var instanceData in contextData.Instances)
            {
                if (!seenInstances.Add(instanceData.GameObject.Id)) continue;
                if (_hiddenInstances.Contains(instanceData.GameObject.Id)) continue;
                if (_focusedInstanceId.HasValue && instanceData.GameObject.Id != _focusedInstanceId.Value) continue;

                if (LayerVisibility.UseSkyRendering && instanceData.GameObject.IsSky()) continue;
                if (LayerVisibility.UseReflections && instanceData.Model?.IsReflectionContent() == true) continue;

                if (instanceData.Model == null || !ShowModels) continue;

                var transform = ConvertToOpenTK(instanceData.GameObject.Transform);
                var skeleton = instanceData.Object?.Skeleton;

                var modelBounds = BoundsCalculator.CalculateModelBounds(instanceData.Model, transform, skeleton);
                if (modelBounds.IsValid)
                {
                    var center = modelBounds.Center;
                    float radius = modelBounds.Size.Length * 0.5f;
                    spheres.Add((center, radius));
                }
            }
        }

        if (spheres.Count == 0) return null;

        return MergeSpheres(spheres);
    }

    private static (Vector3 center, float radius) MergeSpheres(List<(Vector3 center, float radius)> spheres)
    {
        if (spheres.Count == 0) return (Vector3.Zero, 100f);
        if (spheres.Count == 1) return spheres[0];

        var result = spheres[0];

        foreach (var (center, radius) in spheres.Skip(1))
        {
            var d = center - result.center;
            float dist = d.Length;

            if (dist + radius > result.radius)
            {
                if (dist + result.radius <= radius)
                {
                    result = (center, radius);
                }
                else if (dist > 0.0001f)
                {
                    float newRadius = (dist + result.radius + radius) * 0.5f;
                    float k = (newRadius - result.radius) / dist;
                    result = (result.center + d * k, newRadius);
                }
            }
        }

        result.radius *= 1.1f;
        return result;
    }

    private bool IsCollisionCategoryVisible(GowCollision collision)
    {
        if (collision.Shape is CollisionBallHull ballHull)
        {
            return ballHull.Type switch
            {
                BallHullType.Object => Config.LevelEditor.ShowCollisionObject,
                BallHullType.Camera => Config.LevelEditor.ShowCollisionCamera,
                BallHullType.Sensor => Config.LevelEditor.ShowCollisionSensor,
                BallHullType.SoundEmitter => Config.LevelEditor.ShowCollisionSoundEmitter,
                _ => true
            };
        }
        if (collision.Shape is CollisionRibSheet) return Config.LevelEditor.ShowCollisionRibSheet;
        if (collision.Shape is CollisionDbgHdr) return Config.LevelEditor.ShowCollisionDbgHdr;
        return true;
    }

    private static void AddCollisionBounds(GowCollision collision, Matrix4 transform, List<(Vector3 center, float radius)> spheres)
    {
        if (collision.Shape is CollisionBallHull ballHull)
        {
            var localCenter = new Vector3(ballHull.BSphere.X, ballHull.BSphere.Y, ballHull.BSphere.Z);
            var result = new Vector4(localCenter, 1.0f) * transform;
            spheres.Add((result.Xyz, ballHull.BSphere.W));
        }
        else if (collision.Shape is CollisionRibSheet ribSheet)
        {
            var min = new Vector3(ribSheet.LevelBBox[0].X, ribSheet.LevelBBox[0].Y, ribSheet.LevelBBox[0].Z);
            var max = new Vector3(ribSheet.LevelBBox[1].X, ribSheet.LevelBBox[1].Y, ribSheet.LevelBBox[1].Z);
            var center = (min + max) * 0.5f;
            var size = max - min;
            spheres.Add((center, size.Length * 0.5f));
        }
        else if (collision.Shape is CollisionDbgHdr dbgHdr)
        {
            foreach (var mesh in dbgHdr.Meshes)
            {
                if (mesh.Vertices.Length == 0) continue;
                var bmin = new Vector3(float.MaxValue);
                var bmax = new Vector3(float.MinValue);
                foreach (var v in mesh.Vertices)
                {
                    bmin = Vector3.ComponentMin(bmin, new Vector3(v.X, v.Y, v.Z));
                    bmax = Vector3.ComponentMax(bmax, new Vector3(v.X, v.Y, v.Z));
                }
                var c = (bmin + bmax) * 0.5f;
                var s = bmax - bmin;
                var tc = (new Vector4(c, 1.0f) * transform).Xyz;
                spheres.Add((tc, s.Length * 0.5f));
            }
        }
    }

    private void FocusCameraOnBounds(Vector3 center, float radius)
    {
        if (Camera == null) return;

        var min = center - new Vector3(radius);
        var max = center + new Vector3(radius);
        Camera.FitToBounds(min, max, fillPercentage: 0.8f, minDistance: radius * 0.5f);
    }

    #endregion

    #region Keyboard Input

    public override void OnKeyboardInput(ImGuiKey key, bool isPressed)
    {
        if (!isPressed) return;

        if (key == ImGuiKey.Escape)
        {
            ClearSelection();
        }
        else if (key == ImGuiKey.F)
        {
            FocusOnSelection();
        }
        else if (key == ImGuiKey.Q)
        {
            GizmoMode = GizmoMode.None;
        }
        else if (key == ImGuiKey.W)
        {
            GizmoMode = GizmoMode.Translate;
        }
        else if (key == ImGuiKey.E)
        {
            GizmoMode = GizmoMode.Rotate;
        }
        else if (key == ImGuiKey.R)
        {
            GizmoMode = GizmoMode.Scale;
        }
    }

    #endregion

    #region Utility

    public static Matrix4 ConvertToOpenTK(System.Numerics.Matrix4x4 m)
    {
        return new Matrix4(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44
        );
    }

    private static Vector3 ConvertVector3(System.Numerics.Vector3 v)
    {
        return new Vector3(v.X, v.Y, v.Z);
    }

    private static Quaternion EulerToQuaternion(Vector3 euler)
    {
        float pitch = euler.X * MathF.PI / 180.0f;
        float yaw = euler.Y * MathF.PI / 180.0f;
        float roll = euler.Z * MathF.PI / 180.0f;

        return Quaternion.FromEulerAngles(pitch, yaw, roll);
    }

    #endregion
}
