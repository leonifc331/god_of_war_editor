using ImGuiNET;
using NativeFileDialogSharp;

namespace GowEditor.Widgets;

public static class PathInputWithHistory
{
    public enum DialogMode { OpenFile, SaveFile, OpenFolder }

    private const int MaxHistory = 10;

    public static bool Render(string label, ref string path, DialogMode mode, string? fileFilter = null, string imguiId = "")
    {
        var selected = false;
        var id = string.IsNullOrEmpty(imguiId) ? label : imguiId;
        var popupId = $"##pathHistory_{id}";

        ImGui.PushID(id);

        var style = ImGui.GetStyle();
        var spacing = style.ItemSpacing.X;
        var browseWidth = ImGui.CalcTextSize("Browse...").X + style.FramePadding.X * 2;
        var arrowWidth = ImGui.GetFrameHeight();
        var labelWidth = ImGui.CalcTextSize(label).X;
        var availWidth = ImGui.GetContentRegionAvail().X;
        var inputWidth = availWidth - labelWidth - browseWidth - arrowWidth - spacing * 4;

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);

        ImGui.SameLine(0, spacing);
        ImGui.SetNextItemWidth(inputWidth);
        ImGui.InputText($"##{id}_input", ref path, 512);

        ImGui.SameLine(0, spacing);
        if (ImGui.ArrowButton("##dropdown", ImGuiDir.Down))
            ImGui.OpenPopup(popupId);

        if (ImGui.BeginPopup(popupId))
        {
            var history = EditorConfig.Instance.PathHistory;
            if (history.Count == 0)
            {
                ImGui.TextDisabled("No recent paths");
            }
            else
            {
                for (int i = 0; i < history.Count; i++)
                {
                    if (ImGui.Selectable(history[i]))
                    {
                        path = history[i];
                        selected = true;
                    }
                }
            }
            ImGui.EndPopup();
        }

        ImGui.SameLine(0, spacing);
        if (ImGui.Button("Browse..."))
        {
            string? defaultPath = null;
            if (!string.IsNullOrEmpty(path))
            {
                var dir = Path.GetDirectoryName(path);
                if (dir != null && Directory.Exists(dir))
                    defaultPath = dir;
                else if (Directory.Exists(path))
                    defaultPath = path;
            }

            DialogResult result = mode switch
            {
                DialogMode.OpenFile => Dialog.FileOpen(fileFilter, defaultPath),
                DialogMode.SaveFile => Dialog.FileSave(fileFilter, defaultPath),
                DialogMode.OpenFolder => Dialog.FolderPicker(defaultPath),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };

            if (result.IsOk)
            {
                path = result.Path;
                selected = true;
                AddToHistory(result.Path);
            }
        }

        ImGui.PopID();
        return selected;
    }

    private static void AddToHistory(string path)
    {
        var history = EditorConfig.Instance.PathHistory;
        history.Remove(path);
        history.Insert(0, path);
        if (history.Count > MaxHistory)
            history.RemoveAt(history.Count - 1);
    }
}
