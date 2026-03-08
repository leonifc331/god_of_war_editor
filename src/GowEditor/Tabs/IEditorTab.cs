using GowEditor.Core;
using ImGuiNET;

namespace GowEditor.Tabs;

/// WAD-focused editor tab interface. Each tab type manages its entire domain
/// for a WAD with its own isolated systems (scene, camera, viewport, etc).
public interface IEditorTab : IDisposable
{
    /// Display name for the tab
    string TabName { get; }

    /// Icon/prefix for the tab (e.g., "[L]" for Level)
    string TabIcon { get; }

    /// Whether this tab has unsaved changes
    bool IsDirty { get; }

    /// The WAD currently being edited (null if not activated)
    WadFile? CurrentWad { get; }

    /// Invalidate a cached GPU texture so it gets re-uploaded next frame
    void InvalidateTexture(Guid textureId) { }

    /// Called when tab becomes active with a WAD.
    /// Same tab instance can be reused across WADs.
    void OnActivate(WadFile wad);

    /// Called when switching away from this tab or WAD changing.
    /// Should cleanup old WAD state but keep tab instance alive.
    void OnDeactivate();

    /// Render the full tab UI including any viewports.
    /// Uses ImGui.GetContentRegionAvail() for sizing.
    void OnRenderUI();

    /// Update animations and other time-dependent state.
    void OnUpdate(float deltaTime);

    /// Handle keyboard input when tab is active.
    void OnKeyboardInput(ImGuiKey key, bool isPressed);

    /// Check if tab can be closed (prompt for unsaved changes).
    bool CanClose();
}
