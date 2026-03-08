using GowEditor.Core.Resources;
using GowEditor.Serialization;
using ImGuiNET;
using System.Numerics;

namespace GowEditor.Editors;

public static class ResourceInspectorRenderer
{
    // Model rendering
    public static void RenderMdlFlags(Mdl mdl, bool compact = false)
    {
        if (compact)
        {
            // Compact: single line summary
            string viewMode = mdl.IsMirrorOnly ? "Mirror" : mdl.IsBothViews ? "Both" : "Main";
            string type = mdl.IsAnimated ? "Animated" : mdl.HasInverseBindMatrices ? "InvBind" : "Static";
            ImGui.TextDisabled($"[{type}] Layer:{mdl.LayerID} View:{viewMode}");
            return;
        }

        ImGui.Text($"ModelFlags: 0x{mdl.ModelFlags:X8}  LayerID: {mdl.LayerID}");
        ImGui.Text($"GROBFlags: 0x{mdl.GROBFlagsLow:X8}_{mdl.GROBFlagsHigh:X8}");

        // View mode
        ImGui.Indent();
        if (mdl.IsMirrorOnly)
            ImGui.TextColored(new Vector4(1f, 0.5f, 1f, 1f), "Mirror only");
        else if (mdl.IsBothViews)
            ImGui.TextColored(new Vector4(0.5f, 1f, 0.5f, 1f), "Main + Reflections");
        else
            ImGui.TextDisabled("Main view only");

        // Type flags
        if (mdl.IsAnimated) ImGui.BulletText("Animated");
        if (mdl.HasInverseBindMatrices) ImGui.BulletText("HasInverseBindMatrices");
        if (mdl.IsBreakable) ImGui.BulletText("Breakable");
        if (mdl.UseDualBlending) ImGui.BulletText("DualBlending");
        if (mdl.HasGroupVisFlags) ImGui.BulletText("HasGroupVisFlags");
        ImGui.Unindent();
    }

    // Mesh rendering
    public static void RenderMeshFlags(Mesh meshData, bool compact = false)
    {
        string typeStr = meshData.Flags switch
        {
            0x00 => "GUI",
            0x10 => "Static",
            0x24 => "Dynamic",
            _ => $"Unknown(0x{meshData.Flags:X2})"
        };

        Vector4 typeColor = meshData.Flags switch
        {
            0x00 => new Vector4(1f, 1f, 0.5f, 1f),
            0x10 => new Vector4(0.5f, 1f, 0.5f, 1f),
            0x24 => new Vector4(0.5f, 0.8f, 1f, 1f),
            _ => new Vector4(1f, 0.5f, 0.5f, 1f)
        };

        if (compact)
        {
            ImGui.TextColored(typeColor, $"[{typeStr}]");
            if (meshData.IsReflectionOnly)
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1f, 0.5f, 1f, 1f), " Reflect");
            }
            return;
        }

        ImGui.Text($"Flags: 0x{meshData.Flags:X8}");
        ImGui.SameLine();
        ImGui.TextColored(typeColor, typeStr);

        if (meshData.IsReflectionOnly)
            ImGui.TextColored(new Vector4(1f, 0.5f, 1f, 1f), "REFLECTION ONLY");

        if (meshData.CustomAttributes.Count > 0)
        {
            ImGui.TextDisabled($"Attributes: {string.Join(", ", meshData.CustomAttributes)}");
        }
    }

    public static void RenderMeshStats(GowMesh mesh)
    {
        ImGui.Text($"Vertices: {mesh.GetTotalVertexCount()}, Triangles: {mesh.GetTotalTriangleCount()}");
        ImGui.TextDisabled($"Parts: {mesh.MeshData.Parts.Length}");
    }

    public static void RenderMeshHierarchy(GowMesh mesh)
    {
        var meshData = mesh.MeshData;
        if (meshData == null) return;

        for (int i = 0; i < meshData.Parts.Length; i++)
        {
            var part = meshData.Parts[i];
            int partVerts = 0;
            int partTris = 0;

            foreach (var group in part.Groups)
            {
                foreach (var prim in group.Primitives)
                {
                    partVerts += prim.Vertices.Length;
                    partTris += prim.Indices.Length / 3;
                }
            }

            if (ImGui.TreeNode($"Part {i}: {partVerts}v {partTris}t##part{i}"))
            {
                for (int g = 0; g < part.Groups.Length; g++)
                {
                    var group = part.Groups[g];
                    ImGui.BulletText($"Group {g}: {group.Primitives.Length} primitives");
                }
                ImGui.TreePop();
            }
        }
    }

    public static void RenderAnimationList(IReadOnlyList<GowAnimation?> animations)
    {
        foreach (var anim in animations)
        {
            if (anim == null) continue;
            ImGui.BulletText($"{anim.Metadata.Name}: {anim.AnmData.Groups.Length} groups");
        }
    }

    public static void RenderSkeletonTree(Skeleton skeleton, bool compact = false)
    {
        if (compact)
        {
            // Just show root bones count
            int rootCount = skeleton.Bones.Count(b => b.ParentIndex < 0);
            ImGui.TextDisabled($"{skeleton.Bones.Count} bones ({rootCount} roots)");
            return;
        }

        // Build parent-child relationships
        var childrenMap = new Dictionary<int, List<int>>();
        var rootBones = new List<int>();

        for (int i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];
            if (bone.ParentIndex < 0)
            {
                rootBones.Add(i);
            }
            else
            {
                if (!childrenMap.ContainsKey(bone.ParentIndex))
                    childrenMap[bone.ParentIndex] = new List<int>();
                childrenMap[bone.ParentIndex].Add(i);
            }
        }

        // Render tree
        foreach (int rootIdx in rootBones)
        {
            RenderBoneNode(skeleton, rootIdx, childrenMap);
        }
    }

    private static void RenderBoneNode(Skeleton skeleton, int boneIdx, Dictionary<int, List<int>> childrenMap)
    {
        var bone = skeleton.Bones[boneIdx];
        bool hasChildren = childrenMap.ContainsKey(boneIdx);

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.SpanAvailWidth;
        if (!hasChildren) flags |= ImGuiTreeNodeFlags.Leaf;

        bool open = ImGui.TreeNodeEx($"[{boneIdx}] {bone.Name}##bone{boneIdx}", flags);

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Parent: {bone.ParentIndex}\nFlags: 0x{bone.Flags:X4}");
        }

        if (open)
        {
            if (hasChildren)
            {
                foreach (int childIdx in childrenMap[boneIdx])
                {
                    RenderBoneNode(skeleton, childIdx, childrenMap);
                }
            }
            ImGui.TreePop();
        }
    }

}
