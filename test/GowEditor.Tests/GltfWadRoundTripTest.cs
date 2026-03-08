using System.Numerics;
using GowEditor.Core;
using GowEditor.Core.Import;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class GltfWadRoundTripTest
{
    private const float FLOAT_TOLERANCE = 0.01f;
    private const float POS_TOLERANCE = 0.1f;

    [Fact]
    public void BoxRoundTrip()
    {
        using var _ = TestParseLog.For("BoxRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("OLYMP02.WAD");
        var gltfPath = TestGameFiles.RequireGltfSample("Box/Box.glb");
        RunRoundTrip(wadPkg, gltfPath, "Box", expectSkeleton: false, minJoints: 1);
    }

    [Fact]
    public void AvocadoRoundTrip()
    {
        using var _ = TestParseLog.For("AvocadoRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("OLYMP02.WAD");
        var gltfPath = TestGameFiles.RequireGltfSample("Avocado/Avocado.glb");
        RunRoundTrip(wadPkg, gltfPath, "Avocado", expectSkeleton: false, minJoints: 1);
    }

    [Fact]
    public void SimpleSkinRoundTrip()
    {
        using var _ = TestParseLog.For("SimpleSkinRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("OLYMP02.WAD");
        var gltfPath = TestGameFiles.RequireGltfSample("SimpleSkin/SimpleSkin.gltf");
        RunRoundTrip(wadPkg, gltfPath, "SimpleSkin", expectSkeleton: true, minJoints: 2);
    }

    [Fact]
    public void FoxRoundTrip()
    {
        using var _ = TestParseLog.For("FoxRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("OLYMP02.WAD");
        var gltfPath = TestGameFiles.RequireGltfSample("Fox/Fox.glb");
        RunRoundTrip(wadPkg, gltfPath, "Fox", expectSkeleton: true, minJoints: 2);
    }

    private static void RunRoundTrip(PackageFile wadPackageFile, string gltfPath, string modelName,
        bool expectSkeleton, int minJoints)
    {
        // 1. Import base WAD
        var log = LogContext.Root.Sub("roundtrip");
        var importer = new WadImporter(log, wadPackageFile);
        var wad = importer.Import();
        int originalResourceCount = wad.NamespaceCount;

        // 2. Import GLTF
        var importResult = GltfImporter.Import(new GltfImporter.ImportOptions
        {
            FilePath = gltfPath,
            ObjectName = modelName,
            TextureMode = TextureImportMode.Palette256,
            Position = new Vector3(10f, 20f, 30f),
            Rotation = Vector3.Zero,
            Scale = 1.0f,
            EnableBvh = true,
            EnableGroupBbox = true,
        });

        // 3. Insert into WAD
        var newResources = GltfImporter.InsertIntoWad(wad, importResult);
        Xunit.Assert.True(newResources.Count > 0, $"InsertIntoWad should create resources, got {newResources.Count}");
        Assert(wad.NamespaceCount > originalResourceCount,
            $"WAD should have more resources after insert: {originalResourceCount} -> {wad.NamespaceCount}");

        // 3b. Attach instance to CXT_default context (tests CXT attach operation round-trip)
        var cxtDefault = wad.NamespaceResources.OfType<GowContext>()
            .FirstOrDefault(c => c.Metadata.Name == "CXT_default");
        var importedInstance = newResources.OfType<GowGameObjectInstance>().FirstOrDefault();
        uint cxtMaxClientsBefore = 0;
        int cxtGameObjectsBefore = 0;
        if (cxtDefault != null && importedInstance != null)
        {
            cxtMaxClientsBefore = cxtDefault.CxtData.MaxClients;
            cxtGameObjectsBefore = cxtDefault.GameObjects.Count;

            // Attach: add to context's GameObjects, increment MaxClients, add ref tag to context group.
            // For sub-contexts, ALL child server contexts must share the same MaxClients.
            cxtDefault.AddGameObject(importedInstance);
            cxtDefault.CxtData.MaxClients++;
            cxtDefault.CxtData.MaxConnections++;
            cxtDefault.Metadata.IsDirty = true;

            foreach (var svrCtx in cxtDefault.FindServerContexts(wad))
            {
                if (svrCtx == null) continue;
                svrCtx.ParmData.MaxClients = cxtDefault.CxtData.MaxClients;
                svrCtx.ParmData.MaxConnections = cxtDefault.CxtData.MaxClients;
                svrCtx.Metadata.IsDirty = true;
            }

            var contextGroup = wad.FindGroupContainingResource(cxtDefault);
            Xunit.Assert.True(contextGroup != null, "CXT_default should have a containing group");
            var refTag = new WadTagResource
            {
                Name = importedInstance.Metadata.Name,
                Tag = (ushort)WadTagKind.Inst30,
                Flags = 0,
                OriginalSize = 0,
                OriginalData = [],
                TagIndex = wad.GetMaxTagIndex() + 1
            };
            contextGroup!.Children.Add(refTag);

            wad.InvalidateCaches();

            Assert(cxtDefault.GameObjects.Count == cxtGameObjectsBefore + 1,
                $"CXT_default GameObjects should increase: {cxtGameObjectsBefore} -> {cxtDefault.GameObjects.Count}");
            Assert(cxtDefault.CxtData.MaxClients == cxtMaxClientsBefore + 1,
                $"CXT_default MaxClients should increase: {cxtMaxClientsBefore} -> {cxtDefault.CxtData.MaxClients}");
        }
        else
        {
            Console.Write("(no CXT_default, skipping attach) ");
        }

        // 4. Snapshot original resources and dump DMA data before export
        var originalSnapshot = SnapshotImportedResources(wad, modelName);
        Xunit.Assert.True(originalSnapshot.MeshPartsCount > 0, "Original snapshot should have mesh data");

        // Dump GLTF-imported mesh DMA data for comparison
        var dumpDir = Path.Combine(ParseLog.RootDir, $"ROUNDTRIP_{modelName}");
        if (ParseLog.IsEnabled)
            Directory.CreateDirectory(dumpDir);

        var importedMesh = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
        if (ParseLog.IsEnabled)
        {
            if (importedMesh != null)
            {
                var origTag = wad.FindTagForResource(importedMesh);
                if (origTag != null)
                    File.WriteAllText(Path.Combine(dumpDir, "ORIGINAL_dma_raw.txt"),
                        DmaVifDumper.DumpMeshDmaRawFromBytes(origTag.OriginalData, importedMesh.MeshData, $"ORIGINAL_{modelName}"));
                DumpPrimHeaderComparison(dumpDir, "ORIGINAL", importedMesh.MeshData);
            }
            DumpGameMeshReference(wad, dumpDir);
        }

        // 5. Export WAD to bytes
        var exportLog = LogContext.Root.Sub("export");
        var ctx = new WadExportContext { Log = exportLog, Wad = wad };
        ctx.CollectDependencies(wad.NamespaceResources);
        ctx.ValidateAgainstWad();

        if (ctx.HasErrors)
        {
            foreach (var issue in ctx.Issues)
                Console.WriteLine($"    Export issue: {issue.Severity}: {issue.Message}");
            throw new Exception("Export validation failed");
        }

        var exporter = new WadExporter(ctx);
        var exportedBytes = exporter.ExportToBytes();
        Xunit.Assert.True(exportedBytes.Length > 0, "Exported bytes should not be empty");

        if (ParseLog.IsEnabled)
            DumpWadTagBinary(dumpDir, exportedBytes);

        // 6. Re-import from bytes with ParseLog (enabled when GOW_PARSE_LOG_DIR is set)
        try
        {
            var memPkg = new MemoryPackageFile($"ROUNDTRIP_{modelName}.WAD", exportedBytes);
            var reimportLog = LogContext.Root.Sub("reimport");
            ParseLog.SetWadContext($"ROUNDTRIP_{modelName}");
            var reimporter = new WadImporter(reimportLog, memPkg);
            var reimportedWad = reimporter.Import();

            // 7. Snapshot re-imported resources
            var reimportedSnapshot = SnapshotImportedResources(reimportedWad, modelName);

            // Dump reimported mesh DMA data using OriginalData (raw bytes from WAD, preserves JointMap)
            var reimportedMesh = reimportedWad.NamespaceResources.OfType<GowMesh>()
                .FirstOrDefault(m => m.Metadata.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
            if (ParseLog.IsEnabled && reimportedMesh != null)
            {
                var reimTag = reimportedWad.FindTagForResource(reimportedMesh);
                if (reimTag != null)
                    File.WriteAllText(Path.Combine(dumpDir, "REIMPORTED_dma_raw.txt"),
                        DmaVifDumper.DumpMeshDmaRawFromBytes(reimTag.OriginalData, reimportedMesh.MeshData, $"REIMPORTED_{modelName}"));
                DumpPrimHeaderComparison(dumpDir, "REIMPORTED", reimportedMesh.MeshData);
            }

            if (ParseLog.IsEnabled && importedMesh != null && reimportedMesh != null)
            {
                File.WriteAllText(Path.Combine(dumpDir, "COMPARISON.txt"),
                    CompareMeshes(importedMesh.MeshData, reimportedMesh.MeshData, modelName));
            }

            // 8. Verify CXT_default attachment survived round-trip
            if (cxtDefault != null && importedInstance != null)
            {
                var reimportedCxtDefault = reimportedWad.NamespaceResources.OfType<GowContext>()
                    .FirstOrDefault(c => c.Metadata.Name == "CXT_default");
                Xunit.Assert.True(reimportedCxtDefault != null, "CXT_default should exist in reimported WAD");
                Assert(reimportedCxtDefault!.CxtData.MaxClients == cxtMaxClientsBefore + 1,
                    $"CXT_default MaxClients after reimport: expected {cxtMaxClientsBefore + 1}, got {reimportedCxtDefault.CxtData.MaxClients}");
                Assert(reimportedCxtDefault.CxtData.MaxConnections == reimportedCxtDefault.CxtData.MaxClients,
                    $"CXT_default MaxConnections should equal MaxClients");

                var attachedInstance = reimportedCxtDefault.GameObjects
                    .FirstOrDefault(i => i?.Metadata.Name == importedInstance.Metadata.Name);
                Assert(attachedInstance != null,
                    $"Instance '{importedInstance.Metadata.Name}' should be attached to CXT_default after reimport");
            }

            // 9. Verify resource snapshots
            VerifySnapshots(originalSnapshot, reimportedSnapshot, expectSkeleton, minJoints);
        }
        finally
        {
            ParseLog.ClearContext();
        }

        Console.WriteLine("PASSED");
    }

    private static ResourceSnapshot SnapshotImportedResources(WadFile wad, string modelName)
    {
        var snap = new ResourceSnapshot();

        // Find mesh
        var meshRes = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
        if (meshRes != null)
        {
            var md = meshRes.MeshData;
            snap.MeshPartsCount = md.Parts.Length;
            snap.MeshFlags = md.Flags;
            snap.MeshSkeletonJointsCount = md.SkeletonJointsCount;
            snap.MeshRootJointName = md.RootJointName;
            snap.MeshVectorsCount = md.VectorsCount;
            snap.MeshTotalVertices = meshRes.GetTotalVertexCount();
            snap.MeshTotalTriangles = meshRes.GetTotalTriangleCount();

            if (md.Vectors.Length > 0)
            {
                var v = md.Vectors[0];
                snap.MeshCullSphere = new[] { v.Radius, v.X, v.Y, v.Z };
            }

            if (md.Parts.Length > 0 && md.Parts[0].Groups.Length > 0)
            {
                var prims = md.Parts[0].Groups[0].Primitives;
                snap.PrimitiveVertexCounts = prims.Select(p => p.Vertices.Length).ToArray();
                snap.PrimitiveIndexCounts = prims.Select(p => p.Indices.Length).ToArray();
                snap.PrimitiveMaterialIds = prims.Select(p => p._uMaterialID).ToArray();
                if (md.Parts[0].Groups[0].HasBbox)
                    snap.BoundingBoxRadii = md.Parts[0].Groups[0].BoundingBoxes.Select(b => b.Size).ToArray();
            }
        }

        // Find model
        var modelRes = wad.NamespaceResources.OfType<GowModel>()
            .FirstOrDefault(m => m.Metadata.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
        if (modelRes != null)
        {
            snap.MdlTextureCount = modelRes.MdlData.MaterialCount;
            snap.MdlMeshCount = modelRes.MdlData.MeshCount;
            snap.MdlJointsCount = modelRes.MdlData.JointsCount;
            snap.MdlLodRanges = modelRes.MdlData.LodRanges;

            // Snapshot materials via model's resolved dependencies
            foreach (var mat in modelRes.Materials.OfType<GowMaterial>().OrderBy(m => m.Metadata.Name))
            {
                snap.Materials.Add(new MaterialSnap
                {
                    Name = mat.Metadata.Name,
                    ColorR = mat.MatData.m_AmbientDiffuseSpecCoeff.X,
                    ColorG = mat.MatData.m_AmbientDiffuseSpecCoeff.Y,
                    ColorB = mat.MatData.m_AmbientDiffuseSpecCoeff.Z,
                    Alpha = mat.MatData.m_fAlpha,
                    LayerCount = mat.MatData.Layers.Length,
                    TextureNames = mat.MatData.Layers.Select(l => l.Texture).ToArray(),
                });
            }

            // Snapshot textures via materials
            var textures = modelRes.Materials
                .OfType<GowMaterial>()
                .SelectMany(m => m.Textures)
                .Where(t => t != null)
                .Cast<GowTexture>()
                .DistinctBy(t => t.Metadata.Name)
                .OrderBy(t => t.Metadata.Name);

            foreach (var tex in textures)
            {
                snap.Textures.Add(new TextureSnap
                {
                    Name = tex.Metadata.Name,
                    GfxName = tex.TxrData.GfxName,
                    PalName = tex.TxrData.PalName,
                });
            }

            // Snapshot GFX via texture references
            var gfxNames = snap.Textures
                .SelectMany(t => new[] { t.GfxName, t.PalName })
                .Where(n => !string.IsNullOrEmpty(n))
                .ToHashSet();

            foreach (var gfx in wad.NamespaceResources.OfType<GowGfx>()
                .Where(g => gfxNames.Contains(g.Metadata.Name))
                .OrderBy(g => g.Metadata.Name))
            {
                snap.Gfxs.Add(new GfxSnap
                {
                    Name = gfx.Metadata.Name,
                    Width = (int)gfx.GfxData.Width,
                    Height = (int)gfx.GfxData.Height,
                    Bpi = (int)gfx.GfxData.Bpi,
                    DataSize = (int)gfx.GfxData.DataSize,
                });
            }
        }

        // Find prototype
        var protoRes = wad.NamespaceResources.OfType<GowGameObjectPrototype>()
            .FirstOrDefault(p => p.Metadata.Name.Contains(modelName, StringComparison.OrdinalIgnoreCase));
        if (protoRes != null)
        {
            snap.ProtoJointsCount = protoRes.PrototypeData.JointsCount;
            snap.ProtoName = protoRes.PrototypeData.Name;
            snap.JointParentIndices = protoRes.PrototypeData.Joints.Select(j => (int)j._sParentIdx).ToArray();
            snap.JointChildIndices = protoRes.PrototypeData.Joints.Select(j => (int)j._sChildIdx).ToArray();
            snap.JointSiblingIndices = protoRes.PrototypeData.Joints.Select(j => (int)j._sSiblingIdx).ToArray();
            snap.InvBindPoseCount = protoRes.PrototypeData.InvBindPoseMatrices.Length;
        }

        // Find instance
        var instRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.InstanceData.ObjectName.Contains(modelName, StringComparison.OrdinalIgnoreCase));
        if (instRes != null)
        {
            snap.InstPosX = instRes.InstanceData.LocalPosition.X;
            snap.InstPosY = instRes.InstanceData.LocalPosition.Y;
            snap.InstPosZ = instRes.InstanceData.LocalPosition.Z;
            snap.InstObjectName = instRes.InstanceData.ObjectName;
        }

        return snap;
    }

    private static void VerifySnapshots(ResourceSnapshot original, ResourceSnapshot reimported,
        bool expectSkeleton, int minJoints)
    {
        // --- Mesh ---
        Assert(reimported.MeshPartsCount == original.MeshPartsCount,
            $"Mesh PartsCount: {original.MeshPartsCount} vs {reimported.MeshPartsCount}");
        Assert(reimported.MeshFlags == original.MeshFlags,
            $"Mesh Flags: 0x{original.MeshFlags:X} vs 0x{reimported.MeshFlags:X}");
        Assert(reimported.MeshSkeletonJointsCount == original.MeshSkeletonJointsCount,
            $"Mesh SkeletonJointsCount: {original.MeshSkeletonJointsCount} vs {reimported.MeshSkeletonJointsCount}");
        Assert(reimported.MeshRootJointName == original.MeshRootJointName,
            $"Mesh RootJointName: '{original.MeshRootJointName}' vs '{reimported.MeshRootJointName}'");
        Assert(reimported.MeshVectorsCount == original.MeshVectorsCount,
            $"Mesh VectorsCount: {original.MeshVectorsCount} vs {reimported.MeshVectorsCount}");
        Xunit.Assert.True(reimported.MeshTotalVertices > 0, "Re-imported mesh should have vertices");
        Assert(reimported.MeshTotalTriangles == original.MeshTotalTriangles,
            $"Mesh triangles: {original.MeshTotalTriangles} vs {reimported.MeshTotalTriangles}");

        AssertArrayClose(original.MeshCullSphere, reimported.MeshCullSphere, POS_TOLERANCE, "MeshCullSphere");

        // Primitive structure
        Assert(reimported.PrimitiveVertexCounts.Length == original.PrimitiveVertexCounts.Length,
            $"Primitive count: {original.PrimitiveVertexCounts.Length} vs {reimported.PrimitiveVertexCounts.Length}");
        for (int i = 0; i < original.PrimitiveIndexCounts.Length; i++)
        {
            Assert(reimported.PrimitiveIndexCounts[i] == original.PrimitiveIndexCounts[i],
                $"Prim[{i}] index count: {original.PrimitiveIndexCounts[i]} vs {reimported.PrimitiveIndexCounts[i]}");
            Assert(reimported.PrimitiveMaterialIds[i] == original.PrimitiveMaterialIds[i],
                $"Prim[{i}] materialId: {original.PrimitiveMaterialIds[i]} vs {reimported.PrimitiveMaterialIds[i]}");
        }

        AssertArrayClose(original.BoundingBoxRadii, reimported.BoundingBoxRadii, POS_TOLERANCE, "BoundingBoxRadii");

        // --- Model ---
        Assert(reimported.MdlTextureCount == original.MdlTextureCount,
            $"Mdl TextureCount: {original.MdlTextureCount} vs {reimported.MdlTextureCount}");
        Assert(reimported.MdlMeshCount == original.MdlMeshCount,
            $"Mdl MeshCount: {original.MdlMeshCount} vs {reimported.MdlMeshCount}");
        Assert(reimported.MdlJointsCount == original.MdlJointsCount,
            $"Mdl JointsCount: {original.MdlJointsCount} vs {reimported.MdlJointsCount}");
        AssertArrayClose(original.MdlLodRanges, reimported.MdlLodRanges, FLOAT_TOLERANCE, "MdlLodRanges");

        // --- Materials ---
        Assert(reimported.Materials.Count == original.Materials.Count,
            $"Material count: {original.Materials.Count} vs {reimported.Materials.Count}");
        for (int i = 0; i < original.Materials.Count; i++)
        {
            var orig = original.Materials[i];
            var reim = reimported.Materials[i];
            Xunit.Assert.True(reim.Name == orig.Name, $"Mat[{i}] name: '{orig.Name}' vs '{reim.Name}'");
            AssertClose(orig.ColorR, reim.ColorR, FLOAT_TOLERANCE, $"Mat[{i}].ColorR");
            AssertClose(orig.ColorG, reim.ColorG, FLOAT_TOLERANCE, $"Mat[{i}].ColorG");
            AssertClose(orig.ColorB, reim.ColorB, FLOAT_TOLERANCE, $"Mat[{i}].ColorB");
            AssertClose(orig.Alpha, reim.Alpha, FLOAT_TOLERANCE, $"Mat[{i}].Alpha");
            Assert(reim.LayerCount == orig.LayerCount,
                $"Mat[{i}] LayerCount: {orig.LayerCount} vs {reim.LayerCount}");
        }

        // --- Textures ---
        Assert(reimported.Textures.Count == original.Textures.Count,
            $"Texture count: {original.Textures.Count} vs {reimported.Textures.Count}");
        for (int i = 0; i < original.Textures.Count; i++)
        {
            Assert(reimported.Textures[i].GfxName == original.Textures[i].GfxName,
                $"Tex[{i}] GfxName: '{original.Textures[i].GfxName}' vs '{reimported.Textures[i].GfxName}'");
            Assert(reimported.Textures[i].PalName == original.Textures[i].PalName,
                $"Tex[{i}] PalName: '{original.Textures[i].PalName}' vs '{reimported.Textures[i].PalName}'");
        }

        // --- GFX ---
        Assert(reimported.Gfxs.Count == original.Gfxs.Count,
            $"GFX count: {original.Gfxs.Count} vs {reimported.Gfxs.Count}");
        for (int i = 0; i < original.Gfxs.Count; i++)
        {
            Assert(reimported.Gfxs[i].Width == original.Gfxs[i].Width,
                $"Gfx[{i}] Width: {original.Gfxs[i].Width} vs {reimported.Gfxs[i].Width}");
            Assert(reimported.Gfxs[i].Height == original.Gfxs[i].Height,
                $"Gfx[{i}] Height: {original.Gfxs[i].Height} vs {reimported.Gfxs[i].Height}");
            Assert(reimported.Gfxs[i].Bpi == original.Gfxs[i].Bpi,
                $"Gfx[{i}] Bpi: {original.Gfxs[i].Bpi} vs {reimported.Gfxs[i].Bpi}");
            Assert(reimported.Gfxs[i].DataSize == original.Gfxs[i].DataSize,
                $"Gfx[{i}] DataSize: {original.Gfxs[i].DataSize} vs {reimported.Gfxs[i].DataSize}");
        }

        // --- Prototype / Skeleton ---
        Assert(reimported.ProtoJointsCount == original.ProtoJointsCount,
            $"Proto JointsCount: {original.ProtoJointsCount} vs {reimported.ProtoJointsCount}");
        Assert(reimported.ProtoName == original.ProtoName,
            $"Proto Name: '{original.ProtoName}' vs '{reimported.ProtoName}'");

        if (expectSkeleton)
        {
            Assert((int)reimported.ProtoJointsCount >= minJoints,
                $"Proto should have >= {minJoints} joints, got {reimported.ProtoJointsCount}");
            Assert(reimported.InvBindPoseCount == original.InvBindPoseCount,
                $"InvBindPose count: {original.InvBindPoseCount} vs {reimported.InvBindPoseCount}");

            for (int i = 0; i < original.JointParentIndices.Length; i++)
            {
                Assert(reimported.JointParentIndices[i] == original.JointParentIndices[i],
                    $"Joint[{i}] parent: {original.JointParentIndices[i]} vs {reimported.JointParentIndices[i]}");
                Assert(reimported.JointChildIndices[i] == original.JointChildIndices[i],
                    $"Joint[{i}] child: {original.JointChildIndices[i]} vs {reimported.JointChildIndices[i]}");
                Assert(reimported.JointSiblingIndices[i] == original.JointSiblingIndices[i],
                    $"Joint[{i}] sibling: {original.JointSiblingIndices[i]} vs {reimported.JointSiblingIndices[i]}");
            }
        }

        // --- Instance ---
        AssertClose(original.InstPosX, reimported.InstPosX, FLOAT_TOLERANCE, "Instance PosX");
        AssertClose(original.InstPosY, reimported.InstPosY, FLOAT_TOLERANCE, "Instance PosY");
        AssertClose(original.InstPosZ, reimported.InstPosZ, FLOAT_TOLERANCE, "Instance PosZ");
        Assert(reimported.InstObjectName == original.InstObjectName,
            $"Instance ObjectName: '{original.InstObjectName}' vs '{reimported.InstObjectName}'");
    }

    // --- Snapshot types ---

    private class ResourceSnapshot
    {
        public int MeshPartsCount;
        public int MeshTotalVertices;
        public int MeshTotalTriangles;
        public uint MeshFlags;
        public uint MeshSkeletonJointsCount;
        public string MeshRootJointName = "";
        public uint MeshVectorsCount;
        public float[] MeshCullSphere = Array.Empty<float>();
        public int[] PrimitiveVertexCounts = Array.Empty<int>();
        public int[] PrimitiveIndexCounts = Array.Empty<int>();
        public ushort[] PrimitiveMaterialIds = Array.Empty<ushort>();
        public float[] BoundingBoxRadii = Array.Empty<float>();

        public uint MdlTextureCount;
        public uint MdlMeshCount;
        public uint MdlJointsCount;
        public float[] MdlLodRanges = Array.Empty<float>();

        public List<MaterialSnap> Materials = [];
        public List<TextureSnap> Textures = [];
        public List<GfxSnap> Gfxs = [];

        public uint ProtoJointsCount;
        public string ProtoName = "";
        public int[] JointParentIndices = Array.Empty<int>();
        public int[] JointChildIndices = Array.Empty<int>();
        public int[] JointSiblingIndices = Array.Empty<int>();
        public int InvBindPoseCount;

        public float InstPosX, InstPosY, InstPosZ;
        public string InstObjectName = "";
    }

    private class MaterialSnap
    {
        public string Name = "";
        public float ColorR, ColorG, ColorB;
        public float Alpha;
        public int LayerCount;
        public string[] TextureNames = Array.Empty<string>();
    }

    private class TextureSnap
    {
        public string Name = "";
        public string GfxName = "";
        public string PalName = "";
    }

    private class GfxSnap
    {
        public string Name = "";
        public int Width, Height, Bpi;
        public int DataSize;
    }

    // --- DMA Comparison Helpers ---

    private static void DumpPrimHeaderComparison(string dumpDir, string prefix, Mesh mesh)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"=== {prefix} Primitive Headers ===");
        sb.AppendLine($"Mesh: Flags=0x{mesh.Flags:X2} Parts={mesh.PartsCount} Joints={mesh.SkeletonJointsCount} " +
            $"BlendJoints={mesh.BlendJointsCount} Root={mesh.RootJointName}");
        sb.AppendLine($"  TotalTriangles={mesh.TotalTriangles} TotalVertices={mesh.TotalVertices} TotalStrips={mesh.TotalStrips}");
        sb.AppendLine();

        int primIdx = 0;
        for (int p = 0; p < mesh.Parts.Length; p++)
        {
            var part = mesh.Parts[p];
            for (int g = 0; g < part.Groups.Length; g++)
            {
                var group = part.Groups[g];
                for (int i = 0; i < group.Primitives.Length; i++)
                {
                    var prim = group.Primitives[i];
                    sb.AppendLine($"Prim[{primIdx}] Part[{p}].Group[{g}].Prim[{i}]:");
                    sb.AppendLine($"  m_uID=0x{prim.m_uID:X4}  _uNumDMAChunks={prim._uNumDMAChunks}");
                    sb.AppendLine($"  _uMaterialID={prim._uMaterialID}  _uNumTransforms={prim._uNumTransforms}");
                    sb.AppendLine($"  _uNumInstances={prim._uNumInstances}");
                    sb.AppendLine($"  _Flags=0x{prim._Flags:X8}  _FlagsMask=0x{prim._FlagsMask:X8}");
                    sb.AppendLine($"  _uNumChunkSets={prim._uNumChunkSets}  _uChunksPerVU1Buff={prim._uChunksPerVU1Buff}  _uNextFreeVuBufferId={prim._uNextFreeVuBufferId}");
                    sb.AppendLine($"  _uNumStrips={prim._uNumStrips}  _uNumVertices={prim._uNumVertices}");
                    sb.AppendLine($"  Vertices={prim.Vertices.Length} Normals={prim.Normals.Length} Indices={prim.Indices.Length}");
                    sb.AppendLine($"  UVLayers={prim.UVs.Length} ColorLayers={prim.Colors.Length} JointMaps={prim.JointMaps.Length}");

                    if (prim.JointMaps.Length > 0)
                    {
                        for (int jm = 0; jm < prim.JointMaps.Length; jm++)
                            sb.AppendLine($"  JointMap[{jm}]: [{string.Join(",", prim.JointMaps[jm])}]");
                    }

                    if (prim.VifMetadataBlocks != null)
                    {
                        sb.AppendLine($"  MetadataBlocks ({prim.VifMetadataBlocks.Count}):");
                        foreach (var b in prim.VifMetadataBlocks)
                        {
                            sb.AppendLine($"    {BitConverter.ToString(b).Replace("-", " ")}");
                        }
                    }
                    sb.AppendLine();
                    primIdx++;
                }
            }
        }
        File.WriteAllText(Path.Combine(dumpDir, $"{prefix}_prim_headers.txt"), sb.ToString());
    }

    private static void DumpWadTagBinary(string dumpDir, byte[] wadBytes)
    {
        // Scan the WAD binary for IFF tag headers and dump the last 2000 bytes worth of tags
        // Tag header: u16 tag_id, u16 flags, u32 size, char[24] name = 32 bytes
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"=== WAD Binary Tag Scan (total {wadBytes.Length} bytes) ===");
        sb.AppendLine();

        int pos = 0;
        var tags = new List<(int offset, ushort id, ushort flags, uint size, string name)>();
        while (pos + 32 <= wadBytes.Length)
        {
            ushort tagId = BitConverter.ToUInt16(wadBytes, pos);
            ushort flags = BitConverter.ToUInt16(wadBytes, pos + 2);
            uint size = BitConverter.ToUInt32(wadBytes, pos + 4);

            // Check if this looks like a valid tag (known IDs)
            if (tagId == 0x1E || tagId == 0x18 || tagId == 0x28 || tagId == 0x32 ||
                tagId == 0x46 || tagId == 0x50 || tagId == 0x71 || tagId == 0x72 ||
                tagId == 0x29A || tagId == 0x309 || tagId == 0x378 || tagId == 0x3E7 ||
                tagId == 0x6E || tagId == 0x6F || tagId == 0x70 || tagId == 0xC8)
            {
                // Read name (24 bytes starting at offset 8)
                var nameBytes = new byte[24];
                Array.Copy(wadBytes, pos + 8, nameBytes, 0, 24);
                int nameLen = Array.IndexOf(nameBytes, (byte)0);
                if (nameLen < 0) nameLen = 24;
                string name = System.Text.Encoding.ASCII.GetString(nameBytes, 0, nameLen);

                tags.Add((pos, tagId, flags, size, name));

                // Advance past header
                pos += 32;
                // Advance past data (aligned to 16)
                if (tagId != 0x18) // Variable24 has no data
                {
                    uint alignedSize = (size + 15) & ~15u;
                    pos += (int)alignedSize;
                }
                // Align to 16 after header+data
                pos = (pos + 15) & ~15;
            }
            else
            {
                pos += 16; // skip unknown data, try next aligned position
            }
        }

        // Dump last 50 tags
        int startIdx = Math.Max(0, tags.Count - 50);
        for (int i = startIdx; i < tags.Count; i++)
        {
            var (offset, tagId, flagsVal, size, name) = tags[i];
            string tagName = tagId switch
            {
                0x1E => "Inst30",
                0x18 => "Var24",
                0x28 => "GrpStart",
                0x32 => "GrpEnd",
                0x378 => "Hdr888",
                0x3E7 => "PopHeap",
                0x71 => "Twk113",
                0x29A => "PushCxt",
                0x309 => "PopCxt",
                _ => $"Tag{tagId:X}"
            };
            sb.AppendLine($"  @0x{offset:X8} {tagName,-10} flags=0x{flagsVal:X4} size={size,8} name=\"{name}\"");
            // Dump raw hex of header
            sb.Append("    hex: ");
            for (int j = 0; j < 32 && offset + j < wadBytes.Length; j++)
                sb.Append($"{wadBytes[offset + j]:X2} ");
            sb.AppendLine();
        }

        File.WriteAllText(Path.Combine(dumpDir, "WAD_TAG_BINARY.txt"), sb.ToString());
    }

    private static void DumpGameMeshReference(WadFile wad, string dumpDir)
    {
        // Find any non-imported mesh from the original WAD for structural reference
        var gameMesh = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => !m.Metadata.Name.Contains("_mesh", StringComparison.OrdinalIgnoreCase)
                              && m.MeshData.Parts.Length > 0
                              && m.MeshData.Parts[0].Groups.Length > 0
                              && m.MeshData.Parts[0].Groups[0].Primitives.Length > 0);

        if (gameMesh == null) return;

        // Use OriginalData for game meshes (preserves exact binary including JointMap)
        var gameTag = wad.FindTagForResource(gameMesh);
        if (gameTag != null)
        {
            File.WriteAllText(Path.Combine(dumpDir, "GAME_REF_dma_raw.txt"),
                DmaVifDumper.DumpMeshDmaRawFromBytes(gameTag.OriginalData, gameMesh.MeshData, $"GAME_REF_{gameMesh.Metadata.Name}"));
        }
        DumpPrimHeaderComparison(dumpDir, "GAME_REF", gameMesh.MeshData);
    }

    private static string CompareMeshes(Mesh original, Mesh reimported, string name)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"=== MESH COMPARISON: {name} ===");
        sb.AppendLine();

        // Header comparison
        sb.AppendLine("--- Mesh Header ---");
        CompareField(sb, "Flags", $"0x{original.Flags:X2}", $"0x{reimported.Flags:X2}");
        CompareField(sb, "PartsCount", $"{original.PartsCount}", $"{reimported.PartsCount}");
        CompareField(sb, "SkeletonJointsCount", $"{original.SkeletonJointsCount}", $"{reimported.SkeletonJointsCount}");
        CompareField(sb, "BlendJointsCount", $"{original.BlendJointsCount}", $"{reimported.BlendJointsCount}");
        CompareField(sb, "VectorsCount", $"{original.VectorsCount}", $"{reimported.VectorsCount}");
        CompareField(sb, "RootJointName", original.RootJointName, reimported.RootJointName);
        CompareField(sb, "BaseBoneIndex", $"{original.BaseBoneIndex}", $"{reimported.BaseBoneIndex}");
        CompareField(sb, "TotalTriangles", $"{original.TotalTriangles}", $"{reimported.TotalTriangles}");
        CompareField(sb, "TotalVertices", $"{original.TotalVertices}", $"{reimported.TotalVertices}");
        CompareField(sb, "TotalStrips", $"{original.TotalStrips}", $"{reimported.TotalStrips}");
        CompareField(sb, "CommentOffset", $"0x{original.CommentOffset:X}", $"0x{reimported.CommentOffset:X}");
        sb.AppendLine();

        // Primitive-by-primitive comparison
        int maxParts = Math.Max(original.Parts.Length, reimported.Parts.Length);
        for (int p = 0; p < maxParts; p++)
        {
            if (p >= original.Parts.Length) { sb.AppendLine($"Part[{p}]: MISSING in original"); continue; }
            if (p >= reimported.Parts.Length) { sb.AppendLine($"Part[{p}]: MISSING in reimported"); continue; }

            var origPart = original.Parts[p];
            var reimPart = reimported.Parts[p];
            int maxGroups = Math.Max(origPart.Groups.Length, reimPart.Groups.Length);

            for (int g = 0; g < maxGroups; g++)
            {
                if (g >= origPart.Groups.Length) { sb.AppendLine($"Part[{p}].Group[{g}]: MISSING in original"); continue; }
                if (g >= reimPart.Groups.Length) { sb.AppendLine($"Part[{p}].Group[{g}]: MISSING in reimported"); continue; }

                var origGroup = origPart.Groups[g];
                var reimGroup = reimPart.Groups[g];
                int maxPrims = Math.Max(origGroup.Primitives.Length, reimGroup.Primitives.Length);

                for (int i = 0; i < maxPrims; i++)
                {
                    if (i >= origGroup.Primitives.Length) { sb.AppendLine($"Prim Part[{p}].Group[{g}].Prim[{i}]: MISSING in original"); continue; }
                    if (i >= reimGroup.Primitives.Length) { sb.AppendLine($"Prim Part[{p}].Group[{g}].Prim[{i}]: MISSING in reimported"); continue; }

                    sb.AppendLine($"--- Part[{p}].Group[{g}].Prim[{i}] ---");
                    var origPrim = origGroup.Primitives[i];
                    var reimPrim = reimGroup.Primitives[i];

                    CompareField(sb, "m_uID", $"0x{origPrim.m_uID:X4}", $"0x{reimPrim.m_uID:X4}");
                    CompareField(sb, "_uNumDMAChunks", $"{origPrim._uNumDMAChunks}", $"{reimPrim._uNumDMAChunks}");
                    CompareField(sb, "_uMaterialID", $"{origPrim._uMaterialID}", $"{reimPrim._uMaterialID}");
                    CompareField(sb, "_uNumTransforms", $"{origPrim._uNumTransforms}", $"{reimPrim._uNumTransforms}");
                    CompareField(sb, "_uNumInstances", $"{origPrim._uNumInstances}", $"{reimPrim._uNumInstances}");
                    CompareField(sb, "_Flags", $"0x{origPrim._Flags:X8}", $"0x{reimPrim._Flags:X8}");
                    CompareField(sb, "_FlagsMask", $"0x{origPrim._FlagsMask:X8}", $"0x{reimPrim._FlagsMask:X8}");
                    CompareField(sb, "_uNumChunkSets", $"{origPrim._uNumChunkSets}", $"{reimPrim._uNumChunkSets}");
                    CompareField(sb, "_uChunksPerVU1Buff", $"{origPrim._uChunksPerVU1Buff}", $"{reimPrim._uChunksPerVU1Buff}");
                    CompareField(sb, "_uNextFreeVuBufferId", $"{origPrim._uNextFreeVuBufferId}", $"{reimPrim._uNextFreeVuBufferId}");
                    CompareField(sb, "_uNumStrips", $"{origPrim._uNumStrips}", $"{reimPrim._uNumStrips}");
                    CompareField(sb, "_uNumVertices", $"{origPrim._uNumVertices}", $"{reimPrim._uNumVertices}");
                    CompareField(sb, "Vertices.Length", $"{origPrim.Vertices.Length}", $"{reimPrim.Vertices.Length}");
                    CompareField(sb, "Indices.Length", $"{origPrim.Indices.Length}", $"{reimPrim.Indices.Length}");
                    CompareField(sb, "JointMaps.Length", $"{origPrim.JointMaps.Length}", $"{reimPrim.JointMaps.Length}");

                    // Compare metadata blocks
                    int origMeta = origPrim.VifMetadataBlocks?.Count ?? 0;
                    int reimMeta = reimPrim.VifMetadataBlocks?.Count ?? 0;
                    CompareField(sb, "MetadataBlocks.Count", $"{origMeta}", $"{reimMeta}");

                    int minMeta = Math.Min(origMeta, reimMeta);
                    for (int m = 0; m < minMeta; m++)
                    {
                        var origBlock = origPrim.VifMetadataBlocks![m];
                        var reimBlock = reimPrim.VifMetadataBlocks![m];
                        bool match = origBlock.SequenceEqual(reimBlock);
                        if (!match)
                        {
                            sb.AppendLine($"  MetadataBlock[{m}] DIFFERS:");
                            sb.AppendLine($"    orig: {BitConverter.ToString(origBlock).Replace("-", " ")}");
                            sb.AppendLine($"    reim: {BitConverter.ToString(reimBlock).Replace("-", " ")}");
                        }
                    }
                    sb.AppendLine();
                }
            }
        }

        return sb.ToString();
    }

    private static void CompareField(System.Text.StringBuilder sb, string name, string orig, string reim)
    {
        string marker = orig == reim ? "  " : "!>";
        sb.AppendLine($"{marker} {name}: {orig} | {reim}");
    }

    // --- Helpers ---

    private static void Assert(bool condition, string message = "Assertion failed") =>
        Xunit.Assert.True(condition, message);

    private static void AssertClose(float expected, float actual, float tolerance, string label)
    {
        if (BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual))
            return;
        Assert(Math.Abs(expected - actual) < tolerance,
            $"{label}: {expected} vs {actual} (tolerance {tolerance})");
    }

    private static void AssertArrayClose(float[] expected, float[] actual, float tolerance, string label)
    {
        Assert(expected.Length == actual.Length,
            $"{label} length: {expected.Length} vs {actual.Length}");
        for (int i = 0; i < expected.Length; i++)
            AssertClose(expected[i], actual[i], tolerance, $"{label}[{i}]");
    }
}
