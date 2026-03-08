using System.Numerics;
using GowEditor.Core;
using GowEditor.Core.Export;
using GowEditor.Core.Replace;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class CollisionGltfRoundTripTest
{
    private static (WadFile wad, List<(GowCollision collision, byte[] originalData)> ribSheets) LoadRibSheets(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        byte[] originalBytes;
        using (var stream = packageFile.OpenRead())
        {
            originalBytes = new byte[packageFile.Length];
            stream.ReadExactly(originalBytes);
        }
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wad = importer.Import();

        var results = new List<(GowCollision, byte[])>();
        CollectRibSheets(wad.RootTags, results);
        return (wad, results);
    }

    private static void CollectRibSheets(List<WadTag> tags, List<(GowCollision, byte[])> results)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagResource rt && rt.Resource is GowCollision coll && coll.Shape is CollisionRibSheet)
                results.Add((coll, rt.OriginalData));
            if (tag is WadTagGroup group)
                CollectRibSheets(group.Children, results);
        }
    }

    [Fact]
    public void RibSheetGltfRoundTrip()
    {
        using var _ = TestParseLog.Disabled();
        var (wad, ribSheets) = LoadRibSheets("ATHN01A.WAD");
        Assert.True(ribSheets.Count > 0, "No RibSheet collisions found");

        foreach (var (coll, _) in ribSheets)
        {
            var original = (CollisionRibSheet)coll.Shape!;

            // Export to temp GLTF
            var tmpPath = Path.Combine(Path.GetTempPath(), $"collision_test_{Guid.NewGuid()}.glb");
            try
            {
                CollisionGltfExporter.ExportRibSheet(original, tmpPath);
                Assert.True(File.Exists(tmpPath), "GLTF file not created");

                // Import back
                var result = CollisionRibSheetReplacer.Replace(original, tmpPath);
                var imported = result.NewRibSheet;

                // Triangle count: original tris + 2*quads minus degenerate triangles
                // SharpGLTF drops zero-area (degenerate) triangles during mesh building
                int origNonDegenerate = CountNonDegenerateTriangles(original);
                Assert.Equal(origNonDegenerate, imported.Triangles.Length);

                // Quads should be empty after round-trip
                Assert.Empty(imported.Quads);

                // Material count preserved (at least original materials)
                Assert.True(imported.Materials.Length >= original.Materials.Length,
                    $"Materials: {imported.Materials.Length} < {original.Materials.Length}");

                // Per-material triangle counts (non-degenerate only)
                var origMatCounts = CountNonDegenerateByMaterial(original);
                var importedMatCounts = new Dictionary<int, int>();
                foreach (var tri in imported.Triangles)
                    importedMatCounts[tri.MaterialIndex] = importedMatCounts.GetValueOrDefault(tri.MaterialIndex) + 1;

                foreach (var (matIdx, count) in origMatCounts)
                {
                    Assert.True(importedMatCounts.ContainsKey(matIdx),
                        $"Material {matIdx} missing in imported data");
                    Assert.Equal(count, importedMatCounts[matIdx]);
                }

                // Flags preserved (non-degenerate only)
                var origFlagCounts = CountNonDegenerateByMaterialFlags(original);
                var importedFlagCounts = new Dictionary<(int mat, ushort flags), int>();
                foreach (var tri in imported.Triangles)
                    importedFlagCounts[(tri.MaterialIndex, tri.Flags)] = importedFlagCounts.GetValueOrDefault((tri.MaterialIndex, tri.Flags)) + 1;

                foreach (var (key, count) in origFlagCounts)
                    Assert.Equal(count, importedFlagCounts.GetValueOrDefault(key));

                // Zone count and data preserved
                Assert.Equal(original.Zones.Length, imported.Zones.Length);
                for (int i = 0; i < original.Zones.Length; i++)
                {
                    AssertVec3Close(original.Zones[i].Min, imported.Zones[i].Min, 0.01f, $"Zone {i} Min");
                    AssertVec3Close(original.Zones[i].Max, imported.Zones[i].Max, 0.01f, $"Zone {i} Max");
                    Assert.Equal(original.Zones[i].ContextZoneRef, imported.Zones[i].ContextZoneRef);
                }

                // Marshal and re-parse works
                var collOut = new GowCollision { ShapeName = "SheetHdr", Shape = imported };
                var marshaled = collOut.Marshal();
                var reParsed = CollisionRibSheet.Parse(new BufStack(marshaled, "reparse"));
                Assert.Equal(imported.Triangles.Length, reParsed.Triangles.Length);
                Assert.Equal(imported.Vertices.Length, reParsed.Vertices.Length);
                Assert.Equal(imported.Materials.Length, reParsed.Materials.Length);

                // KD-tree valid
                ValidateKdTree(imported);
            }
            finally
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
        }
    }

    [Fact]
    public void RibSheetGltfRoundTrip_ComparableTriangles()
    {
        using var _ = TestParseLog.Disabled();
        var (wad, ribSheets) = LoadRibSheets("ATHN01A.WAD");
        Assert.True(ribSheets.Count > 0);

        foreach (var (coll, _) in ribSheets)
        {
            var original = (CollisionRibSheet)coll.Shape!;

            var tmpPath = Path.Combine(Path.GetTempPath(), $"collision_cmp_{Guid.NewGuid()}.glb");
            try
            {
                CollisionGltfExporter.ExportRibSheet(original, tmpPath);
                var result = CollisionRibSheetReplacer.Replace(original, tmpPath);
                var imported = result.NewRibSheet;

                // Build canonical triangle sets
                var origSet = BuildCanonicalTriangleSet(original);
                var importedSet = BuildCanonicalTriangleSet(imported);

                // Every original triangle should be in the imported set
                var missing = new List<string>();
                foreach (var tri in origSet)
                {
                    if (!importedSet.Contains(tri))
                        missing.Add(tri);
                }

                Assert.True(missing.Count == 0,
                    $"Missing {missing.Count} triangles out of {origSet.Count}. First: {(missing.Count > 0 ? missing[0] : "")}");

                // Imported should have same count
                Assert.Equal(origSet.Count, importedSet.Count);
            }
            finally
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
        }
    }

    [Fact]
    public void AllRibSheetGltfRoundTrips()
    {
        using var _ = TestParseLog.Disabled();
        TwkHasher.Initialize();

        var allWads = TestGameFiles.AllWads();
        int totalRibSheets = 0, passed = 0;
        var failures = new List<string>();

        foreach (var wadPkg in allWads)
        {
            try
            {
                var log = LogContext.Root.Sub(wadPkg.Name);
                var importer = new WadImporter(log, wadPkg);
                var wad = importer.Import();

                var ribSheets = new List<(GowCollision, byte[])>();
                CollectRibSheets(wad.RootTags, ribSheets);

                foreach (var (coll, _) in ribSheets)
                {
                    totalRibSheets++;
                    var original = (CollisionRibSheet)coll.Shape!;

                    var tmpPath = Path.Combine(Path.GetTempPath(), $"col_all_{Guid.NewGuid()}.glb");
                    try
                    {
                        CollisionGltfExporter.ExportRibSheet(original, tmpPath);
                        var result = CollisionRibSheetReplacer.Replace(original, tmpPath);
                        var imported = result.NewRibSheet;

                        int expectedTris = CountNonDegenerateTriangles(original);
                        int diff = Math.Abs(imported.Triangles.Length - expectedTris);
                        // Allow small tolerance for SharpGLTF dedup of identical/near-degenerate tris
                        double tolerance = Math.Max(expectedTris * 0.01, 2);
                        if (diff > tolerance)
                        {
                            failures.Add($"{wadPkg.Name}/{coll.Metadata.Name}: tri count {imported.Triangles.Length} != expected {expectedTris} (diff={diff})");
                            continue;
                        }

                        var collOut = new GowCollision { ShapeName = "SheetHdr", Shape = imported };
                        var marshaled = collOut.Marshal();
                        CollisionRibSheet.Parse(new BufStack(marshaled, "reparse"));

                        passed++;
                    }
                    finally
                    {
                        if (File.Exists(tmpPath)) File.Delete(tmpPath);
                    }
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{wadPkg.Name}: ERROR {ex.Message}");
            }
        }

        Assert.True(failures.Count == 0,
            $"GLTF round-trip: {passed} passed, {failures.Count} failed out of {totalRibSheets}\n" +
            string.Join("\n", failures.Take(20)));
    }

    private static HashSet<string> BuildCanonicalTriangleSet(CollisionRibSheet rib)
    {
        var set = new HashSet<string>();

        foreach (var tri in rib.Triangles)
        {
            if (IsDegenerate(rib.Vertices, tri.Indexes)) continue;
            var key = CanonicalTriKey(rib.Vertices, tri.Indexes, tri.MaterialIndex, tri.Flags);
            set.Add(key);
        }

        foreach (var quad in rib.Quads)
        {
            var idx1 = new[] { quad.Indexes[0], quad.Indexes[1], quad.Indexes[2] };
            var idx2 = new[] { quad.Indexes[0], quad.Indexes[2], quad.Indexes[3] };
            if (!IsDegenerate(rib.Vertices, idx1))
                set.Add(CanonicalTriKey(rib.Vertices, idx1, quad.MaterialIndex, quad.Flags));
            if (!IsDegenerate(rib.Vertices, idx2))
                set.Add(CanonicalTriKey(rib.Vertices, idx2, quad.MaterialIndex, quad.Flags));
        }

        return set;
    }

    private static string CanonicalTriKey(Vector3[] verts, ushort[] indexes, ushort matIdx, ushort flags)
    {
        // Quantize vertex positions to avoid float precision issues
        var v = new (int x, int y, int z)[3];
        for (int i = 0; i < 3; i++)
        {
            var p = verts[indexes[i]];
            v[i] = ((int)MathF.Round(p.X * 1000), (int)MathF.Round(p.Y * 1000), (int)MathF.Round(p.Z * 1000));
        }

        // Sort vertices for canonical form
        Array.Sort(v, (a, b) =>
        {
            int c = a.x.CompareTo(b.x);
            if (c != 0) return c;
            c = a.y.CompareTo(b.y);
            return c != 0 ? c : a.z.CompareTo(b.z);
        });

        return $"{matIdx}:{flags}:{v[0].x},{v[0].y},{v[0].z}|{v[1].x},{v[1].y},{v[1].z}|{v[2].x},{v[2].y},{v[2].z}";
    }

    private static void ValidateKdTree(CollisionRibSheet rib)
    {
        if (rib.KdTreeNodes.Length == 0) return;

        var referencedPolygons = new HashSet<int>();

        for (int i = 0; i < rib.KdTreeNodes.Length; i++)
        {
            var node = rib.KdTreeNodes[i];
            if (node.IsPolygon)
            {
                // Leaf: validate polygon range
                Assert.True(node.PolygonIndex + node.PolygonsCount <= (uint)rib.Polygons.Length,
                    $"KD leaf {i}: polygon range [{node.PolygonIndex}..{node.PolygonIndex + node.PolygonsCount}) exceeds polygons array ({rib.Polygons.Length})");

                for (uint p = node.PolygonIndex; p < node.PolygonIndex + node.PolygonsCount; p++)
                {
                    Assert.True(referencedPolygons.Add((int)p),
                        $"Polygon {p} referenced by multiple leaves");
                }
            }
            else
            {
                // Plane: validate child index
                Assert.True(node.PlaneSubNodeHigher > i && node.PlaneSubNodeHigher < rib.KdTreeNodes.Length,
                    $"KD plane {i}: PlaneSubNodeHigher={node.PlaneSubNodeHigher} out of range");
                Assert.True(node.PlaneAxis <= 2, $"KD plane {i}: invalid axis {node.PlaneAxis}");
            }
        }

        // All polygons should be referenced
        Assert.Equal(rib.Polygons.Length, referencedPolygons.Count);
    }

    private static bool IsDegenerate(Vector3[] verts, ushort[] indexes)
    {
        // Index-degenerate: same vertex used twice
        if (indexes[0] == indexes[1] || indexes[1] == indexes[2] || indexes[0] == indexes[2])
            return true;
        // Position-degenerate: two or more vertices at same position
        var v0 = verts[indexes[0]];
        var v1 = verts[indexes[1]];
        var v2 = verts[indexes[2]];
        if (v0 == v1 || v1 == v2 || v0 == v2)
            return true;
        var cross = Vector3.Cross(v1 - v0, v2 - v0);
        return cross.LengthSquared() < 1e-12f;
    }

    private static int CountNonDegenerateTriangles(CollisionRibSheet rib)
    {
        int count = 0;
        foreach (var tri in rib.Triangles)
            if (!IsDegenerate(rib.Vertices, tri.Indexes)) count++;
        foreach (var quad in rib.Quads)
        {
            if (!IsDegenerate(rib.Vertices, new[] { quad.Indexes[0], quad.Indexes[1], quad.Indexes[2] })) count++;
            if (!IsDegenerate(rib.Vertices, new[] { quad.Indexes[0], quad.Indexes[2], quad.Indexes[3] })) count++;
        }
        return count;
    }

    private static Dictionary<int, int> CountNonDegenerateByMaterial(CollisionRibSheet rib)
    {
        var counts = new Dictionary<int, int>();
        foreach (var tri in rib.Triangles)
            if (!IsDegenerate(rib.Vertices, tri.Indexes))
                counts[tri.MaterialIndex] = counts.GetValueOrDefault(tri.MaterialIndex) + 1;
        foreach (var quad in rib.Quads)
        {
            if (!IsDegenerate(rib.Vertices, new[] { quad.Indexes[0], quad.Indexes[1], quad.Indexes[2] }))
                counts[quad.MaterialIndex] = counts.GetValueOrDefault(quad.MaterialIndex) + 1;
            if (!IsDegenerate(rib.Vertices, new[] { quad.Indexes[0], quad.Indexes[2], quad.Indexes[3] }))
                counts[quad.MaterialIndex] = counts.GetValueOrDefault(quad.MaterialIndex) + 1;
        }
        return counts;
    }

    private static Dictionary<(int mat, ushort flags), int> CountNonDegenerateByMaterialFlags(CollisionRibSheet rib)
    {
        var counts = new Dictionary<(int mat, ushort flags), int>();
        foreach (var tri in rib.Triangles)
            if (!IsDegenerate(rib.Vertices, tri.Indexes))
                counts[(tri.MaterialIndex, tri.Flags)] = counts.GetValueOrDefault((tri.MaterialIndex, tri.Flags)) + 1;
        foreach (var quad in rib.Quads)
        {
            if (!IsDegenerate(rib.Vertices, new[] { quad.Indexes[0], quad.Indexes[1], quad.Indexes[2] }))
                counts[(quad.MaterialIndex, quad.Flags)] = counts.GetValueOrDefault((quad.MaterialIndex, quad.Flags)) + 1;
            if (!IsDegenerate(rib.Vertices, new[] { quad.Indexes[0], quad.Indexes[2], quad.Indexes[3] }))
                counts[(quad.MaterialIndex, quad.Flags)] = counts.GetValueOrDefault((quad.MaterialIndex, quad.Flags)) + 1;
        }
        return counts;
    }

    private static void AssertVec3Close(Vector3 expected, Vector3 actual, float tolerance, string msg)
    {
        Assert.True(MathF.Abs(expected.X - actual.X) <= tolerance &&
                    MathF.Abs(expected.Y - actual.Y) <= tolerance &&
                    MathF.Abs(expected.Z - actual.Z) <= tolerance,
            $"{msg}: expected ({expected.X:F3},{expected.Y:F3},{expected.Z:F3}) " +
            $"got ({actual.X:F3},{actual.Y:F3},{actual.Z:F3})");
    }
}
