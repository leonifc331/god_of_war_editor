using System.Numerics;
using ImGuiNET;

namespace GowEditor.UI;

public enum SplitSide { Left, Top }

public static class SplitPanel
{
    private const float SplitterWidth = 8f;
    private const float MinFillSize = 50f;

    private enum PanelKind { Fixed, Fill }

    private readonly struct PanelState
    {
        public readonly string Id;
        public readonly SplitSide Side;
        public readonly PanelKind Kind;
        public readonly float MinSize;
        public readonly float RenderedSize;
        public readonly Dictionary<string, float>? Sizes;

        public PanelState(string id, SplitSide side, PanelKind kind,
            float minSize, float renderedSize, Dictionary<string, float>? sizes)
        {
            Id = id;
            Side = side;
            Kind = kind;
            MinSize = minSize;
            RenderedSize = renderedSize;
            Sizes = sizes;
        }
    }

    private static readonly Stack<PanelState> _panelStack = new();

    // After End() of a fixed panel, store the resize delta so the next
    // StartFixed can absorb it (keeping the fill panel stable).
    private static float _pendingDelta;
    private static bool _hasPendingDelta;

    public static bool StartFixed(string id, Dictionary<string, float> sizes,
        SplitSide side, float defaultSize, float minSize = 100f,
        ImGuiChildFlags childFlags = ImGuiChildFlags.None,
        ImGuiWindowFlags windowFlags = ImGuiWindowFlags.None)
    {
        var available = ImGui.GetContentRegionAvail();

        if (!sizes.TryGetValue(id, out float size))
            size = defaultSize;

        // If the previous fixed panel's splitter was dragged, absorb the
        // opposite delta so this panel shrinks/grows to compensate.
        if (_hasPendingDelta)
        {
            size -= _pendingDelta;
            _hasPendingDelta = false;
            _pendingDelta = 0;
        }

        float totalAvail = side == SplitSide.Left ? available.X : available.Y;
        float maxSize = totalAvail - SplitterWidth - MinFillSize;

        float clampedSize = Math.Clamp(size, minSize, Math.Max(minSize, maxSize));

        if (clampedSize == size)
            sizes[id] = size;

        Vector2 childSize;
        if (side == SplitSide.Left)
            childSize = new Vector2(clampedSize, available.Y);
        else
            childSize = new Vector2(available.X, clampedSize);

        ImGui.BeginChild(id, childSize, childFlags, windowFlags);

        _panelStack.Push(new PanelState(id, side, PanelKind.Fixed, minSize, clampedSize, sizes));

        return true;
    }

    public static bool StartFill(string id)
    {
        // Fill panel doesn't absorb pending delta — it takes all remaining space
        _hasPendingDelta = false;
        _pendingDelta = 0;

        var available = ImGui.GetContentRegionAvail();

        ImGui.BeginChild(id, available, ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);

        _panelStack.Push(new PanelState(id, SplitSide.Left, PanelKind.Fill, 0, 0, null));

        return true;
    }

    public static void End()
    {
        if (_panelStack.Count == 0) return;

        var panel = _panelStack.Pop();

        ImGui.EndChild();

        if (panel.Kind == PanelKind.Fixed)
        {
            float size = panel.RenderedSize;

            if (panel.Side == SplitSide.Left)
            {
                ImGui.SameLine(0, 0);
                var remaining = ImGui.GetContentRegionAvail();
                float maxPos = size + remaining.X - SplitterWidth - MinFillSize;
                ImGuiSplitter.Vertical($"##{panel.Id}_split",
                    remaining.Y,
                    ref size, panel.MinSize, Math.Max(panel.MinSize, maxPos));
                ImGui.SameLine(0, 0);
            }
            else
            {
                var remaining = ImGui.GetContentRegionAvail();
                float maxPos = size + remaining.Y - SplitterWidth - MinFillSize;
                ImGuiSplitter.Horizontal($"##{panel.Id}_split",
                    remaining.X,
                    ref size, panel.MinSize, Math.Max(panel.MinSize, maxPos));
            }

            float delta = size - panel.RenderedSize;
            if (panel.Sizes != null)
                panel.Sizes[panel.Id] = size;

            // Store delta for the next panel to absorb
            _pendingDelta = delta;
            _hasPendingDelta = delta != 0;
        }
    }
}
