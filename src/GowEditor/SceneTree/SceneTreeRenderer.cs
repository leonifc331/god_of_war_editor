using GowEditor.Core.Scene;
using ImGuiNET;

namespace GowEditor.SceneTree;

public class SceneTreeRenderer
{
    private string _searchFilter = "";

    private SceneNode? _selectedNode;
    private Guid? _selectedContextId;
    private Guid? _selectedInstanceId;
    private Guid? _selectedObjectId;
    private Guid? _selectedCollisionId;

    private bool _scrollToSelection = false;

    public Action<SceneNode>? OnNodeSelected { get; set; }
    public Action<ContextNode, InstanceNode>? OnDetachInstanceRequested { get; set; }
    public Action<InstanceNode>? OnDeleteInstanceRequested { get; set; }

    public string SearchFilter
    {
        get => _searchFilter;
        set => _searchFilter = value;
    }

    public Guid? SelectedContextId => _selectedContextId;
    public Guid? SelectedInstanceId => _selectedInstanceId;
    public Guid? SelectedObjectId => _selectedObjectId;
    public void SelectInstance(Guid instanceId, Guid? contextId = null, Guid? objectId = null)
    {
        _selectedInstanceId = instanceId;
        _selectedContextId = contextId;
        _selectedObjectId = objectId;
        _selectedCollisionId = null;
        _scrollToSelection = true;
    }

    public void ClearSelection()
    {
        _selectedNode = null;
        _selectedContextId = null;
        _selectedInstanceId = null;
        _selectedObjectId = null;
        _selectedCollisionId = null;
    }

    public void Render(List<SceneNode> roots)
    {
        foreach (var root in roots)
            RenderNode(root);
    }

    private void RenderNode(SceneNode node)
    {
        if (!string.IsNullOrEmpty(_searchFilter) && !NodeMatchesSearch(node))
            return;

        bool isSelected = IsNodeSelected(node);

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.OpenOnArrow | ImGuiTreeNodeFlags.SpanAvailWidth;
        if (node.Children.Count == 0) flags |= ImGuiTreeNodeFlags.Leaf;
        if (isSelected) flags |= ImGuiTreeNodeFlags.Selected;

        if (_scrollToSelection && ContainsSelectedInstance(node))
            ImGui.SetNextItemOpen(true);

        string label = GetNodeLabel(node, false);
        bool nodeOpen = ImGui.TreeNodeEx($"{label}###node_{node.Id}", flags);

        if (isSelected && _scrollToSelection && node is InstanceNode)
        {
            ImGui.SetScrollHereY(0.5f);
            _scrollToSelection = false;
        }

        RenderNodeContextMenu(node, false, false);

        if (ImGui.IsItemClicked() && !ImGui.IsItemToggledOpen())
            SelectNode(node);

        if (nodeOpen)
        {
            foreach (var child in node.Children)
                RenderNode(child);

            ImGui.TreePop();
        }
    }

    private string GetNodeLabel(SceneNode node, bool isHidden)
    {
        string icon = isHidden ? "[-]" : node.Icon;

        if (node is ContextNode ctx)
            return $"{icon} {node.Name} ({ctx.InstanceCount})";

        return $"{icon} {node.Name}";
    }

    private bool IsNodeSelected(SceneNode node)
    {
        return node switch
        {
            ContextNode => _selectedContextId == node.Id,
            InstanceNode inst => _selectedInstanceId == inst.Instance.Id,
            LevelCollisionNode col => _selectedCollisionId == col.Collision.Id,
            _ => _selectedNode == node
        };
    }

    private bool ContainsSelectedInstance(SceneNode node)
    {
        if (!_selectedInstanceId.HasValue) return false;
        if (node is InstanceNode inst && inst.Instance.Id == _selectedInstanceId.Value)
            return true;
        return node.GetDescendantsOfType<InstanceNode>()
            .Any(n => n.Instance.Id == _selectedInstanceId.Value);
    }

    private bool NodeMatchesSearch(SceneNode node)
    {
        if (MatchesSearch(node.Name)) return true;

        if (node is InstanceNode instNode)
        {
            if (MatchesSearch(instNode.Instance.InstanceData.ObjectName))
                return true;
            if (instNode.Prototype != null && MatchesSearch(instNode.Prototype.Metadata.Name))
                return true;
        }

        return node.Children.Any(NodeMatchesSearch);
    }

    private bool MatchesSearch(string text)
    {
        if (string.IsNullOrEmpty(_searchFilter)) return true;
        return text.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase);
    }

    private void SelectNode(SceneNode node)
    {
        _selectedNode = node;

        switch (node)
        {
            case ContextNode:
                _selectedContextId = node.Id;
                _selectedInstanceId = null;
                _selectedObjectId = null;
                _selectedCollisionId = null;
                break;

            case InstanceNode inst:
                _selectedContextId = inst.FindAncestor<ContextNode>()?.Id;
                _selectedInstanceId = inst.Instance.Id;
                _selectedObjectId = inst.Prototype?.Id;
                _selectedCollisionId = null;
                break;

            case LevelCollisionNode colNode:
                _selectedCollisionId = colNode.Collision.Id;
                _selectedContextId = null;
                _selectedInstanceId = null;
                _selectedObjectId = null;
                break;

            case ZoneNode zoneNode:
                _selectedCollisionId = zoneNode.Collision.Id;
                _selectedContextId = null;
                _selectedInstanceId = null;
                _selectedObjectId = null;
                break;

            case JointNode:
            case CollisionBallNode:
            case CollisionMeshNode:
            case EmitterNode:
                _selectedCollisionId = null;
                var parentInst = node.FindAncestor<InstanceNode>();
                if (parentInst != null)
                {
                    _selectedContextId = parentInst.FindAncestor<ContextNode>()?.Id;
                    _selectedInstanceId = parentInst.Instance.Id;
                    _selectedObjectId = parentInst.Prototype?.Id;
                }
                break;
        }

        OnNodeSelected?.Invoke(node);
    }

    private void RenderNodeContextMenu(SceneNode node, bool isHidden, bool isFocused)
    {
        if (!ImGui.BeginPopupContextItem($"node_menu_{node.Id}"))
            return;

        switch (node)
        {
            case ContextNode:
                RenderContextMenu(node, isHidden, isFocused);
                break;
            case InstanceNode inst:
                RenderInstanceMenu(inst, isHidden, isFocused);
                break;
        }

        ImGui.EndPopup();
    }

    private void RenderContextMenu(SceneNode node, bool isHidden, bool isFocused)
    {
    }

    private void RenderInstanceMenu(InstanceNode node, bool isHidden, bool isFocused)
    {
        var parentContext = node.FindAncestor<ContextNode>();
        if (parentContext != null && ImGui.MenuItem("Detach from Context"))
        {
            OnDetachInstanceRequested?.Invoke(parentContext, node);
        }

        if (ImGui.MenuItem("Delete Instance"))
        {
            OnDeleteInstanceRequested?.Invoke(node);
        }

    }

    private void DeselectAllNodes(SceneNode node)
    {
        node.IsSelected = false;
        foreach (var child in node.Children)
            DeselectAllNodes(child);
    }

    private InstanceNode? FindNodeByInstanceId(SceneNode node, Guid instanceId)
    {
        if (node is InstanceNode inst && inst.Instance.Id == instanceId)
            return inst;

        foreach (var child in node.Children)
        {
            var found = FindNodeByInstanceId(child, instanceId);
            if (found != null) return found;
        }

        return null;
    }

}
