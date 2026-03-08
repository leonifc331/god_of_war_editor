using System.IO.Compression;
using System.Numerics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace GowEditor.Core.Export;

using VERTEX_SKINNED = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexJoints4>;
using VERTEX_RIGID = VertexBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using MESH_SKINNED = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexJoints4>;
using MESH_RIGID = MeshBuilder<VertexPositionNormal, VertexColor1Texture1, VertexEmpty>;
using VERTEX_COL = VertexBuilder<VertexPosition, VertexColor1Texture1, VertexEmpty>;
using MESH_COL = MeshBuilder<VertexPosition, VertexColor1Texture1, VertexEmpty>;

public static class GltfExporter
{
    public static void Export(
        GowMesh gowMesh,
        GowModel model,
        GowGameObjectPrototype prototype,
        string goInstanceName,
        string outputPath,
        List<GowEntityData>? entities = null)
    {
        var mesh = gowMesh.MeshData;
        var skeleton = prototype.Skeleton;
        var scene = new SceneBuilder();

        var protoName = prototype.PrototypeData.Name;
        var rootNode = new NodeBuilder($"go{goInstanceName}");
        var protoNode = rootNode.CreateNode(protoName);

        // Build materials
        var materials = BuildMaterials(model);

        // Build skeleton joint nodes if we have a skeleton
        NodeBuilder[]? jointNodes = null;
        if (skeleton != null && skeleton.Bones.Count > 0)
        {
            jointNodes = BuildSkeleton(skeleton, protoNode);
        }

        // Build meshes per part — each GOW primitive becomes a separate GLTF mesh node
        // with metadata encoded in the node name for round-trip replacement
        bool hasSkinning = skeleton != null && jointNodes != null && mesh.SkeletonJointsCount > 0;

        for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
        {
            var part = mesh.Parts[partIdx];
            var partJointId = part.JointId;

            for (int groupIdx = 0; groupIdx < part.Groups.Length; groupIdx++)
            {
                var group = part.Groups[groupIdx];
                string partNodeName = $"{gowMesh.Metadata.Name ?? "mesh"}.part.{partIdx}";
                if (groupIdx > 0)
                    partNodeName += $".lod.{groupIdx}";

                // Pre-compute name collision counts within this group
                var nameCount = new Dictionary<string, int>();
                foreach (var p in group.Primitives)
                {
                    if (p.Indices.Length == 0 || p.Vertices.Length == 0) continue;
                    var s = EncodePrimitiveNodeName(p);
                    nameCount[s] = nameCount.GetValueOrDefault(s) + 1;
                }
                var nameNextIdx = new Dictionary<string, int>();

                // Each primitive gets its own mesh node
                for (int primIdx = 0; primIdx < group.Primitives.Length; primIdx++)
                {
                    var prim = group.Primitives[primIdx];
                    if (prim.Indices.Length == 0 || prim.Vertices.Length == 0) continue;

                    string primSuffix = EncodePrimitiveNodeName(prim);
                    // Append dedup index only when multiple prims share the same encoded name
                    if (nameCount.GetValueOrDefault(primSuffix) > 1)
                    {
                        int idx = nameNextIdx.GetValueOrDefault(primSuffix);
                        nameNextIdx[primSuffix] = idx + 1;
                        primSuffix += $".{idx}";
                    }
                    string fullPrimName = $"{partNodeName}.{primSuffix}";

                    bool primHasSkin = hasSkinning && (prim._Flags & RenTriParm.FLAG_SKIN) != 0;
                    if (primHasSkin)
                    {
                        var gltfMesh = BuildSkinnedPrimMesh(fullPrimName, prim, mesh, materials, skeleton!);
                        if (gltfMesh.Primitives.Count > 0)
                            scene.AddSkinnedMesh(gltfMesh, Matrix4x4.Identity, jointNodes!).WithName(fullPrimName);
                    }
                    else
                    {
                        AddRigidPrimToScene(scene, prim, mesh, materials, skeleton,
                            jointNodes, protoNode, partJointId, fullPrimName, primSuffix, partNodeName);
                    }
                }
            }
        }

        // Export collision BallHull shapes
        if (prototype.Collisions.Count > 0)
        {
            foreach (var collision in prototype.Collisions)
            {
                if (collision?.Shape is CollisionBallHull ballHull)
                {
                    var cdvName = collision.Metadata.Name ?? "CDV";
                    ExportBallHullCollision(scene, ballHull, jointNodes, protoNode, cdvName);
                }
            }
        }

        // Export entity positions as empty nodes
        if (entities != null && entities.Count > 0)
        {
            ExportEntities(scene, entities, protoNode, jointNodes, goInstanceName);
        }

        // Also add root node to scene (for hierarchy)
        scene.AddNode(rootNode);

        var gltfModel = scene.ToGltf2();

        var ext = Path.GetExtension(outputPath).ToLowerInvariant();
        if (ext == ".glb")
            gltfModel.SaveGLB(outputPath);
        else
            gltfModel.SaveGLTF(outputPath);
    }

    public static void ExportCollisionOnly(
        GowGameObjectPrototype prototype,
        string outputPath)
    {
        var scene = new SceneBuilder();
        var protoName = prototype.PrototypeData.Name;
        var rootNode = new NodeBuilder(protoName);

        NodeBuilder[]? jointNodes = null;
        if (prototype.Skeleton != null && prototype.Skeleton.Bones.Count > 0)
            jointNodes = BuildSkeleton(prototype.Skeleton, rootNode);

        foreach (var collision in prototype.Collisions)
        {
            if (collision?.Shape is CollisionBallHull ballHull)
            {
                var cdvName = collision.Metadata.Name ?? "CDV";
                ExportBallHullCollision(scene, ballHull, jointNodes, rootNode, cdvName);
            }
        }

        scene.AddNode(rootNode);
        var gltfModel = scene.ToGltf2();

        var ext = Path.GetExtension(outputPath).ToLowerInvariant();
        if (ext == ".glb")
            gltfModel.SaveGLB(outputPath);
        else
            gltfModel.SaveGLTF(outputPath);
    }

    private static MaterialBuilder[] BuildMaterials(GowModel model)
    {
        var materials = new MaterialBuilder[model.Materials.Count];

        for (int i = 0; i < model.Materials.Count; i++)
        {
            var mat = model.Materials[i];
            var matName = mat?.Metadata.Name ?? $"mat_{i}";
            var mb = new MaterialBuilder(matName)
                .WithMetallicRoughnessShader()
                .WithMetallicRoughness(0f, 1f);

            if (mat != null && mat.Textures.Count > 0)
            {
                var texture = mat.Textures[0];
                if (texture != null)
                {
                    var pngBytes = GetTexturePngBytes(texture);
                    if (pngBytes != null)
                    {
                        ImageBuilder img = pngBytes;
                        mb.WithChannelImage(KnownChannel.BaseColor, img);
                    }
                }
            }

            if (mat != null && mat.MatData.Layers.Length > 0)
            {
                var layer = mat.MatData.Layers[0];
                if (layer.MatFlagForceTransparency || layer.MatFlagMaybeAlphaBlendEnable)
                    mb.WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);
                else if (layer.MatFlagAlphaCutout)
                    mb.WithAlpha(SharpGLTF.Materials.AlphaMode.MASK, 0.5f);
            }

            materials[i] = mb;
        }

        return materials;
    }

    private static byte[]? GetTexturePngBytes(GowTexture texture)
    {
        var pixelDataArrays = texture.GetPixelData();
        if (pixelDataArrays == null || pixelDataArrays.Length == 0)
            return null;

        var gfx = texture.Gfx.Value;
        if (gfx == null) return null;

        int width = (int)gfx.GfxData.Width;
        int height = (int)gfx.GfxData.RealHeight;
        var rgba = pixelDataArrays[0];

        // Fix PS2 alpha: 0-128 range → 0-255
        var fixedRgba = new byte[rgba.Length];
        Array.Copy(rgba, fixedRgba, rgba.Length);
        for (int j = 3; j < fixedRgba.Length; j += 4)
        {
            fixedRgba[j] = (byte)Math.Min(fixedRgba[j] * 2, 255);
        }

        return EncodePng(fixedRgba, width, height);
    }

    private static NodeBuilder[] BuildSkeleton(Skeleton skeleton, NodeBuilder parentNode)
    {
        var jointNodes = new NodeBuilder[skeleton.Bones.Count];

        // First pass: create all joint nodes
        for (int i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];
            var name = $"j.{(string.IsNullOrEmpty(bone.Name) ? $"bone_{i}" : bone.Name)}";

            if (bone.ParentIndex < 0)
            {
                jointNodes[i] = parentNode.CreateNode(name);
            }
            else if (bone.ParentIndex < jointNodes.Length && jointNodes[bone.ParentIndex] != null)
            {
                jointNodes[i] = jointNodes[bone.ParentIndex].CreateNode(name);
            }
            else
            {
                jointNodes[i] = parentNode.CreateNode(name);
            }

            // Use BindPose (ParentToJointMatrices) as the authoritative local transform.
            // BindPose is what the renderer uses for world matrix composition.
            // IdlePosition/IdleRotation/IdleScale may differ due to Q14 fixed-point precision.
            if (i < skeleton.BindPose.Length &&
                Matrix4x4.Decompose(skeleton.BindPose[i], out var scale, out var rotation, out var position))
            {
                jointNodes[i].LocalTransform = new SharpGLTF.Transforms.AffineTransform(
                    scale, rotation, position);
            }
            else
            {
                jointNodes[i].LocalTransform = new SharpGLTF.Transforms.AffineTransform(
                    bone.IdleScale,
                    bone.IdleRotation,
                    bone.IdlePosition);
            }
        }

        return jointNodes;
    }

    private static string EncodePrimitiveNodeName(RenTriParm prim)
    {
        string typeStr = prim.m_uID == 0x0E ? "dynamic" : "static";
        string name = $"mat.{prim._uMaterialID}.{typeStr}.flags{prim._Flags:X8}";
        if (prim._FlagsMask != 0xFFFFFFFF)
            name += $".mask{prim._FlagsMask:X8}";
        if (prim.Normals.Length == 0)
            name += ".nonorm";
        if (prim.VifMetadataBlocks != null && prim.VifMetadataBlocks.Count > 0
            && prim.VifMetadataBlocks[0][6] == 0x26)
            name += ".nouv";
        return name;
    }

    private static void AddRigidPrimToScene(
        SceneBuilder scene,
        RenTriParm prim,
        Mesh mesh,
        MaterialBuilder[] materials,
        Skeleton? skeleton,
        NodeBuilder[]? jointNodes,
        NodeBuilder protoNode,
        int partJointId,
        string fullPrimName,
        string primSuffix,
        string partNodeName)
    {
        var jointMap = prim.JointMaps.Length > 0 ? prim.JointMaps[0] : null;

        // If no JointMap or single-entry JointMap, export as single rigid mesh (no splitting needed)
        if (jointMap == null || jointMap.Length <= 1)
        {
            var gltfMesh = BuildRigidPrimMesh(fullPrimName, prim, mesh, materials);
            if (gltfMesh.Primitives.Count > 0)
            {
                int parentJointIdx = partJointId;
                if (jointMap != null && jointMap.Length > 0)
                    parentJointIdx = (int)jointMap[0];

                var parentNode = (jointNodes != null && parentJointIdx < jointNodes.Length)
                    ? jointNodes[parentJointIdx]
                    : protoNode;
                var primNode = parentNode.CreateNode(fullPrimName);
                scene.AddRigidMesh(gltfMesh, primNode);
            }
            return;
        }

        // Multi-joint JointMap: classify each vertex by effective joint
        // weight >= 0.999 → uses JointMap[JointIndex1]
        // weight <= 0.001 → uses JointMap[JointIndex2]
        // otherwise → blended between two different joints
        bool hasBlendedVertex = false;
        var vertexJoint = new int[prim.Vertices.Length]; // global joint index per vertex

        for (int vi = 0; vi < prim.Vertices.Length; vi++)
        {
            var v = prim.Vertices[vi];
            uint localJ1 = v.JointIndex1 < jointMap.Length ? v.JointIndex1 : 0u;
            uint localJ2 = v.JointIndex2 < jointMap.Length ? v.JointIndex2 : 0u;
            int globalJ1 = (int)jointMap[localJ1];
            int globalJ2 = (int)jointMap[localJ2];

            if (v.Weight >= 0.999f)
            {
                vertexJoint[vi] = globalJ1;
            }
            else if (v.Weight <= 0.001f)
            {
                vertexJoint[vi] = globalJ2;
            }
            else if (globalJ1 == globalJ2)
            {
                vertexJoint[vi] = globalJ1;
            }
            else
            {
                hasBlendedVertex = true;
                break;
            }
        }

        // If any vertex truly blends between two different joints, fall back to skinned export
        if (hasBlendedVertex && skeleton != null && jointNodes != null)
        {
            var gltfMesh = BuildSkinnedPrimMesh(fullPrimName, prim, mesh, materials, skeleton);
            if (gltfMesh.Primitives.Count > 0)
                scene.AddSkinnedMesh(gltfMesh, Matrix4x4.Identity, jointNodes).WithName(fullPrimName);
            return;
        }

        // Group triangles by their effective joint
        // All 3 vertices of a triangle should have same joint (no blending)
        var trisByGlobalJoint = new Dictionary<int, List<int>>(); // globalJointIdx → list of triangle start indices
        for (int t = 0; t < prim.Indices.Length; t += 3)
        {
            int j0 = vertexJoint[prim.Indices[t]];
            int j1 = vertexJoint[prim.Indices[t + 1]];
            int j2 = vertexJoint[prim.Indices[t + 2]];
            // Use majority joint if vertices disagree (shouldn't happen for non-blended)
            int triJoint = j0;
            if (j1 == j2) triJoint = j1;
            else if (j0 == j2) triJoint = j0;

            if (!trisByGlobalJoint.ContainsKey(triJoint))
                trisByGlobalJoint[triJoint] = new List<int>();
            trisByGlobalJoint[triJoint].Add(t);
        }

        // Check if all triangles use the same joint — no split needed
        if (trisByGlobalJoint.Count <= 1)
        {
            var gltfMesh = BuildRigidPrimMesh(fullPrimName, prim, mesh, materials);
            if (gltfMesh.Primitives.Count > 0)
            {
                int parentJointIdx = trisByGlobalJoint.Keys.FirstOrDefault(partJointId);
                var parentNode = (jointNodes != null && parentJointIdx < jointNodes.Length)
                    ? jointNodes[parentJointIdx]
                    : protoNode;
                var primNode = parentNode.CreateNode(fullPrimName);
                scene.AddRigidMesh(gltfMesh, primNode);
            }
            return;
        }

        // Split: build a separate rigid mesh per joint group
        foreach (var (globalJointIdx, triStarts) in trisByGlobalJoint)
        {
            string splitSuffix = InsertJointSuffix(primSuffix, globalJointIdx);
            string splitName = $"{partNodeName}.{splitSuffix}";

            var splitMesh = BuildRigidPrimMeshForTriangles(splitName, prim, mesh, materials, triStarts);
            if (splitMesh.Primitives.Count > 0)
            {
                var parentNode = (jointNodes != null && globalJointIdx < jointNodes.Length)
                    ? jointNodes[globalJointIdx]
                    : protoNode;
                var primNode = parentNode.CreateNode(splitName);
                scene.AddRigidMesh(splitMesh, primNode);
            }
        }
    }

    private static string InsertJointSuffix(string primSuffix, int localJointIdx)
    {
        // Insert .j{N} before .flags in the suffix
        // Input:  "mat.0.dynamic.flags00000010.maskFFFFFF25"
        // Output: "mat.0.dynamic.j0.flags00000010.maskFFFFFF25"
        int flagsPos = primSuffix.IndexOf(".flags");
        if (flagsPos >= 0)
            return primSuffix.Insert(flagsPos, $".j{localJointIdx}");
        return primSuffix + $".j{localJointIdx}";
    }

    private static MESH_RIGID BuildRigidPrimMeshForTriangles(
        string meshName,
        RenTriParm prim,
        Mesh mesh,
        MaterialBuilder[] materials,
        List<int> triStartIndices)
    {
        var gltfMesh = new MESH_RIGID(meshName);

        var matIdx = prim._uMaterialID;
        var mat = matIdx < materials.Length ? materials[matIdx] : materials[0];
        var primBuilder = gltfMesh.UsePrimitive(mat);

        var hasNormals = prim.Normals.Length > 0;
        var hasUVs = prim.UVs.Length > 0 && prim.UVs[0].Length > 0;
        var hasColors = prim.Colors.Length > 0 && prim.Colors[0].Length > 0;

        foreach (int t in triStartIndices)
        {
            var verts = new VERTEX_RIGID[3];
            for (int vi = 0; vi < 3; vi++)
            {
                int idx = prim.Indices[t + vi];
                var vertex = prim.Vertices[idx];
                var pos = vertex.Position;

                var normal = hasNormals && idx < prim.Normals.Length
                    ? prim.Normals[idx] : Vector3.UnitY;
                var uv = hasUVs && idx < prim.UVs[0].Length
                    ? new Vector2(prim.UVs[0][idx].X, prim.UVs[0][idx].Y)
                    : Vector2.Zero;
                var color = hasColors && idx < prim.Colors[0].Length
                    ? ClampColor(prim.Colors[0][idx])
                    : Vector4.One;

                var geom = new VertexPositionNormal(pos, normal);
                var material = new VertexColor1Texture1(color, uv);
                verts[vi] = new VERTEX_RIGID(geom, material);
            }

            if (hasNormals)
                FixWinding(ref verts[0], ref verts[1], ref verts[2]);

            primBuilder.AddTriangle(verts[0], verts[1], verts[2]);
        }

        return gltfMesh;
    }

    private static MESH_SKINNED BuildSkinnedPrimMesh(
        string meshName,
        RenTriParm prim,
        Mesh mesh,
        MaterialBuilder[] materials,
        Skeleton skeleton)
    {
        var gltfMesh = new MESH_SKINNED(meshName);

        var matIdx = prim._uMaterialID;
        var mat = matIdx < materials.Length ? materials[matIdx] : materials[0];
        var primBuilder = gltfMesh.UsePrimitive(mat);

        bool isDynamic = prim.m_uID == 0x0E;
        var hasNormals = prim.Normals.Length > 0;
        var hasUVs = prim.UVs.Length > 0 && prim.UVs[0].Length > 0;
        var hasColors = prim.Colors.Length > 0 && prim.Colors[0].Length > 0;

        for (int t = 0; t < prim.Indices.Length; t += 3)
        {
            var verts = new VERTEX_SKINNED[3];
            for (int vi = 0; vi < 3; vi++)
            {
                int idx = prim.Indices[t + vi];
                var vertex = prim.Vertices[idx];
                var pos = vertex.Position;

                if (!isDynamic && prim.StrowBlocks != null && prim.StrowBlocks.Count > 0)
                    pos = ApplyStrow(pos, prim.StrowBlocks[0]);

                var normal = hasNormals && idx < prim.Normals.Length
                    ? prim.Normals[idx] : Vector3.UnitY;
                var uv = hasUVs && idx < prim.UVs[0].Length
                    ? new Vector2(prim.UVs[0][idx].X, prim.UVs[0][idx].Y)
                    : Vector2.Zero;
                var color = hasColors && idx < prim.Colors[0].Length
                    ? ClampColor(prim.Colors[0][idx])
                    : Vector4.One;

                var geom = new VertexPositionNormal(pos, normal);
                var material = new VertexColor1Texture1(color, uv);
                var skinning = GetSkinning(vertex, prim, mesh, skeleton);
                verts[vi] = new VERTEX_SKINNED(geom, material, skinning);
            }

            if (hasNormals)
                FixWinding(ref verts[0], ref verts[1], ref verts[2]);

            primBuilder.AddTriangle(verts[0], verts[1], verts[2]);
        }

        return gltfMesh;
    }

    private static MESH_RIGID BuildRigidPrimMesh(
        string meshName,
        RenTriParm prim,
        Mesh mesh,
        MaterialBuilder[] materials)
    {
        var gltfMesh = new MESH_RIGID(meshName);

        var matIdx = prim._uMaterialID;
        var mat = matIdx < materials.Length ? materials[matIdx] : materials[0];
        var primBuilder = gltfMesh.UsePrimitive(mat);

        var hasNormals = prim.Normals.Length > 0;
        var hasUVs = prim.UVs.Length > 0 && prim.UVs[0].Length > 0;
        var hasColors = prim.Colors.Length > 0 && prim.Colors[0].Length > 0;

        for (int t = 0; t < prim.Indices.Length; t += 3)
        {
            var verts = new VERTEX_RIGID[3];
            for (int vi = 0; vi < 3; vi++)
            {
                int idx = prim.Indices[t + vi];
                var vertex = prim.Vertices[idx];
                var pos = vertex.Position;
                // No STROW here — vertex positions are bone-local.
                // The GLTF joint hierarchy provides the world transform via node parenting.

                var normal = hasNormals && idx < prim.Normals.Length
                    ? prim.Normals[idx] : Vector3.UnitY;
                var uv = hasUVs && idx < prim.UVs[0].Length
                    ? new Vector2(prim.UVs[0][idx].X, prim.UVs[0][idx].Y)
                    : Vector2.Zero;
                var color = hasColors && idx < prim.Colors[0].Length
                    ? ClampColor(prim.Colors[0][idx])
                    : Vector4.One;

                var geom = new VertexPositionNormal(pos, normal);
                var material = new VertexColor1Texture1(color, uv);
                verts[vi] = new VERTEX_RIGID(geom, material);
            }

            if (hasNormals)
                FixWinding(ref verts[0], ref verts[1], ref verts[2]);

            primBuilder.AddTriangle(verts[0], verts[1], verts[2]);
        }

        return gltfMesh;
    }

    private static VertexJoints4 GetSkinning(Vertex vertex, RenTriParm prim, Mesh mesh, Skeleton skeleton)
    {
        var jointMap = prim.JointMaps.Length > 0 ? prim.JointMaps[0] : null;

        uint globalJoint1 = vertex.JointIndex1;
        uint globalJoint2 = vertex.JointIndex2;

        if (jointMap != null)
        {
            if (vertex.JointIndex1 < jointMap.Length)
                globalJoint1 = jointMap[vertex.JointIndex1];
            if (vertex.JointIndex2 < jointMap.Length)
                globalJoint2 = jointMap[vertex.JointIndex2];
        }

        // Resolve blend joints to real skeleton joints
        globalJoint1 = ResolveBlendJoint(globalJoint1, mesh, skeleton);
        globalJoint2 = ResolveBlendJoint(globalJoint2, mesh, skeleton);

        // vertex.Weight is the raw weight for JointIndex1 in the shader
        float weight1 = vertex.Weight;
        float weight2 = 1.0f - vertex.Weight;

        // Clamp joint indices to valid range
        int maxJoint = skeleton.Bones.Count - 1;
        int j1 = (int)Math.Min(globalJoint1, maxJoint);
        int j2 = (int)Math.Min(globalJoint2, maxJoint);

        // Always export both joints to preserve the exact bone pair through GLTF round-trip.
        // SharpGLTF's SparseWeight8.Create drops entries with Weight==0, so use a small epsilon
        // to keep the zero-weight joint alive. ReduceSkinning uses 0.0001 threshold, so stay below that.
        const float minWeight = 0.00005f;
        if (weight1 < minWeight) weight1 = minWeight;
        if (weight2 < minWeight) weight2 = minWeight;
        return new VertexJoints4((j1, weight1), (j2, weight2));
    }

    private static uint ResolveBlendJoint(uint jointIdx, Mesh mesh, Skeleton skeleton)
    {
        if (jointIdx < mesh.SkeletonJointsCount)
            return jointIdx;

        int blendIdx = (int)(jointIdx - mesh.SkeletonJointsCount);
        if (blendIdx >= 0 && blendIdx < mesh.BlendJoints.Length)
        {
            var blendJoint = mesh.BlendJoints[blendIdx];
            if (blendJoint.JointIds.Length > 0)
                return blendJoint.JointIds[0];
        }

        return 0;
    }

    private static Vector3 ApplyStrow(Vector3 pos, byte[] strowData)
    {
        if (strowData.Length < 12) return pos;
        int rx = BitConverter.ToInt32(strowData, 0);
        int ry = BitConverter.ToInt32(strowData, 4);
        int rz = BitConverter.ToInt32(strowData, 8);
        return new Vector3(
            pos.X + rx / 16.0f,
            pos.Y + ry / 16.0f,
            pos.Z + rz / 16.0f);
    }

    private static bool ShouldFlipWinding(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 n0, Vector3 n1, Vector3 n2)
    {
        var faceNormal = Vector3.Cross(p1 - p0, p2 - p0);
        if (faceNormal.LengthSquared() < 1e-12f)
            return false; // degenerate triangle
        var avgVertexNormal = n0 + n1 + n2;
        return Vector3.Dot(faceNormal, avgVertexNormal) < 0;
    }

    private static void FixWinding(ref VERTEX_SKINNED v0, ref VERTEX_SKINNED v1, ref VERTEX_SKINNED v2)
    {
        if (ShouldFlipWinding(v0.Geometry.Position, v1.Geometry.Position, v2.Geometry.Position,
                              v0.Geometry.Normal, v1.Geometry.Normal, v2.Geometry.Normal))
            (v1, v2) = (v2, v1);
    }

    private static void FixWinding(ref VERTEX_RIGID v0, ref VERTEX_RIGID v1, ref VERTEX_RIGID v2)
    {
        if (ShouldFlipWinding(v0.Geometry.Position, v1.Geometry.Position, v2.Geometry.Position,
                              v0.Geometry.Normal, v1.Geometry.Normal, v2.Geometry.Normal))
            (v1, v2) = (v2, v1);
    }

    private static void ExportBallHullCollision(
        SceneBuilder scene,
        CollisionBallHull ballHull,
        NodeBuilder[]? jointNodes,
        NodeBuilder protoNode,
        string cdvName)
    {
        // Build collision materials with distinct colors
        var colMats = BuildCollisionMaterials(Math.Max((int)ballHull.MaterialsCount, 1));

        // Export balls as icosphere meshes
        for (int i = 0; i < ballHull.Balls.Length; i++)
        {
            var ball = ballHull.Balls[i];
            var center = new Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z);
            var radius = ball.Coord.W;

            var nodeName = $"{cdvName}.ball.{i}.j{ball.Joint}.mat{ball.Material}.sm{ball.ScriptMark}";
            var (positions, indices) = GenerateIcosphere(center, radius, 2);

            var colMat = ball.Material < colMats.Length ? colMats[ball.Material] : colMats[0];
            var gltfMesh = new MESH_COL(nodeName);
            var primBuilder = gltfMesh.UsePrimitive(colMat);

            for (int t = 0; t < indices.Length; t += 3)
            {
                var v0 = new VERTEX_COL(new VertexPosition(positions[indices[t]]), new VertexColor1Texture1(Vector4.One, Vector2.Zero));
                var v1 = new VERTEX_COL(new VertexPosition(positions[indices[t + 1]]), new VertexColor1Texture1(Vector4.One, Vector2.Zero));
                var v2 = new VERTEX_COL(new VertexPosition(positions[indices[t + 2]]), new VertexColor1Texture1(Vector4.One, Vector2.Zero));
                primBuilder.AddTriangle(v0, v1, v2);
            }

            var parentNode = (jointNodes != null && ball.Joint < jointNodes.Length)
                ? jointNodes[ball.Joint] : protoNode;
            var meshNode = parentNode.CreateNode(nodeName);
            scene.AddRigidMesh(gltfMesh, meshNode);
        }

        // Export hulls as convex meshes from plane intersections
        for (int i = 0; i < ballHull.Meshes.Length; i++)
        {
            var hull = ballHull.Meshes[i];
            if (hull.Planes.Length == 0) continue;

            var nodeName = $"{cdvName}.hull.{i}.j{hull.Joint}.sm{hull.ScriptMark}";
            var hullResult = ConvexHullBuilder.Build(hull.Planes);
            if (hullResult.Vertices == null || hullResult.TriangleIndices == null) continue;
            var positions = hullResult.Vertices;
            var triIndices = hullResult.TriangleIndices;
            var facePlaneIndices = hullResult.FacePlaneIndices;

            var gltfMesh = new MESH_COL(nodeName);

            // Each triangle gets the material of its originating plane
            for (int t = 0; t < triIndices.Length; t += 3)
            {
                int planeIdx = facePlaneIndices[t / 3];
                byte matIdx = planeIdx < hull.Materials.Length ? hull.Materials[planeIdx] : (byte)0;
                var colMat = matIdx < colMats.Length ? colMats[matIdx] : colMats[0];
                var primBuilder = gltfMesh.UsePrimitive(colMat);

                var v0 = new VERTEX_COL(new VertexPosition(positions[triIndices[t]]), new VertexColor1Texture1(Vector4.One, Vector2.Zero));
                var v1 = new VERTEX_COL(new VertexPosition(positions[triIndices[t + 1]]), new VertexColor1Texture1(Vector4.One, Vector2.Zero));
                var v2 = new VERTEX_COL(new VertexPosition(positions[triIndices[t + 2]]), new VertexColor1Texture1(Vector4.One, Vector2.Zero));
                primBuilder.AddTriangle(v0, v1, v2);
            }

            var parentNode = (jointNodes != null && hull.Joint < jointNodes.Length)
                ? jointNodes[hull.Joint] : protoNode;
            var meshNode = parentNode.CreateNode(nodeName);
            scene.AddRigidMesh(gltfMesh, meshNode);
        }
    }

    private static void ExportEntities(
        SceneBuilder scene,
        List<GowEntityData> entities,
        NodeBuilder protoNode,
        NodeBuilder[]? jointNodes,
        string instanceName)
    {
        for (int i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            var nodeName = EncodeEntityNodeName(entity, i, instanceName);

            // Parent to joint node if entity has a JointID, otherwise to prototype node
            var parentNode = (jointNodes != null && entity.JointID > 0 && entity.JointID < jointNodes.Length)
                ? jointNodes[entity.JointID]
                : protoNode;

            var entityNode = parentNode.CreateNode(nodeName);

            // Set transform from entity matrix
            if (Matrix4x4.Decompose(entity.Matrix, out var scale, out var rotation, out var translation))
            {
                entityNode.LocalTransform = new SharpGLTF.Transforms.AffineTransform(
                    scale, rotation, translation);
            }
            else
            {
                // Fallback: use translation only
                entityNode.LocalTransform = new SharpGLTF.Transforms.AffineTransform(
                    Vector3.One, Quaternion.Identity, entity.Position);
            }

            // No mesh — entity nodes are empty (empties in Blender)
        }
    }

    public static string EncodeEntityNodeName(GowEntityData entity, int index, string instanceName)
    {
        var name = entity.Name.Replace('.', '_').Replace(' ', '_');
        if (string.IsNullOrEmpty(name)) name = $"entity{index}";
        return $"{name}.entity.{index}.t{(int)entity.Type}.uid{entity.UniqueId}.vol{entity.VolumeID}.pol{entity.Policy}.j{entity.JointID}";
    }

    private static MaterialBuilder[] BuildCollisionMaterials(int count)
    {
        var mats = new MaterialBuilder[count];
        // Distinct colors for collision materials
        var colors = new[]
        {
            new Vector4(1, 0, 1, 0.5f), new Vector4(0, 1, 1, 0.5f),
            new Vector4(1, 1, 0, 0.5f), new Vector4(1, 0.5f, 0, 0.5f),
            new Vector4(0.5f, 0, 1, 0.5f), new Vector4(0, 1, 0.5f, 0.5f),
            new Vector4(1, 0, 0.5f, 0.5f), new Vector4(0.5f, 1, 0, 0.5f),
        };

        for (int i = 0; i < count; i++)
        {
            var color = colors[i % colors.Length];
            mats[i] = new MaterialBuilder($"col_mat_{i}")
                .WithMetallicRoughnessShader()
                .WithMetallicRoughness(0f, 1f)
                .WithBaseColor(color)
                .WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);
        }

        return mats;
    }

    private static (Vector3[] positions, int[] indices) GenerateIcosphere(Vector3 center, float radius, int subdivisions)
    {
        // Start with icosahedron vertices
        float t = (1.0f + MathF.Sqrt(5.0f)) / 2.0f;
        var verts = new List<Vector3>
        {
            Vector3.Normalize(new Vector3(-1, t, 0)),
            Vector3.Normalize(new Vector3(1, t, 0)),
            Vector3.Normalize(new Vector3(-1, -t, 0)),
            Vector3.Normalize(new Vector3(1, -t, 0)),
            Vector3.Normalize(new Vector3(0, -1, t)),
            Vector3.Normalize(new Vector3(0, 1, t)),
            Vector3.Normalize(new Vector3(0, -1, -t)),
            Vector3.Normalize(new Vector3(0, 1, -t)),
            Vector3.Normalize(new Vector3(t, 0, -1)),
            Vector3.Normalize(new Vector3(t, 0, 1)),
            Vector3.Normalize(new Vector3(-t, 0, -1)),
            Vector3.Normalize(new Vector3(-t, 0, 1)),
        };

        var tris = new List<int>
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
            1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
            4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };

        // Subdivide
        for (int s = 0; s < subdivisions; s++)
        {
            var midCache = new Dictionary<long, int>();
            var newTris = new List<int>();

            int GetMidpoint(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (midCache.TryGetValue(key, out int idx)) return idx;
                var mid = Vector3.Normalize((verts[a] + verts[b]) * 0.5f);
                idx = verts.Count;
                verts.Add(mid);
                midCache[key] = idx;
                return idx;
            }

            for (int i = 0; i < tris.Count; i += 3)
            {
                int v0 = tris[i], v1 = tris[i + 1], v2 = tris[i + 2];
                int m01 = GetMidpoint(v0, v1);
                int m12 = GetMidpoint(v1, v2);
                int m20 = GetMidpoint(v2, v0);

                newTris.AddRange(new[] { v0, m01, m20, v1, m12, m01, v2, m20, m12, m01, m12, m20 });
            }

            tris = newTris;
        }

        // Scale and translate
        var positions = verts.Select(v => center + v * radius).ToArray();
        return (positions, tris.ToArray());
    }


    private static Vector4 ClampColor(Vector4 color)
    {
        // Colors are already parsed as 0.0-1.0 floats by FixedPoint.ColorBytesToFloat
        return new Vector4(
            Math.Clamp(color.X, 0f, 1f),
            Math.Clamp(color.Y, 0f, 1f),
            Math.Clamp(color.Z, 0f, 1f),
            Math.Clamp(color.W, 0f, 1f));
    }

    private static byte[] EncodePng(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // PNG signature
        bw.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        // IHDR
        WriteChunk(bw, "IHDR", writer =>
        {
            writer.Write(BSwap(width));
            writer.Write(BSwap(height));
            writer.Write((byte)8);  // bit depth
            writer.Write((byte)6);  // RGBA
            writer.Write((byte)0);  // compression
            writer.Write((byte)0);  // filter
            writer.Write((byte)0);  // interlace
        });

        // IDAT - compress the raw scanlines with filter byte 0 (None) per row
        byte[] rawData;
        using (var rawMs = new MemoryStream())
        {
            for (int y = 0; y < height; y++)
            {
                rawMs.WriteByte(0); // filter: None
                rawMs.Write(rgba, y * width * 4, width * 4);
            }
            rawData = rawMs.ToArray();
        }

        byte[] compressedData;
        using (var compMs = new MemoryStream())
        {
            // zlib header
            compMs.WriteByte(0x78);
            compMs.WriteByte(0x01);
            using (var deflate = new DeflateStream(compMs, CompressionLevel.Fastest, leaveOpen: true))
            {
                deflate.Write(rawData);
            }
            // Adler-32 checksum
            uint adler = Adler32(rawData);
            compMs.WriteByte((byte)(adler >> 24));
            compMs.WriteByte((byte)(adler >> 16));
            compMs.WriteByte((byte)(adler >> 8));
            compMs.WriteByte((byte)(adler));
            compressedData = compMs.ToArray();
        }

        WriteChunk(bw, "IDAT", writer => writer.Write(compressedData));

        // IEND
        WriteChunk(bw, "IEND", _ => { });

        return ms.ToArray();
    }

    private static void WriteChunk(BinaryWriter bw, string type, Action<BinaryWriter> writeData)
    {
        using var dataMs = new MemoryStream();
        using (var dataBw = new BinaryWriter(dataMs, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writeData(dataBw);
        }
        var data = dataMs.ToArray();
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);

        bw.Write(BSwap(data.Length));
        bw.Write(typeBytes);
        bw.Write(data);

        // CRC32 over type + data
        uint crc = Crc32(typeBytes, data);
        bw.Write(BSwap((int)crc));
    }

    private static int BSwap(int value)
    {
        return ((value >> 24) & 0xFF)
             | ((value >> 8) & 0xFF00)
             | ((value << 8) & 0xFF0000)
             | ((value << 24));
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        foreach (byte d in data)
        {
            a = (a + d) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }

    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint Crc32(byte[] typeBytes, byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in typeBytes)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (byte b in data)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }
}
