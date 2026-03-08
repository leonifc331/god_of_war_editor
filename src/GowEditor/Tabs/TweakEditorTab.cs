using System.Text;
using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using GowEditor.UI;
using ImGuiNET;

namespace GowEditor.Tabs;

/// Editor tab for viewing and editing tweaks in a WAD.
/// Shows a unified tree organized by tweak path hierarchy, with data fields in the inspector.
public class TweakEditorTab : IEditorTab
{
    private readonly Project _project;
    private readonly EditorConfig _config;

    public string TabName => "Tweaks";
    public string TabIcon => "[W]";
    public bool IsDirty => false;
    public WadFile? CurrentWad { get; private set; }

    private TweakTreeNode? _rootNode;
    private TweakTreeNode? _selectedNode;
    private string _searchFilter = "";

    // Drag undo state: snapshot of field value before drag started
    private byte[]? _dragSnapshot;
    private TwkNode? _dragField;
    private GowTweak? _dragResource;

    public TweakEditorTab(Project project, EditorConfig config)
    {
        _project = project;
        _config = config;
    }

    public void OnActivate(WadFile wad)
    {
        CurrentWad = wad;
        _rootNode = BuildUnifiedTree(wad);
        _selectedNode = null;
        _searchFilter = "";
    }

    public void OnDeactivate()
    {
        _rootNode = null;
        _selectedNode = null;
        CurrentWad = null;
    }

    private TweakTreeNode BuildUnifiedTree(WadFile wad)
    {
        var root = new TweakTreeNode { Name = "Tweaks", IsDirectory = true };
        var tweaks = wad.GetResourcesOfType<GowTweak>().ToList();

        foreach (var tweak in tweaks)
        {
            string path = tweak.TwkData?.Name?.TrimStart('/') ?? "";
            if (string.IsNullOrEmpty(path))
                path = tweak.Metadata.Name;

            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                continue;

            var current = root;
            for (int i = 0; i < segments.Length - 1; i++)
                current = GetOrCreateDirectoryChild(current, segments[i]);

            string leafName = segments[^1];
            var leafNode = new TweakTreeNode
            {
                Name = leafName,
                DisplayName = $"{leafName} ({tweak.Metadata.Name})",
                IsDirectory = false,
                IsResourceLeaf = true,
                TweakResource = tweak,
                TwkPath = path
            };

            var twkPathNode = FindTwkNodeAtPath(tweak.TwkData, path);
            if (twkPathNode != null)
            {
                leafNode.TwkNode = twkPathNode;
                foreach (var child in twkPathNode.Children)
                {
                    if (child.Value != null && child.Value.Length > 0)
                    {
                        leafNode.DataFields.Add(child);
                    }
                    else if (child.Children.Count > 0)
                    {
                        BuildNodeChildrenFiltered(leafNode, child, tweak, path);
                    }
                }
            }

            current.Children.Add(leafNode);
        }

        SortChildren(root);
        return root;
    }

    private static TweakTreeNode GetOrCreateDirectoryChild(TweakTreeNode parent, string name)
    {
        var existing = parent.Children.FirstOrDefault(c => c.Name == name && c.IsDirectory);
        if (existing != null) return existing;

        var dir = new TweakTreeNode
        {
            Name = name,
            DisplayName = name,
            IsDirectory = true
        };
        parent.Children.Add(dir);
        return dir;
    }

    private static TwkNode? FindTwkNodeAtPath(Twk? twkData, string path)
    {
        if (twkData?.Root == null) return null;
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var node = twkData.Root;
        foreach (var seg in segments)
        {
            node = node.FindChild(seg);
            if (node == null) return null;
        }
        return node;
    }

    private void BuildNodeChildrenFiltered(TweakTreeNode parent, TwkNode node, GowTweak tweak, string twkPath)
    {
        string name = !string.IsNullOrEmpty(node.Name) ? node.Name : $"[0x{node.NameHash:X8}]";
        var treeNode = new TweakTreeNode
        {
            Name = name,
            DisplayName = name,
            IsDirectory = true,
            TweakResource = tweak,
            TwkNode = node,
            TwkPath = twkPath
        };

        foreach (var child in node.Children)
        {
            if (child.Value != null && child.Value.Length > 0)
            {
                treeNode.DataFields.Add(child);
            }
            else if (child.Children.Count > 0)
            {
                BuildNodeChildrenFiltered(treeNode, child, tweak, twkPath);
            }
        }

        parent.Children.Add(treeNode);
    }

    private void SortChildren(TweakTreeNode node)
    {
        node.Children.Sort((a, b) =>
        {
            if (a.IsDirectory != b.IsDirectory)
                return a.IsDirectory ? -1 : 1;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        foreach (var child in node.Children)
        {
            SortChildren(child);
        }
    }

    public void OnRenderUI()
    {
        if (SplitPanel.StartFixed("tweakList", _config.PanelSizes, SplitSide.Left, 300))
            RenderTweakTree();
        SplitPanel.End();

        if (SplitPanel.StartFill("tweakValues"))
            RenderTweakValues();
        SplitPanel.End();
    }

    private void RenderTweakTree()
    {
        ImGui.Text("Tweaks Hierarchy");
        ImGui.Separator();

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##tweakSearch", "Search...", ref _searchFilter, 256);

        ImGui.Separator();

        ImGui.BeginChild("TweakTreeScroll");

        if (_rootNode != null)
        {
            RenderTreeNodes(_rootNode.Children, 0);
        }

        ImGui.EndChild();
    }

    private void RenderTreeNodes(List<TweakTreeNode> nodes, int depth)
    {
        foreach (var node in nodes)
        {
            if (!string.IsNullOrEmpty(_searchFilter) && !NodeMatchesSearch(node, _searchFilter))
                continue;

            bool hasChildren = node.Children.Count > 0;
            var flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen;

            if (!hasChildren)
                flags |= ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen;

            if (_selectedNode == node)
                flags |= ImGuiTreeNodeFlags.Selected;

            bool isOpen = false;
            if (hasChildren)
            {
                isOpen = ImGui.TreeNodeEx($"{node.DisplayName}##{node.GetHashCode()}_{depth}", flags);
            }
            else
            {
                ImGui.TreeNodeEx($"{node.DisplayName}##{node.GetHashCode()}_{depth}", flags);
            }

            if (ImGui.IsItemClicked())
            {
                _selectedNode = node;
            }

            if (hasChildren && isOpen)
            {
                RenderTreeNodes(node.Children, depth + 1);
                ImGui.TreePop();
            }
        }
    }

    private bool NodeMatchesSearch(TweakTreeNode node, string filter)
    {
        if (node.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            return true;

        if (node.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            return true;

        if (node.TwkNode != null && $"0x{node.TwkNode.NameHash:X8}".Contains(filter, StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var field in node.DataFields)
        {
            if (!string.IsNullOrEmpty(field.Name) && field.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        foreach (var child in node.Children)
        {
            if (NodeMatchesSearch(child, filter))
                return true;
        }

        return false;
    }

    private string? GetTemplateType(TweakTreeNode node)
    {
        if (node.TwkPath == null) return null;
        var parts = node.TwkPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && parts[0] == "TweakTemplates")
            return parts[1];
        return null;
    }

    private void PushImmediateUndo(TwkNode field, GowTweak resource, byte[] oldValue, string fieldName)
    {
        resource.Metadata.IsDirty = true;
        var snapshot = (byte[])oldValue.Clone();
        _project.Commands.Push($"Edit TWK {fieldName}", () =>
        {
            field.Value = snapshot;
            resource.Metadata.IsDirty = true;
        });
    }

    private void HandleDragUndo(TwkNode field, GowTweak resource, string fieldName)
    {
        if (ImGui.IsItemActivated())
        {
            _dragSnapshot = (byte[])field.Value!.Clone();
            _dragField = field;
            _dragResource = resource;
        }
        if (ImGui.IsItemDeactivatedAfterEdit() && _dragSnapshot != null && _dragField == field)
        {
            if (!_dragSnapshot.AsSpan().SequenceEqual(field.Value))
            {
                resource.Metadata.IsDirty = true;
                var snapshot = _dragSnapshot;
                var capturedField = field;
                var capturedResource = resource;
                _project.Commands.Push($"Edit TWK {fieldName}", () =>
                {
                    capturedField.Value = snapshot;
                    capturedResource.Metadata.IsDirty = true;
                });
            }
            _dragSnapshot = null;
            _dragField = null;
            _dragResource = null;
        }
    }

    private void RenderTweakValues()
    {
        ImGui.Text("Inspector");
        ImGui.Separator();

        if (_selectedNode == null)
        {
            ImGui.TextDisabled("Select a tweak node to view values");
            return;
        }

        ImGui.Text($"Name: {_selectedNode.DisplayName}");

        if (_selectedNode.TwkNode != null)
            ImGui.Text($"Hash: 0x{_selectedNode.TwkNode.NameHash:X8}");

        if (_selectedNode.TweakResource != null)
            ImGui.TextDisabled($"Resource: {_selectedNode.TweakResource.Metadata.Name}");

        ImGui.Spacing();
        ImGui.Separator();

        if (_selectedNode.DataFields.Count == 0)
        {
            if (_selectedNode.IsDirectory)
                ImGui.TextDisabled($"Directory with {_selectedNode.Children.Count} children");
            else if (_selectedNode.IsResourceLeaf)
                ImGui.TextDisabled("No data fields");
            else
                ImGui.TextDisabled("No data");
            return;
        }

        var templateType = GetTemplateType(_selectedNode);
        TwkTemplateSchema? schema = templateType != null
            ? TwkFieldSchemaRegistry.GetTemplateSchema(templateType)
            : null;

        if (schema != null)
            ImGui.TextDisabled($"Template: {templateType}");

        ImGui.Text($"{_selectedNode.DataFields.Count} fields");
        ImGui.Spacing();

        var resource = _selectedNode.TweakResource;
        if (resource == null) return;

        ImGui.BeginChild("ValuesList");

        if (ImGui.BeginTable("FieldsTable", 3,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthFixed, 200);
            ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            foreach (var field in _selectedNode.DataFields)
            {
                string fieldName = !string.IsNullOrEmpty(field.Name) ? field.Name : $"[0x{field.NameHash:X8}]";
                var decl = schema?.GetField(fieldName);

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.Text(fieldName);

                if (decl != null)
                {
                    RenderTypedField(field, decl, resource, fieldName);
                }
                else
                {
                    RenderUnknownField(field, resource, fieldName);
                }
            }

            ImGui.EndTable();
        }

        ImGui.EndChild();
    }

    private void RenderTypedField(TwkNode field, TwkFieldDeclaration decl, GowTweak resource, string fieldName)
    {
        var value = decl.ReadValue(field.Value!);

        ImGui.TableNextColumn();
        ImGui.TextDisabled(decl.Type.ToString());

        ImGui.TableNextColumn();
        switch (decl.Type)
        {
            case TwkFieldType.Bool:
            {
                bool boolVal = value is bool b && b;
                if (ImGui.Checkbox($"###{field.NameHash}", ref boolVal))
                {
                    var oldValue = (byte[])field.Value!.Clone();
                    field.Value = decl.WriteValue(boolVal);
                    PushImmediateUndo(field, resource, oldValue, fieldName);
                }
                break;
            }
            case TwkFieldType.Float:
            {
                float floatVal = value is float f ? f : 0f;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.DragFloat($"###{field.NameHash}", ref floatVal, 0.1f))
                {
                    field.Value = decl.WriteValue(floatVal);
                }
                HandleDragUndo(field, resource, fieldName);
                break;
            }
            case TwkFieldType.Int32:
            {
                int intVal = value is int i ? i : 0;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.DragInt($"###{field.NameHash}", ref intVal))
                {
                    field.Value = decl.WriteValue(intVal);
                }
                HandleDragUndo(field, resource, fieldName);
                break;
            }
            case TwkFieldType.Int16:
            {
                int intVal = value is short s ? s : 0;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.DragInt($"###{field.NameHash}", ref intVal, 1f, short.MinValue, short.MaxValue))
                {
                    field.Value = decl.WriteValue((short)intVal);
                }
                HandleDragUndo(field, resource, fieldName);
                break;
            }
            case TwkFieldType.Int8:
            {
                int intVal = value is sbyte sb ? sb : 0;
                ImGui.SetNextItemWidth(-1);
                if (ImGui.DragInt($"###{field.NameHash}", ref intVal, 1f, sbyte.MinValue, sbyte.MaxValue))
                {
                    field.Value = decl.WriteValue((sbyte)intVal);
                }
                HandleDragUndo(field, resource, fieldName);
                break;
            }
            case TwkFieldType.String:
            {
                string strVal = value is string str ? str : "";
                ImGui.SetNextItemWidth(-1);
                if (ImGui.InputText($"###{field.NameHash}", ref strVal, (uint)(decl.Size > 0 ? decl.Size : 256)))
                {
                    var oldValue = (byte[])field.Value!.Clone();
                    field.Value = decl.WriteValue(strVal);
                    PushImmediateUndo(field, resource, oldValue, fieldName);
                }
                break;
            }
            case TwkFieldType.Bytes:
            {
                RenderRawHex(field);
                break;
            }
        }
    }

    private void RenderUnknownField(TwkNode field, GowTweak resource, string fieldName)
    {
        ImGui.TableNextColumn();
        ImGui.TextDisabled($"{field.Value!.Length}B");

        ImGui.TableNextColumn();

        if (field.Value!.Length == 4)
        {
            int intVal = BitConverter.ToInt32(field.Value, 0);
            float floatVal = BitConverter.ToSingle(field.Value, 0);

            ImGui.SetNextItemWidth(100);
            if (ImGui.InputInt($"###int_{field.NameHash}", ref intVal))
            {
                var oldValue = (byte[])field.Value.Clone();
                field.Value = BitConverter.GetBytes(intVal);
                PushImmediateUndo(field, resource, oldValue, fieldName);
            }
            ImGui.SameLine();
            bool isPlausibleFloat = !float.IsNaN(floatVal) && !float.IsInfinity(floatVal)
                && Math.Abs(floatVal) > 1e-7f && Math.Abs(floatVal) < 1e7f;
            if (isPlausibleFloat)
            {
                ImGui.TextDisabled($"({floatVal:F4})");
            }
            else
            {
                ImGui.TextDisabled($"(0x{BitConverter.ToUInt32(field.Value, 0):X8})");
            }
        }
        else
        {
            RenderRawHex(field);
        }
    }

    private static void RenderRawHex(TwkNode field)
    {
        var sb = new StringBuilder();
        foreach (byte b in field.Value!)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append($"{b:X2}");
            if (sb.Length > 80) { sb.Append("..."); break; }
        }
        ImGui.TextDisabled(sb.ToString());
    }

    public void OnUpdate(float deltaTime)
    {
    }

    public void OnKeyboardInput(ImGuiKey key, bool isPressed)
    {
    }

    public bool CanClose()
    {
        return true;
    }

    public void Dispose()
    {
        OnDeactivate();
        GC.SuppressFinalize(this);
    }
}

class TweakTreeNode
{
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool IsDirectory { get; set; }
    public bool IsResourceLeaf { get; set; }
    public GowTweak? TweakResource { get; set; }
    public TwkNode? TwkNode { get; set; }
    public string? TwkPath { get; set; }
    public List<TwkNode> DataFields { get; } = new();
    public List<TweakTreeNode> Children { get; } = new();
}
