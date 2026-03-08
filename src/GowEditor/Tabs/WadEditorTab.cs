using GowEditor.Core;
using GowEditor.UI;
using GowEditor.Widgets;
using ImGuiNET;

namespace GowEditor.Tabs;

/// Editor tab for viewing overall WAD structure and organization.
/// Shows overview with actions, resource list, and warnings panel.
public class WadEditorTab : IEditorTab
{
    private readonly Project _project;
    private readonly EditorConfig _config;

    public string TabName => "WAD";
    public string TabIcon => "[W]";
    public bool IsDirty => false;
    public WadFile? CurrentWad { get; private set; }

    // Resource data
    private List<ResourceEntry> _orderedResources = new();
    private Dictionary<string, int> _resourceCounts = new();

    // Selection state
    private ResourceEntry? _selectedResource;
    private int? _dragSourceIndex;

    // Validation/Warnings
    private List<ValidationMessage> _validationMessages = new();

    // Search
    private string _resourceSearchFilter = "";

    public WadEditorTab(Project project, EditorConfig config)
    {
        _project = project;
        _config = config;
    }

    public void OnActivate(WadFile wad)
    {
        CurrentWad = wad;
        RefreshResourceData(wad);
        _validationMessages.Clear();
        _selectedResource = null;
        _resourceSearchFilter = "";
    }

    public void OnDeactivate()
    {
        _orderedResources.Clear();
        _resourceCounts.Clear();
        _validationMessages.Clear();
        _selectedResource = null;
        CurrentWad = null;
    }

    private void RefreshResourceData(WadFile wad)
    {
        _orderedResources.Clear();
        _resourceCounts.Clear();

        int index = 0;
        foreach (var resourceId in wad.AllResourceIds)
        {
            if (_project.TryGetResource(resourceId, out var resource) && resource != null)
            {
                _orderedResources.Add(new ResourceEntry
                {
                    Index = index++,
                    Id = resourceId,
                    Name = resource.Metadata.Name,
                    Type = resource.GetType().Name,
                    Group = resource.Metadata.Type ?? "Uncategorized",
                    Resource = resource
                });

                string typeName = resource.GetType().Name;
                if (!_resourceCounts.ContainsKey(typeName))
                {
                    _resourceCounts[typeName] = 0;
                }
                _resourceCounts[typeName]++;
            }
        }
    }

    public void OnRenderUI()
    {
        if (CurrentWad == null)
        {
            ImGui.TextDisabled("No WAD loaded");
            return;
        }

        // Top section: Overview + Resource List
        SplitPanel.StartFixed("wadMain", _config.PanelSizes, SplitSide.Top, 400, minSize: 150);
        {
            if (SplitPanel.StartFixed("wadOverview", _config.PanelSizes, SplitSide.Left, 220))
                RenderOverviewWithActions();
            SplitPanel.End();

            if (SplitPanel.StartFill("wadResources"))
                RenderResourceList();
            SplitPanel.End();
        }
        SplitPanel.End();

        // Bottom section: Messages + Export Settings
        if (_validationMessages.Count > 0)
        {
            SplitPanel.StartFixed("wadMessages", _config.PanelSizes, SplitSide.Top, 120, minSize: 60);
            RenderWarningsPanel();
            SplitPanel.End();
        }

        if (SplitPanel.StartFill("wadExport"))
            RenderExportSettings();
        SplitPanel.End();
    }

    private void RenderOverviewWithActions()
    {
        if (CurrentWad == null) return;

        ImGui.Text("WAD Overview");
        ImGui.Separator();

        ImGui.Text($"Name: {CurrentWad.Name}");
        ImGui.Text($"Resources: {_orderedResources.Count}");
        ImGui.Text($"Types: {_resourceCounts.Count}");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text("Actions");
        ImGui.Separator();

        if (ImGui.Button("Validate WAD", new System.Numerics.Vector2(-1, 0)))
        {
            ValidateWad();
        }

        if (ImGui.Button("Export WAD...", new System.Numerics.Vector2(-1, 0)))
        {
            ExportCurrentWad();
        }

        ImGui.Spacing();
        ImGui.Separator();

        // Selected resource info
        if (_selectedResource != null)
        {
            ImGui.Text("Selected:");
            ImGui.TextWrapped(_selectedResource.Name);
            ImGui.TextDisabled($"Type: {_selectedResource.Type}");
            ImGui.TextDisabled($"Group: {_selectedResource.Group}");

            ImGui.Spacing();

            ImGui.BeginDisabled();
            if (ImGui.Button("Export Resource", new System.Numerics.Vector2(-1, 0)))
            {
                // TODO: Export individual resource
            }
            ImGui.EndDisabled();
        }
    }

    private void RenderResourceList()
    {
        ImGui.Text("Resources");
        ImGui.Separator();

        // Search bar
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##resourceSearch", "Filter resources...", ref _resourceSearchFilter, 256);

        ImGui.Separator();

        // Resource table
        if (ImGui.BeginTable("Resources", 4,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable |
            ImGuiTableFlags.ScrollY | ImGuiTableFlags.Sortable))
        {
            ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 40);
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 120);
            ImGui.TableSetupColumn("Group", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();

            var filteredResources = string.IsNullOrEmpty(_resourceSearchFilter)
                ? _orderedResources
                : _orderedResources.Where(r =>
                    r.Name.Contains(_resourceSearchFilter, StringComparison.OrdinalIgnoreCase) ||
                    r.Type.Contains(_resourceSearchFilter, StringComparison.OrdinalIgnoreCase) ||
                    r.Group.Contains(_resourceSearchFilter, StringComparison.OrdinalIgnoreCase))
                  .ToList();

            for (int i = 0; i < filteredResources.Count; i++)
            {
                var entry = filteredResources[i];
                bool isSelected = _selectedResource == entry;

                ImGui.TableNextRow();

                // Index column
                ImGui.TableNextColumn();
                ImGui.Text($"{entry.Index}");

                // Name column (selectable)
                ImGui.TableNextColumn();
                if (ImGui.Selectable($"{entry.Name}##res_{entry.Id}", isSelected, ImGuiSelectableFlags.SpanAllColumns))
                {
                    _selectedResource = entry;
                }

                // Drag & drop for reordering (only in unfiltered mode)
                if (string.IsNullOrEmpty(_resourceSearchFilter))
                {
                    if (ImGui.BeginDragDropSource(ImGuiDragDropFlags.None))
                    {
                        _dragSourceIndex = i;
                        ImGui.SetDragDropPayload("RESOURCE_REORDER", IntPtr.Zero, 0);
                        ImGui.Text($"Moving: {entry.Name}");
                        ImGui.EndDragDropSource();
                    }

                    if (ImGui.BeginDragDropTarget())
                    {
                        var payload = ImGui.AcceptDragDropPayload("RESOURCE_REORDER");
                        unsafe
                        {
                            if (payload.NativePtr != null && _dragSourceIndex.HasValue)
                            {
                                int srcIdx = _dragSourceIndex.Value;
                                if (srcIdx != i)
                                {
                                    var item = _orderedResources[srcIdx];
                                    _orderedResources.RemoveAt(srcIdx);
                                    int targetIdx = srcIdx < i ? i - 1 : i;
                                    _orderedResources.Insert(targetIdx, item);

                                    // Update indices
                                    for (int j = 0; j < _orderedResources.Count; j++)
                                    {
                                        _orderedResources[j].Index = j;
                                    }
                                }
                                _dragSourceIndex = null;
                            }
                        }
                        ImGui.EndDragDropTarget();
                    }
                }

                // Tooltip with details
                if (ImGui.IsItemHovered())
                {
                    ImGui.BeginTooltip();
                    ImGui.Text($"ID: {entry.Id}");
                    ImGui.Text($"Type: {entry.Type}");
                    ImGui.Text($"Group: {entry.Group}");
                    ImGui.EndTooltip();
                }

                // Type column
                ImGui.TableNextColumn();
                ImGui.TextDisabled(entry.Type.Replace("Gow", ""));

                // Group column
                ImGui.TableNextColumn();
                ImGui.TextDisabled(entry.Group);
            }

            ImGui.EndTable();
        }
    }

    private void RenderWarningsPanel()
    {
        // Header with clear button
        ImGui.Text("Messages");
        ImGui.SameLine(ImGui.GetContentRegionAvail().X - 50);
        if (ImGui.SmallButton("Clear"))
        {
            _validationMessages.Clear();
        }
        ImGui.Separator();

        // Messages list
        foreach (var msg in _validationMessages)
        {
            var color = msg.Severity switch
            {
                ValidationSeverity.Error => new System.Numerics.Vector4(1, 0.3f, 0.3f, 1),
                ValidationSeverity.Warning => new System.Numerics.Vector4(1, 0.8f, 0.2f, 1),
                _ => new System.Numerics.Vector4(0.7f, 0.7f, 0.7f, 1)
            };

            string prefix = msg.Severity switch
            {
                ValidationSeverity.Error => "[ERR]",
                ValidationSeverity.Warning => "[WRN]",
                _ => "[INF]"
            };

            ImGui.TextColored(color, prefix);
            ImGui.SameLine();
            ImGui.Text(msg.Message);
        }
    }

    private void ValidateWad()
    {
        _validationMessages.Clear();

        if (CurrentWad == null)
        {
            _validationMessages.Add(new ValidationMessage
            {
                Severity = ValidationSeverity.Error,
                Message = "No WAD loaded"
            });
            return;
        }

        // Check for empty names
        int emptyNames = 0;
        foreach (var entry in _orderedResources)
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                emptyNames++;
            }
        }
        if (emptyNames > 0)
        {
            _validationMessages.Add(new ValidationMessage
            {
                Severity = ValidationSeverity.Warning,
                Message = $"{emptyNames} resources have empty names"
            });
        }

        // Check for duplicate names
        var duplicateGroups = _orderedResources
            .GroupBy(r => r.Name)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in duplicateGroups)
        {
            _validationMessages.Add(new ValidationMessage
            {
                Severity = ValidationSeverity.Warning,
                Message = $"Duplicate resource name: '{group.Key}' ({group.Count()} occurrences)"
            });
        }

        // Summary
        _validationMessages.Add(new ValidationMessage
        {
            Severity = ValidationSeverity.Info,
            Message = $"Validated {_orderedResources.Count} resources in {_resourceCounts.Count} types"
        });
    }

    private void RenderExportSettings()
    {
        ImGui.Text("Export Settings");

        PathInputWithHistory.Render("Directory", ref _config.ExportDirectory,
            PathInputWithHistory.DialogMode.OpenFolder, imguiId: "exportDir");

        ImGui.SetNextItemWidth(150);
        ImGui.InputText("##exportSuffix", ref _config.ExportSuffix, 64);
        ImGui.SameLine();
        ImGui.Text("Suffix");

        if (CurrentWad != null)
        {
            var exportPath = GetExportPath();
            if (exportPath != null)
                ImGui.TextDisabled($"Preview: {exportPath}");
            else
                ImGui.TextColored(new System.Numerics.Vector4(1, 0.6f, 0, 1), "Select export directory to enable export.");
        }
    }

    private static string ExpandPath(string path)
    {
        if (path.StartsWith('~'))
            path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[1..].TrimStart('/'));
        return Path.GetFullPath(path);
    }

    private string? GetExportPath()
    {
        if (CurrentWad == null) return null;
        if (string.IsNullOrEmpty(_config.ExportDirectory)) return null;

        string wadName = Path.GetFileNameWithoutExtension(CurrentWad.SourcePath);
        string exportFileName = wadName + _config.ExportSuffix + ".WAD";

        return Path.Combine(ExpandPath(_config.ExportDirectory), exportFileName);
    }

    private void ExportCurrentWad()
    {
        if (CurrentWad == null) return;

        _validationMessages.Clear();

        try
        {
            var log = LogContext.Root.Sub("export");
            var ctx = new WadExportContext { Log = log, Wad = CurrentWad };
            ctx.CollectDependencies(CurrentWad.NamespaceResources);
            ctx.ValidateAgainstWad();

            if (ctx.HasErrors)
            {
                foreach (var issue in ctx.Issues)
                {
                    _validationMessages.Add(new ValidationMessage
                    {
                        Severity = issue.Severity == WadExportIssueSeverity.Error
                            ? ValidationSeverity.Error : ValidationSeverity.Warning,
                        Message = issue.Message
                    });
                }
                return;
            }

            var exportPath = GetExportPath();
            if (exportPath == null)
            {
                _validationMessages.Add(new ValidationMessage
                {
                    Severity = ValidationSeverity.Error,
                    Message = "Select an export directory first."
                });
                return;
            }

            var exporter = new WadExporter(ctx);
            exporter.ExportToFile(exportPath);

            _validationMessages.Add(new ValidationMessage
            {
                Severity = ValidationSeverity.Info,
                Message = $"Exported to: {exportPath}"
            });
        }
        catch (Exception ex)
        {
            _validationMessages.Add(new ValidationMessage
            {
                Severity = ValidationSeverity.Error,
                Message = $"Export failed: {ex.Message}"
            });
        }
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

class ResourceEntry
{
    public int Index { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Group { get; set; } = "";
    public Resource? Resource { get; set; }
}

enum ValidationSeverity { Info, Warning, Error }

class ValidationMessage
{
    public ValidationSeverity Severity { get; set; }
    public string Message { get; set; } = "";
}
