using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Editors.Inspector;
using GowEditor.Rendering;
using OpenTK.Mathematics;

namespace GowEditor.Editors;

/// Renders collision shapes (RibSheet, BallHull, DbgHdr) as wireframe
public class CollisionRenderer
{
    private readonly LineBatcher _batcher;

    public CollisionRenderer(LineBatcher batcher)
    {
        _batcher = batcher;
    }

    /// Render a collision shape with optional skeleton skinning and selection highlighting
    public void RenderShape(GowCollision collision, Matrix4 objectTransform, GowGameObjectPrototype? obj = null,
        Guid? selectedCollisionId = null, int? selectedElementIndex = null,
        CollisionElementType selectedType = CollisionElementType.None)
    {
        if (collision.Shape is CollisionRibSheet ribSheet)
        {
            RenderRibSheet(ribSheet, objectTransform);
        }
        else if (collision.Shape is CollisionBallHull ballHull)
        {
            RenderBallHull(ballHull, objectTransform, obj, collision.Id, selectedCollisionId, selectedElementIndex, selectedType);
        }
        else if (collision.Shape is CollisionDbgHdr dbgHdr)
        {
            RenderDbgHdr(dbgHdr, objectTransform);
        }
    }

    /// Render RibSheet collision (static level collision)
    public void RenderRibSheet(CollisionRibSheet ribSheet, Matrix4 objectTransform,
        bool useMaterialColors = false, int highlightMaterialIndex = -1)
    {
        var defaultColor = new Color4(0.0f, 1.0f, 1.0f, 1.0f); // Cyan for static collision
        var highlightColor = new Color4(1.0f, 1.0f, 1.0f, 1.0f); // White for highlighted
        var dimFactor = 0.15f;

        // Render triangles
        foreach (var tri in ribSheet.Triangles)
        {
            if (tri.Indexes[0] >= ribSheet.Vertices.Length ||
                tri.Indexes[1] >= ribSheet.Vertices.Length ||
                tri.Indexes[2] >= ribSheet.Vertices.Length)
                continue;

            var color = useMaterialColors ? GetMaterialColor(ribSheet, tri.MaterialIndex, defaultColor) : defaultColor;
            if (highlightMaterialIndex >= 0)
                color = tri.MaterialIndex == highlightMaterialIndex ? highlightColor
                    : new Color4(color.R * dimFactor, color.G * dimFactor, color.B * dimFactor, color.A);

            var v0 = ConvertVector3(ribSheet.Vertices[tri.Indexes[0]]);
            var v1 = ConvertVector3(ribSheet.Vertices[tri.Indexes[1]]);
            var v2 = ConvertVector3(ribSheet.Vertices[tri.Indexes[2]]);

            v0 = TransformPoint(v0, objectTransform);
            v1 = TransformPoint(v1, objectTransform);
            v2 = TransformPoint(v2, objectTransform);

            _batcher.AddLine(v0, v1, color);
            _batcher.AddLine(v1, v2, color);
            _batcher.AddLine(v2, v0, color);
        }

        // Render quads
        foreach (var quad in ribSheet.Quads)
        {
            if (quad.Indexes[0] >= ribSheet.Vertices.Length ||
                quad.Indexes[1] >= ribSheet.Vertices.Length ||
                quad.Indexes[2] >= ribSheet.Vertices.Length ||
                quad.Indexes[3] >= ribSheet.Vertices.Length)
                continue;

            var color = useMaterialColors ? GetMaterialColor(ribSheet, quad.MaterialIndex, defaultColor) : defaultColor;
            if (highlightMaterialIndex >= 0)
                color = quad.MaterialIndex == highlightMaterialIndex ? highlightColor
                    : new Color4(color.R * dimFactor, color.G * dimFactor, color.B * dimFactor, color.A);

            var v0 = ConvertVector3(ribSheet.Vertices[quad.Indexes[0]]);
            var v1 = ConvertVector3(ribSheet.Vertices[quad.Indexes[1]]);
            var v2 = ConvertVector3(ribSheet.Vertices[quad.Indexes[2]]);
            var v3 = ConvertVector3(ribSheet.Vertices[quad.Indexes[3]]);

            v0 = TransformPoint(v0, objectTransform);
            v1 = TransformPoint(v1, objectTransform);
            v2 = TransformPoint(v2, objectTransform);
            v3 = TransformPoint(v3, objectTransform);

            _batcher.AddLine(v0, v1, color);
            _batcher.AddLine(v1, v2, color);
            _batcher.AddLine(v2, v3, color);
            _batcher.AddLine(v3, v0, color);
        }
    }

    private static Color4 GetMaterialColor(CollisionRibSheet ribSheet, ushort materialIndex, Color4 defaultColor)
    {
        if (materialIndex >= ribSheet.Materials.Length)
            return defaultColor;

        var editorColor = ribSheet.Materials[materialIndex].EditorColor;
        if (editorColor.X == 0 && editorColor.Y == 0 && editorColor.Z == 0 && editorColor.W == 0)
            return defaultColor;

        return new Color4(editorColor.X, editorColor.Y, editorColor.Z, editorColor.W);
    }

    /// Render BallHull collision (per-object skinned collision)
    public void RenderBallHull(CollisionBallHull ballHull, Matrix4 objectTransform, GowGameObjectPrototype? obj,
        Guid collisionId = default, Guid? selectedCollisionId = null, int? selectedElementIndex = null,
        CollisionElementType selectedType = CollisionElementType.None)
    {
        var normalBallColor = new Color4(1.0f, 0.0f, 1.0f, 1.0f); // Magenta for balls
        var selectedBallColor = new Color4(1.0f, 1.0f, 0.0f, 1.0f); // Yellow for selected ball
        var normalMeshColor = new Color4(1.0f, 1.0f, 0.0f, 1.0f); // Yellow for convex meshes
        var selectedMeshColor = new Color4(0.0f, 1.0f, 1.0f, 1.0f); // Cyan for selected mesh

        bool hasSelection = selectedCollisionId.HasValue && selectedCollisionId == collisionId;

        // Check if skeleton is available and valid
        bool hasValidSkeleton = obj?.Skeleton != null &&
                                obj.Skeleton.Bones.Count > 0 &&
                                obj.Skeleton.CurrentWorldMat != null &&
                                obj.Skeleton.CurrentWorldMat.Length > 0;

        // Render balls with skinning support
        for (int bi = 0; bi < ballHull.Balls.Length; bi++)
        {
            var ball = ballHull.Balls[bi];
            Matrix4 jointTransform = Matrix4.Identity;

            if (hasValidSkeleton && ball.Joint >= 0 && ball.Joint < obj!.Skeleton!.CurrentWorldMat!.Length)
            {
                var mat = obj.Skeleton.CurrentWorldMat[ball.Joint];
                if (mat.M11 != 0 || mat.M22 != 0 || mat.M33 != 0 || mat.M44 != 0)
                {
                    jointTransform = ConvertMatrix(mat);
                }
            }

            var position = new Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z);
            var radius = ball.Coord.W;
            position = TransformPoint(position, jointTransform * objectTransform);

            bool isSelected = hasSelection && selectedType == CollisionElementType.Ball && selectedElementIndex == bi;
            DrawSphere(position, radius, isSelected ? selectedBallColor : normalBallColor);
        }

        // Render convex meshes with skinning support
        for (int mi = 0; mi < ballHull.Meshes.Length; mi++)
        {
            var mesh = ballHull.Meshes[mi];
            Matrix4 jointTransform = Matrix4.Identity;

            if (hasValidSkeleton && mesh.Joint >= 0 && mesh.Joint < obj!.Skeleton!.CurrentWorldMat!.Length)
            {
                var mat = obj.Skeleton.CurrentWorldMat[mesh.Joint];
                if (mat.M11 != 0 || mat.M22 != 0 || mat.M33 != 0 || mat.M44 != 0)
                {
                    jointTransform = ConvertMatrix(mat);
                }
            }

            bool isSelected = hasSelection && selectedType == CollisionElementType.Mesh && selectedElementIndex == mi;
            var color = isSelected ? selectedMeshColor : normalMeshColor;

            var hull = ConvexHullBuilder.Build(mesh.Planes);
            if (hull.Vertices == null || hull.EdgeIndices == null) continue;

            var combinedTransform = jointTransform * objectTransform;
            for (int ei = 0; ei < hull.EdgeIndices.Length; ei += 2)
            {
                var v0 = ConvertVector3(hull.Vertices[hull.EdgeIndices[ei]]);
                var v1 = ConvertVector3(hull.Vertices[hull.EdgeIndices[ei + 1]]);
                v0 = TransformPoint(v0, combinedTransform);
                v1 = TransformPoint(v1, combinedTransform);
                _batcher.AddLine(v0, v1, color);
            }
        }
    }

    /// Render DbgHdr collision (debug collision meshes)
    public void RenderDbgHdr(CollisionDbgHdr dbgHdr, Matrix4 objectTransform)
    {
        var color = new Color4(1.0f, 0.5f, 0.0f, 1.0f); // Orange for debug collision

        foreach (var mesh in dbgHdr.Meshes)
        {
            // Render edges (indices are pairs of vertex indices, 2 per edge)
            for (int i = 0; i < mesh.Indices.Length; i += 2)
            {
                if (i + 1 >= mesh.Indices.Length) break;

                var idx0 = mesh.Indices[i];
                var idx1 = mesh.Indices[i + 1];

                if (idx0 >= mesh.Vertices.Length || idx1 >= mesh.Vertices.Length)
                    continue;

                var v0 = new Vector3(mesh.Vertices[idx0].X, mesh.Vertices[idx0].Y, mesh.Vertices[idx0].Z);
                var v1 = new Vector3(mesh.Vertices[idx1].X, mesh.Vertices[idx1].Y, mesh.Vertices[idx1].Z);

                v0 = TransformPoint(v0, objectTransform);
                v1 = TransformPoint(v1, objectTransform);

                _batcher.AddLine(v0, v1, color);
            }
        }
    }

    /// Draw a wireframe sphere
    public void DrawSphere(Vector3 position, float radius, Color4 color)
    {
        _batcher.AddSphere(position, radius, color);
    }

    private static readonly Color4[] ZoneColors =
    {
        new(0.0f, 1.0f, 0.0f, 1.0f),   // Green
        new(0.0f, 0.5f, 1.0f, 1.0f),   // Blue
        new(1.0f, 0.5f, 0.0f, 1.0f),   // Orange
        new(1.0f, 0.0f, 0.5f, 1.0f),   // Pink
        new(0.5f, 0.0f, 1.0f, 1.0f),   // Purple
        new(0.0f, 1.0f, 0.5f, 1.0f),   // Teal
        new(1.0f, 1.0f, 0.0f, 1.0f),   // Yellow
        new(0.5f, 1.0f, 0.0f, 1.0f),   // Lime
    };

    public void RenderZones(CollisionRibSheet ribSheet, Guid? selectedZoneCollisionId, Guid collisionId, int selectedZoneIndex)
    {
        var selectedColor = new Color4(1.0f, 1.0f, 1.0f, 1.0f);

        for (int i = 0; i < ribSheet.Zones.Length; i++)
        {
            var zone = ribSheet.Zones[i];
            var min = new Vector3(zone.Min.X, zone.Min.Y, zone.Min.Z);
            var max = new Vector3(zone.Max.X, zone.Max.Y, zone.Max.Z);

            bool isSelected = selectedZoneCollisionId == collisionId && selectedZoneIndex == i;
            var color = isSelected ? selectedColor : ZoneColors[i % ZoneColors.Length];

            DrawAABB(min, max, color);
        }
    }

    private void DrawAABB(Vector3 min, Vector3 max, Color4 color)
    {
        // Bottom face
        _batcher.AddLine(new Vector3(min.X, min.Y, min.Z), new Vector3(max.X, min.Y, min.Z), color);
        _batcher.AddLine(new Vector3(max.X, min.Y, min.Z), new Vector3(max.X, min.Y, max.Z), color);
        _batcher.AddLine(new Vector3(max.X, min.Y, max.Z), new Vector3(min.X, min.Y, max.Z), color);
        _batcher.AddLine(new Vector3(min.X, min.Y, max.Z), new Vector3(min.X, min.Y, min.Z), color);

        // Top face
        _batcher.AddLine(new Vector3(min.X, max.Y, min.Z), new Vector3(max.X, max.Y, min.Z), color);
        _batcher.AddLine(new Vector3(max.X, max.Y, min.Z), new Vector3(max.X, max.Y, max.Z), color);
        _batcher.AddLine(new Vector3(max.X, max.Y, max.Z), new Vector3(min.X, max.Y, max.Z), color);
        _batcher.AddLine(new Vector3(min.X, max.Y, max.Z), new Vector3(min.X, max.Y, min.Z), color);

        // Vertical edges
        _batcher.AddLine(new Vector3(min.X, min.Y, min.Z), new Vector3(min.X, max.Y, min.Z), color);
        _batcher.AddLine(new Vector3(max.X, min.Y, min.Z), new Vector3(max.X, max.Y, min.Z), color);
        _batcher.AddLine(new Vector3(max.X, min.Y, max.Z), new Vector3(max.X, max.Y, max.Z), color);
        _batcher.AddLine(new Vector3(min.X, min.Y, max.Z), new Vector3(min.X, max.Y, max.Z), color);
    }

    private static Vector3 ConvertVector3(System.Numerics.Vector3 v)
    {
        return new Vector3(v.X, v.Y, v.Z);
    }

    private static Vector3 TransformPoint(Vector3 point, Matrix4 transform)
    {
        return (new Vector4(point, 1.0f) * transform).Xyz;
    }

    private static Matrix4 ConvertMatrix(System.Numerics.Matrix4x4 m)
    {
        return new Matrix4(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44
        );
    }
}
