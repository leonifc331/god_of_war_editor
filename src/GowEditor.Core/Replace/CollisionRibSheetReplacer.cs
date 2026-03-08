using System.Numerics;
using System.Text.RegularExpressions;
using GowEditor.Core.Import;
using GowEditor.Core.Resources;

namespace GowEditor.Core.Replace;

public static class CollisionRibSheetReplacer
{
    public struct ReplaceResult
    {
        public CollisionRibSheet NewRibSheet;
        public List<string> Warnings;
    }

    // mat_{name} or mat_{name}.flags_0x{XXXX}
    // Blender may append .001, .002 etc — strip those
    private static readonly Regex MatNodeRegex = new(
        @"^mat_(.+?)(?:\.flags_0x([0-9A-Fa-f]{1,4}))?(?:\.\d{3})?$",
        RegexOptions.Compiled);

    // zone_{idx} optionally with Blender suffix
    private static readonly Regex ZoneNodeRegex = new(
        @"^zone_(\d+)(?:\.\d{3})?$",
        RegexOptions.Compiled);

    public static ReplaceResult Replace(CollisionRibSheet original, string gltfPath)
    {
        var warnings = new List<string>();
        var gltf = GltfParser.Parse(gltfPath);

        // Build material name → index map from original
        var matNameToIdx = new Dictionary<string, int>();
        for (int i = 0; i < original.Materials.Length; i++)
            matNameToIdx[original.Materials[i].Name] = i;

        // Collect materials list (may grow if new ones found)
        var materialsList = new List<RibMaterial>(original.Materials);

        // Parse mesh nodes
        var allTriangles = new List<(Vector3 v0, Vector3 v1, Vector3 v2, int matIdx, ushort flags)>();
        var zoneBoxes = new Dictionary<int, (Vector3 min, Vector3 max)>();

        foreach (var node in gltf.Nodes)
        {
            if (node.MeshIndex < 0) continue;

            var matMatch = MatNodeRegex.Match(node.Name);
            var zoneMatch = ZoneNodeRegex.Match(node.Name);

            if (matMatch.Success)
            {
                string matName = matMatch.Groups[1].Value;
                ushort flags = 0;
                if (matMatch.Groups[2].Success)
                    flags = ushort.Parse(matMatch.Groups[2].Value, System.Globalization.NumberStyles.HexNumber);

                int matIdx;
                if (!matNameToIdx.TryGetValue(matName, out matIdx))
                {
                    // New material
                    matIdx = materialsList.Count;
                    matNameToIdx[matName] = matIdx;
                    materialsList.Add(CreateDefaultMaterial(matName, original.MaterialFields));
                    warnings.Add($"New material '{matName}' added at index {matIdx}");
                }

                // Extract triangles from mesh primitives
                var mesh = gltf.Meshes[node.MeshIndex];
                foreach (var prim in mesh.Primitives)
                {
                    for (int t = 0; t < prim.Indices.Length; t += 3)
                    {
                        var v0 = prim.Positions[prim.Indices[t]];
                        var v1 = prim.Positions[prim.Indices[t + 1]];
                        var v2 = prim.Positions[prim.Indices[t + 2]];
                        allTriangles.Add((v0, v1, v2, matIdx, flags));
                    }
                }
            }
            else if (zoneMatch.Success)
            {
                int zoneIdx = int.Parse(zoneMatch.Groups[1].Value);

                // Compute AABB from mesh vertices
                var mesh = gltf.Meshes[node.MeshIndex];
                var zMin = new Vector3(float.MaxValue);
                var zMax = new Vector3(float.MinValue);
                foreach (var prim in mesh.Primitives)
                {
                    foreach (var pos in prim.Positions)
                    {
                        zMin = Vector3.Min(zMin, pos);
                        zMax = Vector3.Max(zMax, pos);
                    }
                }

                zoneBoxes[zoneIdx] = (zMin, zMax);
            }
        }

        if (allTriangles.Count == 0)
        {
            warnings.Add("No collision mesh nodes found (expected mat_* names)");
            return new ReplaceResult { NewRibSheet = original, Warnings = warnings };
        }

        // Deduplicate vertices by position
        var vertexMap = new Dictionary<(int x, int y, int z), ushort>();
        var vertices = new List<Vector3>();

        ushort GetOrAddVertex(Vector3 pos)
        {
            // Quantize to ~1e-4 precision for dedup
            var key = ((int)MathF.Round(pos.X * 10000), (int)MathF.Round(pos.Y * 10000), (int)MathF.Round(pos.Z * 10000));
            if (vertexMap.TryGetValue(key, out var idx))
                return idx;
            idx = (ushort)vertices.Count;
            vertices.Add(pos);
            vertexMap[key] = idx;
            return idx;
        }

        // Build triangles
        var triangles = new RibTriangle[allTriangles.Count];
        for (int i = 0; i < allTriangles.Count; i++)
        {
            var (v0, v1, v2, matIdx, flags) = allTriangles[i];
            triangles[i] = new RibTriangle
            {
                Flags = flags,
                MaterialIndex = (ushort)matIdx,
                Indexes = new[]
                {
                    GetOrAddVertex(v0),
                    GetOrAddVertex(v1),
                    GetOrAddVertex(v2),
                },
            };
        }

        // Build KD-tree
        ushort maxLeafPrims = original.MaxLeafPrims > 0 ? original.MaxLeafPrims : (ushort)16;
        var kdResult = KdTreeBuilder.Build(triangles, Array.Empty<RibQuad>(), vertices.ToArray(), maxLeafPrims);

        // Build zones
        RibZone[] zones;
        if (zoneBoxes.Count > 0)
        {
            int maxZoneIdx = zoneBoxes.Keys.Max();
            zones = new RibZone[maxZoneIdx + 1];
            for (int i = 0; i <= maxZoneIdx; i++)
            {
                if (zoneBoxes.TryGetValue(i, out var box))
                {
                    // Preserve ContextZoneRef from original if available
                    uint ctxRef = i < original.Zones.Length ? original.Zones[i].ContextZoneRef : 0;
                    zones[i] = new RibZone
                    {
                        Min = box.min,
                        Max = box.max,
                        ContextZoneRef = ctxRef,
                        ResolvedContextNames = i < original.Zones.Length
                            ? original.Zones[i].ResolvedContextNames
                            : Array.Empty<string>(),
                    };
                }
                else if (i < original.Zones.Length)
                {
                    zones[i] = original.Zones[i];
                }
                else
                {
                    zones[i] = new RibZone
                    {
                        Min = Vector3.Zero,
                        Max = Vector3.Zero,
                        ContextZoneRef = 0,
                        ResolvedContextNames = Array.Empty<string>(),
                    };
                    warnings.Add($"Zone {i} gap: no mesh and no original data");
                }
            }
        }
        else
        {
            zones = original.Zones;
        }

        // Compute LevelBBox
        var bboxMin = new Vector3(float.MaxValue);
        var bboxMax = new Vector3(float.MinValue);
        foreach (var v in vertices)
        {
            bboxMin = Vector3.Min(bboxMin, v);
            bboxMax = Vector3.Max(bboxMax, v);
        }

        var vertArray = vertices.ToArray();

        var newRib = new CollisionRibSheet
        {
            AtrVersion = original.AtrVersion,
            SheetVersion = original.SheetVersion,
            LevelBBox = new[]
            {
                new Vector4(bboxMin, original.LevelBBox[0].W),
                new Vector4(bboxMax, original.LevelBBox[1].W),
            },
            Height = kdResult.Height,
            FirstLeafDepth = kdResult.FirstLeafDepth,
            NumLeaves = kdResult.NumLeaves,
            NumTotalLeafPrims = kdResult.NumTotalLeafPrims,
            MaxLeafPrims = kdResult.MaxLeafPrims,
            SizeofPropMat = original.SizeofPropMat,
            SizeofPropMatEntry = original.SizeofPropMatEntry,
            NumTotalOccluders = original.NumTotalOccluders,
            ContextZoneLookupCount = original.ContextZoneLookupCount,
            Unused0x58 = original.Unused0x58,
            Unk0x5E = original.Unk0x5E,

            KdTreeNodes = kdResult.Nodes,
            ContextZoneLookup = original.ContextZoneLookup,
            ContextNames = original.ContextNames,
            Materials = materialsList.ToArray(),
            MaterialFields = original.MaterialFields,
            Polygons = kdResult.SortedPolygons,
            Triangles = triangles,
            Quads = Array.Empty<RibQuad>(),
            Vertices = vertArray,
            OccludersData = original.OccludersData,
            Zones = zones,
        };

        return new ReplaceResult { NewRibSheet = newRib, Warnings = warnings };
    }

    private static RibMaterial CreateDefaultMaterial(string name, RibMaterialField[] fields)
    {
        var mat = new RibMaterial
        {
            Name = name,
            Values = new Dictionary<string, object>(),
            EditorColor = new Vector4(0.5f, 0.5f, 0.5f, 0.5f),
            EditorMaterial = "",
        };

        foreach (var field in fields)
        {
            mat.Values[field.Name] = field.Type switch
            {
                1 => BitConverter.Int32BitsToSingle((int)field.DefaultValue),
                _ => field.DefaultValue,
            };
        }

        return mat;
    }
}
