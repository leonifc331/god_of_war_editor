using System.Numerics;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class MeshPreprocessorTest
{
    // Helper: create a quad (2 triangles) with specified UV range
    private static (Vector2[] uvs, int[] indices) MakeQuad(float uMin, float uMax, float vMin, float vMax, int baseVertex = 0)
    {
        var uvs = new Vector2[]
        {
            new(uMin, vMin), new(uMax, vMin),
            new(uMax, vMax), new(uMin, vMax),
        };
        var indices = new int[]
        {
            baseVertex, baseVertex + 1, baseVertex + 2,
            baseVertex, baseVertex + 2, baseVertex + 3,
        };
        return (uvs, indices);
    }

    [Fact]
    public void UvShiftIslands_SingleIsland_CentersNearZero()
    {
        // Quad with UVs at [30,31]x[40,41] — should shift to [0,1]x[0,1]
        var (uvs, indices) = MakeQuad(30, 31, 40, 41);

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        Assert.Single(islands);
        // All shifted UVs should be in [0,1] range
        foreach (var uv in shifted)
        {
            Assert.InRange(uv.X, -0.5f, 1.5f);
            Assert.InRange(uv.Y, -0.5f, 1.5f);
        }
        // Shift should be integer amounts
        Assert.Equal(MathF.Floor(islands[0].UvShift.X), islands[0].UvShift.X);
        Assert.Equal(MathF.Floor(islands[0].UvShift.Y), islands[0].UvShift.Y);
        Assert.False(islands[0].ExceedsLimit);
    }

    [Fact]
    public void UvShiftIslands_TwoDisconnectedIslands_ShiftedIndependently()
    {
        // Two separate quads: island A at [30,31]x[40,41], island B at [-20,-19]x[-10,-9]
        var uvsA = new Vector2[] { new(30, 40), new(31, 40), new(31, 41), new(30, 41) };
        var uvsB = new Vector2[] { new(-20, -10), new(-19, -10), new(-19, -9), new(-20, -9) };

        var uvs = uvsA.Concat(uvsB).ToArray();
        var indices = new int[]
        {
            0, 1, 2, 0, 2, 3, // island A
            4, 5, 6, 4, 6, 7, // island B
        };

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        Assert.Equal(2, islands.Count);

        // Both islands should be centered near zero
        for (int i = 0; i < shifted.Length; i++)
        {
            Assert.InRange(shifted[i].X, -1.5f, 1.5f);
            Assert.InRange(shifted[i].Y, -1.5f, 1.5f);
        }

        // Each island should have different shifts
        var shifts = islands.Select(i => i.UvShift).ToList();
        Assert.NotEqual(shifts[0], shifts[1]);
    }

    [Fact]
    public void UvShiftIslands_AlreadyNearZero_NoChange()
    {
        var (uvs, indices) = MakeQuad(0, 1, 0, 1);

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        Assert.Single(islands);
        // UVs should be unchanged (shift is 0,0)
        for (int i = 0; i < uvs.Length; i++)
        {
            Assert.Equal(uvs[i].X, shifted[i].X);
            Assert.Equal(uvs[i].Y, shifted[i].Y);
        }
        Assert.Equal(0, islands[0].UvShift.X);
        Assert.Equal(0, islands[0].UvShift.Y);
    }

    [Fact]
    public void UvShiftIslands_NegativeUvs_ShiftedCorrectly()
    {
        var (uvs, indices) = MakeQuad(-30, -29, -40, -39);

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        Assert.Single(islands);
        foreach (var uv in shifted)
        {
            Assert.InRange(uv.X, -0.5f, 1.5f);
            Assert.InRange(uv.Y, -0.5f, 1.5f);
        }
    }

    [Fact]
    public void UvShiftIslands_LargeIsland_MarkedAsExceeding()
    {
        // Quad spanning UV [0, 20] — with 256px texture: 256*10 = 2560 > 2047 even after centering
        var (uvs, indices) = MakeQuad(0, 20, 0, 20);

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        Assert.Single(islands);
        Assert.True(islands[0].ExceedsLimit);
    }

    [Fact]
    public void UvShiftIslands_SmallTextureAllowsLargeUv()
    {
        // UV range [0, 50] with 16px texture: 16*25 = 400 < 2047 after centering
        var (uvs, indices) = MakeQuad(0, 50, 0, 50);

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 16, 16);

        Assert.Single(islands);
        Assert.False(islands[0].ExceedsLimit);
    }

    [Fact]
    public void UvShiftIslands_SharedEdgeVertices_SameIsland()
    {
        // Two triangles sharing an edge (vertices 1,2) = same island
        var uvs = new Vector2[]
        {
            new(30, 40), new(31, 40), new(30, 41), // triangle 0
            new(31, 41), // triangle 1 shares verts 1,2
        };
        var indices = new int[]
        {
            0, 1, 2, // tri 0
            1, 3, 2, // tri 1 — shares edge (1,2)
        };

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        Assert.Single(islands);
        Assert.Equal(4, islands[0].VertexIndices.Length);
    }

    [Fact]
    public void UvShiftIslands_EmptyInput_ReturnsEmpty()
    {
        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(
            Array.Empty<Vector2>(), Array.Empty<int>(), 256, 256);

        Assert.Empty(islands);
        Assert.Empty(shifted);
    }

    [Fact]
    public void UvShift_PreservesIntegerDifference()
    {
        // The UV shift must be exactly integer — this ensures REPEAT wrap visuals are preserved
        var (uvs, indices) = MakeQuad(30.3f, 31.7f, 40.1f, 41.9f);

        var (shifted, islands) = MeshPreprocessor.UvShiftIslands(uvs, indices, 256, 256);

        for (int i = 0; i < uvs.Length; i++)
        {
            float diffU = shifted[i].X - uvs[i].X;
            float diffV = shifted[i].Y - uvs[i].Y;
            Assert.Equal(MathF.Round(diffU), diffU, 4); // integer shift
            Assert.Equal(MathF.Round(diffV), diffV, 4);
        }
    }

    [Fact]
    public void UvShift_RoundTrip_PreservesGeometry()
    {
        // Create mesh with large UVs, shift, build DMA, parse back, verify
        var positions = new Vector3[]
        {
            new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0),
        };
        var normals = new Vector3[]
        {
            Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
        };
        var originalUvs = new Vector2[]
        {
            new(30, 40), new(31, 40), new(31, 41), new(30, 41),
        };
        var indices = new int[] { 0, 1, 2, 0, 2, 3 };

        // Step 1: UV shift
        var (shiftedUvs, islands) = MeshPreprocessor.UvShiftIslands(originalUvs, indices, 256, 256);
        Assert.Single(islands);
        Assert.False(islands[0].ExceedsLimit);

        // Step 2: Build DMA with shifted UVs
        var builder = DmaVifBuilder.Default;
        var result = builder.Build(positions, normals, shiftedUvs, indices);
        Assert.True(result.DmaData.Length > 0);

        // Step 3: Parse back via RenTriParm + ParsePackets
        var prim = new RenTriParm
        {
            m_uID = 0x1D,
            _uNumDMAChunks = result.NumDmaChunks,
            _uMaterialID = 0,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = 0x10,
            _FlagsMask = 0,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = result.NumStrips,
            _uNumVertices = result.NumVertices,
        };
        DmaVifParser.ParsePackets(new BufStack(result.DmaData), prim);

        // Verify: positions are close to original (within fixed-point precision)
        Assert.True(prim.Vertices.Length >= positions.Length);
        float posTolerance = 1.0f / FixedPoint.GS_FIXED_POINT_8 + 0.001f;
        for (int i = 0; i < prim.Vertices.Length; i++)
        {
            var actual = prim.Vertices[i].Position;
            bool found = positions.Any(expected =>
                Math.Abs(expected.X - actual.X) < posTolerance &&
                Math.Abs(expected.Y - actual.Y) < posTolerance &&
                Math.Abs(expected.Z - actual.Z) < posTolerance);
            Assert.True(found, $"Parsed vertex[{i}] position {actual} not found in source positions");
        }

        // Verify: UVs are shifted (near [0,1] range, not [30,41])
        Assert.True(prim.UVs.Length > 0);
        float uvTolerance = 1.0f / FixedPoint.GS_FIXED_POINT_24 + 0.001f;
        for (int i = 0; i < prim.UVs[0].Length; i++)
        {
            var actual = prim.UVs[0][i];
            bool found = shiftedUvs.Any(expected =>
                Math.Abs(expected.X - actual.X) < uvTolerance &&
                Math.Abs(expected.Y - actual.Y) < uvTolerance);
            Assert.True(found, $"Parsed UV[{i}] {actual} not found in shifted UVs");
        }
    }

    // ---- Spatial Partition Tests ----

    [Fact]
    public void SpatialPartition_SingleCell_AllSameCell()
    {
        // Small mesh fits in one cell
        var positions = new Vector3[]
        {
            new(0, 0, 0), new(1, 0, 0), new(0, 1, 0),
        };
        var indices = new int[] { 0, 1, 2 };

        var (triCellIds, grid) = MeshPreprocessor.SpatialPartition(positions, indices, 2);

        Assert.Single(triCellIds);
        // With 2 divisions on a 1-unit mesh, there's only 1 cell with geometry
    }

    [Fact]
    public void SpatialPartition_FourQuadrants_FourCells()
    {
        // Four quads placed in different quadrants of XZ plane (Y=0)
        var positions = new Vector3[]
        {
            // Quad 0: X=[0,1], Z=[0,1]
            new(0.25f, 0, 0.25f), new(0.75f, 0, 0.25f), new(0.25f, 0, 0.75f),
            // Quad 1: X=[2,3], Z=[0,1]
            new(2.25f, 0, 0.25f), new(2.75f, 0, 0.25f), new(2.25f, 0, 0.75f),
            // Quad 2: X=[0,1], Z=[2,3]
            new(0.25f, 0, 2.25f), new(0.75f, 0, 2.25f), new(0.25f, 0, 2.75f),
            // Quad 3: X=[2,3], Z=[2,3]
            new(2.25f, 0, 2.25f), new(2.75f, 0, 2.25f), new(2.25f, 0, 2.75f),
        };
        var indices = new int[]
        {
            0, 1, 2,   // quad 0
            3, 4, 5,   // quad 1
            6, 7, 8,   // quad 2
            9, 10, 11, // quad 3
        };

        var (triCellIds, grid) = MeshPreprocessor.SpatialPartition(positions, indices, 2);

        Assert.Equal(4, triCellIds.Length);
        // Each quad should be in a different cell
        var uniqueCells = triCellIds.Distinct().Count();
        Assert.Equal(4, uniqueCells);
    }

    [Fact]
    public void SpatialPartition_2D_IgnoresFlatAxis()
    {
        // Flat mesh (Y=0 everywhere) should not subdivide Y axis
        var positions = new Vector3[]
        {
            new(0, 0, 0), new(10, 0, 0), new(0, 0, 10), new(10, 0, 10),
        };
        var indices = new int[] { 0, 1, 2, 1, 3, 2 };

        var (triCellIds, grid) = MeshPreprocessor.SpatialPartition(positions, indices, 3);

        Assert.Equal(1, grid.CellCountY); // flat axis not subdivided
        Assert.Equal(3, grid.CellCountX);
        Assert.Equal(3, grid.CellCountZ);
    }

    [Fact]
    public void SpatialPartition_EmptyInput_ReturnsEmpty()
    {
        var (triCellIds, grid) = MeshPreprocessor.SpatialPartition(
            Array.Empty<Vector3>(), Array.Empty<int>(), 2);

        Assert.Empty(triCellIds);
    }

    [Fact]
    public void GroupTrianglesByCellId_CorrectGrouping()
    {
        var triCellIds = new int[] { 0, 1, 0, 2 }; // 4 triangles in cells 0, 1, 0, 2
        var indices = new int[]
        {
            0, 1, 2,  // tri 0 → cell 0
            3, 4, 5,  // tri 1 → cell 1
            6, 7, 8,  // tri 2 → cell 0
            9, 10, 11 // tri 3 → cell 2
        };

        var groups = MeshPreprocessor.GroupTrianglesByCellId(triCellIds, indices);

        Assert.Equal(3, groups.Count);
        Assert.Equal(6, groups[0].Count); // 2 triangles × 3 indices
        Assert.Equal(3, groups[1].Count); // 1 triangle
        Assert.Equal(3, groups[2].Count); // 1 triangle
    }

    [Fact]
    public void SpatialPartition_MeshMarshalRoundTrip()
    {
        // Create a simple mesh, partition it, marshal, parse back, verify multi-part structure
        var positions = new Vector3[]
        {
            // Two well-separated triangles
            new(0, 0, 0), new(1, 0, 0), new(0, 1, 0),     // near origin
            new(10, 0, 10), new(11, 0, 10), new(10, 1, 10), // far away
        };
        var normals = new Vector3[]
        {
            Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
            Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
        };
        var uvs = new Vector2[]
        {
            new(0, 0), new(1, 0), new(0, 1),
            new(0, 0), new(1, 0), new(0, 1),
        };
        var indices = new int[] { 0, 1, 2, 3, 4, 5 };

        // Partition into cells
        var (triCellIds, grid) = MeshPreprocessor.SpatialPartition(positions, indices, 2);
        Assert.Equal(2, triCellIds.Length);
        // Triangles should be in different cells (they're far apart)
        Assert.NotEqual(triCellIds[0], triCellIds[1]);

        // Build per-cell vertex arrays using GroupTrianglesByCellId
        var cellGroups = MeshPreprocessor.GroupTrianglesByCellId(triCellIds, indices);

        // Build parts manually (simulating what GltfImporter does)
        var parts = new List<RenModelPart>();
        var partSpheres = new List<BoundingBox>();
        foreach (var (cellId, cellIndices) in cellGroups.OrderBy(kv => kv.Key))
        {
            // Remap indices to compact vertex set
            var vertexMap = new Dictionary<int, int>();
            var remapped = new int[cellIndices.Count];
            for (int i = 0; i < cellIndices.Count; i++)
            {
                if (!vertexMap.TryGetValue(cellIndices[i], out int newIdx))
                {
                    newIdx = vertexMap.Count;
                    vertexMap[cellIndices[i]] = newIdx;
                }
                remapped[i] = newIdx;
            }

            var cellPositions = new Vector3[vertexMap.Count];
            var cellNormals = new Vector3[vertexMap.Count];
            var cellUvs = new Vector2[vertexMap.Count];
            foreach (var (origIdx, newIdx) in vertexMap)
            {
                cellPositions[newIdx] = positions[origIdx];
                cellNormals[newIdx] = normals[origIdx];
                cellUvs[newIdx] = uvs[origIdx];
            }

            var vertices = cellPositions.Select((p, i) =>
                new Vertex(p, 0, 0, 0, i == 0)).ToArray();

            var result = DmaVifBuilder.Default.Build(cellPositions, cellNormals, cellUvs, remapped);

            var prim = new RenTriParm
            {
                m_uID = 0x1D,
                _uNumDMAChunks = result.NumDmaChunks,
                _uMaterialID = 0,
                _uNumTransforms = 0,
                _uNumInstances = 1,
                _Flags = 0x10,
                _FlagsMask = 0,
                _uNumChunkSets = 1,
                _uChunksPerVU1Buff = 1,
                _uNextFreeVuBufferId = 0,
                _uNumStrips = result.NumStrips,
                _uNumVertices = result.NumVertices,
                Vertices = vertices,
                Normals = cellNormals,
                UVs = new[] { cellUvs },
                Colors = new[] { Enumerable.Repeat(Vector4.One, vertexMap.Count).ToArray() },
                Indices = remapped,
                JointMaps = Array.Empty<uint[]>(),
            };

            var bbox = GltfImporter_CalculateBoundingSphere(cellPositions);

            var group = new RenPartDetailSet
            {
                _fMaxZ = -34359738368.0f,
                _uNumPrims = 1,
                _uFlags = 0x01,
                Primitives = new[] { prim },
                BoundingBoxes = new[] { bbox },
            };

            partSpheres.Add(bbox);
            parts.Add(new RenModelPart
            {
                _uNumParents = 1,
                JointId = 0,
                Groups = new[] { group },
            });
        }

        // Build BVH sphere tree matching game format
        var vectors = MeshPreprocessor.BuildSphereTree(partSpheres.ToArray());

        var mesh = new Mesh
        {
            Magic = Mesh.MESH_MAGIC,
            PartsCount = (uint)parts.Count,
            TotalTriangles = 0,
            TotalVertices = 0,
            TotalStrips = 0,
            VectorsCount = (uint)vectors.Length,
            Pad1c = 0,
            Flags = 0x10,
            Pad24 = 0,
            SkeletonJointsCount = 1,
            BlendJointsCount = 0,
            Unk30 = 0,
            BaseBoneIndex = 0,
            RootJointName = "main",
            Parts = parts.ToArray(),
            Vectors = vectors,
            BlendJoints = Array.Empty<BlendJoint>(),
        };

        var marshalled = mesh.Marshal(DmaVifBuilder.Default);
        Assert.True(marshalled.Length > 0);

        var parsed = Mesh.Parse(new BufStack(marshalled));

        Assert.Equal(Mesh.MESH_MAGIC, parsed.Magic);
        Assert.Equal((uint)parts.Count, parsed.PartsCount);
        Assert.Equal(parts.Count, parsed.Parts.Length);
        Assert.Equal(0x10u, parsed.Flags);

        // Each part should have 1 group with 1 primitive
        foreach (var part in parsed.Parts)
        {
            Assert.Single(part.Groups);
            Assert.Single(part.Groups[0].Primitives);
            Assert.Equal(0x01u, part.Groups[0]._uFlags);
            Assert.Single(part.Groups[0].BoundingBoxes);
            Assert.True(part.Groups[0].Primitives[0].Vertices.Length >= 3);
        }

        // Total vertices across all parts should be >= original 6
        int totalVerts = parsed.Parts.Sum(p => p.Groups[0].Primitives[0].Vertices.Length);
        Assert.True(totalVerts >= 6, $"Total vertices {totalVerts} should be >= 6");

        // Verify BVH sphere tree structure
        int expectedNodes = 2 * MeshPreprocessorTestHelper.NextPow2(parts.Count) - 1;
        Assert.Equal(expectedNodes, parsed.Vectors.Length);

        // Root should be internal node (PartIndex=-1) for multi-part, or leaf for single
        if (parts.Count > 1)
            Assert.Equal(-1, parsed.Vectors[0].PartIndex);

        // All part indices 0..N-1 should appear in leaf nodes
        var leafPartIndices = parsed.Vectors.Where(v => v.PartIndex >= 0)
            .Select(v => (int)v.PartIndex).OrderBy(x => x).ToArray();
        Assert.Equal(Enumerable.Range(0, parts.Count).ToArray(), leafPartIndices);
    }

    private static class MeshPreprocessorTestHelper
    {
        public static int NextPow2(int n)
        {
            int v = 1;
            while (v < n) v <<= 1;
            return v;
        }
    }

    private static BoundingBox GltfImporter_CalculateBoundingSphere(Vector3[] positions)
    {
        if (positions.Length == 0)
            return new BoundingBox { Pos = Vector3.Zero, Size = 0 };
        var min = positions[0];
        var max = positions[0];
        for (int i = 1; i < positions.Length; i++)
        {
            min = Vector3.Min(min, positions[i]);
            max = Vector3.Max(max, positions[i]);
        }
        var center = (min + max) * 0.5f;
        float radius = 0;
        for (int i = 0; i < positions.Length; i++)
            radius = MathF.Max(radius, Vector3.Distance(center, positions[i]));
        return new BoundingBox { Pos = center, Size = radius };
    }

    // ---- BVH Sphere Tree Tests ----

    [Fact]
    public void BuildSphereTree_SinglePart_SingleLeaf()
    {
        var spheres = new BoundingBox[]
        {
            new() { Pos = new Vector3(1, 2, 3), Size = 5 },
        };
        var tree = MeshPreprocessor.BuildSphereTree(spheres);

        Assert.Single(tree);
        Assert.Equal(0, tree[0].PartIndex); // leaf pointing to part 0
        Assert.Equal(5f, tree[0].Radius); // radius
        Assert.Equal(1f, tree[0].X); // x
    }

    [Fact]
    public void BuildSphereTree_TwoParts_ThreeNodes()
    {
        var spheres = new BoundingBox[]
        {
            new() { Pos = new Vector3(0, 0, 0), Size = 1 },
            new() { Pos = new Vector3(10, 0, 0), Size = 1 },
        };
        var tree = MeshPreprocessor.BuildSphereTree(spheres);

        // nextPow2(2)=2, total=3 nodes
        Assert.Equal(3, tree.Length);
        Assert.Equal(-1, tree[0].PartIndex); // root = internal node
        Assert.Equal(0, tree[1].PartIndex);  // left leaf = part 0
        Assert.Equal(1, tree[2].PartIndex);  // right leaf = part 1

        // Root sphere should contain both children
        Assert.True(tree[0].Radius >= 5.5f, $"Root radius {tree[0].Radius} should contain both parts");
    }

    [Fact]
    public void BuildSphereTree_14Parts_31Nodes()
    {
        // Matches the game example: 14 parts → 31 nodes (nextPow2(14)=16, 2*16-1=31)
        var spheres = new BoundingBox[14];
        for (int i = 0; i < 14; i++)
            spheres[i] = new BoundingBox { Pos = new Vector3(i * 10, 0, 0), Size = 3 };

        var tree = MeshPreprocessor.BuildSphereTree(spheres);

        Assert.Equal(31, tree.Length);

        // First 15 nodes are internal (indices 0..14)
        for (int i = 0; i < 15; i++)
        {
            // Internal or propagated from single valid child
            Assert.True(tree[i].PartIndex == -1 || tree[i].PartIndex == -42,
                $"Node {i} should be internal or unused, got PartIndex={tree[i].PartIndex}");
        }

        // Leaf slots 15..30: 14 parts + 2 unused
        int partCount = 0, unusedCount = 0;
        for (int i = 15; i < 31; i++)
        {
            if (tree[i].PartIndex >= 0) partCount++;
            else if (tree[i].PartIndex == -42) unusedCount++;
        }
        Assert.Equal(14, partCount);
        Assert.Equal(2, unusedCount);

        // Root should be internal
        Assert.Equal(-1, tree[0].PartIndex);
        // Root sphere should be large enough to contain all parts (span ~130 units)
        Assert.True(tree[0].Radius > 60, $"Root radius {tree[0].Radius} should be large");
    }

    [Fact]
    public void BuildSphereTree_Empty_ReturnsEmpty()
    {
        var tree = MeshPreprocessor.BuildSphereTree(Array.Empty<BoundingBox>());
        Assert.Empty(tree);
    }

    // ---- Full Round-Trip Tests ----

    [Fact]
    public void UvShift_FullMeshMarshalRoundTrip()
    {
        // Full Mesh.Marshal → Mesh.Parse round-trip with UV-shifted primitive
        var vertices = new Vertex[]
        {
            new(new Vector3(0, 0, 0), 0, 0, 0, true),
            new(new Vector3(1, 0, 0), 0, 0, 0, true),
            new(new Vector3(1, 1, 0), 0, 0, 0, false),
            new(new Vector3(0, 1, 0), 0, 0, 0, false),
        };

        // UVs already shifted from [30..31] to [0..1]
        var uvs = new Vector2[] { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };

        var prim = new RenTriParm
        {
            m_uID = 0x1D,
            _uNumDMAChunks = 0,
            _uMaterialID = 0,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = 0x10,
            _FlagsMask = 0,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = 1,
            _uNumVertices = 4,
            Vertices = vertices,
            Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
            UVs = new[] { uvs },
            Colors = new[] { new Vector4[] { Vector4.One, Vector4.One, Vector4.One, Vector4.One } },
            Indices = new[] { 0, 1, 2, 0, 2, 3 },
            JointMaps = Array.Empty<uint[]>(),
        };

        var group = new RenPartDetailSet
        {
            _fMaxZ = -34359738368.0f,
            _uNumPrims = 1,
            _uFlags = 0x01,
            Primitives = new[] { prim },
            BoundingBoxes = new[] { new BoundingBox { Pos = new(0.5f, 0.5f, 0), Size = 1.0f } },
        };

        var part = new RenModelPart
        {
            _uNumParents = 1,
            JointId = 0,
            Groups = new[] { group },
        };

        var mesh = new Mesh
        {
            Magic = Mesh.MESH_MAGIC,
            PartsCount = 1,
            TotalTriangles = 0,
            TotalVertices = 0,
            TotalStrips = 0,
            VectorsCount = 1,
            Pad1c = 0,
            Flags = 0x10,
            Pad24 = 0,
            SkeletonJointsCount = 1,
            BlendJointsCount = 0,
            Unk30 = 0,
            BaseBoneIndex = 0,
            RootJointName = "main",
            Parts = new[] { part },
            Vectors = new[]
            {
                new MeshVector
                {
                    PartIndex = -1,
                    InstanceIndex = 0,
                    Radius = 1.0f,
                    X = 0.5f,
                    Y = 0.5f,
                    Z = 0,
                }
            },
            BlendJoints = Array.Empty<BlendJoint>(),
        };

        var marshalled = mesh.Marshal(DmaVifBuilder.Default);
        Assert.True(marshalled.Length > 0);

        var parsed = Mesh.Parse(new BufStack(marshalled));

        Assert.Equal(Mesh.MESH_MAGIC, parsed.Magic);
        Assert.Equal(1u, parsed.PartsCount);
        Assert.Equal(0x10u, parsed.Flags);
        Assert.Single(parsed.Parts);
        Assert.Single(parsed.Parts[0].Groups);
        Assert.Single(parsed.Parts[0].Groups[0].Primitives);

        var parsedPrim = parsed.Parts[0].Groups[0].Primitives[0];
        Assert.True(parsedPrim.Vertices.Length >= 4);
        Assert.Equal((ushort)0x1D, parsedPrim.m_uID);
        Assert.Equal(0x10u, parsedPrim._Flags);

        // Verify BBox survived
        Assert.Equal(0x01u, parsed.Parts[0].Groups[0]._uFlags);
        Assert.Single(parsed.Parts[0].Groups[0].BoundingBoxes);

        // Verify MeshVector survived
        Assert.Single(parsed.Vectors);
        Assert.Equal(-1, parsed.Vectors[0].PartIndex);
    }
}
