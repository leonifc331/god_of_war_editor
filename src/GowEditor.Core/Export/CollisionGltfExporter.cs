using System.Numerics;
using GowEditor.Core.Resources;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace GowEditor.Core.Export;

using VERTEX_COL = VertexBuilder<VertexPosition, VertexColor1Texture1, VertexEmpty>;
using MESH_COL = MeshBuilder<VertexPosition, VertexColor1Texture1, VertexEmpty>;

public static class CollisionGltfExporter
{
    public static void ExportRibSheet(CollisionRibSheet ribSheet, string outputPath)
    {
        var scene = new SceneBuilder();
        var rootNode = new NodeBuilder("collision");

        var materials = BuildMaterials(ribSheet);

        // Group triangles by (MaterialIndex, Flags)
        var triGroups = new Dictionary<(ushort matIdx, ushort flags), List<RibTriangle>>();
        foreach (var tri in ribSheet.Triangles)
        {
            var key = (tri.MaterialIndex, tri.Flags);
            if (!triGroups.TryGetValue(key, out var list))
                triGroups[key] = list = new List<RibTriangle>();
            list.Add(tri);
        }

        // Add quads as triangles, grouped same way
        foreach (var quad in ribSheet.Quads)
        {
            var key = (quad.MaterialIndex, quad.Flags);
            if (!triGroups.TryGetValue(key, out var list))
                triGroups[key] = list = new List<RibTriangle>();
            // Split quad into 2 triangles: (0,1,2) and (0,2,3)
            list.Add(new RibTriangle
            {
                Flags = quad.Flags,
                MaterialIndex = quad.MaterialIndex,
                Indexes = new[] { quad.Indexes[0], quad.Indexes[1], quad.Indexes[2] },
            });
            list.Add(new RibTriangle
            {
                Flags = quad.Flags,
                MaterialIndex = quad.MaterialIndex,
                Indexes = new[] { quad.Indexes[0], quad.Indexes[2], quad.Indexes[3] },
            });
        }

        // Build mesh per group
        foreach (var ((matIdx, flags), tris) in triGroups)
        {
            string matName = matIdx < ribSheet.Materials.Length
                ? ribSheet.Materials[matIdx].Name
                : $"unknown_{matIdx}";
            string nodeName = flags == 0
                ? $"mat_{matName}"
                : $"mat_{matName}.flags_0x{flags:X4}";

            var mat = matIdx < materials.Length ? materials[matIdx] : materials[0];
            var gltfMesh = new MESH_COL(nodeName);
            var primBuilder = gltfMesh.UsePrimitive(mat);

            var color = GetMaterialColor(ribSheet, matIdx);

            foreach (var tri in tris)
            {
                if (tri.Indexes[0] >= ribSheet.Vertices.Length ||
                    tri.Indexes[1] >= ribSheet.Vertices.Length ||
                    tri.Indexes[2] >= ribSheet.Vertices.Length)
                    continue;

                var v0 = MakeVertex(ribSheet.Vertices[tri.Indexes[0]], color);
                var v1 = MakeVertex(ribSheet.Vertices[tri.Indexes[1]], color);
                var v2 = MakeVertex(ribSheet.Vertices[tri.Indexes[2]], color);
                primBuilder.AddTriangle(v0, v1, v2);
            }

            if (gltfMesh.Primitives.Count > 0)
            {
                var meshNode = rootNode.CreateNode(nodeName);
                scene.AddRigidMesh(gltfMesh, meshNode);
            }
        }

        // Export zones as box meshes
        for (int i = 0; i < ribSheet.Zones.Length; i++)
        {
            var zone = ribSheet.Zones[i];
            var zoneName = $"zone_{i}";
            var zoneMat = new MaterialBuilder($"zone_{i}")
                .WithMetallicRoughnessShader()
                .WithMetallicRoughness(0f, 1f)
                .WithBaseColor(ZoneColors[i % ZoneColors.Length])
                .WithAlpha(AlphaMode.BLEND);

            var boxMesh = BuildBoxMesh(zoneName, zone.Min, zone.Max, zoneMat);
            var zoneNode = rootNode.CreateNode(zoneName);
            scene.AddRigidMesh(boxMesh, zoneNode);
        }

        scene.AddNode(rootNode);
        var gltfModel = scene.ToGltf2();

        var ext = Path.GetExtension(outputPath).ToLowerInvariant();
        if (ext == ".glb")
            gltfModel.SaveGLB(outputPath);
        else
            gltfModel.SaveGLTF(outputPath);
    }

    private static MaterialBuilder[] BuildMaterials(CollisionRibSheet ribSheet)
    {
        var materials = new MaterialBuilder[ribSheet.Materials.Length];
        for (int i = 0; i < ribSheet.Materials.Length; i++)
        {
            var mat = ribSheet.Materials[i];
            var color = GetMaterialColor(ribSheet, (ushort)i);
            materials[i] = new MaterialBuilder(mat.Name)
                .WithMetallicRoughnessShader()
                .WithMetallicRoughness(0f, 1f)
                .WithBaseColor(color)
                .WithAlpha(AlphaMode.BLEND);
        }
        return materials;
    }

    private static Vector4 GetMaterialColor(CollisionRibSheet ribSheet, ushort matIdx)
    {
        if (matIdx < ribSheet.Materials.Length)
        {
            var ec = ribSheet.Materials[matIdx].EditorColor;
            if (ec.X != 0 || ec.Y != 0 || ec.Z != 0 || ec.W != 0)
                return ec;
        }
        return new Vector4(0f, 1f, 1f, 0.5f); // Default cyan
    }

    private static VERTEX_COL MakeVertex(Vector3 pos, Vector4 color)
    {
        return new VERTEX_COL(
            new VertexPosition(pos),
            new VertexColor1Texture1(color, Vector2.Zero));
    }

    private static MESH_COL BuildBoxMesh(string name, Vector3 min, Vector3 max, MaterialBuilder mat)
    {
        var mesh = new MESH_COL(name);
        var prim = mesh.UsePrimitive(mat);
        var color = new Vector4(0.5f, 1f, 0.5f, 0.3f);

        // 8 vertices of the AABB
        var v000 = MakeVertex(new Vector3(min.X, min.Y, min.Z), color);
        var v100 = MakeVertex(new Vector3(max.X, min.Y, min.Z), color);
        var v110 = MakeVertex(new Vector3(max.X, max.Y, min.Z), color);
        var v010 = MakeVertex(new Vector3(min.X, max.Y, min.Z), color);
        var v001 = MakeVertex(new Vector3(min.X, min.Y, max.Z), color);
        var v101 = MakeVertex(new Vector3(max.X, min.Y, max.Z), color);
        var v111 = MakeVertex(new Vector3(max.X, max.Y, max.Z), color);
        var v011 = MakeVertex(new Vector3(min.X, max.Y, max.Z), color);

        // 6 faces, 2 triangles each (12 triangles total)
        // Front (-Z)
        prim.AddTriangle(v000, v110, v100);
        prim.AddTriangle(v000, v010, v110);
        // Back (+Z)
        prim.AddTriangle(v001, v101, v111);
        prim.AddTriangle(v001, v111, v011);
        // Bottom (-Y)
        prim.AddTriangle(v000, v100, v101);
        prim.AddTriangle(v000, v101, v001);
        // Top (+Y)
        prim.AddTriangle(v010, v111, v110);
        prim.AddTriangle(v010, v011, v111);
        // Left (-X)
        prim.AddTriangle(v000, v001, v011);
        prim.AddTriangle(v000, v011, v010);
        // Right (+X)
        prim.AddTriangle(v100, v110, v111);
        prim.AddTriangle(v100, v111, v101);

        return mesh;
    }

    private static readonly Vector4[] ZoneColors =
    {
        new(0.0f, 1.0f, 0.0f, 0.3f),
        new(0.0f, 0.5f, 1.0f, 0.3f),
        new(1.0f, 0.5f, 0.0f, 0.3f),
        new(1.0f, 0.0f, 0.5f, 0.3f),
        new(0.5f, 0.0f, 1.0f, 0.3f),
        new(0.0f, 1.0f, 0.5f, 0.3f),
        new(1.0f, 1.0f, 0.0f, 0.3f),
        new(0.5f, 1.0f, 0.0f, 0.3f),
    };
}
