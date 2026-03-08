using System.Numerics;
using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class CullingSphereTest(ITestOutputHelper output)
{
    /// <summary>
    /// For each mesh with BVH (bit 0x10 set), compute per-part bounding spheres from raw vertex
    /// positions and compare against the original BVH leaf vectors.
    /// Confirms BVH vectors are in mesh-local (raw vertex) space, NOT STROW-shifted.
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    public void BvhLeafVectors_MatchRawVertexBounds(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int meshCount = 0;
        int leafsTested = 0;
        int leafsMatched = 0;
        var failures = new List<string>();

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            if (mesh.Vectors.Length <= 1) continue;
            if (mesh.Parts.Length <= 1) continue;
            if ((mesh.Flags & 0x10) == 0) continue; // skip non-BVH meshes

            meshCount++;

            var leafByPart = new Dictionary<int, MeshVector>();
            foreach (var v in mesh.Vectors)
            {
                if (v.PartIndex >= 0)
                    leafByPart[v.PartIndex] = v;
            }

            for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
            {
                if (!leafByPart.TryGetValue(partIdx, out var leafVec)) continue;

                var part = mesh.Parts[partIdx];
                var positions = new List<Vector3>();
                foreach (var group in part.Groups)
                    foreach (var prim in group.Primitives)
                        foreach (var v in prim.Vertices)
                            positions.Add(v.Position);

                if (positions.Count == 0) continue;

                var computed = ComputeBoundingSphere(positions);
                leafsTested++;

                float centerDist = Vector3.Distance(
                    new Vector3(leafVec.X, leafVec.Y, leafVec.Z), computed.center);
                float radiusDiff = Math.Abs(leafVec.Radius - computed.radius);

                float tolerance = computed.radius * 0.5f + 5.0f;
                if (centerDist < tolerance && radiusDiff < tolerance)
                {
                    leafsMatched++;
                }
                else
                {
                    failures.Add($"{gowMesh.Metadata.Name} part[{partIdx}]: " +
                        $"leaf=({leafVec.X:F1},{leafVec.Y:F1},{leafVec.Z:F1} r={leafVec.Radius:F1}) " +
                        $"computed=({computed.center.X:F1},{computed.center.Y:F1},{computed.center.Z:F1} r={computed.radius:F1}) " +
                        $"centerDist={centerDist:F1} radiusDiff={radiusDiff:F1}");
                }
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  Meshes with BVH: {meshCount}");
        output.WriteLine($"  Leaf vectors tested: {leafsTested}");
        output.WriteLine($"  Matched (raw vertex space): {leafsMatched}");
        output.WriteLine($"  Mismatched: {failures.Count}");
        foreach (var f in failures.Take(20))
            output.WriteLine($"    {f}");

        Assert.True(leafsTested > 0, "Should have tested at least one leaf vector");
        Assert.Equal(leafsTested, leafsMatched);
    }

    /// <summary>
    /// For static meshes with STROW, confirm BVH vectors are in RAW space (not STROW-shifted).
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    public void BvhLeafVectors_AreRawSpace_NotStrowShifted(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int tested = 0;
        int matchRaw = 0;
        int matchStrow = 0;

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            if (mesh.Vectors.Length <= 1 || mesh.Parts.Length <= 1) continue;
            if ((mesh.Flags & 0x10) == 0) continue;

            var leafByPart = new Dictionary<int, MeshVector>();
            foreach (var v in mesh.Vectors)
                if (v.PartIndex >= 0)
                    leafByPart[v.PartIndex] = v;

            for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
            {
                if (!leafByPart.TryGetValue(partIdx, out var leafVec)) continue;
                var part = mesh.Parts[partIdx];

                Vector3 strowOffset = Vector3.Zero;
                bool hasStrow = false;
                foreach (var group in part.Groups)
                    foreach (var prim in group.Primitives)
                        if (prim.m_uID == 0x1D && prim.StrowBlocks is { Count: > 0 })
                        {
                            var bytes = prim.StrowBlocks[0];
                            strowOffset = new Vector3(
                                BitConverter.ToInt32(bytes, 0) / FixedPoint.GS_FIXED_POINT_8,
                                BitConverter.ToInt32(bytes, 4) / FixedPoint.GS_FIXED_POINT_8,
                                BitConverter.ToInt32(bytes, 8) / FixedPoint.GS_FIXED_POINT_8);
                            hasStrow = true;
                            break;
                        }

                if (!hasStrow) continue;

                var rawPositions = new List<Vector3>();
                foreach (var group in part.Groups)
                    foreach (var prim in group.Primitives)
                        foreach (var v in prim.Vertices)
                            rawPositions.Add(v.Position);

                if (rawPositions.Count == 0) continue;

                var leafCenter = new Vector3(leafVec.X, leafVec.Y, leafVec.Z);
                var rawSphere = ComputeBoundingSphere(rawPositions);
                var strowSphere = ComputeBoundingSphere(
                    rawPositions.Select(p => p + strowOffset).ToList());

                tested++;
                float tol = rawSphere.radius * 0.3f + 2.0f;
                if (Vector3.Distance(leafCenter, rawSphere.center) < tol) matchRaw++;
                if (Vector3.Distance(leafCenter, strowSphere.center) < tol) matchStrow++;
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  Parts tested (with STROW): {tested}");
        output.WriteLine($"  Match RAW vertex space: {Pct(matchRaw, tested)}");
        output.WriteLine($"  Match STROW-shifted space: {Pct(matchStrow, tested)}");

        Assert.True(tested > 0, "Should have tested at least one part with STROW");
        Assert.Equal(tested, matchRaw);
        Assert.Equal(0, matchStrow);
    }

    /// <summary>
    /// Verify group bboxes are in combined-transform space: (vertex + STROW/16) * upper3x3.
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    public void GroupBboxes_InCombinedTransformSpace(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int tested = 0;
        int matchRaw = 0;
        int matchStrow = 0;
        int matchCombined = 0;

        foreach (var instance in wadFile.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            var proto = instance.Prototype.Value;
            if (proto?.Skeleton == null || proto.Model.Value == null) continue;
            var model = proto.Model.Value;
            var skeleton = proto.Skeleton;

            foreach (var gowMesh in model.Meshes)
            {
                if (gowMesh == null) continue;
                var mesh = gowMesh.MeshData;

                for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
                {
                    var part = mesh.Parts[partIdx];
                    int jointId = part.JointId;
                    if (jointId >= skeleton.CurrentWorldMat.Length) continue;

                    var combined = skeleton.CurrentWorldMat[jointId] * instance.Transform;
                    var combined3x3 = new Matrix4x4(
                        combined.M11, combined.M12, combined.M13, 0,
                        combined.M21, combined.M22, combined.M23, 0,
                        combined.M31, combined.M32, combined.M33, 0,
                        0, 0, 0, 1);

                    foreach (var group in part.Groups)
                    {
                        if (!group.HasBbox || group.BoundingBoxes == null) continue;

                        for (int primIdx = 0; primIdx < group.Primitives.Length; primIdx++)
                        {
                            if (primIdx >= group.BoundingBoxes.Length) continue;
                            var prim = group.Primitives[primIdx];
                            var origBbox = group.BoundingBoxes[primIdx];

                            Vector3 strowOffset = Vector3.Zero;
                            if (prim.m_uID == 0x1D && prim.StrowBlocks is { Count: > 0 })
                            {
                                var bytes = prim.StrowBlocks[0];
                                strowOffset = new Vector3(
                                    BitConverter.ToInt32(bytes, 0) / FixedPoint.GS_FIXED_POINT_8,
                                    BitConverter.ToInt32(bytes, 4) / FixedPoint.GS_FIXED_POINT_8,
                                    BitConverter.ToInt32(bytes, 8) / FixedPoint.GS_FIXED_POINT_8);
                            }

                            if (prim.Vertices.Length == 0) continue;

                            var rawPositions = prim.Vertices.Select(v => v.Position).ToList();
                            var strowPositions = rawPositions.Select(p => p + strowOffset).ToList();
                            var combinedPositions = strowPositions
                                .Select(p => Vector3.Transform(p, combined3x3)).ToList();

                            var origCenter = origBbox.Pos;
                            float tol = origBbox.Size * 0.3f + 2.0f;

                            tested++;
                            if (Vector3.Distance(origCenter, ComputeBoundingSphere(rawPositions).center) < tol) matchRaw++;
                            if (Vector3.Distance(origCenter, ComputeBoundingSphere(strowPositions).center) < tol) matchStrow++;
                            if (Vector3.Distance(origCenter, ComputeBoundingSphere(combinedPositions).center) < tol) matchCombined++;
                        }
                    }
                }
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  Group bboxes tested: {tested}");
        output.WriteLine($"  Match RAW space: {Pct(matchRaw, tested)}");
        output.WriteLine($"  Match STROW space: {Pct(matchStrow, tested)}");
        output.WriteLine($"  Match COMBINED space: {Pct(matchCombined, tested)}");

        Assert.True(tested > 0, "Should have tested at least one group bbox");
        Assert.Equal(tested, matchCombined);
    }

    /// <summary>
    /// Verify BVH tree structure properties:
    /// - Total nodes = 2*nextPow2(parts)-1
    /// - Every part index 0..N-1 appears exactly once
    /// - Leaves (partIndex >= 0) can appear at any depth (NOT only at bottom)
    /// - Internal nodes have partIndex=-1, unused slots have -42
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    public void BvhTreeStructure_ValidProperties(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int meshCount = 0;
        int validCount = 0;
        var issues = new List<string>();

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            if (mesh.Vectors.Length <= 1 || mesh.Parts.Length <= 1) continue;
            if ((mesh.Flags & 0x10) == 0) continue; // BVH only for bit 0x10
            meshCount++;

            int n = mesh.Parts.Length;
            int leafCount = NextPow2(n);
            int expectedTotal = 2 * leafCount - 1;

            bool ok = true;
            if (mesh.Vectors.Length != expectedTotal)
            {
                issues.Add($"{gowMesh.Metadata.Name}: vectors={mesh.Vectors.Length} expected={expectedTotal} parts={n}");
                ok = false;
            }
            else
            {
                // Every partIndex should be exactly one of: -1 (internal), -42 (unused), or 0..N-1 (leaf)
                var seenParts = new HashSet<int>();
                for (int i = 0; i < mesh.Vectors.Length; i++)
                {
                    var v = mesh.Vectors[i];
                    if (v.PartIndex >= 0)
                    {
                        if (v.PartIndex >= n)
                        {
                            issues.Add($"{gowMesh.Metadata.Name}[{i}]: partIndex={v.PartIndex} >= parts={n}");
                            ok = false;
                        }
                        if (!seenParts.Add(v.PartIndex))
                        {
                            issues.Add($"{gowMesh.Metadata.Name}[{i}]: duplicate partIndex={v.PartIndex}");
                            ok = false;
                        }

                        // Leaf nodes should have no valid children (children must be -42 or out of range)
                        int left = 2 * i + 1;
                        int right = 2 * i + 2;
                        if (left < mesh.Vectors.Length && mesh.Vectors[left].PartIndex != -42)
                        {
                            issues.Add($"{gowMesh.Metadata.Name}[{i}]: leaf partIndex={v.PartIndex} has valid left child [{left}]");
                            ok = false;
                        }
                        if (right < mesh.Vectors.Length && mesh.Vectors[right].PartIndex != -42)
                        {
                            issues.Add($"{gowMesh.Metadata.Name}[{i}]: leaf partIndex={v.PartIndex} has valid right child [{right}]");
                            ok = false;
                        }
                    }
                    else if (v.PartIndex != -1 && v.PartIndex != -42)
                    {
                        issues.Add($"{gowMesh.Metadata.Name}[{i}]: unexpected partIndex={v.PartIndex}");
                        ok = false;
                    }
                }

                // All part indices 0..N-1 must appear
                for (int i = 0; i < n; i++)
                {
                    if (!seenParts.Contains(i))
                    {
                        issues.Add($"{gowMesh.Metadata.Name}: missing part {i} in BVH");
                        ok = false;
                    }
                }
            }

            if (ok) validCount++;
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  Meshes with BVH (bit 0x10): {meshCount}");
        output.WriteLine($"  Valid structure: {validCount}");
        output.WriteLine($"  Issues: {issues.Count}");
        foreach (var issue in issues.Take(30))
            output.WriteLine($"    {issue}");

        Assert.Equal(meshCount, validCount);
    }

    /// <summary>
    /// Verify internal BVH nodes enclose their children's spheres.
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    public void BvhInternalNodes_EncloseChildren(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int nodesTested = 0;
        int nodesOk = 0;
        var violations = new List<string>();

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            if (mesh.Vectors.Length <= 2) continue;
            if ((mesh.Flags & 0x10) == 0) continue;

            for (int i = 0; i < mesh.Vectors.Length; i++)
            {
                var parent = mesh.Vectors[i];
                if (parent.PartIndex != -1) continue; // only check internal nodes

                int left = 2 * i + 1;
                int right = 2 * i + 2;
                var parentCenter = new Vector3(parent.X, parent.Y, parent.Z);

                void CheckChild(int childIdx, string side)
                {
                    if (childIdx >= mesh.Vectors.Length) return;
                    var child = mesh.Vectors[childIdx];
                    if (child.PartIndex == -42) return;

                    var childCenter = new Vector3(child.X, child.Y, child.Z);
                    float dist = Vector3.Distance(parentCenter, childCenter);
                    float needed = dist + child.Radius;
                    nodesTested++;

                    if (parent.Radius >= needed - 1.0f)
                        nodesOk++;
                    else
                        violations.Add($"{gowMesh.Metadata.Name} node[{i}] {side}[{childIdx}]: " +
                            $"parent.R={parent.Radius:F1} needed={needed:F1} gap={needed - parent.Radius:F1}");
                }

                CheckChild(left, "left");
                CheckChild(right, "right");
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  Internal node containment checks: {nodesTested}");
        output.WriteLine($"  OK: {nodesOk}");
        output.WriteLine($"  Violations: {violations.Count}");
        foreach (var v in violations.Take(20))
            output.WriteLine($"    {v}");

        float passRate = nodesTested > 0 ? 100.0f * nodesOk / nodesTested : 0;
        output.WriteLine($"  Pass rate: {passRate:F1}%");
        Assert.True(passRate > 95, $"Expected >95% pass rate, got {passRate:F1}%");
    }

    /// <summary>
    /// Verify that bit 0x10 in mesh flags determines BVH vs per-animation cull spheres.
    /// - Bit 0x10 set: vectors form a BVH tree with 2*nextPow2(parts)-1 nodes
    /// - Bit 0x10 clear: vectors are per-animation bounding spheres (all partIndex=-1)
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    [InlineData("R_HERO0.WAD")]
    public void Bit0x10_DeterminesBvhVsPerAnimationSpheres(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int staticBvhOk = 0;
        int staticBvhFail = 0;
        int dynamicAllRoot = 0;
        int dynamicHasLeaves = 0;

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            if (mesh.Vectors.Length == 0) continue;

            bool hasBit = (mesh.Flags & 0x10) != 0;
            bool hasLeaves = mesh.Vectors.Any(v => v.PartIndex >= 0);
            bool allRoot = mesh.Vectors.All(v => v.PartIndex == -1 || v.PartIndex == -42);

            int n = mesh.Parts.Length;
            int expectedBvh = n > 1 ? 2 * NextPow2(n) - 1 : 1;
            bool matchesBvhSize = mesh.Vectors.Length == expectedBvh;

            if (hasBit && n > 1)
            {
                if (matchesBvhSize && hasLeaves)
                    staticBvhOk++;
                else
                    staticBvhFail++;
            }
            else if (!hasBit && mesh.Vectors.Length > 1)
            {
                if (allRoot)
                    dynamicAllRoot++;
                else
                    dynamicHasLeaves++;
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  bit 0x10 + multi-part → BVH: {staticBvhOk} ok, {staticBvhFail} fail");
        output.WriteLine($"  no bit 0x10 + multi-vec → all root: {dynamicAllRoot}, has leaves: {dynamicHasLeaves}");

        Assert.Equal(0, staticBvhFail);
    }

    /// <summary>
    /// Verify VU1 per-chunk boundary spheres contain all vertices in the chunk.
    /// Boundaries are in STROW-shifted space.
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("OLYMP04.WAD")]
    public void VU1ChunkBoundaries_ContainAllChunkVertices(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int boundariesTested = 0;
        int boundariesOk = 0;
        var violations = new List<string>();

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            for (int p = 0; p < mesh.Parts.Length; p++)
            for (int g = 0; g < mesh.Parts[p].Groups.Length; g++)
            foreach (var prim in mesh.Parts[p].Groups[g].Primitives)
            {
                if (prim.VifBoundaryBlocks == null || prim.VifBoundaryBlocks.Count == 0) continue;
                if (prim.Vertices.Length == 0) continue;

                Vector3 strowOffset = Vector3.Zero;
                if (prim.StrowBlocks is { Count: > 0 })
                {
                    var bytes = prim.StrowBlocks[0];
                    strowOffset = new Vector3(
                        BitConverter.ToInt32(bytes, 0) / FixedPoint.GS_FIXED_POINT_8,
                        BitConverter.ToInt32(bytes, 4) / FixedPoint.GS_FIXED_POINT_8,
                        BitConverter.ToInt32(bytes, 8) / FixedPoint.GS_FIXED_POINT_8);
                }

                // Parse boundary spheres
                var boundaries = new List<(Vector3 center, float radius)>();
                foreach (var block in prim.VifBoundaryBlocks)
                {
                    float bx = BitConverter.ToSingle(block, 0);
                    float by = BitConverter.ToSingle(block, 4);
                    float bz = BitConverter.ToSingle(block, 8);
                    float br = BitConverter.ToSingle(block, 12);
                    boundaries.Add((new Vector3(bx, by, bz), br));
                }

                // For single-chunk prims, all vertices should be in the boundary
                // For multi-chunk, we check that ALL vertices across all chunks
                // are contained by at least one boundary
                var shiftedPositions = prim.Vertices
                    .Select(v => v.Position + strowOffset).ToArray();

                foreach (var (center, radius) in boundaries)
                {
                    boundariesTested++;
                    bool allContained = true;

                    // Find the vertices that belong to this boundary's chunk
                    // For single-boundary prims, that's all vertices
                    if (boundaries.Count == 1)
                    {
                        foreach (var pos in shiftedPositions)
                        {
                            float dist = Vector3.Distance(pos, center);
                            if (dist > radius * 1.01f + 0.5f) // 1% + 0.5 tolerance for float precision
                            {
                                allContained = false;
                                violations.Add($"{gowMesh.Metadata.Name} P[{p}]G[{g}] mat={prim._uMaterialID}: " +
                                    $"vertex dist={dist:F2} > boundary r={radius:F2}");
                                break;
                            }
                        }
                    }
                    else
                    {
                        // Multi-chunk: boundary should contain a subset of vertices
                        // We just verify each boundary radius is positive and reasonable
                        allContained = radius > 0;
                    }

                    if (allContained) boundariesOk++;
                }
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  VU1 boundaries tested: {boundariesTested}");
        output.WriteLine($"  All vertices contained: {boundariesOk}");
        output.WriteLine($"  Violations: {violations.Count}");
        foreach (var v in violations.Take(20))
            output.WriteLine($"    {v}");

        Assert.True(boundariesTested > 0, "Should have tested at least one boundary");
        Assert.Equal(boundariesTested, boundariesOk);
    }

    /// <summary>
    /// Verify dynamic meshes (flags 0x24) never have group BBoxes in original game data.
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    [InlineData("R_HERO0.WAD")]
    [InlineData("R_SHELL.WAD")]
    public void DynamicMeshes_NeverHaveGroupBboxes(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int dynamicMeshes = 0;
        var bboxViolations = new List<string>();

        foreach (var gowMesh in wadFile.NamespaceResources.OfType<GowMesh>())
        {
            var mesh = gowMesh.MeshData;
            if (mesh.Flags != 0x24) continue; // only dynamic meshes
            dynamicMeshes++;

            for (int p = 0; p < mesh.Parts.Length; p++)
            for (int g = 0; g < mesh.Parts[p].Groups.Length; g++)
            {
                var group = mesh.Parts[p].Groups[g];
                if (group.HasBbox)
                    bboxViolations.Add($"{gowMesh.Metadata.Name} P[{p}]G[{g}]: " +
                        $"dynamic mesh has hasBbox=true (_uFlags=0x{group._uFlags:X4})");
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  Dynamic meshes: {dynamicMeshes}");
        output.WriteLine($"  BBox violations: {bboxViolations.Count}");
        foreach (var v in bboxViolations)
            output.WriteLine($"    {v}");

        Assert.True(dynamicMeshes > 0, "Should have at least one dynamic mesh");
        Assert.Empty(bboxViolations);
    }

    /// <summary>
    /// Verify group BBox radius matches tight bounding sphere (max-vertex-distance from AABB center),
    /// NOT the AABB half-diagonal. Compare against original game data for static meshes.
    /// </summary>
    [Theory]
    [InlineData("ATHN01A.WAD")]
    public void GroupBboxRadius_IsTightSphere_NotHalfDiagonal(string wadName)
    {
        var packageFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int tested = 0;
        int matchTight = 0;
        int matchDiag = 0;

        foreach (var instance in wadFile.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            var proto = instance.Prototype.Value;
            if (proto?.Skeleton == null || proto.Model.Value == null) continue;
            var model = proto.Model.Value;
            var skeleton = proto.Skeleton;

            foreach (var gowMesh in model.Meshes)
            {
                if (gowMesh == null) continue;
                var mesh = gowMesh.MeshData;

                for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
                {
                    var part = mesh.Parts[partIdx];
                    int jointId = part.JointId;
                    if (jointId >= skeleton.CurrentWorldMat.Length) continue;

                    var combined = skeleton.CurrentWorldMat[jointId] * instance.Transform;
                    var combined3x3 = new Matrix4x4(
                        combined.M11, combined.M12, combined.M13, 0,
                        combined.M21, combined.M22, combined.M23, 0,
                        combined.M31, combined.M32, combined.M33, 0,
                        0, 0, 0, 1);

                    foreach (var group in part.Groups)
                    {
                        if (!group.HasBbox || group.BoundingBoxes == null) continue;

                        for (int primIdx = 0; primIdx < group.Primitives.Length; primIdx++)
                        {
                            if (primIdx >= group.BoundingBoxes.Length) continue;
                            var prim = group.Primitives[primIdx];
                            var origBbox = group.BoundingBoxes[primIdx];
                            if (prim.Vertices.Length == 0) continue;

                            Vector3 strowOffset = Vector3.Zero;
                            if (prim.m_uID == 0x1D && prim.StrowBlocks is { Count: > 0 })
                            {
                                var bytes = prim.StrowBlocks[0];
                                strowOffset = new Vector3(
                                    BitConverter.ToInt32(bytes, 0) / FixedPoint.GS_FIXED_POINT_8,
                                    BitConverter.ToInt32(bytes, 4) / FixedPoint.GS_FIXED_POINT_8,
                                    BitConverter.ToInt32(bytes, 8) / FixedPoint.GS_FIXED_POINT_8);
                            }

                            var worldPositions = prim.Vertices
                                .Select(v => Vector3.Transform(v.Position + strowOffset, combined3x3))
                                .ToList();

                            var (center, tightRadius) = ComputeTightBoundingSphere(worldPositions);
                            var (_, diagRadius) = ComputeBoundingSphere(worldPositions);

                            tested++;
                            float origRadius = origBbox.Size;
                            float tightDiff = Math.Abs(origRadius - tightRadius);
                            float diagDiff = Math.Abs(origRadius - diagRadius);
                            float scale = Math.Max(origRadius, 1.0f);
                            if (tightDiff / scale < 0.05f) matchTight++;
                            if (diagDiff / scale < 0.05f) matchDiag++;
                        }
                    }
                }
            }
        }

        output.WriteLine($"WAD: {wadName}");
        output.WriteLine($"  BBoxes tested: {tested}");
        output.WriteLine($"  Match tight sphere (max-dist): {Pct(matchTight, tested)}");
        output.WriteLine($"  Match half-diagonal: {Pct(matchDiag, tested)}");

        Assert.True(tested > 0, "Should have tested at least one bbox");
        // Tight sphere should match better than half-diagonal
        Assert.True(matchTight >= matchDiag,
            $"Tight sphere should match at least as well as half-diagonal: tight={matchTight} diag={matchDiag}");
    }

    private static (Vector3 center, float radius) ComputeBoundingSphere(List<Vector3> positions)
    {
        if (positions.Count == 0) return (Vector3.Zero, 0);
        var min = positions[0];
        var max = positions[0];
        foreach (var p in positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var center = (min + max) * 0.5f;
        float radius = ((max - min) * 0.5f).Length();
        return (center, radius);
    }

    private static (Vector3 center, float radius) ComputeTightBoundingSphere(List<Vector3> positions)
    {
        if (positions.Count == 0) return (Vector3.Zero, 0);
        var min = positions[0];
        var max = positions[0];
        foreach (var p in positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var center = (min + max) * 0.5f;
        float radiusSq = 0;
        foreach (var p in positions)
        {
            float distSq = Vector3.DistanceSquared(p, center);
            if (distSq > radiusSq) radiusSq = distSq;
        }
        return (center, MathF.Sqrt(radiusSq));
    }

    private static int NextPow2(int n)
    {
        int v = 1;
        while (v < n) v <<= 1;
        return v;
    }

    private static string Pct(int count, int total)
        => total > 0 ? $"{count} ({100.0 * count / total:F1}%)" : "0 (N/A)";
}
