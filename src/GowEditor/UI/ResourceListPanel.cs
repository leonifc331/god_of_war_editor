using ImGuiNET;

namespace GowEditor.UI;

public static class ResourceListPanel
{
    public static T? Render<T>(
        string title, string imguiId,
        IReadOnlyList<T> items, T? selected,
        ref string searchFilter,
        Func<T, string> getName,
        Action<T>? onSelected = null,
        Action<T, bool>? customRenderer = null,
        Func<T, string>? getTooltip = null) where T : class
    {
        ImGui.Text(title);
        ImGui.Separator();

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint($"##{imguiId}Search", "Search...", ref searchFilter, 256);

        ImGui.Separator();

        ImGui.BeginChild($"{imguiId}Scroll");

        string filter = searchFilter;
        IEnumerable<T> filtered = string.IsNullOrEmpty(filter)
            ? items
            : items.Where(item => getName(item).Contains(filter, StringComparison.OrdinalIgnoreCase));

        T? newSelected = selected;

        foreach (var item in filtered)
        {
            bool isSelected = ReferenceEquals(selected, item);

            customRenderer?.Invoke(item, isSelected);

            if (customRenderer == null)
            {
                if (ImGui.Selectable(getName(item), isSelected))
                {
                    newSelected = item;
                    onSelected?.Invoke(item);
                }
            }

            if (getTooltip != null && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(getTooltip(item));
            }
        }

        ImGui.EndChild();

        return newSelected;
    }
}
