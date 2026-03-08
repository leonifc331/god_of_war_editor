using ImGuiNET;
using System.Numerics;

namespace GowEditor.UI;

/// Simple inline splitter helper - renders a draggable visual splitter bar.
/// Based on the SoundBankEditor pattern which provides good visual feedback.
public static class ImGuiSplitter
{
    private static string? _activeSplitterId;

    /// Renders a vertical splitter (for horizontal split: left | right).
    /// Call this after ImGui.SameLine() between two child panels.
    /// <param name="id">Unique ID for this splitter</param>
    /// <param name="height">Height of the splitter bar</param>
    /// <param name="position">Current position value to modify</param>
    /// <param name="minPos">Minimum position</param>
    /// <param name="maxPos">Maximum position</param>
    /// <param name="width">Hit area width (default 8px)</param>
    /// <returns>True if the splitter is being dragged</returns>
    public static bool Vertical(string id, float height, ref float position, float minPos, float maxPos, float width = 8f)
    {
        ImGui.InvisibleButton(id, new Vector2(width, height));

        bool isHovered = ImGui.IsItemHovered();
        bool isActive = ImGui.IsItemActive();

        if (isHovered || _activeSplitterId == id)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEW);
        }

        if (isActive && _activeSplitterId == null)
        {
            _activeSplitterId = id;
        }

        bool isDragging = false;
        if (_activeSplitterId == id)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                position += ImGui.GetIO().MouseDelta.X;
                position = Math.Clamp(position, minPos, maxPos);
                isDragging = true;
            }
            else
            {
                _activeSplitterId = null;
            }
        }

        // Draw visual splitter line
        var drawList = ImGui.GetWindowDrawList();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        float centerX = (min.X + max.X) / 2f;

        uint color = (isHovered || _activeSplitterId == id)
            ? ImGui.GetColorU32(new Vector4(0.6f, 0.6f, 0.6f, 1f))
            : ImGui.GetColorU32(new Vector4(0.35f, 0.35f, 0.35f, 1f));

        drawList.AddRectFilled(
            new Vector2(centerX - 1, min.Y),
            new Vector2(centerX + 1, max.Y),
            color);

        return isDragging;
    }

    /// Renders a horizontal splitter (for vertical split: top / bottom).
    /// Call this between two child panels in vertical flow.
    /// <param name="id">Unique ID for this splitter</param>
    /// <param name="width">Width of the splitter bar</param>
    /// <param name="position">Current position value to modify</param>
    /// <param name="minPos">Minimum position</param>
    /// <param name="maxPos">Maximum position</param>
    /// <param name="height">Hit area height (default 8px)</param>
    /// <returns>True if the splitter is being dragged</returns>
    public static bool Horizontal(string id, float width, ref float position, float minPos, float maxPos, float height = 8f)
    {
        ImGui.InvisibleButton(id, new Vector2(width, height));

        bool isHovered = ImGui.IsItemHovered();
        bool isActive = ImGui.IsItemActive();

        if (isHovered || _activeSplitterId == id)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeNS);
        }

        if (isActive && _activeSplitterId == null)
        {
            _activeSplitterId = id;
        }

        bool isDragging = false;
        if (_activeSplitterId == id)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                position += ImGui.GetIO().MouseDelta.Y;
                position = Math.Clamp(position, minPos, maxPos);
                isDragging = true;
            }
            else
            {
                _activeSplitterId = null;
            }
        }

        // Draw visual splitter line
        var drawList = ImGui.GetWindowDrawList();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        float centerY = (min.Y + max.Y) / 2f;

        uint color = (isHovered || _activeSplitterId == id)
            ? ImGui.GetColorU32(new Vector4(0.6f, 0.6f, 0.6f, 1f))
            : ImGui.GetColorU32(new Vector4(0.35f, 0.35f, 0.35f, 1f));

        drawList.AddRectFilled(
            new Vector2(min.X, centerY - 1),
            new Vector2(max.X, centerY + 1),
            color);

        return isDragging;
    }

}
