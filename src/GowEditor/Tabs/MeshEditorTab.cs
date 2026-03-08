using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Editors;
using GowEditor.Rendering;
using GowEditor.Systems;
using GowEditor.Systems.Scene;
using ImGuiNET;

namespace GowEditor.Tabs;

/// Editor tab for viewing and editing meshes in a WAD.
public class MeshEditorTab : ResourcePreviewTab<GowMesh, MeshSceneObject>
{
    public override string TabName => "Meshes";
    public override string TabIcon => "[m]";
    protected override string ListTitle => "Meshes";
    protected override string ListId => "mesh";

    private bool _showWireframe = false;
    private bool _showNormals = false;

    public MeshEditorTab(Project project, EditorConfig config, SharedRenderResources shared) : base(project, config, shared)
    {
    }

    protected override MeshSceneObject CreateSceneObject(GowMesh mesh) => new(mesh);

    protected override RenderOptions GetRenderOptions()
    {
        return new RenderOptions
        {
            ShowGrid = true,
            ShowWireframe = _showWireframe,
            EnableTextures = false,
            ShowOutlines = true,
            DebugMode = 0
        };
    }

    protected override void RenderToolbarItems()
    {
        ImGui.Checkbox("Wireframe", ref _showWireframe);
        ImGui.SameLine();
        ImGui.Checkbox("Normals", ref _showNormals);
        ImGui.SameLine();

        if (ImGui.Button("Focus") && SelectedItem != null)
        {
            FocusOnSelection();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("RMB: Orbit | MMB: Pan | Wheel: Zoom");
    }

    protected override void RenderInspector(GowMesh mesh)
    {
        var meshData = mesh.MeshData;
        if (meshData == null)
        {
            ImGui.TextDisabled("No mesh data");
            return;
        }

        ResourceInspectorRenderer.RenderMeshFlags(meshData);
        ResourceInspectorRenderer.RenderMeshStats(mesh);

        ImGui.Separator();

        if (ImGui.CollapsingHeader($"Parts ({meshData.Parts.Length})", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ResourceInspectorRenderer.RenderMeshHierarchy(mesh);
        }
    }
}
