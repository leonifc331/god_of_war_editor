using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Editors;
using GowEditor.Rendering;
using GowEditor.Systems;
using GowEditor.Systems.Scene;
using GowEditor.UI;
using ImGuiNET;

namespace GowEditor.Tabs;

/// Editor tab for viewing and editing models in a WAD.
/// Displays a list of models with a 3D preview viewport.
public class ModelEditorTab : ResourcePreviewTab<GowModel, ModelSceneObject>
{
    public override string TabName => "Models";
    public override string TabIcon => "[D]";
    protected override string ListTitle => "Models";
    protected override string ListId => "model";

    private GowMaterial? _selectedMaterial;
    private bool _showWireframe = false;
    private bool _enableTextures = true;

    public ModelEditorTab(Project project, EditorConfig config, SharedRenderResources shared) : base(project, config, shared)
    {
    }

    protected override void OnItemDeselected()
    {
        _selectedMaterial = null;
    }

    protected override ModelSceneObject CreateSceneObject(GowModel model) => new(model);

    protected override Func<GowModel, string>? GetItemTooltipFunc() =>
        m => $"Meshes: {m.Meshes.Count}, Materials: {m.Materials.Count}";

    protected override RenderOptions GetRenderOptions()
    {
        return new RenderOptions
        {
            ShowGrid = true,
            ShowWireframe = _showWireframe,
            EnableTextures = _enableTextures,
            ShowOutlines = true,
            DebugMode = 0
        };
    }

    protected override void RenderToolbarItems()
    {
        ImGui.Checkbox("Wireframe", ref _showWireframe);
        ImGui.SameLine();
        ImGui.Checkbox("Textures", ref _enableTextures);
        ImGui.SameLine();

        if (ImGui.Button("Focus") && SelectedItem != null)
        {
            FocusOnSelection();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("RMB: Orbit | MMB: Pan | Wheel: Zoom");
    }

    protected override void RenderInspector(GowModel model)
    {
        if (model.MdlData != null)
        {
            ResourceInspectorRenderer.RenderMdlFlags(model.MdlData, compact: true);
        }

        if (ImGui.CollapsingHeader($"Meshes ({model.Meshes.Count})", ImGuiTreeNodeFlags.DefaultOpen))
        {
            for (int i = 0; i < model.Meshes.Count; i++)
            {
                var mesh = model.Meshes[i];
                if (mesh == null) continue;

                if (ImGui.TreeNode($"{mesh.Metadata.Name}##mesh{i}"))
                {
                    if (mesh.MeshData != null)
                    {
                        ResourceInspectorRenderer.RenderMeshFlags(mesh.MeshData, compact: true);
                        ResourceInspectorRenderer.RenderMeshStats(mesh);
                    }
                    ImGui.TreePop();
                }
            }
        }

        if (ImGui.CollapsingHeader($"Materials ({model.Materials.Count})", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var mat in model.Materials)
            {
                if (mat == null) continue;

                string blendIcon = BlendModeHelper.GetIcon(mat.MatData.BlendMode);

                bool isSelected = _selectedMaterial == mat;
                if (ImGui.Selectable($"{blendIcon} {mat.Metadata.Name}##mat{mat.Id}", isSelected))
                {
                    _selectedMaterial = isSelected ? null : mat;
                }
            }

            if (_selectedMaterial != null && model.Materials.Contains(_selectedMaterial))
            {
                ImGui.Separator();
                MaterialInspector.Render(_selectedMaterial, Project.Commands, texMgr: null);
            }
        }

        if (model.Animations.Count > 0)
        {
            if (ImGui.CollapsingHeader($"Animations ({model.Animations.Count})"))
            {
                ResourceInspectorRenderer.RenderAnimationList(model.Animations);
            }
        }
    }
}
