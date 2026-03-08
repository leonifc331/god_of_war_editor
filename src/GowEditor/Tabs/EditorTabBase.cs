using GowEditor.Core;
using GowEditor.Rendering;
using GowEditor.Systems;
using ImGuiNET;

namespace GowEditor.Tabs;

/// Base class for WAD-focused editor tabs.
/// Provides common systems (scene, camera, viewport, rendering, picker, animation)
/// that each tab instance owns independently.
public abstract class EditorTabBase : IEditorTab
{
    protected Project Project { get; }
    protected EditorConfig Config { get; }
    public WadFile? CurrentWad { get; private set; }

    public abstract string TabName { get; }
    public abstract string TabIcon { get; }
    public virtual bool IsDirty => false;

    protected EditorScene? Scene { get; private set; }
    protected EditorCamera? Camera { get; private set; }
    protected EditorViewport? Viewport { get; private set; }
    protected RenderingSystem? Rendering { get; private set; }
    protected PickerSystem? Picker { get; private set; }
    protected DrawCallCollector? DrawCalls { get; private set; }

    protected SharedRenderResources? Shared { get; }

    private bool _systemsInitialized;

    protected EditorTabBase(Project project, EditorConfig config, SharedRenderResources? shared = null)
    {
        Project = project;
        Config = config;
        Shared = shared;
    }

    public virtual void OnActivate(WadFile wad)
    {
        CurrentWad = wad;
        InitializeSystems();
        OnWadActivated(wad);
    }

    public virtual void OnDeactivate()
    {
        if (CurrentWad != null)
        {
            OnWadDeactivated(CurrentWad);
        }
        DisposeSystems();
        CurrentWad = null;
    }

    protected virtual void OnWadActivated(WadFile wad)
    {
    }

    protected virtual void OnWadDeactivated(WadFile wad)
    {
    }

    private void InitializeSystems()
    {
        if (_systemsInitialized) return;

        Scene = new EditorScene();
        Camera = new EditorCamera();
        Viewport = new EditorViewport();
        Rendering = new RenderingSystem();
        Picker = new PickerSystem();
        DrawCalls = new DrawCallCollector();

        Rendering.Initialize(Shared);

        _systemsInitialized = true;
    }

    private void DisposeSystems()
    {
        Scene?.Dispose();
        Viewport?.Dispose();
        Rendering?.Dispose();
        DrawCalls?.Dispose();

        Scene = null;
        Camera = null;
        Viewport = null;
        Rendering = null;
        Picker = null;
        DrawCalls = null;

        _systemsInitialized = false;
    }

    public void InvalidateTexture(Guid textureId)
    {
        Rendering?.TextureManager?.InvalidateTexture(textureId);
    }

    public abstract void OnRenderUI();

    public virtual void OnUpdate(float deltaTime)
    {
    }

    public virtual void OnKeyboardInput(ImGuiKey key, bool isPressed)
    {
    }

    public virtual bool CanClose()
    {
        return true;
    }

    protected void RenderViewport(System.Numerics.Vector2 size, Action? renderCustomContent = null)
    {
        if (Viewport == null || Camera == null || Rendering == null || Scene == null || DrawCalls == null)
        {
            ImGui.TextDisabled("Viewport not initialized");
            return;
        }

        int width = (int)size.X;
        int height = (int)size.Y;

        if (width <= 0 || height <= 0) return;

        int textureId = Viewport.BeginRender(width, height);

        var options = GetRenderOptions();
        Rendering.RenderSceneWithDrawCalls(Viewport, Scene, Camera, DrawCalls, options);

        renderCustomContent?.Invoke();

        Viewport.EndRender();

        ImGui.Image((IntPtr)textureId, size, new System.Numerics.Vector2(0, 1), new System.Numerics.Vector2(1, 0));

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) || ImGui.IsItemActive())
        {
            HandleViewportInput(width, height);
        }
    }

    /// Renders viewport with a toolbar above it. Override RenderToolbarItems() for tab-specific controls.
    protected void RenderViewportWithToolbar(float totalHeight)
    {
        float toolbarHeight = 28;

        ImGui.BeginChild("ViewportToolbar", new System.Numerics.Vector2(0, toolbarHeight),
            ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar);

        RenderToolbarItems();

        ImGui.EndChild();

        var viewportSize = new System.Numerics.Vector2(ImGui.GetContentRegionAvail().X, totalHeight - toolbarHeight);
        RenderViewport(viewportSize, GetAdditionalRenderCallback());
    }

    /// Override to provide a custom render callback invoked after scene rendering inside the viewport.
    protected virtual Action? GetAdditionalRenderCallback() => null;

    /// Override to add tab-specific toolbar controls (checkboxes, buttons).
    protected virtual void RenderToolbarItems()
    {
        if (ImGui.Button("Focus"))
        {
            FocusOnSelection();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("RMB: Orbit | MMB: Pan | Wheel: Zoom");
    }

    protected virtual RenderOptions GetRenderOptions()
    {
        return new RenderOptions
        {
            ShowGrid = true,
            ShowWireframe = false,
            EnableTextures = true,
            ShowOutlines = true,
            DebugMode = 0
        };
    }

    protected virtual void HandleViewportInput(int viewportWidth, int viewportHeight)
    {
        if (Camera == null) return;

        var io = ImGui.GetIO();

        Camera.HandleInput(io, true);

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            bool modShift = ImGui.IsKeyDown(ImGuiKey.LeftShift) || ImGui.IsKeyDown(ImGuiKey.RightShift);
            bool modCtrl = ImGui.IsKeyDown(ImGuiKey.LeftCtrl) || ImGui.IsKeyDown(ImGuiKey.RightCtrl);
            bool modAlt = ImGui.IsKeyDown(ImGuiKey.LeftAlt) || ImGui.IsKeyDown(ImGuiKey.RightAlt);

            if (!modShift && !modCtrl && !modAlt)
            {
                var mousePos = ImGui.GetMousePos();
                var imageMin = ImGui.GetItemRectMin();
                int clickX = (int)(mousePos.X - imageMin.X);
                int clickY = (int)(mousePos.Y - imageMin.Y);

                HandlePick(clickX, clickY, viewportWidth, viewportHeight);
            }
        }
    }

    protected virtual void HandlePick(int screenX, int screenY, int viewportWidth, int viewportHeight)
    {
        if (Picker == null || Scene == null || Camera == null) return;

        var result = Picker.Pick(Scene, Camera, screenX, screenY, viewportWidth, viewportHeight);
        if (result.HasHit)
        {
            OnObjectPicked(result);
        }
        else
        {
            OnPickMissed();
        }
    }

    protected virtual void OnObjectPicked(PickResult result)
    {
        if (result.Object != null)
        {
            Scene?.Select(result.Object);
        }
    }

    protected virtual void OnPickMissed()
    {
        Scene?.ClearSelection();
    }

    protected void FocusOnSelection()
    {
        if (Camera == null || Scene == null) return;

        var bounds = Scene.GetSelectedBounds();
        if (bounds.HasValue)
        {
            Camera.FitToBounds(bounds.Value.Min, bounds.Value.Max, fillPercentage: 0.8f, minDistance: 50f);
        }
    }

    protected void FocusOnAll()
    {
        if (Camera == null || Scene == null) return;

        var bounds = Scene.GetVisibleBounds();
        if (bounds.HasValue)
        {
            Camera.FitToBounds(bounds.Value.Min, bounds.Value.Max, fillPercentage: 0.8f, minDistance: 50f);
        }
    }

    public void Dispose()
    {
        OnDeactivate();
        GC.SuppressFinalize(this);
    }
}
