using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Rendering;
using GowEditor.Systems.Scene;
using GowEditor.UI;
using ImGuiNET;

namespace GowEditor.Tabs;

public abstract class ResourcePreviewTab<TResource, TSceneObject> : EditorTabBase
    where TResource : Resource
    where TSceneObject : ISceneObject
{
    protected abstract string ListTitle { get; }
    protected abstract string ListId { get; }

    private List<TResource> _items = new();
    private TResource? _selectedItem;
    private string _searchFilter = "";

    protected TResource? SelectedItem => _selectedItem;

    protected ResourcePreviewTab(Project project, EditorConfig config, SharedRenderResources shared)
        : base(project, config, shared)
    {
    }

    protected override void OnWadActivated(WadFile wad)
    {
        _items = wad.GetResourcesOfType<TResource>().ToList();
        _selectedItem = null;
        _searchFilter = "";

        Scene?.Reset();
        Scene?.AddEditorGrid();
    }

    protected override void OnWadDeactivated(WadFile wad)
    {
        _items.Clear();
        _selectedItem = null;
        OnItemDeselected();
        Scene?.Reset();
    }

    public void SelectItem(TResource item)
    {
        if (ReferenceEquals(_selectedItem, item)) return;

        _selectedItem = item;
        RebuildScene();
    }

    private void RebuildScene()
    {
        if (Scene == null) return;

        Scene.Reset();
        Scene.AddEditorGrid();

        if (_selectedItem != null)
        {
            var sceneObj = CreateSceneObject(_selectedItem);
            Scene.AddObject(sceneObj);
            Scene.Select(sceneObj);
            FocusOnAll();
        }
    }

    protected abstract TSceneObject CreateSceneObject(TResource item);
    protected abstract void RenderInspector(TResource item);

    protected virtual void OnItemDeselected() { }

    protected virtual string GetItemName(TResource item) => item.Metadata.Name;
    protected virtual Func<TResource, string>? GetItemTooltipFunc() => null;

    protected virtual void RenderListCustom(TResource item, bool isSelected)
    {
    }

    protected virtual bool UseCustomListRenderer => false;

    public override void OnRenderUI()
    {
        if (SplitPanel.StartFixed($"{ListId}List", Config.PanelSizes, SplitSide.Left, 250))
            RenderList();
        SplitPanel.End();

        if (SplitPanel.StartFixed($"{ListId}Viewport", Config.PanelSizes, SplitSide.Left, 600, minSize: 200,
                childFlags: ImGuiChildFlags.None, windowFlags: ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            RenderViewportWithToolbar(ImGui.GetContentRegionAvail().Y);
        SplitPanel.End();

        if (SplitPanel.StartFill($"{ListId}Inspector"))
            RenderInspectorPanel();
        SplitPanel.End();
    }

    private void RenderList()
    {
        if (UseCustomListRenderer)
        {
            ResourceListPanel.Render(
                ListTitle, ListId, _items, _selectedItem,
                ref _searchFilter,
                GetItemName,
                customRenderer: (item, isSelected) => RenderListCustom(item, isSelected),
                getTooltip: GetItemTooltipFunc());
        }
        else
        {
            ResourceListPanel.Render(
                ListTitle, ListId, _items, _selectedItem,
                ref _searchFilter,
                GetItemName,
                onSelected: SelectItem,
                getTooltip: GetItemTooltipFunc());
        }
    }

    private void RenderInspectorPanel()
    {
        ImGui.Text("Inspector");
        ImGui.Separator();

        if (_selectedItem == null)
        {
            ImGui.TextDisabled($"Select a {ListTitle.ToLowerInvariant().TrimEnd('s')} to inspect");
            return;
        }

        ImGui.Text($"Name: {GetItemName(_selectedItem)}");
        ImGui.Spacing();

        RenderInspector(_selectedItem);
    }

    public override void OnKeyboardInput(ImGuiKey key, bool isPressed)
    {
        if (!isPressed) return;

        if (key == ImGuiKey.F && _selectedItem != null)
        {
            FocusOnSelection();
        }
    }
}
