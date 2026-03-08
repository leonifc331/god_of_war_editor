using System.Numerics;
using System.Text.RegularExpressions;
using GowEditor.Core.Import;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Core.Replace;

public static class ModelReplacer
{
    public struct ReplaceResult
    {
        public Mesh NewMeshData;
        public List<string> Warnings;
        public Dictionary<string, CollisionBallHull>? ReplacedCollisions;
        public List<EntityUpdate>? EntityUpdates;
    }

    public struct EntityUpdate
    {
        public ushort UniqueId;
        public Matrix4x4? NewMatrix;
        public bool IsRemoved;
    }

    public struct EntityNodeInfo
    {
        public int Index;
        public ushort TypeId;
        public ushort UniqueId;
        public short VolumeId;
        public ushort Policy;
        public ushort JointId;
    }

    public struct ReplaceOptions
    {
        public bool[]? ReplaceTextures;
        public TextureImportMode TextureMode;
        public bool ReplaceCullSphere;
    }

    public struct GltfReplacePreview
    {
        public MaterialSlot[] Slots;
    }

    public struct MaterialSlot
    {
        public string OriginalName;
        public int OriginalIndex;
        public string GltfMaterialName;  // matched GLTF material name ("" if no match)
        public bool ReplaceTexture;
        public bool HasGltfTexture;
    }

    public struct GowPrimitiveInfo
    {
        public ushort MaterialId;
        public ushort TypeId;      // 0x1D=static, 0x0E=dynamic
        public uint Flags;         // RenTriParm._Flags
        public uint FlagsMask;     // RenTriParm._FlagsMask
        public bool HasNormals;    // True if original prim had normals (no .nonorm suffix)
        public bool HasUV;         // True if original prim rendered with UVs (no .nouv suffix)
    }

    public struct MeshNodeInfo
    {
        public int PartIndex;
        public int GroupIndex;     // LOD level, 0 = highest detail
        public int JointLocalIndex; // -1 = not split, 0+ = local index into JointMap
        public GowPrimitiveInfo PrimInfo;
    }

    public struct CollisionNodeInfo
    {
        public string CdvName;
        public bool IsBall;
        public int Index;
        public int Joint;
        public int MaterialIndex; // balls only
        public int ScriptMark;
    }

    // Pattern: {meshName}.part.{N}[.lod.{M}].mat.{matId}.{dynamic|static}[.j{J}].flags{hex}[.mask{hex}][.nonorm][.nouv][.NNN]
    // Blender may append .001/.002/.003 suffixes when duplicating — tolerated at the end
    private static readonly Regex MeshNodeRegex = new(
        @"\.part\.(\d+)(?:\.lod\.(\d+))?\.mat\.(\d+)\.(dynamic|static)(?:\.j(\d+))?\.flags([0-9A-Fa-f]{8})(?:\.mask([0-9A-Fa-f]{8}))?(\.nonorm)?(\.nouv)?(?:\.\d+)?$",
        RegexOptions.Compiled);

    // Collision node patterns: {cdvName}.ball.{idx}.j{joint}.mat{matIdx}.sm{scriptMark}[.NNN]
    //                          {cdvName}.hull.{idx}.j{joint}.sm{scriptMark}[.NNN]
    private static readonly Regex CollisionBallRegex = new(
        @"^(.+)\.ball\.(\d+)\.j(\d+)\.mat(\d+)\.sm(\d+)(?:\.\d+)?$",
        RegexOptions.Compiled);
    private static readonly Regex CollisionHullRegex = new(
        @"^(.+)\.hull\.(\d+)\.j(\d+)\.sm(\d+)(?:\.\d+)?$",
        RegexOptions.Compiled);

    // Entity node pattern: {name}.entity.{idx}.t{type}.uid{uid}.vol{vol}.pol{pol}.j{joint}[.NNN]
    private static readonly Regex EntityNodeRegex = new(
        @"\.entity\.(\d+)\.t(\d+)\.uid(\d+)\.vol(-?\d+)\.pol(\d+)\.j(\d+)(?:\.\d+)?$",
        RegexOptions.Compiled);

    // Strip Blender's .001/.002/... duplicate suffix from material names
    private static readonly Regex BlenderSuffixRegex = new(@"\.\d{3}$", RegexOptions.Compiled);

    private static string StripBlenderSuffix(string name)
    {
        return BlenderSuffixRegex.Replace(name, "");
    }

    // Build mapping: GOW material index → GLTF material index
    // Matches by name (stripping Blender suffixes), then fills remaining by index
    private static Dictionary<int, int> BuildGltfMaterialMap(GltfImportData gltfData, GowModel model)
    {
        var result = new Dictionary<int, int>();
        var usedGltf = new HashSet<int>();

        // Pass 1: exact name match (after stripping Blender suffix)
        for (int gi = 0; gi < gltfData.Materials.Count; gi++)
        {
            var gltfName = StripBlenderSuffix(gltfData.Materials[gi].Name);
            for (int mi = 0; mi < model.Materials.Count; mi++)
            {
                if (result.ContainsKey(mi)) continue;
                var gowName = model.Materials[mi]?.Metadata.Name ?? "";
                if (string.Equals(gowName, gltfName, StringComparison.OrdinalIgnoreCase))
                {
                    result[mi] = gi;
                    usedGltf.Add(gi);
                    break;
                }
            }
        }

        // Pass 2: for unmatched GOW materials, assign remaining GLTF materials by index
        for (int mi = 0; mi < model.Materials.Count; mi++)
        {
            if (result.ContainsKey(mi)) continue;
            // Find first unmatched GLTF material
            for (int gi = 0; gi < gltfData.Materials.Count; gi++)
            {
                if (!usedGltf.Contains(gi))
                {
                    result[mi] = gi;
                    usedGltf.Add(gi);
                    break;
                }
            }
        }

        return result;
    }

    public static MeshNodeInfo? ParseMeshNodeName(string name)
    {
        var match = MeshNodeRegex.Match(name);
        if (!match.Success)
            return null;

        int partIdx = int.Parse(match.Groups[1].Value);
        int groupIdx = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
        ushort matId = ushort.Parse(match.Groups[3].Value);
        bool isDynamic = match.Groups[4].Value == "dynamic";
        int jointLocalIdx = match.Groups[5].Success ? int.Parse(match.Groups[5].Value) : -1;
        uint flags = Convert.ToUInt32(match.Groups[6].Value, 16);
        uint flagsMask = match.Groups[7].Success
            ? Convert.ToUInt32(match.Groups[7].Value, 16)
            : 0xFFFFFFFF;
        bool hasNormals = !match.Groups[8].Success; // .nonorm absent = has normals
        bool hasUV = !match.Groups[9].Success;     // .nouv absent = has UVs

        return new MeshNodeInfo
        {
            PartIndex = partIdx,
            GroupIndex = groupIdx,
            JointLocalIndex = jointLocalIdx,
            PrimInfo = new GowPrimitiveInfo
            {
                MaterialId = matId,
                TypeId = isDynamic ? (ushort)0x0E : (ushort)0x1D,
                Flags = flags,
                FlagsMask = flagsMask,
                HasNormals = hasNormals,
                HasUV = hasUV,
            }
        };
    }

    public static CollisionNodeInfo? ParseCollisionNodeName(string name)
    {
        var ballMatch = CollisionBallRegex.Match(name);
        if (ballMatch.Success)
        {
            return new CollisionNodeInfo
            {
                CdvName = ballMatch.Groups[1].Value,
                IsBall = true,
                Index = int.Parse(ballMatch.Groups[2].Value),
                Joint = int.Parse(ballMatch.Groups[3].Value),
                MaterialIndex = int.Parse(ballMatch.Groups[4].Value),
                ScriptMark = int.Parse(ballMatch.Groups[5].Value),
            };
        }

        var hullMatch = CollisionHullRegex.Match(name);
        if (hullMatch.Success)
        {
            return new CollisionNodeInfo
            {
                CdvName = hullMatch.Groups[1].Value,
                IsBall = false,
                Index = int.Parse(hullMatch.Groups[2].Value),
                Joint = int.Parse(hullMatch.Groups[3].Value),
                MaterialIndex = 0,
                ScriptMark = int.Parse(hullMatch.Groups[4].Value),
            };
        }

        return null;
    }

    public static EntityNodeInfo? ParseEntityNodeName(string name)
    {
        var match = EntityNodeRegex.Match(name);
        if (!match.Success)
            return null;

        return new EntityNodeInfo
        {
            Index = int.Parse(match.Groups[1].Value),
            TypeId = ushort.Parse(match.Groups[2].Value),
            UniqueId = ushort.Parse(match.Groups[3].Value),
            VolumeId = short.Parse(match.Groups[4].Value),
            Policy = ushort.Parse(match.Groups[5].Value),
            JointId = ushort.Parse(match.Groups[6].Value),
        };
    }

    public static GltfReplacePreview PreviewReplace(string gltfPath, GowModel model)
    {
        var gltfData = GltfParser.Parse(gltfPath);
        var gltfMatMap = BuildGltfMaterialMap(gltfData, model);
        var slots = new MaterialSlot[model.Materials.Count];

        for (int i = 0; i < model.Materials.Count; i++)
        {
            var mat = model.Materials[i];
            bool hasGltfTexture = false;
            string gltfMatName = "";

            if (gltfMatMap.TryGetValue(i, out int gltfIdx))
            {
                gltfMatName = gltfData.Materials[gltfIdx].Name;
                int texIdx = gltfData.Materials[gltfIdx].TextureIndex;
                hasGltfTexture = texIdx >= 0 && texIdx < gltfData.Textures.Count
                    && gltfData.Textures[texIdx].PixelsRGBA.Length > 0;
            }

            slots[i] = new MaterialSlot
            {
                OriginalName = mat?.Metadata.Name ?? $"material_{i}",
                OriginalIndex = i,
                GltfMaterialName = gltfMatName,
                ReplaceTexture = hasGltfTexture,
                HasGltfTexture = hasGltfTexture,
            };
        }

        return new GltfReplacePreview { Slots = slots };
    }

    public struct CollisionReplaceResult
    {
        public Dictionary<string, CollisionBallHull> ReplacedCollisions;
        public List<string> Warnings;
    }

    public static CollisionReplaceResult ReplaceCollisionOnly(
        GowGameObjectPrototype prototype,
        string gltfFilePath)
    {
        var warnings = new List<string>();
        var gltfData = GltfParser.Parse(gltfFilePath);

        var collisionNodes = new Dictionary<string, List<(GltfPrimitiveData prim, CollisionNodeInfo info, GltfNodeData node)>>();
        foreach (var node in gltfData.Nodes)
        {
            var colInfo = ParseCollisionNodeName(node.Name);
            if (colInfo == null) continue;
            if (node.MeshIndex < 0 || node.MeshIndex >= gltfData.Meshes.Count) continue;

            var info = colInfo.Value;
            if (!collisionNodes.ContainsKey(info.CdvName))
                collisionNodes[info.CdvName] = new List<(GltfPrimitiveData, CollisionNodeInfo, GltfNodeData)>();

            var gltfMesh = gltfData.Meshes[node.MeshIndex];
            foreach (var gltfPrim in gltfMesh.Primitives)
                collisionNodes[info.CdvName].Add((gltfPrim, info, node));
        }

        var replacedCollisions = new Dictionary<string, CollisionBallHull>();

        foreach (var (cdvName, nodeList) in collisionNodes)
        {
            CollisionBallHull? origBallHull = null;
            foreach (var coll in prototype.Collisions)
            {
                if (coll?.Metadata.Name == cdvName && coll.Shape is CollisionBallHull bh)
                {
                    origBallHull = bh;
                    break;
                }
            }

            var newBallHull = RebuildBallHull(nodeList, gltfData, origBallHull, warnings, cdvName);
            replacedCollisions[cdvName] = newBallHull;
        }

        if (replacedCollisions.Count == 0)
            warnings.Add("No collision nodes found in GLTF (expected nodes named CDV_NAME.ball.* or CDV_NAME.hull.*)");

        return new CollisionReplaceResult
        {
            ReplacedCollisions = replacedCollisions,
            Warnings = warnings,
        };
    }

    public static ReplaceResult Replace(
        Mesh originalMesh,
        GowModel model,
        GowGameObjectPrototype prototype,
        string gltfFilePath,
        ReplaceOptions? options = null)
    {
        var warnings = new List<string>();
        var gltfData = GltfParser.Parse(gltfFilePath);

        // Parse GLTF node names to find primitives, using node→mesh references
        // Each exported primitive becomes a GLTF node with encoded name referencing a mesh
        var primsByPartGroup = new Dictionary<(int part, int group), List<(GltfPrimitiveData prim, MeshNodeInfo info)>>();

        // First try node-based matching (handles skinned meshes where node name != mesh name)
        foreach (var node in gltfData.Nodes)
        {
            var parsed = ParseMeshNodeName(node.Name);
            if (parsed == null) continue;
            if (node.MeshIndex < 0 || node.MeshIndex >= gltfData.Meshes.Count) continue;

            var nodeInfo = parsed.Value;
            var key = (nodeInfo.PartIndex, nodeInfo.GroupIndex);

            if (!primsByPartGroup.ContainsKey(key))
                primsByPartGroup[key] = new List<(GltfPrimitiveData, MeshNodeInfo)>();

            var gltfMesh = gltfData.Meshes[node.MeshIndex];
            foreach (var gltfPrim in gltfMesh.Primitives)
                primsByPartGroup[key].Add((gltfPrim, nodeInfo));
        }

        // Fallback: also check mesh names directly (for GLTFs exported without node structure)
        if (primsByPartGroup.Count == 0)
        {
            foreach (var gltfMesh in gltfData.Meshes)
            {
                var parsed = ParseMeshNodeName(gltfMesh.Name);
                if (parsed == null)
                {
                    warnings.Add($"Skipping mesh '{gltfMesh.Name}': name doesn't match expected pattern");
                    continue;
                }

                var nodeInfo = parsed.Value;
                var key = (nodeInfo.PartIndex, nodeInfo.GroupIndex);

                if (!primsByPartGroup.ContainsKey(key))
                    primsByPartGroup[key] = new List<(GltfPrimitiveData, MeshNodeInfo)>();

                foreach (var gltfPrim in gltfMesh.Primitives)
                    primsByPartGroup[key].Add((gltfPrim, nodeInfo));
            }
        }

        // Validate: every original part/group with exportable geometry must have GLTF data
        for (int p = 0; p < originalMesh.Parts.Length; p++)
        {
            for (int g = 0; g < originalMesh.Parts[p].Groups.Length; g++)
            {
                bool origHasExportableGeometry = originalMesh.Parts[p].Groups[g].Primitives
                    .Any(prim => prim.Vertices.Length > 0 && prim.Indices.Length > 0
                        && prim.Vertices.Any(v => v.Position != System.Numerics.Vector3.Zero));
                if (origHasExportableGeometry && !primsByPartGroup.ContainsKey((p, g)))
                    throw new InvalidDataException(
                        $"No GLTF mesh data found for part {p}, group {g}. " +
                        $"Expected mesh names matching: *.part.{p}{(g > 0 ? $".lod.{g}" : "")}.mat.*");
            }
        }

        // Build new parts
        var newParts = new RenModelPart[originalMesh.Parts.Length];

        for (int p = 0; p < originalMesh.Parts.Length; p++)
        {
            var origPart = originalMesh.Parts[p];
            var newGroups = new RenPartDetailSet[origPart.Groups.Length];

            for (int g = 0; g < origPart.Groups.Length; g++)
            {
                var origGroup = origPart.Groups[g];

                if (!primsByPartGroup.TryGetValue((p, g), out var gltfPrims))
                {
                    // No GLTF data — preserve original primitives (degenerate or unexportable geometry)
                    newGroups[g] = origGroup;
                    continue;
                }

                var renPrimList = new List<RenTriParm>();
                var bboxList = new List<BoundingBox>();

                // Group joint-split nodes: nodes with same (matId, typeId, flags, flagsMask) but different .j{N}
                // should be merged back into a single RenTriParm
                var jointSplitGroups = new Dictionary<(ushort matId, ushort typeId, uint flags, uint flagsMask),
                    List<(GltfPrimitiveData prim, MeshNodeInfo info)>>();
                var nonSplitPrims = new List<(GltfPrimitiveData prim, MeshNodeInfo info)>();

                foreach (var (prim, info) in gltfPrims)
                {
                    if (info.JointLocalIndex >= 0)
                    {
                        var primKey = (info.PrimInfo.MaterialId, info.PrimInfo.TypeId, info.PrimInfo.Flags, info.PrimInfo.FlagsMask);
                        if (!jointSplitGroups.ContainsKey(primKey))
                            jointSplitGroups[primKey] = new List<(GltfPrimitiveData, MeshNodeInfo)>();
                        jointSplitGroups[primKey].Add((prim, info));
                    }
                    else
                    {
                        nonSplitPrims.Add((prim, info));
                    }
                }

                // Process joint-split groups: merge sub-meshes back into single prims
                foreach (var (primKey, splitParts) in jointSplitGroups)
                {
                    var newPrim = MergeJointSplitPrims(splitParts, origGroup, primKey);

                    // Preserve STROW from original
                    var origPrimForStrow = origGroup.Primitives
                        .FirstOrDefault(op => op._uMaterialID == primKey.matId);
                    if (origPrimForStrow?.StrowBlocks != null && origPrimForStrow.StrowBlocks.Count > 0)
                        newPrim.StrowBlocks = origPrimForStrow.StrowBlocks;

                    // If merged JointMap exceeds VU1 limit, split into multiple prims
                    if (newPrim.JointMaps.Length > 0 && newPrim.JointMaps[0].Length > SkinningReducer.MAX_JOINT_MAP_SIZE)
                    {
                        var skinning = new SkinningReducer.VertexSkinning[newPrim.Vertices.Length];
                        var jm = newPrim.JointMaps[0];
                        for (int vi = 0; vi < newPrim.Vertices.Length; vi++)
                        {
                            var v = newPrim.Vertices[vi];
                            int gj1 = v.JointIndex1 < jm.Length ? (int)jm[v.JointIndex1] : 0;
                            int gj2 = v.JointIndex2 < jm.Length ? (int)jm[v.JointIndex2] : 0;
                            skinning[vi] = new SkinningReducer.VertexSkinning
                                { SkeletonJoint1 = gj1, SkeletonJoint2 = gj2, Weight = v.Weight };
                        }
                        var splitIndices = SkinningReducer.SplitIndicesByJointLimit(newPrim.Indices, skinning);
                        foreach (var subIndices in splitIndices)
                        {
                            var subPrim = SplitRenTriParm(newPrim, subIndices, skinning);
                            renPrimList.Add(subPrim);
                            var subPositions = subPrim.Vertices.Select(v => v.Position).ToArray();
                            bboxList.Add(GltfImporter.CalculateBoundingSphere(subPositions));
                        }
                    }
                    else
                    {
                        renPrimList.Add(newPrim);
                        var positions = newPrim.Vertices.Select(v => v.Position).ToArray();
                        bboxList.Add(GltfImporter.CalculateBoundingSphere(positions));
                    }

                }

                // Process non-split prims normally
                foreach (var (prim, info) in nonSplitPrims)
                {
                    bool isSkinned = prim.JointIndices.Length > 0 && prim.JointWeights.Length > 0;

                    if (isSkinned)
                    {
                        var skinning = new SkinningReducer.VertexSkinning[prim.Positions.Length];
                        for (int v = 0; v < prim.Positions.Length; v++)
                            skinning[v] = SkinningReducer.ReduceSkinning(prim.JointIndices[v], prim.JointWeights[v]);

                        var splitIndices = SkinningReducer.SplitIndicesByJointLimit(prim.Indices, skinning);
                        foreach (var subIndices in splitIndices)
                        {
                            var subPrim = GltfImporter.SplitPrimitiveByIndices(prim, subIndices);
                            renPrimList.Add(GltfImporter.CreateRenTriParm(
                                subPrim, info.PrimInfo.MaterialId, info.PrimInfo.TypeId, info.PrimInfo.Flags, info.PrimInfo.FlagsMask, info.PrimInfo.HasNormals, info.PrimInfo.HasUV));
                            bboxList.Add(GltfImporter.CalculateBoundingSphere(subPrim.Positions));
                        }
                    }
                    else
                    {
                        var newPrim = GltfImporter.CreateRenTriParm(
                            prim, info.PrimInfo.MaterialId, info.PrimInfo.TypeId, info.PrimInfo.Flags, info.PrimInfo.FlagsMask, info.PrimInfo.HasNormals, info.PrimInfo.HasUV);

                        var origPrim = origGroup.Primitives
                            .FirstOrDefault(op => op._uMaterialID == info.PrimInfo.MaterialId);
                        if (origPrim != null)
                        {
                            if (newPrim.JointMaps.Length == 0 && origPrim.JointMaps.Length > 0)
                                newPrim.JointMaps = origPrim.JointMaps;
                            if (origPrim.StrowBlocks != null && origPrim.StrowBlocks.Count > 0)
                                newPrim.StrowBlocks = origPrim.StrowBlocks;
                        }

                        renPrimList.Add(newPrim);
                        bboxList.Add(GltfImporter.CalculateBoundingSphere(prim.Positions));
                    }
                }

                // Sort primitives to match original ordering by materialId
                // Build per-materialId ordered queue from original primitive sequence.
                // This preserves the exact interleaved order of materials (e.g., mat9,mat9,...,mat8,...,mat3,mat8,mat9,mat3)
                // by assigning each new prim of a given material the next available original index for that material.
                var origMatIndices = new Dictionary<ushort, Queue<int>>();
                for (int oi = 0; oi < origGroup.Primitives.Length; oi++)
                {
                    var matId = origGroup.Primitives[oi]._uMaterialID;
                    if (!origMatIndices.ContainsKey(matId))
                        origMatIndices[matId] = new Queue<int>();
                    origMatIndices[matId].Enqueue(oi);
                }
                var sortKeys = new int[renPrimList.Count];
                // Track how many extra prims per material exceed original count
                var matExtraCount = new Dictionary<ushort, int>();
                for (int i = 0; i < renPrimList.Count; i++)
                {
                    var matId = renPrimList[i]._uMaterialID;
                    if (origMatIndices.TryGetValue(matId, out var queue) && queue.Count > 0)
                    {
                        sortKeys[i] = queue.Dequeue();
                    }
                    else
                    {
                        // Extra prim beyond original count: place after all original prims of this material
                        // Find last original index for this material
                        int lastIdx = -1;
                        for (int oi = origGroup.Primitives.Length - 1; oi >= 0; oi--)
                        {
                            if (origGroup.Primitives[oi]._uMaterialID == matId) { lastIdx = oi; break; }
                        }
                        matExtraCount.TryGetValue(matId, out int extra);
                        sortKeys[i] = (lastIdx >= 0 ? lastIdx : origGroup.Primitives.Length) * 1000 + 500 + extra;
                        matExtraCount[matId] = extra + 1;
                    }
                }
                var sortedIndices = Enumerable.Range(0, renPrimList.Count)
                    .OrderBy(i => sortKeys[i])
                    .ToArray();
                var sortedPrims = sortedIndices.Select(i => renPrimList[i]).ToArray();
                var sortedBboxes = sortedIndices.Select(i => bboxList[i]).ToArray();

                newGroups[g] = new RenPartDetailSet
                {
                    _fMaxZ = origGroup._fMaxZ,
                    _uNumPrims = (uint)sortedPrims.Length,
                    _uFlags = origGroup._uFlags,
                    Primitives = sortedPrims,
                    BoundingBoxes = origGroup.HasBbox ? sortedBboxes : Array.Empty<BoundingBox>(),
                };
            }

            newParts[p] = new RenModelPart
            {
                _uNumParents = origPart._uNumParents,
                JointId = origPart.JointId,
                Groups = newGroups,
            };
        }

        // Cull sphere replacement for non-BVH meshes (bit 0x10 = BVH sphere tree)
        var opts2 = options ?? new ReplaceOptions();
        MeshVector[] newVectors;
        if (opts2.ReplaceCullSphere && (originalMesh.Flags & 0x10) == 0)
        {
            // Collect all vertex positions from new geometry
            var allPositions = new List<Vector3>();
            foreach (var part in newParts)
            {
                foreach (var group in part.Groups)
                {
                    foreach (var prim in group.Primitives)
                    {
                        foreach (var v in prim.Vertices)
                            allPositions.Add(v.Position);
                    }
                }
            }

            // Transform to BaseBoneIndex bone-local space using inverse bind pose
            var cullPositions = allPositions.ToArray();
            if (prototype.Skeleton != null && prototype.Skeleton.InverseBindPose.Length > (int)originalMesh.BaseBoneIndex)
            {
                var invBind = prototype.Skeleton.InverseBindPose[(int)originalMesh.BaseBoneIndex];
                for (int i = 0; i < cullPositions.Length; i++)
                    cullPositions[i] = Vector3.Transform(cullPositions[i], invBind);
            }

            var cullSphere = GltfImporter.CalculateBoundingSphere(cullPositions);
            newVectors = new[]
            {
                new MeshVector
                {
                    PartIndex = -1,
                    InstanceIndex = 0,
                    Radius = cullSphere.Size,
                    X = cullSphere.Pos.X,
                    Y = cullSphere.Pos.Y,
                    Z = cullSphere.Pos.Z,
                }
            };
            warnings.Add("Replaced cull sphere from new geometry");
        }
        else
        {
            // Preserve original vectors (cull spheres for animations / BVH for static)
            newVectors = originalMesh.Vectors ?? Array.Empty<MeshVector>();
        }

        var newMesh = new Mesh
        {
            Magic = originalMesh.Magic,
            PartsCount = originalMesh.PartsCount,
            TotalTriangles = 0,  // Recomputed by Marshal()
            TotalVertices = 0,   // Recomputed by Marshal()
            TotalStrips = 0,     // Recomputed by Marshal()
            VectorsCount = (uint)newVectors.Length,
            Pad1c = originalMesh.Pad1c,
            Flags = originalMesh.Flags,
            Pad24 = originalMesh.Pad24,
            SkeletonJointsCount = originalMesh.SkeletonJointsCount,
            BlendJointsCount = originalMesh.BlendJointsCount,
            Unk30 = originalMesh.Unk30,
            BaseBoneIndex = originalMesh.BaseBoneIndex,
            RootJointName = originalMesh.RootJointName,
            Parts = newParts,
            Vectors = newVectors,
            BlendJoints = originalMesh.BlendJoints,
            CustomAttributes = originalMesh.CustomAttributes,
        };

        // Texture replacement
        var opts = options ?? new ReplaceOptions();
        if (opts.ReplaceTextures != null)
        {
            bool usePalette = opts.TextureMode == TextureImportMode.Palette256;
            var gltfMatMap = BuildGltfMaterialMap(gltfData, model);

            for (int i = 0; i < model.Materials.Count; i++)
            {
                if (i >= opts.ReplaceTextures.Length || !opts.ReplaceTextures[i])
                    continue;

                var mat = model.Materials[i];
                if (mat == null || mat.Textures.Count == 0 || mat.Textures[0] == null)
                {
                    warnings.Add($"Material {i} '{mat?.Metadata.Name}' has no texture slot, skipping texture replace");
                    continue;
                }

                if (!gltfMatMap.TryGetValue(i, out int gltfMatIdx))
                {
                    warnings.Add($"No GLTF material for '{mat.Metadata.Name}' (index {i}), skipping texture replace");
                    continue;
                }

                int gltfTexIdx = gltfData.Materials[gltfMatIdx].TextureIndex;
                if (gltfTexIdx < 0 || gltfTexIdx >= gltfData.Textures.Count)
                {
                    warnings.Add($"GLTF material {i} has no texture, skipping texture replace");
                    continue;
                }

                var gltfTex = gltfData.Textures[gltfTexIdx];
                if (gltfTex.PixelsRGBA.Length == 0)
                {
                    warnings.Add($"GLTF texture '{gltfTex.Name}' has no pixel data, skipping");
                    continue;
                }

                var gowTexture = mat.Textures[0]!;
                var gowGfx = gowTexture.Gfx.Value;
                if (gowGfx == null)
                {
                    warnings.Add($"Texture '{gowTexture.Metadata.Name}' has no GFX, skipping");
                    continue;
                }

                // Use palette mode only if the original texture actually has a palette
                bool origHasPalette = gowTexture.Pal.Value != null;
                bool useThisPalette = origHasPalette && usePalette;

                var converted = TextureConverter.ConvertRGBA(
                    gltfTex.PixelsRGBA, gltfTex.Width, gltfTex.Height,
                    gowTexture.Metadata.Name ?? $"tex{i}", useThisPalette);

                // Replace only GFX pixel data — do NOT touch TxrData (preserves flags, LOD, names)
                gowGfx.GfxData = converted.TextureGfx;
                gowGfx.Metadata.IsDirty = true;

                if (useThisPalette && converted.PaletteGfx != null)
                {
                    var gowPal = gowTexture.Pal.Value;
                    if (gowPal != null)
                    {
                        gowPal.GfxData = converted.PaletteGfx;
                        gowPal.Metadata.IsDirty = true;
                    }
                    else
                    {
                        warnings.Add($"Texture '{gowTexture.Metadata.Name}' has no palette GFX but palette conversion was used");
                    }
                }

                gowTexture.ResetTransparencyCache();

                warnings.Add($"Replaced texture for material {i} '{mat.Metadata.Name}' ({gltfTex.Width}x{gltfTex.Height})");
            }
        }

        // Scan for collision nodes
        Dictionary<string, CollisionBallHull>? replacedCollisions = null;
        var collisionNodes = new Dictionary<string, List<(GltfPrimitiveData prim, CollisionNodeInfo info, GltfNodeData node)>>();

        foreach (var node in gltfData.Nodes)
        {
            var colInfo = ParseCollisionNodeName(node.Name);
            if (colInfo == null) continue;
            if (node.MeshIndex < 0 || node.MeshIndex >= gltfData.Meshes.Count) continue;

            var info = colInfo.Value;
            if (!collisionNodes.ContainsKey(info.CdvName))
                collisionNodes[info.CdvName] = new List<(GltfPrimitiveData, CollisionNodeInfo, GltfNodeData)>();

            var gltfMesh = gltfData.Meshes[node.MeshIndex];
            foreach (var gltfPrim in gltfMesh.Primitives)
                collisionNodes[info.CdvName].Add((gltfPrim, info, node));
        }

        if (collisionNodes.Count > 0)
        {
            replacedCollisions = new Dictionary<string, CollisionBallHull>();

            foreach (var (cdvName, nodeList) in collisionNodes)
            {
                CollisionBallHull? origBallHull = null;
                foreach (var coll in prototype.Collisions)
                {
                    if (coll?.Metadata.Name == cdvName && coll.Shape is CollisionBallHull bh)
                    {
                        origBallHull = bh;
                        break;
                    }
                }

                replacedCollisions[cdvName] = RebuildBallHull(nodeList, gltfData, origBallHull, warnings, cdvName);
            }
        }

        // Scan for entity nodes
        List<EntityUpdate>? entityUpdates = null;
        foreach (var node in gltfData.Nodes)
        {
            var entityInfo = ParseEntityNodeName(node.Name);
            if (entityInfo == null) continue;

            entityUpdates ??= new List<EntityUpdate>();
            var info = entityInfo.Value;

            // Reconstruct entity matrix from GLTF node TRS
            var matrix = Matrix4x4.CreateScale(node.Scale)
                * Matrix4x4.CreateFromQuaternion(node.Rotation)
                * Matrix4x4.CreateTranslation(node.Translation);

            entityUpdates.Add(new EntityUpdate
            {
                UniqueId = info.UniqueId,
                NewMatrix = matrix,
                IsRemoved = false,
            });
        }

        return new ReplaceResult
        {
            NewMeshData = newMesh,
            Warnings = warnings,
            ReplacedCollisions = replacedCollisions,
            EntityUpdates = entityUpdates,
        };
    }

    private static RenTriParm MergeJointSplitPrims(
        List<(GltfPrimitiveData prim, MeshNodeInfo info)> splitParts,
        RenPartDetailSet origGroup,
        (ushort matId, ushort typeId, uint flags, uint flagsMask) primKey)
    {
        // Build JointMap from global joint indices encoded in node names (.j{globalIdx}).
        // Collect all unique global joints, sort them to form the JointMap.
        var globalJoints = new SortedSet<int>();
        foreach (var (_, info) in splitParts)
        {
            if (info.JointLocalIndex >= 0)
                globalJoints.Add(info.JointLocalIndex);
        }
        uint[] jointMap = globalJoints.Select(j => (uint)j).ToArray();
        var globalToLocal = new Dictionary<int, ushort>();
        for (int i = 0; i < jointMap.Length; i++)
            globalToLocal[(int)jointMap[i]] = (ushort)i;

        // Check if original prim had normals/UVs
        bool hasNormals = splitParts[0].info.PrimInfo.HasNormals;
        bool hasUV = splitParts[0].info.PrimInfo.HasUV;

        // Merge all sub-meshes
        int totalVerts = splitParts.Sum(sp => sp.prim.Positions.Length);
        int totalIndices = splitParts.Sum(sp => sp.prim.Indices.Length);

        var vertices = new Vertex[totalVerts];
        var normals = hasNormals ? new Vector3[totalVerts] : Array.Empty<Vector3>();
        var uvs = hasUV ? new Vector2[totalVerts] : Array.Empty<Vector2>();
        var colors = new Vector4[totalVerts];
        var indices = new int[totalIndices];

        int vertOffset = 0;
        int idxOffset = 0;

        foreach (var (subPrim, info) in splitParts)
        {
            ushort localJoint = globalToLocal.GetValueOrDefault(info.JointLocalIndex);

            for (int v = 0; v < subPrim.Positions.Length; v++)
            {
                vertices[vertOffset + v] = new Vertex(
                    subPrim.Positions[v], weight: 1.0f,
                    joint1: localJoint, joint2: localJoint);

                if (hasNormals)
                    normals[vertOffset + v] = v < subPrim.Normals.Length
                        ? subPrim.Normals[v] : Vector3.UnitY;

                if (hasUV)
                    uvs[vertOffset + v] = v < subPrim.UVs.Length
                        ? subPrim.UVs[v] : Vector2.Zero;

                colors[vertOffset + v] = v < subPrim.Colors.Length
                    ? SnapColorToPS2(subPrim.Colors[v]) : Vector4.One;
            }

            for (int i = 0; i < subPrim.Indices.Length; i++)
                indices[idxOffset + i] = subPrim.Indices[i] + vertOffset;

            vertOffset += subPrim.Positions.Length;
            idxOffset += subPrim.Indices.Length;
        }

        return new RenTriParm
        {
            m_uID = primKey.typeId,
            _uNumDMAChunks = 0,
            _uMaterialID = primKey.matId,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = primKey.flags,
            _FlagsMask = primKey.flagsMask,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = (ushort)(indices.Length / 3),
            _uNumVertices = (ushort)vertices.Length,
            Vertices = vertices,
            Normals = normals,
            UVs = hasUV ? new[] { uvs } : Array.Empty<Vector2[]>(),
            Colors = new[] { colors },
            Indices = indices,
            JointMaps = new[] { jointMap },
            StageToUVLayerMapping = new StageToUVMapping(),
        };
    }

    private static RenTriParm SplitRenTriParm(RenTriParm source, int[] subIndices,
        SkinningReducer.VertexSkinning[] skinning)
    {
        var usedVerts = new Dictionary<int, int>();
        var newIndices = new int[subIndices.Length];
        for (int i = 0; i < subIndices.Length; i++)
        {
            int oldIdx = subIndices[i];
            if (!usedVerts.TryGetValue(oldIdx, out int newIdx))
            {
                newIdx = usedVerts.Count;
                usedVerts[oldIdx] = newIdx;
            }
            newIndices[i] = newIdx;
        }

        int newVertCount = usedVerts.Count;
        var sortedOldIndices = usedVerts.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();

        // Collect unique global joints for new JointMap
        var globalJoints = new SortedSet<int>();
        foreach (int oldIdx in sortedOldIndices)
        {
            globalJoints.Add(skinning[oldIdx].SkeletonJoint1);
            globalJoints.Add(skinning[oldIdx].SkeletonJoint2);
        }
        uint[] newJointMap = globalJoints.Select(j => (uint)j).ToArray();
        var globalToLocal = new Dictionary<int, ushort>();
        for (int i = 0; i < newJointMap.Length; i++)
            globalToLocal[(int)newJointMap[i]] = (ushort)i;

        var newVerts = new Vertex[newVertCount];
        for (int i = 0; i < newVertCount; i++)
        {
            int oldIdx = sortedOldIndices[i];
            var s = skinning[oldIdx];
            newVerts[i] = new Vertex(
                source.Vertices[oldIdx].Position, s.Weight,
                globalToLocal[s.SkeletonJoint1], globalToLocal[s.SkeletonJoint2]);
        }

        bool hasNormals = source.Normals.Length > 0;
        bool hasUVs = source.UVs.Length > 0 && source.UVs[0].Length > 0;

        var newNormals = hasNormals
            ? sortedOldIndices.Select(i => i < source.Normals.Length ? source.Normals[i] : Vector3.UnitY).ToArray()
            : Array.Empty<Vector3>();
        var newUVs = hasUVs
            ? sortedOldIndices.Select(i => i < source.UVs[0].Length ? source.UVs[0][i] : Vector2.Zero).ToArray()
            : Array.Empty<Vector2>();
        var newColors = source.Colors.Length > 0
            ? sortedOldIndices.Select(i => i < source.Colors[0].Length ? source.Colors[0][i] : Vector4.One).ToArray()
            : Array.Empty<Vector4>();

        var result = new RenTriParm
        {
            m_uID = source.m_uID,
            _uNumDMAChunks = 0,
            _uMaterialID = source._uMaterialID,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = source._Flags,
            _FlagsMask = source._FlagsMask,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = (ushort)(newIndices.Length / 3),
            _uNumVertices = (ushort)newVerts.Length,
            Vertices = newVerts,
            Normals = newNormals,
            UVs = hasUVs ? new[] { newUVs } : Array.Empty<Vector2[]>(),
            Colors = newColors.Length > 0 ? new[] { newColors } : Array.Empty<Vector4[]>(),
            Indices = newIndices,
            JointMaps = new[] { newJointMap },
            StrowBlocks = source.StrowBlocks,
            StageToUVLayerMapping = new StageToUVMapping(),
        };
        return result;
    }

    // GLTF COLOR_0 is stored as UNSIGNED_BYTE normalized (0-255 → 0.0-1.0).
    // PS2 colors use 0-128 byte range (128 = full intensity).
    // Round-trip: ps2_byte/128 → float → gltf_byte=round(float*255) → float=gltf_byte/255
    // This quantization loses precision. Snap back to PS2 grid: round(float * 128) / 128.
    private static Vector4 SnapColorToPS2(Vector4 c) => new(
        MathF.Round(c.X * 128f) / 128f,
        MathF.Round(c.Y * 128f) / 128f,
        MathF.Round(c.Z * 128f) / 128f,
        MathF.Round(c.W * 128f) / 128f);

    private static CollisionBallHull RebuildBallHull(
        List<(GltfPrimitiveData prim, CollisionNodeInfo info, GltfNodeData node)> nodeList,
        GltfImportData gltfData,
        CollisionBallHull? origBallHull,
        List<string> warnings,
        string cdvName)
    {
        var balls = new List<BallHullBall>();
        var hulls = new List<BallHullMesh>();

        foreach (var (prim, info, node) in nodeList)
        {
            if (info.IsBall)
            {
                if (prim.Positions.Length == 0) continue;
                var centroid = Vector3.Zero;
                foreach (var p in prim.Positions) centroid += p;
                centroid /= prim.Positions.Length;

                float maxDist = 0;
                foreach (var p in prim.Positions)
                {
                    float dist = Vector3.Distance(centroid, p);
                    if (dist > maxDist) maxDist = dist;
                }

                balls.Add(new BallHullBall
                {
                    Coord = new Vector4(centroid.X, centroid.Y, centroid.Z, maxDist),
                    Joint = (byte)info.Joint,
                    Material = (byte)info.MaterialIndex,
                    ScriptMark = (byte)info.ScriptMark,
                });
            }
            else
            {
                if (prim.Positions.Length < 3 || prim.Indices.Length < 3) continue;

                var planes = new List<Vector4>();
                var planeMats = new List<byte>();

                for (int t = 0; t < prim.Indices.Length; t += 3)
                {
                    var p0 = prim.Positions[prim.Indices[t]];
                    var p1 = prim.Positions[prim.Indices[t + 1]];
                    var p2 = prim.Positions[prim.Indices[t + 2]];

                    var normal = Vector3.Cross(p1 - p0, p2 - p0);
                    if (normal.LengthSquared() < 1e-12f) continue;
                    normal = Vector3.Normalize(normal);
                    float d = -Vector3.Dot(normal, p0);

                    bool merged = false;
                    for (int pi = 0; pi < planes.Count; pi++)
                    {
                        var existN = new Vector3(planes[pi].X, planes[pi].Y, planes[pi].Z);
                        if (Vector3.Dot(existN, normal) > 0.999f &&
                            MathF.Abs(planes[pi].W - d) < 0.01f)
                        {
                            merged = true;
                            break;
                        }
                    }

                    if (!merged)
                    {
                        planes.Add(new Vector4(normal.X, normal.Y, normal.Z, d));

                        byte matIdx = 0;
                        if (prim.MaterialIndex >= 0 && prim.MaterialIndex < gltfData.Materials.Count)
                        {
                            var matName = gltfData.Materials[prim.MaterialIndex].Name;
                            if (matName.StartsWith("col_mat_") &&
                                byte.TryParse(matName.AsSpan(8), out byte parsed))
                                matIdx = parsed;
                        }
                        planeMats.Add(matIdx);
                    }
                }

                if (planes.Count == 0) continue;

                var bboxMin = prim.Positions[0];
                var bboxMax = prim.Positions[0];
                foreach (var p in prim.Positions)
                {
                    bboxMin = Vector3.Min(bboxMin, p);
                    bboxMax = Vector3.Max(bboxMax, p);
                }
                var bboxCenter = (bboxMin + bboxMax) * 0.5f;
                float halfExtent = ((bboxMax - bboxMin) * 0.5f).Length();

                hulls.Add(new BallHullMesh
                {
                    BBox = new Vector4(bboxCenter.X, bboxCenter.Y, bboxCenter.Z, halfExtent),
                    Joint = (byte)info.Joint,
                    ScriptMark = (byte)info.ScriptMark,
                    Planes = planes.ToArray(),
                    Materials = planeMats.ToArray(),
                });
            }
        }

        var allPoints = new List<Vector3>();
        foreach (var ball in balls)
        {
            var c = new Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z);
            allPoints.Add(c + new Vector3(ball.Coord.W, 0, 0));
            allPoints.Add(c - new Vector3(ball.Coord.W, 0, 0));
            allPoints.Add(c + new Vector3(0, ball.Coord.W, 0));
            allPoints.Add(c - new Vector3(0, ball.Coord.W, 0));
            allPoints.Add(c + new Vector3(0, 0, ball.Coord.W));
            allPoints.Add(c - new Vector3(0, 0, ball.Coord.W));
        }
        foreach (var hull in hulls)
        {
            var c = new Vector3(hull.BBox.X, hull.BBox.Y, hull.BBox.Z);
            float r = hull.BBox.W;
            allPoints.Add(c + new Vector3(r, 0, 0));
            allPoints.Add(c - new Vector3(r, 0, 0));
        }

        var bsphere = Vector4.Zero;
        uint bsphereJoint = 0;
        if (allPoints.Count > 0)
        {
            var bs = GltfImporter.CalculateBoundingSphere(allPoints.ToArray());
            bsphere = new Vector4(bs.Pos.X, bs.Pos.Y, bs.Pos.Z, bs.Size);
        }

        warnings.Add($"Replaced collision '{cdvName}': {balls.Count} balls, {hulls.Count} hulls");

        return new CollisionBallHull
        {
            Type = origBallHull?.Type ?? BallHullType.Object,
            BallsCount = (uint)balls.Count,
            MeshesCount = (uint)hulls.Count,
            BSphere = bsphere,
            BSphereJoint = origBallHull?.BSphereJoint ?? bsphereJoint,
            MaterialsCount = origBallHull?.MaterialsCount ?? 0,
            MaterialSize = origBallHull?.MaterialSize ?? 0,
            MaterialsData = origBallHull?.MaterialsData ?? Array.Empty<byte>(),
            Balls = balls.ToArray(),
            Meshes = hulls.ToArray(),
        };
    }
}
