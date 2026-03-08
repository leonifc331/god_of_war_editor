using System.Numerics;
using GowEditor.Core.Import;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class GltfImportTest
{
    [Fact]
    public void DmaVifBuilderRoundTrip()
    {
        var positions = new Vector3[]
        {
            new(-1, -1, -1), new(1, -1, -1), new(1, 1, -1), new(-1, 1, -1),
            new(-1, -1, 1), new(1, -1, 1), new(1, 1, 1), new(-1, 1, 1),
        };
        var normals = new Vector3[]
        {
            Vector3.Normalize(new(-1, -1, -1)), Vector3.Normalize(new(1, -1, -1)),
            Vector3.Normalize(new(1, 1, -1)), Vector3.Normalize(new(-1, 1, -1)),
            Vector3.Normalize(new(-1, -1, 1)), Vector3.Normalize(new(1, -1, 1)),
            Vector3.Normalize(new(1, 1, 1)), Vector3.Normalize(new(-1, 1, 1)),
        };
        var uvs = new Vector2[]
        {
            new(0, 0), new(1, 0), new(1, 1), new(0, 1),
            new(0, 0), new(1, 0), new(1, 1), new(0, 1),
        };
        var indices = new int[]
        {
            0, 1, 2, 0, 2, 3, // front
            4, 6, 5, 4, 7, 6, // back
            0, 4, 5, 0, 5, 1, // bottom
            2, 6, 7, 2, 7, 3, // top
            0, 3, 7, 0, 7, 4, // left
            1, 5, 6, 1, 6, 2, // right
        };

        var result = DmaVifBuilder.Default.Build(positions, normals, uvs, indices);
        Assert.True(result.DmaData.Length > 0, "DMA data should not be empty");
        Assert.True(result.NumVertices <= 36, $"Expected <= 36 vertices after stripification, got {result.NumVertices}");
        Assert.True(result.NumVertices > 0, "Expected > 0 vertices");
        Assert.True(result.NumStrips > 0 && result.NumStrips <= 12, $"Expected 1-12 strips, got {result.NumStrips}");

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

        var buf = new BufStack(result.DmaData);
        DmaVifParser.ParsePackets(buf, prim);

        int realTriCount = 0;
        for (int ti = 0; ti < prim.Indices.Length / 3; ti++)
        {
            var pa = prim.Vertices[prim.Indices[ti * 3]].Position;
            var pb = prim.Vertices[prim.Indices[ti * 3 + 1]].Position;
            var pc = prim.Vertices[prim.Indices[ti * 3 + 2]].Position;
            if (pa != pb && pb != pc && pa != pc) realTriCount++;
        }
        Assert.Equal(12, realTriCount);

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

        float ratio = (float)result.NumVertices / 12;
        Assert.True(ratio < 2.5f, $"Strip efficiency too low: {ratio:F2} verts/tri (expected < 2.5)");
    }

    [Fact]
    public void DmaVifBuilderUnpackCodes()
    {
        var positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) };
        var normals = new Vector3[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uvs = new Vector2[] { new(0, 0), new(1, 0), new(0, 1) };
        var indices = new int[] { 0, 1, 2 };

        var result = DmaVifBuilder.Default.Build(positions, normals, uvs, indices);
        var data = result.DmaData;

        var foundCodes = new List<byte>();
        for (int i = 0; i < data.Length - 3; i++)
        {
            byte cmd = data[i + 3];
            if (cmd > 0x60 && cmd < 0x80)
                foundCodes.Add(cmd);
        }

        Assert.Contains((byte)0x6C, foundCodes); // V4-32 for metadata
        Assert.Contains((byte)0x6D, foundCodes); // V4-16 for positions
        Assert.Contains((byte)0x6A, foundCodes); // V3-8 for normals
        Assert.Contains((byte)0x65, foundCodes); // V2-16 for UVs
        Assert.Contains((byte)0x6E, foundCodes); // V4-8 for colors
        Assert.DoesNotContain((byte)0x64, foundCodes); // NOT V2-32 (UVs fit in 16-bit)
        Assert.DoesNotContain((byte)0x72, foundCodes); // wrong V3-8
    }

    [Fact]
    public void DmaVifBuilderExtendedPrecisionUV()
    {
        // UVs that exceed 16-bit fixed-point range [-8.0, ~7.999]
        var positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) };
        var normals = new Vector3[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uvs = new Vector2[] { new(0, 0), new(50, 0), new(0, 50) }; // far beyond ±8 range
        var indices = new int[] { 0, 1, 2 };

        // Without extended precision: UVs get clamped
        var resultClamped = DmaVifBuilder.Default.Build(positions, normals, uvs, indices);
        Assert.Equal(0, resultClamped.UV32ChunkCount);

        // With extended precision: UVs use V2-32
        var resultExt = DmaVifBuilder.Default.Build(positions, normals, uvs, indices,
            allowExtendedPrecision: true);
        Assert.True(resultExt.UV32ChunkCount > 0, "Expected UV32 chunks for large UVs");

        // Verify V2-32 opcode (0x69) is present
        var foundCodes = new List<byte>();
        for (int i = 0; i < resultExt.DmaData.Length - 3; i++)
        {
            byte cmd = resultExt.DmaData[i + 3];
            if (cmd > 0x60 && cmd < 0x80)
                foundCodes.Add(cmd);
        }
        Assert.Contains((byte)0x64, foundCodes); // V2-32 for extended UVs
        Assert.DoesNotContain((byte)0x65, foundCodes); // NOT V2-16 (all UVs overflow)

        // Round-trip: parse back and verify UV values are preserved
        var prim = new RenTriParm
        {
            m_uID = 0x1D,
            _uNumDMAChunks = resultExt.NumDmaChunks,
            _uMaterialID = 0,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = 0x10,
            _FlagsMask = 0,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = resultExt.NumStrips,
            _uNumVertices = resultExt.NumVertices,
        };
        DmaVifParser.ParsePackets(new BufStack(resultExt.DmaData), prim);

        float uvTolerance = 1.0f / FixedPoint.GS_FIXED_POINT_24 + 0.001f;
        for (int i = 0; i < prim.Vertices.Length; i++)
        {
            var parsedUV = prim.UVs[0][i];
            bool found = uvs.Any(expected =>
                Math.Abs(expected.X - parsedUV.X) < uvTolerance &&
                Math.Abs(expected.Y - parsedUV.Y) < uvTolerance);
            Assert.True(found, $"Parsed UV[{i}] ({parsedUV}) not found in source UVs (tolerance={uvTolerance})");
        }
    }

    [Fact]
    public void DmaVifBuilderExtendedPrecisionPosition()
    {
        // Positions that exceed 16-bit fixed-point range [-2048, ~2047.9]
        var positions = new Vector3[] { new(0, 0, 0), new(3000, 0, 0), new(0, 3000, 0) };
        var normals = new Vector3[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uvs = new Vector2[] { new(0, 0), new(1, 0), new(0, 1) };
        var indices = new int[] { 0, 1, 2 };

        var resultExt = DmaVifBuilder.Default.Build(positions, normals, uvs, indices,
            allowExtendedPrecision: true);
        Assert.True(resultExt.Position32ChunkCount > 0, "Expected Position32 chunks for large positions");

        // Round-trip
        var prim = new RenTriParm
        {
            m_uID = 0x1D,
            _uNumDMAChunks = resultExt.NumDmaChunks,
            _uMaterialID = 0,
            _uNumTransforms = 0,
            _uNumInstances = 1,
            _Flags = 0x10,
            _FlagsMask = 0,
            _uNumChunkSets = 1,
            _uChunksPerVU1Buff = 1,
            _uNextFreeVuBufferId = 0,
            _uNumStrips = resultExt.NumStrips,
            _uNumVertices = resultExt.NumVertices,
        };
        DmaVifParser.ParsePackets(new BufStack(resultExt.DmaData), prim);

        float posTolerance = 1.0f / FixedPoint.GS_FIXED_POINT_8 + 0.001f;
        for (int i = 0; i < prim.Vertices.Length; i++)
        {
            var actual = prim.Vertices[i].Position;
            bool found = positions.Any(expected =>
                Math.Abs(expected.X - actual.X) < posTolerance &&
                Math.Abs(expected.Y - actual.Y) < posTolerance &&
                Math.Abs(expected.Z - actual.Z) < posTolerance);
            Assert.True(found, $"Parsed position[{i}] ({actual}) not found in source positions");
        }
    }

    [Fact]
    public void DmaVifBuilderSmallValuesStay16Bit()
    {
        // Values within 16-bit range should NOT use 32-bit even with extended precision enabled
        var positions = new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0) };
        var normals = new Vector3[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uvs = new Vector2[] { new(0, 0), new(1, 0), new(0, 1) };
        var indices = new int[] { 0, 1, 2 };

        var result = DmaVifBuilder.Default.Build(positions, normals, uvs, indices,
            allowExtendedPrecision: true);
        Assert.Equal(0, result.UV32ChunkCount);
        Assert.Equal(0, result.Position32ChunkCount);
    }

    [Fact]
    public void MeshMarshalParseRoundTrip()
    {
        var vertices = new Vertex[]
        {
            new(new Vector3(0, 0, 0), 0, 0, 0, true),
            new(new Vector3(1, 0, 0), 0, 0, 0, true),
            new(new Vector3(0, 1, 0), 0, 0, 0, false),
        };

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
            _uNumVertices = 3,
            Vertices = vertices,
            Normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ },
            UVs = new[] { new Vector2[] { new(0, 0), new(1, 0), new(0, 1) } },
            Colors = new[] { new Vector4[] { new(1, 1, 1, 1), new(1, 1, 1, 1), new(1, 1, 1, 1) } },
            Indices = new[] { 0, 1, 2 },
            JointMaps = Array.Empty<uint[]>(),
        };

        var group = new RenPartDetailSet
        {
            _fMaxZ = 10000f,
            _uNumPrims = 1,
            _uFlags = 0,
            Primitives = new[] { prim },
            BoundingBoxes = Array.Empty<BoundingBox>(),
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
            VectorsCount = 0,
            Pad1c = 0,
            Flags = 0x10,
            Pad24 = 0,
            SkeletonJointsCount = 1,
            BlendJointsCount = 0,
            Unk30 = 0,
            BaseBoneIndex = 0,
            RootJointName = "main",
            Parts = new[] { part },
            Vectors = Array.Empty<MeshVector>(),
            BlendJoints = Array.Empty<BlendJoint>(),
        };

        var marshalled = mesh.Marshal(DmaVifBuilder.Default);
        Assert.True(marshalled.Length > 0);

        var parsedMesh = Mesh.Parse(new BufStack(marshalled));

        Assert.Equal(Mesh.MESH_MAGIC, parsedMesh.Magic);
        Assert.Equal(1u, parsedMesh.PartsCount);
        Assert.Equal(0x10u, parsedMesh.Flags);
        Assert.Equal(1u, parsedMesh.SkeletonJointsCount);
        Assert.Equal("main", parsedMesh.RootJointName);
        Assert.Single(parsedMesh.Parts);
        Assert.Single(parsedMesh.Parts[0].Groups);
        Assert.Single(parsedMesh.Parts[0].Groups[0].Primitives);

        var parsedPrim = parsedMesh.Parts[0].Groups[0].Primitives[0];
        Assert.True(parsedPrim.Vertices.Length > 0);
        Assert.Equal((ushort)0x1D, parsedPrim.m_uID);
        Assert.Equal(0x10u, parsedPrim._Flags);
    }

    [Fact]
    public void TextureConverterRoundTrip()
    {
        int width = 4, height = 4;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                pixels[i + 0] = (byte)(x * 85);
                pixels[i + 1] = (byte)(y * 85);
                pixels[i + 2] = 128;
                pixels[i + 3] = 255;
            }
        }

        var converted = TextureConverter.ConvertRGBA(pixels, width, height, "test_tex", true);

        Assert.Equal(Gfx.GFX_MAGIC, converted.TextureGfx.Magic);
        Assert.Equal(4u, converted.TextureGfx.Width);
        Assert.Equal(4u, converted.TextureGfx.Height);
        Assert.Equal(8u, converted.TextureGfx.Bpi);

        Assert.NotNull(converted.PaletteGfx);
        Assert.Equal(16u, converted.PaletteGfx!.Width);
        Assert.Equal(16u, converted.PaletteGfx.Height);
        Assert.Equal(32u, converted.PaletteGfx.Bpi);

        Assert.Equal(Txr.TXR_MAGIC, converted.Txr.Magic);
        Assert.Equal("GFX_test_tex", converted.Txr.GfxName);

        var texGfxData = converted.TextureGfx.Marshal();
        var parsedTexGfx = Gfx.Parse(new BufStack(texGfxData));
        Assert.Equal(4u, parsedTexGfx.Width);
        Assert.Equal(8u, parsedTexGfx.Bpi);

        var palGfxData = converted.PaletteGfx.Marshal();
        var parsedPalGfx = Gfx.Parse(new BufStack(palGfxData));
        Assert.Equal(16u, parsedPalGfx.Width);
        Assert.Equal(32u, parsedPalGfx.Bpi);

        var txrData = converted.Txr.Marshal();
        var parsedTxr = Txr.Parse(new BufStack(txrData));
        Assert.Equal("GFX_test_tex", parsedTxr.GfxName);
        Assert.Equal("PAL_test_tex", parsedTxr.PalName);
    }

    // --- GLTF sample model tests ---

    [Fact]
    public void BoxImport()
    {
        var path = TestGameFiles.RequireGltfSample("Box/Box.glb");
        var result = ImportModel(path, "Box");
        Assert.NotNull(result.Tags);
        Assert.True(result.ResourceCount >= 3, $"Expected >=3 resources, got {result.ResourceCount}");
        VerifyMeshInTags(result.Tags!);
    }

    [Fact]
    public void AvocadoImport()
    {
        var path = TestGameFiles.RequireGltfSample("Avocado/Avocado.glb");
        var result = ImportModel(path, "Avocado");
        Assert.NotNull(result.Tags);
        Assert.True(result.ResourceCount >= 3, $"Expected >=3 resources, got {result.ResourceCount}");
        VerifyMeshInTags(result.Tags!);
    }

    [Fact]
    public void FlightHelmetImport()
    {
        var path = TestGameFiles.RequireGltfSample("FlightHelmet/FlightHelmet.gltf");
        var result = ImportModel(path, "FlightHelmet");
        Assert.NotNull(result.Tags);
        Assert.True(result.ResourceCount >= 10, $"Expected >=10 resources, got {result.ResourceCount}");
        VerifyMeshInTags(result.Tags!);
    }

    [Fact]
    public void FoxImport()
    {
        var path = TestGameFiles.RequireGltfSample("Fox/Fox.glb");
        var result = ImportModel(path, "Fox");
        Assert.NotNull(result.Tags);
        VerifyMeshInTags(result.Tags!);
        VerifySkeletonInTags(result.Tags!, 2);
    }

    [Fact]
    public void RiggedFigureImport()
    {
        var path = TestGameFiles.RequireGltfSample("RiggedFigure/RiggedFigure.glb");
        var result = ImportModel(path, "RiggedFigure");
        Assert.NotNull(result.Tags);
        VerifyMeshInTags(result.Tags!);
        VerifySkeletonInTags(result.Tags!, 2);
    }

    [Fact]
    public void SimpleSkinImport()
    {
        var path = TestGameFiles.RequireGltfSample("SimpleSkin/SimpleSkin.gltf");
        var result = ImportModel(path, "SimpleSkin");
        Assert.NotNull(result.Tags);
        VerifyMeshInTags(result.Tags!);
        VerifySkeletonInTags(result.Tags!, 2);
    }

    // --- Helpers ---

    private static GltfImporter.ImportResult ImportModel(string path, string name)
    {
        return GltfImporter.Import(new GltfImporter.ImportOptions
        {
            FilePath = path,
            ObjectName = name,
            TextureMode = TextureImportMode.Palette256,
            Position = Vector3.Zero,
            Rotation = Vector3.Zero,
            Scale = 1.0f,
            EnableBvh = true,
            EnableGroupBbox = true,
        });
    }

    private static IEnumerable<GowEditor.Core.WadTagResource> FindAllResourceTags(List<GowEditor.Core.WadTag> tags)
    {
        foreach (var tag in tags)
        {
            if (tag is GowEditor.Core.WadTagResource rt)
                yield return rt;
            if (tag is GowEditor.Core.WadTagGroup grp)
            {
                foreach (var child in FindAllResourceTags(grp.Children))
                    yield return child;
            }
        }
    }

    private static void VerifyMeshInTags(List<GowEditor.Core.WadTag> tags)
    {
        byte[]? meshData = null;
        foreach (var rt in FindAllResourceTags(tags))
        {
            if (rt.OriginalData.Length >= 4)
            {
                uint magic = BitConverter.ToUInt32(rt.OriginalData, 0);
                if (magic == Mesh.MESH_MAGIC) { meshData = rt.OriginalData; break; }
            }
        }

        Assert.True(meshData != null, "No MESH resource found in Tags");
        var mesh = Mesh.Parse(new BufStack(meshData!));
        Assert.True(mesh.Parts.Length > 0, "Mesh should have at least 1 part");
        Assert.True(mesh.Parts[0].Groups.Length > 0, "Mesh should have at least 1 group");
        Assert.True(mesh.Parts[0].Groups[0].Primitives.Length > 0, "Mesh should have at least 1 primitive");

        var prim = mesh.Parts[0].Groups[0].Primitives[0];
        Assert.True(prim.Vertices.Length > 0, "Primitive should have vertices");

        var group = mesh.Parts[0].Groups[0];
        bool isDynamic = mesh.Flags == 0x24;
        if (isDynamic)
        {
            Assert.False(group.HasBbox, "Dynamic mesh group should NOT have bounding boxes");
        }
        else
        {
            Assert.True(group.HasBbox, "Static mesh group should have bounding boxes");
            Assert.Equal(group.Primitives.Length, group.BoundingBoxes.Length);
            Assert.True(group.BoundingBoxes[0].Size > 0, "Bounding box radius should be > 0");
        }

        Assert.True(mesh.VectorsCount >= 1, $"Mesh should have >=1 vector, got {mesh.VectorsCount}");
        Assert.True(mesh.Vectors.Length >= 1, "Mesh Vectors array should have entries");
    }

    private static void VerifySkeletonInTags(List<GowEditor.Core.WadTag> tags, int minJoints)
    {
        byte[]? objData = null;
        foreach (var rt in FindAllResourceTags(tags))
        {
            if (rt.OriginalData.Length >= 4)
            {
                uint magic = BitConverter.ToUInt32(rt.OriginalData, 0);
                if (magic == GoPrototype.MAGIC) { objData = rt.OriginalData; break; }
            }
        }

        Assert.True(objData != null, "No GoPrototype resource found in Tags");
        var proto = GoPrototype.Parse(new BufStack(objData!));
        Assert.True((int)proto.JointsCount >= minJoints,
            $"Skeleton should have >= {minJoints} joints, got {proto.JointsCount}");

        for (int i = 0; i < proto.Joints.Length; i++)
        {
            var j = proto.Joints[i];
            Assert.True(j._sParentIdx >= -1 && j._sParentIdx < (int)proto.JointsCount,
                $"Joint[{i}] parentIdx {j._sParentIdx} out of range");
            Assert.True(j._sChildIdx >= -1 && j._sChildIdx < (int)proto.JointsCount,
                $"Joint[{i}] childIdx {j._sChildIdx} out of range");
            Assert.True(j._sSiblingIdx >= -1 && j._sSiblingIdx < (int)proto.JointsCount,
                $"Joint[{i}] siblingIdx {j._sSiblingIdx} out of range");
        }

        Assert.True(proto.InvBindPoseMatrices.Length >= minJoints,
            $"Expected >= {minJoints} InvBindPoseMatrices, got {proto.InvBindPoseMatrices.Length}");

        Assert.Equal((int)proto.JointsCount, proto.IdlePositions.Length);
        Assert.Equal((int)proto.JointsCount, proto.IdleRotations.Length);
        Assert.Equal((int)proto.JointsCount, proto.IdleScales.Length);
    }
}
