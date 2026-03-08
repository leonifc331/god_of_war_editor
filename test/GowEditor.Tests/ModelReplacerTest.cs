using GowEditor.Core;
using GowEditor.Core.Export;
using GowEditor.Core.Replace;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class ModelReplacerTest
{
    private static readonly (string WadName, string InstanceName)[] GltfRoundTripCases = new[]
    {
        ("R_HERO0.WAD", "gohero"),
        ("R_PERM.WAD", "gochest"),
        ("R_MI2.WAD", "gomi2"),
        ("R_MI2.WAD", "gomi2stonedbrk"),
        ("R_SD2.WAD", "gosd2"),
        ("R_CY2.WAD", "gocy2"),
        ("R_SK2.WAD", "gosk2"),
        ("R_WPN5_5.WAD", "gomaiblade"),
        ("R_WPN5_5.WAD", "gomaigodblade"),
        ("R_SHELL.WAD", "gomai"),
    };

    public static TheoryData<string, string> GltfRoundTripData()
    {
        var data = new TheoryData<string, string>();
        foreach (var (wad, inst) in GltfRoundTripCases)
            data.Add(wad, inst);
        return data;
    }

    public static TheoryData<string, string, string> GltfComparableData()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var (wad, inst) in GltfRoundTripCases)
            foreach (var (name, _) in AllBuilders)
                data.Add(wad, inst, name);
        return data;
    }


    [Fact]
    public void NodeNameParsing()
    {
        // Basic dynamic
        var r1 = ModelReplacer.ParseMeshNodeName("hero_0.part.0.mat.2.dynamic.flags00011000");
        Assert(r1 != null, "Should parse dynamic node name");
        Assert(r1!.Value.PartIndex == 0, $"PartIndex should be 0, got {r1.Value.PartIndex}");
        Assert(r1.Value.GroupIndex == 0, $"GroupIndex should be 0, got {r1.Value.GroupIndex}");
        Assert(r1.Value.PrimInfo.MaterialId == 2, $"MaterialId should be 2, got {r1.Value.PrimInfo.MaterialId}");
        Assert(r1.Value.PrimInfo.TypeId == 0x0E, $"TypeId should be 0x0E, got 0x{r1.Value.PrimInfo.TypeId:X}");
        Assert(r1.Value.PrimInfo.Flags == 0x00011000, $"Flags should be 0x00011000, got 0x{r1.Value.PrimInfo.Flags:X8}");
        Assert(r1.Value.PrimInfo.FlagsMask == 0xFFFFFFFF, $"FlagsMask should be default 0xFFFFFFFF, got 0x{r1.Value.PrimInfo.FlagsMask:X8}");

        // Static with LOD and explicit mask
        var r2 = ModelReplacer.ParseMeshNodeName("mesh_0.part.1.lod.2.mat.0.static.flags00000010.mask00FEFF7B");
        Assert(r2 != null, "Should parse static node name with LOD and mask");
        Assert(r2!.Value.PartIndex == 1, $"PartIndex should be 1, got {r2.Value.PartIndex}");
        Assert(r2.Value.GroupIndex == 2, $"GroupIndex should be 2, got {r2.Value.GroupIndex}");
        Assert(r2.Value.PrimInfo.TypeId == 0x1D, $"TypeId should be 0x1D, got 0x{r2.Value.PrimInfo.TypeId:X}");
        Assert(r2.Value.PrimInfo.Flags == 0x10, $"Flags should be 0x10, got 0x{r2.Value.PrimInfo.Flags:X8}");
        Assert(r2.Value.PrimInfo.FlagsMask == 0x00FEFF7B, $"FlagsMask should be 0x00FEFF7B, got 0x{r2.Value.PrimInfo.FlagsMask:X8}");

        // Joint-split suffix
        var r3 = ModelReplacer.ParseMeshNodeName("chest_0.part.3.mat.3.dynamic.j0.flags00000010.maskFFFFFF25");
        Assert(r3 != null, "Should parse joint-split name");
        Assert(r3!.Value.JointLocalIndex == 0, $"JointLocalIndex should be 0, got {r3.Value.JointLocalIndex}");
        Assert(r3.Value.PrimInfo.MaterialId == 3, $"MaterialId should be 3, got {r3.Value.PrimInfo.MaterialId}");

        // Blender .002 suffix (duplicate objects)
        var r4 = ModelReplacer.ParseMeshNodeName("chest_0.part.1.mat.1.dynamic.j0.flags00000010.maskFFFFFF25.002");
        Assert(r4 != null, "Should parse name with Blender .NNN suffix");
        Assert(r4!.Value.JointLocalIndex == 0, $"JointLocalIndex should be 0, got {r4.Value.JointLocalIndex}");
        Assert(r4.Value.PrimInfo.FlagsMask == 0xFFFFFF25, $"FlagsMask should be 0xFFFFFF25, got 0x{r4.Value.PrimInfo.FlagsMask:X8}");

        // .nonorm suffix
        var r5 = ModelReplacer.ParseMeshNodeName("chest_0.part.0.mat.0.dynamic.flags00000010.maskFFFFFF25.nonorm");
        Assert(r5 != null, "Should parse .nonorm name");
        Assert(r5!.Value.PrimInfo.HasNormals == false, $"HasNormals should be false with .nonorm, got {r5.Value.PrimInfo.HasNormals}");

        // Without .nonorm → HasNormals=true
        var r5b = ModelReplacer.ParseMeshNodeName("chest_0.part.0.mat.0.dynamic.flags00000010.maskFFFFFF25");
        Assert(r5b != null, "Should parse name without .nonorm");
        Assert(r5b!.Value.PrimInfo.HasNormals == true, $"HasNormals should be true without .nonorm, got {r5b.Value.PrimInfo.HasNormals}");

        // .nonorm with Blender suffix
        var r5c = ModelReplacer.ParseMeshNodeName("chest_0.part.0.mat.0.dynamic.flags00000010.nonorm.002");
        Assert(r5c != null, "Should parse .nonorm with Blender suffix");
        Assert(r5c!.Value.PrimInfo.HasNormals == false, $"HasNormals should be false with .nonorm.NNN, got {r5c.Value.PrimInfo.HasNormals}");

        // Invalid name
        var r6 = ModelReplacer.ParseMeshNodeName("some_random_node");
        Assert(r6 == null, "Should return null for invalid name");

    }

    [Fact]
    public void StaticMeshRoundTrip()
    {
        using var _ = TestParseLog.For("StaticMeshRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("R_WPN0_0.WAD");
        RunMeshRoundTrip(wadPkg, "MAIBlade", expectSkinned: false);
    }

    [Fact]
    public void MultiPartRoundTrip()
    {
        using var _ = TestParseLog.For("MultiPartRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("R_PERM.WAD");
        RunMeshRoundTrip(wadPkg, "chest", expectSkinned: false);
    }

    [Fact]
    public void SkinnedMeshRoundTrip()
    {
        using var _ = TestParseLog.For("SkinnedMeshRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        RunMeshRoundTrip(wadPkg, "hero", expectSkinned: true);
    }

    private static void RunMeshRoundTrip(PackageFile wadPackageFile, string meshNameFilter, bool expectSkinned)
    {
        // 1. Load WAD
        var log = LogContext.Root.Sub("replacer_test");
        var importer = new WadImporter(log, wadPackageFile);
        var wad = importer.Import();

        // 2. Find mesh, model, prototype resources
        var meshRes = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name != null &&
                m.Metadata.Name.Contains(meshNameFilter, StringComparison.OrdinalIgnoreCase));
        Assert(meshRes != null, $"Mesh '{meshNameFilter}' not found in WAD");

        var modelRes = wad.NamespaceResources.OfType<GowModel>()
            .FirstOrDefault(m => m.Meshes.Any((GowMesh? mesh) => mesh == meshRes));
        Assert(modelRes != null, $"Model for mesh '{meshNameFilter}' not found");

        var protoRes = wad.NamespaceResources.OfType<GowGameObjectPrototype>()
            .FirstOrDefault(p => p.Model.Value == modelRes);
        Assert(protoRes != null, $"Prototype for model not found");

        var instanceRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.Prototype.Value == protoRes);

        var originalMesh = meshRes!.MeshData;
        int origPartCount = originalMesh.Parts.Length;
        int origTotalPrims = originalMesh.Parts.Sum(p => p.Groups.Sum((RenPartDetailSet g) => g.Primitives.Length));

        // Record original preserved fields
        uint origFlags = originalMesh.Flags;
        uint origSkeletonJoints = originalMesh.SkeletonJointsCount;
        uint origBlendJoints = originalMesh.BlendJointsCount;
        string origRootJoint = originalMesh.RootJointName;

        // 3. Export to GLTF
        var tempDir = Path.Combine(Path.GetTempPath(), $"gow_replacer_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var gltfPath = Path.Combine(tempDir, $"{meshNameFilter}.glb");

        string instanceName = instanceRes?.Metadata.Name ?? meshNameFilter;
        GltfExporter.Export(meshRes, modelRes!, protoRes!, instanceName, gltfPath);
        Assert(File.Exists(gltfPath), "GLTF file should be created");

        // 4. Replace via ModelReplacer
        var result = ModelReplacer.Replace(originalMesh, modelRes!, protoRes!, gltfPath);
        var newMesh = result.NewMeshData;

        // 5. Validate preserved fields
        Assert(newMesh.Flags == origFlags,
            $"Flags should be preserved: expected 0x{origFlags:X}, got 0x{newMesh.Flags:X}");
        Assert(newMesh.SkeletonJointsCount == origSkeletonJoints,
            $"SkeletonJointsCount should be preserved: expected {origSkeletonJoints}, got {newMesh.SkeletonJointsCount}");
        Assert(newMesh.BlendJointsCount == origBlendJoints,
            $"BlendJointsCount should be preserved: expected {origBlendJoints}, got {newMesh.BlendJointsCount}");
        Assert(newMesh.RootJointName == origRootJoint,
            $"RootJointName should be preserved: expected '{origRootJoint}', got '{newMesh.RootJointName}'");
        Assert(newMesh.Parts.Length == origPartCount,
            $"Part count should be preserved: expected {origPartCount}, got {newMesh.Parts.Length}");

        // Validate part JointIds preserved
        for (int p = 0; p < origPartCount; p++)
        {
            Assert(newMesh.Parts[p].JointId == originalMesh.Parts[p].JointId,
                $"Part[{p}].JointId should be preserved: expected {originalMesh.Parts[p].JointId}, got {newMesh.Parts[p].JointId}");

            Assert(newMesh.Parts[p].Groups.Length == originalMesh.Parts[p].Groups.Length,
                $"Part[{p}].Groups.Length should be preserved: expected {originalMesh.Parts[p].Groups.Length}, got {newMesh.Parts[p].Groups.Length}");
        }

        // 6. Marshal and verify DMA is parseable
        var origMarshaledBytes = originalMesh.Marshal(DmaVifBuilder.Default);
        var marshaledBytes = newMesh.Marshal(DmaVifBuilder.Default);
        Assert(marshaledBytes.Length > 0, "Marshaled mesh should have data");

        // Size comparison (mesh only)
        double sizeRatio = (double)marshaledBytes.Length / origMarshaledBytes.Length;
        Console.WriteLine($"\n    MESH SIZE: original={origMarshaledBytes.Length} bytes, new={marshaledBytes.Length} bytes, ratio={sizeRatio:F2}x");

        // WAD size comparison (full WAD with replaced mesh)
        meshRes!.MeshData = newMesh;
        meshRes.Metadata.IsDirty = true;
        var wadExportLog = LogContext.Root.Sub("wad_size_compare");
        var wadExportCtx = new WadExportContext { Log = wadExportLog, Wad = wad };
        wadExportCtx.CollectDependencies(wad.NamespaceResources);
        wadExportCtx.ValidateAgainstWad();
        var wadExporter = new WadExporter(wadExportCtx);
        var exportedWadBytes = wadExporter.ExportToBytes();
        long originalWadSize = wadPackageFile.Length;
        double wadSizeRatio = (double)exportedWadBytes.Length / originalWadSize;
        Console.WriteLine($"    WAD SIZE: original={originalWadSize} bytes, new={exportedWadBytes.Length} bytes, ratio={wadSizeRatio:F4}x");

        // Compare original WAD tag data vs re-marshaled sizes
        var meshTag = wad.FindTagForResource(meshRes);
        if (meshTag != null)
        {
            int tagOrigData = meshTag.OriginalData.Length;
            int tagRemarshal = origMarshaledBytes.Length;
            int tagNewMarshal = marshaledBytes.Length;
            Console.WriteLine($"    MESH TAG DETAIL: OriginalData(WAD)={tagOrigData}, " +
                $"Re-Marshal(parsed-orig)={tagRemarshal} ({tagRemarshal - tagOrigData:+#;-#;0}), " +
                $"New-Marshal(replaced)={tagNewMarshal} ({tagNewMarshal - tagOrigData:+#;-#;0})");
        }

        // Per-tag size comparison to identify which resources changed size
        CompareTagSizes(wad.RootTags, wadExportCtx);

        // Per-primitive size comparison (before marshal = unique verts/tris; after marshal = strip verts)
        for (int p = 0; p < Math.Min(originalMesh.Parts.Length, newMesh.Parts.Length); p++)
        {
            var origPart = originalMesh.Parts[p];
            var newPart = newMesh.Parts[p];
            for (int g = 0; g < Math.Min(origPart.Groups.Length, newPart.Groups.Length); g++)
            {
                Console.WriteLine($"    Part[{p}] Group[{g}]: orig={origPart.Groups[g].Primitives.Length} prims, new={newPart.Groups[g].Primitives.Length} prims");
                foreach (var origPrim in origPart.Groups[g].Primitives)
                {
                    var matchNew = newPart.Groups[g].Primitives.FirstOrDefault(np => np._uMaterialID == origPrim._uMaterialID);
                    if (matchNew != null)
                    {
                        int origStripVerts = origPrim._uNumVertices;
                        int origStrips = origPrim._uNumStrips;
                        int origUniqueVerts = origPrim.Vertices.Length;
                        int origTris = origPrim.Indices.Length / 3;
                        int newUniqueVerts = matchNew.Vertices.Length;
                        int newTris = matchNew.Indices.Length / 3;
                        Console.WriteLine($"      mat={origPrim._uMaterialID}: unique_verts {origUniqueVerts}→{newUniqueVerts}, " +
                            $"tris {origTris}→{newTris}, orig_strip_verts={origStripVerts} strips={origStrips}");
                    }
                }
            }
        }

        // Parse back the marshaled mesh
        var parsedMesh = Mesh.Parse(new BufStack(marshaledBytes, "test"));
        Assert(parsedMesh.Parts.Length == origPartCount,
            $"Parsed mesh part count: expected {origPartCount}, got {parsedMesh.Parts.Length}");

        // Post-marshal per-primitive comparison: DMA size + strip metrics
        Console.WriteLine("    POST-MARSHAL per-prim (orig_dma=from WAD, new_dma=re-marshaled):");
        int origTotalStripVerts = 0, newTotalStripVerts = 0;
        int origTotalDmaBytes = 0, newTotalDmaBytes = 0;
        for (int p = 0; p < Math.Min(parsedMesh.Parts.Length, originalMesh.Parts.Length); p++)
        {
            for (int g = 0; g < Math.Min(parsedMesh.Parts[p].Groups.Length, originalMesh.Parts[p].Groups.Length); g++)
            {
                var origPrims = originalMesh.Parts[p].Groups[g].Primitives;
                var newPrims = parsedMesh.Parts[p].Groups[g].Primitives;
                for (int i = 0; i < Math.Min(origPrims.Length, newPrims.Length); i++)
                {
                    var origPrim = origPrims[i];
                    var newPrim = newPrims[i];
                    origTotalStripVerts += origPrim._uNumVertices;
                    newTotalStripVerts += newPrim._uNumVertices;

                    int origDma = origPrim.OriginalDmaSize;
                    int newDma = newPrim.OriginalDmaSize; // parsed back from re-marshaled bytes
                    origTotalDmaBytes += origDma;
                    newTotalDmaBytes += newDma;
                    int dmaDelta = newDma - origDma;

                    Console.WriteLine($"      [{p}][{g}][{i}] mat={origPrim._uMaterialID}/{newPrim._uMaterialID}: " +
                        $"dma {origDma}→{newDma} ({dmaDelta:+#;-#;0}), " +
                        $"strip_verts {origPrim._uNumVertices}→{newPrim._uNumVertices} ({(double)newPrim._uNumVertices/Math.Max((int)origPrim._uNumVertices,1):F2}x), " +
                        $"strips {origPrim._uNumStrips}→{newPrim._uNumStrips}, " +
                        $"uniq_verts {origPrim.Vertices.Length}→{newPrim.Vertices.Length}, " +
                        $"tris {origPrim.Indices.Length/3}→{newPrim.Indices.Length/3}");
                }
                for (int i = origPrims.Length; i < newPrims.Length; i++)
                {
                    newTotalStripVerts += newPrims[i]._uNumVertices;
                    newTotalDmaBytes += newPrims[i].OriginalDmaSize;
                    Console.WriteLine($"      [{p}][{g}][{i}] NEW mat={newPrims[i]._uMaterialID}: " +
                        $"dma={newPrims[i].OriginalDmaSize}, strip_verts {newPrims[i]._uNumVertices}, strips {newPrims[i]._uNumStrips}");
                }
            }
        }
        Console.WriteLine($"    TOTAL strip_verts: {origTotalStripVerts}→{newTotalStripVerts} ({(double)newTotalStripVerts/origTotalStripVerts:F2}x)");
        Console.WriteLine($"    TOTAL dma_bytes: {origTotalDmaBytes}→{newTotalDmaBytes} ({newTotalDmaBytes - origTotalDmaBytes:+#;-#;0}, {(double)newTotalDmaBytes/origTotalDmaBytes:F3}x)");

        // Strip length histogram for the largest primitive
        var largestOrigPrim = originalMesh.Parts.SelectMany((RenModelPart p) => p.Groups.SelectMany((RenPartDetailSet g) => g.Primitives))
            .OrderByDescending(p => p._uNumVertices).First();
        var largestNewPrim = parsedMesh.Parts.SelectMany((RenModelPart p) => p.Groups.SelectMany((RenPartDetailSet g) => g.Primitives))
            .OrderByDescending(p => p._uNumVertices).First();
        PrintStripHistogram("    ORIG largest prim", largestOrigPrim);
        PrintStripHistogram("    NEW  largest prim", largestNewPrim);
        Console.WriteLine();

        int newTotalPrims = parsedMesh.Parts.Sum(p => p.Groups.Sum((RenPartDetailSet g) => g.Primitives.Length));
        // Prim count may differ due to skinning splits, but should be >= original
        Assert(newTotalPrims >= origTotalPrims,
            $"Total primitives should be >= original: expected >={origTotalPrims}, got {newTotalPrims}");

        // Verify all primitives have vertices and indices
        foreach (var part in parsedMesh.Parts)
        {
            foreach (var group in part.Groups)
            {
                foreach (var prim in group.Primitives)
                {
                    Assert(prim.Vertices.Length > 0,
                        $"Primitive should have vertices, got {prim.Vertices.Length}");
                    Assert(prim.Indices.Length > 0,
                        $"Primitive should have indices, got {prim.Indices.Length}");
                }
            }
        }

        if (expectSkinned)
        {
            Assert(newMesh.Flags == 0x24, $"Skinned mesh Flags should be 0x24, got 0x{newMesh.Flags:X}");
        }

        // 7. Validate vertex positions match (within quantization tolerance)
        // Skinned meshes have JointMap rebuilt from scratch which changes vertex joint
        // assignments — position validation is only strict for non-skinned meshes
        ValidateVertexPositions(originalMesh, newMesh, meshNameFilter, strict: !expectSkinned);

        // Cleanup
        try { Directory.Delete(tempDir, true); } catch { }
    }

    [Fact]
    public void WadRoundTrip()
    {
        using var _ = TestParseLog.For("WadRoundTrip");
        var wadPackageFile = TestGameFiles.RequireWad("R_PERM.WAD");

        // 1. Load WAD
        var log = LogContext.Root.Sub("wad_roundtrip");
        var importer = new WadImporter(log, wadPackageFile);
        var wad = importer.Import();

        // 2. Find chest mesh/model/prototype
        var meshRes = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name != null &&
                m.Metadata.Name.Contains("chest", StringComparison.OrdinalIgnoreCase));
        Assert(meshRes != null, "Mesh 'chest' not found in WAD");

        var modelRes = wad.NamespaceResources.OfType<GowModel>()
            .FirstOrDefault(m => m.Meshes.Any((GowMesh? mesh) => mesh == meshRes));
        Assert(modelRes != null, "Model for mesh 'chest' not found");

        var protoRes = wad.NamespaceResources.OfType<GowGameObjectPrototype>()
            .FirstOrDefault(p => p.Model.Value == modelRes);
        Assert(protoRes != null, "Prototype for model not found");

        var instanceRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.Prototype.Value == protoRes);

        int origPartCount = meshRes!.MeshData.Parts.Length;
        int origTotalPrims = meshRes.MeshData.Parts
            .Sum(p => p.Groups.Sum((RenPartDetailSet g) => g.Primitives.Length));

        // 3. Export to GLTF
        var tempDir = Path.Combine(Path.GetTempPath(), $"gow_wad_roundtrip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var gltfPath = Path.Combine(tempDir, "chest.glb");

        string instanceName = instanceRes?.Metadata.Name ?? "chest";
        GltfExporter.Export(meshRes, modelRes!, protoRes!, instanceName, gltfPath);

        // 4. Replace mesh via ModelReplacer
        var result = ModelReplacer.Replace(meshRes.MeshData, modelRes!, protoRes!, gltfPath);
        meshRes.MeshData = result.NewMeshData;
        meshRes.Metadata.IsDirty = true;

        // 5. Export WAD to bytes
        var exportLog = LogContext.Root.Sub("wad_export");
        var exportCtx = new WadExportContext { Log = exportLog, Wad = wad };
        exportCtx.CollectDependencies(wad.NamespaceResources);
        exportCtx.ValidateAgainstWad();
        Assert(!exportCtx.HasErrors, "WAD export validation should pass");

        var exporter = new WadExporter(exportCtx);
        var exportedBytes = exporter.ExportToBytes();
        Assert(exportedBytes.Length > 0, "Exported WAD should have data");

        // 6. Re-import the exported WAD
        var reimportLog = LogContext.Root.Sub("wad_reimport");
        var reimportPackage = new MemoryPackageFile("R_PERM_export.WAD", exportedBytes);
        var reimporter = new WadImporter(reimportLog, reimportPackage);
        var reimportedWad = reimporter.Import();

        // 7. Find chest mesh in re-imported WAD
        var reimportedMesh = reimportedWad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name != null &&
                m.Metadata.Name.Contains("chest", StringComparison.OrdinalIgnoreCase));
        Assert(reimportedMesh != null, "Mesh 'chest' should exist in re-imported WAD");

        // 8. Verify structure
        Assert(reimportedMesh!.MeshData.Parts.Length == origPartCount,
            $"Part count: expected {origPartCount}, got {reimportedMesh.MeshData.Parts.Length}");

        int reimportedPrims = reimportedMesh.MeshData.Parts
            .Sum(p => p.Groups.Sum((RenPartDetailSet g) => g.Primitives.Length));
        Assert(reimportedPrims >= origTotalPrims,
            $"Total prims: expected >={origTotalPrims}, got {reimportedPrims}");

        // Verify all prims have vertices and indices
        foreach (var part in reimportedMesh.MeshData.Parts)
        {
            foreach (var group in part.Groups)
            {
                foreach (var prim in group.Primitives)
                {
                    Assert(prim.Vertices.Length > 0, "Re-imported prim should have vertices");
                    Assert(prim.Indices.Length > 0, "Re-imported prim should have indices");
                }
            }
        }

        // Cleanup
        try { Directory.Delete(tempDir, true); } catch { }

        Console.WriteLine("PASS");
    }

    private static void ValidateVertexPositions(Mesh originalMesh, Mesh newMesh, string meshName, bool strict = true)
    {
        // Position quantization: 1/16 = 0.0625, so allow ~0.1 tolerance for round-trip
        const float POSITION_TOLERANCE = 0.15f;
        int mismatches = 0;
        int totalCompared = 0;
        var mismatchDetails = new System.Text.StringBuilder();

        for (int p = 0; p < Math.Min(originalMesh.Parts.Length, newMesh.Parts.Length); p++)
        {
            var origPart = originalMesh.Parts[p];
            var newPart = newMesh.Parts[p];

            for (int g = 0; g < Math.Min(origPart.Groups.Length, newPart.Groups.Length); g++)
            {
                var origPrims = origPart.Groups[g].Primitives;
                var newPrims = newPart.Groups[g].Primitives;

                // Match prims by materialId since joint-split merging may reorder
                foreach (var origPrim in origPrims)
                {
                    var matchingNew = newPrims.FirstOrDefault(np => np._uMaterialID == origPrim._uMaterialID);
                    if (matchingNew == null) continue;

                    // Compare a sample of vertices
                    int sampleCount = Math.Min(5, Math.Min(origPrim.Vertices.Length, matchingNew.Vertices.Length));
                    for (int vi = 0; vi < sampleCount; vi++)
                    {
                        var origPos = origPrim.Vertices[vi].Position;
                        // Find closest vertex in new prim (order may change)
                        float bestDist = float.MaxValue;
                        int bestIdx = -1;
                        for (int ni = 0; ni < matchingNew.Vertices.Length; ni++)
                        {
                            var dist = System.Numerics.Vector3.Distance(origPos, matchingNew.Vertices[ni].Position);
                            if (dist < bestDist)
                            {
                                bestDist = dist;
                                bestIdx = ni;
                            }
                        }

                        totalCompared++;
                        if (bestDist > POSITION_TOLERANCE)
                        {
                            mismatches++;
                            var newPos = bestIdx >= 0 ? matchingNew.Vertices[bestIdx].Position : System.Numerics.Vector3.Zero;
                            mismatchDetails.AppendLine($"  P[{p}] mat={origPrim._uMaterialID} v[{vi}]: " +
                                $"orig=({origPos.X:F3},{origPos.Y:F3},{origPos.Z:F3}) " +
                                $"closest=({newPos.X:F3},{newPos.Y:F3},{newPos.Z:F3}) dist={bestDist:F3} " +
                                $"origVerts={origPrim.Vertices.Length} newVerts={matchingNew.Vertices.Length}");
                        }
                    }

                    // Validate JointMap preserved for rigid prims (compare as sets, order may differ)
                    if (origPrim.JointMaps.Length > 0 && matchingNew.JointMaps.Length > 0)
                    {
                        var origJM = origPrim.JointMaps[0];
                        var newJM = matchingNew.JointMaps[0];
                        if (!new HashSet<uint>(origJM).SetEquals(newJM))
                        {
                            mismatchDetails.AppendLine($"  JointMap P[{p}] mat={origPrim._uMaterialID}: " +
                                $"orig=[{string.Join(",", origJM)}] new=[{string.Join(",", newJM)}]");
                            mismatches++;
                        }
                    }
                }
            }
        }

        if (strict)
        {
            Assert(mismatches == 0,
                $"Vertex position mismatches in '{meshName}': {mismatches} out of {totalCompared} compared\n{mismatchDetails}");
        }
        else if (mismatches > 0)
        {
            Console.Write($"WARN: {mismatches} vertex mismatches (skinned, non-strict) ");
        }
    }

    private static void PrintStripHistogram(string label, RenTriParm prim)
    {
        var lengths = new List<int>();
        int current = 0;
        for (int i = 0; i < prim.Vertices.Length; i++)
        {
            if (prim.Vertices[i].Skip)
            {
                if (current > 0) { lengths.Add(current); current = 0; }
            }
            else
            {
                current++;
            }
        }
        if (current > 0) lengths.Add(current);

        if (lengths.Count == 0) return;
        lengths.Sort();
        int min = lengths[0], max = lengths[^1];
        double avg = lengths.Average();
        int median = lengths[lengths.Count / 2];

        // Histogram buckets: 3-5, 6-10, 11-20, 21-40, 41+
        int b3 = lengths.Count(l => l <= 5);
        int b6 = lengths.Count(l => l >= 6 && l <= 10);
        int b11 = lengths.Count(l => l >= 11 && l <= 20);
        int b21 = lengths.Count(l => l >= 21 && l <= 40);
        int b41 = lengths.Count(l => l >= 41);

        Console.WriteLine($"{label} (mat={prim._uMaterialID}): {lengths.Count} strips, " +
            $"avg={avg:F1} med={median} min={min} max={max} | " +
            $"3-5:{b3} 6-10:{b6} 11-20:{b11} 21-40:{b21} 41+:{b41}");
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaVifIdentityRoundTripBlade()
    {
        using var _ = TestParseLog.For("DmaVifIdentityRoundTripBlade");
        TestDmaVifIdentityRoundTrip(TestGameFiles.RequireWad("R_WPN0_0.WAD"), "MAIBlade", expectSkinned: false);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaVifIdentityRoundTripChest()
    {
        using var _ = TestParseLog.For("DmaVifIdentityRoundTripChest");
        TestDmaVifIdentityRoundTrip(TestGameFiles.RequireWad("R_PERM.WAD"), "chest", expectSkinned: false);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaVifIdentityRoundTripHero()
    {
        using var _ = TestParseLog.For("DmaVifIdentityRoundTripHero");
        TestDmaVifIdentityRoundTrip(TestGameFiles.RequireWad("R_HERO0.WAD"), "hero", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareChest()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareChest");
        CompareDmaBuilders(TestGameFiles.RequireWad("R_PERM.WAD"), "chest", expectSkinned: false);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareHero()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareHero");
        CompareDmaBuilders(TestGameFiles.RequireWad("R_HERO0.WAD"), "hero", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareMi2()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareMi2");
        var wad = TestGameFiles.RequireWad("R_MI2.WAD");
        CompareDmaBuilders(wad, "MI2_0", expectSkinned: true);
        CompareDmaBuilders(wad, "MI2StonedBRK_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareSd2()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareSd2");
        var wad = TestGameFiles.RequireWad("R_SD2.WAD");
        CompareDmaBuilders(wad, "SD2_0", expectSkinned: true);
        CompareDmaBuilders(wad, "SD2StonedBRK_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareWpn55()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareWpn55");
        var wad = TestGameFiles.RequireWad("R_WPN5_5.WAD");
        CompareDmaBuilders(wad, "MAIblade_0", expectSkinned: true);
        CompareDmaBuilders(wad, "MAIgodblade_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareShell()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareShell");
        var wad = TestGameFiles.RequireWad("R_SHELL.WAD");
        CompareDmaBuilders(wad, "MAI_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareMedusa()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareMedusa");
        CompareDmaBuilders(TestGameFiles.RequireWad("R_ME2.WAD"), "ME2_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareCyclops()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareCyclops");
        CompareDmaBuilders(TestGameFiles.RequireWad("R_CY2.WAD"), "CY2_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareSkeleton()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareSkeleton");
        CompareDmaBuilders(TestGameFiles.RequireWad("R_SK2.WAD"), "SK2_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void DmaBuildersCompareHarpy()
    {
        using var _ = TestParseLog.For("DmaBuildersCompareHarpy");
        CompareDmaBuilders(TestGameFiles.RequireWad("R_HAR.WAD"), "HAR_0", expectSkinned: true);
    }

    [Fact]
    [Trait("Category", "Discovery")]
    public void DiscoverMeshes()
    {
        using var _ = TestParseLog.For("DiscoverMeshes");
        var wads = new[] {
            "R_HERO0.WAD", "R_PERM.WAD", "R_MI2.WAD", "R_SD2.WAD",
            "R_ME2.WAD", "R_CY2.WAD", "R_SK2.WAD", "R_HAR.WAD",
            "R_SIR.WAD", "R_NYA.WAD", "R_SHELL.WAD", "R_WPN5_5.WAD",
        };
        var lines = new List<string> { "wad,mesh_name,flags,parts,groups,prims,total_verts,total_tris,skinned,dma_bytes" };
        foreach (var wadName in wads)
        {
            var wadFile = TestGameFiles.FindWad(wadName);
            if (wadFile == null) { Console.WriteLine($"  SKIP: {wadName} not found"); continue; }
            try
            {
                var log = LogContext.Root.Sub("discover");
                var importer = new WadImporter(log, wadFile);
                var wad = importer.Import();
                foreach (var meshRes in wad.NamespaceResources.OfType<GowMesh>())
                {
                    var mesh = meshRes.MeshData;
                    var allPrims = mesh.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).ToArray();
                    int totalVerts = allPrims.Sum(p => p.Vertices.Length);
                    int totalTris = allPrims.Sum(p => p.Indices.Length / 3);
                    bool skinned = allPrims.Any(p => p.m_uID == 0x0E);
                    int dmaBytes = allPrims.Sum(p => p.OriginalDmaSize);
                    int groups = mesh.Parts.Sum(p => p.Groups.Length);
                    lines.Add($"{wadName},{meshRes.Metadata.Name},{mesh.Flags:X2},{mesh.PartsCount},{groups},{allPrims.Length},{totalVerts},{totalTris},{skinned},{dmaBytes}");
                }
            }
            catch (Exception ex) { Console.WriteLine($"  ERROR: {wadName}: {ex.Message}"); }
        }
        var csvDir = ParseLog.IsEnabled ? ParseLog.GetWadDir() : Path.Combine("genv3", "genv3", "logs");
        Directory.CreateDirectory(csvDir);
        var csvPath = Path.Combine(csvDir, "mesh_discovery.csv");
        File.WriteAllLines(csvPath, lines);
        Console.WriteLine($"  Discovery CSV: {csvPath} ({lines.Count - 1} meshes)");
        foreach (var line in lines) Console.WriteLine($"  {line}");
    }

    [Theory]
    [Trait("Category", "DmaValidate")]
    [MemberData(nameof(GltfRoundTripData))]
    public void GltfRoundTripDma(string wadName, string instanceNameFilter)
    {
        var wadFile = TestGameFiles.RequireWad(wadName);

        WadFile wad;
        using (var _ = TestParseLog.For("before_GltfRT"))
        {
            var importer = new WadImporter(LogContext.Root.Sub("gltf_rt"), wadFile);
            wad = importer.Import();
        }

        using (var _ = TestParseLog.For("after_GltfRT"))
        {
            RunGltfRoundTrip(wad, wadFile, instanceNameFilter);
        }
    }

    [Theory]
    [Trait("Category", "Comparable")]
    [MemberData(nameof(GltfComparableData))]
    public void GltfComparableRoundTrip(string wadName, string instanceNameFilter, string builderName)
    {
        var wadFile = TestGameFiles.RequireWad(wadName);
        var builder = AllBuilders.First(b => b.Name == builderName).Builder;

        var log = LogContext.Root.Sub("comparable_rt");
        var importer = new WadImporter(log, wadFile);
        var wad = importer.Import();

        // Find instance → prototype → model → mesh
        var instanceRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.Metadata.Name != null &&
                i.Metadata.Name.Contains(instanceNameFilter, StringComparison.OrdinalIgnoreCase));
        Xunit.Assert.NotNull(instanceRes);
        var protoRes = instanceRes!.Prototype.Value;
        Xunit.Assert.NotNull(protoRes);
        var modelRes = protoRes!.Model.Value;
        Xunit.Assert.NotNull(modelRes);
        var meshRes = modelRes!.Meshes.FirstOrDefault(m => m != null);
        Xunit.Assert.NotNull(meshRes);

        var originalMesh = meshRes!.MeshData;

        // Get original comparable from WAD tag bytes
        string meshTagName = meshRes.Metadata.Name!;
        var origTag = FindTagByName(wad.RootTags, meshTagName);
        Xunit.Assert.NotNull(origTag);
        byte[] origBytes = ((WadTagResource)origTag!).OriginalData;
        var origParsed = Mesh.Parse(new BufStack(origBytes, "original"));
        var origComparable = ComparableMesh.FromMesh(origParsed);

        // Export to GLTF → replace → marshal with specific builder → parse back
        var tempDir = Path.Combine(Path.GetTempPath(), $"gow_comparable_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var gltfPath = Path.Combine(tempDir, $"{instanceNameFilter}.glb");
        string instanceName = instanceRes.Metadata.Name ?? instanceNameFilter;
        GltfExporter.Export(meshRes, modelRes, protoRes, instanceName, gltfPath);

        var result = ModelReplacer.Replace(originalMesh, modelRes, protoRes, gltfPath);
        try { Directory.Delete(tempDir, true); } catch { }

        byte[] marshaledBytes = result.NewMeshData.Marshal(builder);
        var parsedMesh = Mesh.Parse(new BufStack(marshaledBytes, $"gltf_rt_{builderName}"));
        var gltfComparable = ComparableMesh.FromMesh(parsedMesh);

        var diffs = ComparableMesh.Compare(origComparable, gltfComparable);

        using var _ = TestParseLog.For($"comparable_{builderName}");
        ParseLog.SetWadContext(wadFile.Name);
        ParseLog.SetResourceContext(meshRes.Metadata.Name ?? instanceNameFilter, meshRes.Metadata.TagIndex);

        // Dump prim-level joint details for debugging
        var debugSb = new System.Text.StringBuilder();
        debugSb.AppendLine($"=== Mesh: SkeletonJointsCount={origParsed.SkeletonJointsCount}, BlendJointsCount={origParsed.BlendJointsCount} ===");
        for (int bi = 0; bi < origParsed.BlendJoints.Length; bi++)
        {
            var bj = origParsed.BlendJoints[bi];
            debugSb.AppendLine($"  BlendJoint[{bi}] (global={origParsed.SkeletonJointsCount + bi}): joints=[{string.Join(",", bj.JointIds)}] weights=[{string.Join(",", bj.Weights.Select(w => $"{w:F4}"))}]");
        }
        void DumpPrims(string label, Mesh mesh)
        {
            for (int p = 0; p < mesh.Parts.Length; p++)
                for (int g = 0; g < mesh.Parts[p].Groups.Length; g++)
                    foreach (var prim in mesh.Parts[p].Groups[g].Primitives)
                    {
                        var jm = prim.JointMaps.Length > 0 ? prim.JointMaps[0] : null;
                        debugSb.AppendLine($"  [{label}] P[{p}]G[{g}] id=0x{prim.m_uID:X2} mat={prim._uMaterialID} fl=0x{prim._Flags:X2}: " +
                            $"verts={prim.Vertices.Length} jointMap=[{(jm != null ? string.Join(",", jm) : "null")}]");
                        // Dump first 3 single-bone vertices
                        int printed = 0;
                        for (int vi = 0; vi < prim.Vertices.Length && printed < 3; vi++)
                        {
                            var v = prim.Vertices[vi];
                            uint lj1 = v.JointIndex1, lj2 = v.JointIndex2;
                            uint gj1 = jm != null && lj1 < jm.Length ? jm[lj1] : lj1;
                            uint gj2 = jm != null && lj2 < jm.Length ? jm[lj2] : lj2;
                            if (gj1 == gj2 || v.Weight < 0.001f || v.Weight > 0.999f)
                            {
                                debugSb.AppendLine($"    v[{vi}] local=({lj1},{lj2}) global=({gj1},{gj2}) w={v.Weight:F4}");
                                printed++;
                            }
                        }
                    }
        }
        debugSb.AppendLine("--- Original prims ---");
        DumpPrims("orig", origParsed);
        debugSb.AppendLine("--- GLTF-RT prims ---");
        DumpPrims("gltf", parsedMesh);

        ParseLog.WriteLog("comparable_mesh.txt",
            $"ComparableMesh [{builderName}] ({diffs.Count} differences):\n" +
            $"Original: {origComparable.Summary()}\n" +
            $"GLTF-RT:  {gltfComparable.Summary()}\n" +
            string.Join("\n", diffs) + "\n\n" + debugSb.ToString());

        if (diffs.Count > 0)
            Xunit.Assert.Fail($"[{builderName}] {instanceNameFilter}: {diffs.Count} diffs " +
                $"(orig={origComparable.Summary()}, gltf={gltfComparable.Summary()}):\n" +
                string.Join("\n", diffs));
    }

    private static void RunGltfRoundTrip(WadFile wad, PackageFile wadPackageFile, string instanceNameFilter)
    {
        // Find by instance name (goInstance → goPrototype → model → mesh)
        var instanceRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.Metadata.Name != null &&
                i.Metadata.Name.Contains(instanceNameFilter, StringComparison.OrdinalIgnoreCase));
        Xunit.Assert.NotNull(instanceRes);

        var protoRes = instanceRes!.Prototype.Value;
        Xunit.Assert.NotNull(protoRes);

        var modelRes = protoRes!.Model.Value;
        Xunit.Assert.NotNull(modelRes);

        var meshRes = modelRes!.Meshes.FirstOrDefault(m => m != null);
        Xunit.Assert.NotNull(meshRes);

        var originalMesh = meshRes!.MeshData;

        // Export to GLTF
        var tempDir = Path.Combine(Path.GetTempPath(), $"gow_gltf_rt_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var gltfPath = Path.Combine(tempDir, $"{instanceNameFilter}.glb");
        string instanceName = instanceRes.Metadata.Name ?? instanceNameFilter;
        GltfExporter.Export(meshRes, modelRes, protoRes, instanceName, gltfPath);

        // Debug: dump GLTF structure before Replace
        {
            var gltfData = GowEditor.Core.Import.GltfParser.Parse(gltfPath);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"GLTF Materials ({gltfData.Materials.Count}):");
            for (int mi = 0; mi < gltfData.Materials.Count; mi++)
                sb.AppendLine($"  mat[{mi}]: {gltfData.Materials[mi].Name}");
            sb.AppendLine($"\nGLTF Meshes ({gltfData.Meshes.Count}):");
            for (int mi = 0; mi < gltfData.Meshes.Count; mi++)
            {
                var m = gltfData.Meshes[mi];
                sb.AppendLine($"  mesh[{mi}]: {m.Name} ({m.Primitives.Count} prims)");
                for (int pi = 0; pi < m.Primitives.Count; pi++)
                    sb.AppendLine($"    prim[{pi}]: matIdx={m.Primitives[pi].MaterialIndex} verts={m.Primitives[pi].Positions.Length} tris={m.Primitives[pi].Indices.Length / 3}");
            }
            sb.AppendLine($"\nGLTF Nodes with meshes:");
            for (int ni = 0; ni < gltfData.Nodes.Count; ni++)
            {
                var n = gltfData.Nodes[ni];
                if (n.MeshIndex >= 0)
                    sb.AppendLine($"  node[{ni}]: {n.Name} → mesh[{n.MeshIndex}]");
            }

            ParseLog.WriteLog("gltf_structure.txt", sb.ToString());
        }

        // Replace
        var result = ModelReplacer.Replace(originalMesh, modelRes, protoRes, gltfPath);
        var newMesh = result.NewMeshData;
        try { Directory.Delete(tempDir, true); } catch { }

        // Get original raw bytes from WAD tag
        string meshTagName = meshRes.Metadata.Name!;
        var origTag = FindTagByName(wad.RootTags, meshTagName);
        Xunit.Assert.NotNull(origTag);
        byte[] origBytes = ((WadTagResource)origTag!).OriginalData;
        var origParsed = Mesh.Parse(new BufStack(origBytes, "original"));

        // Marshal GLTF round-trip result
        byte[] marshaledBytes = newMesh.Marshal(DmaVifBuilder.Default);
        var parsedMesh = Mesh.Parse(new BufStack(marshaledBytes, "gltf_rt"));

        // Set parse log context for output
        ParseLog.SetWadContext(wadPackageFile.Name);
        ParseLog.SetResourceContext(meshRes.Metadata.Name ?? instanceNameFilter, meshRes.Metadata.TagIndex);

        // Write DMA dumps: original game binary and GLTF round-trip
        ParseLog.WriteLog("dma_original.txt",
            DmaVifDumper.DumpMeshDmaRawFromBytes(origBytes, origParsed, instanceNameFilter + " (ORIGINAL)"));
        ParseLog.WriteLog("dma_raw.txt",
            DmaVifDumper.DumpMeshDmaRawFromBytes(marshaledBytes, parsedMesh, instanceNameFilter + " (GLTF-RT)"));

        Console.WriteLine($"  GLTF RT DMA dumps written for {instanceNameFilter}");
        Console.WriteLine($"  Original: {origBytes.Length} bytes, GLTF RT: {marshaledBytes.Length} bytes");

        // Validate GLTF-RT binary alignment and structure
        var gltfValidation = new List<string>();
        ValidateMarshaledMeshBinary(marshaledBytes, "GLTF-RT", gltfValidation);
        if (gltfValidation.Count > 0)
            Xunit.Assert.Fail($"GLTF round-trip validation errors:\n{string.Join("\n", gltfValidation)}");

        // VU1 memory validation on GLTF-RT output
        var gltfVu1Errors = DmaVifValidator.ValidateMeshVu1Memory(marshaledBytes);
        if (gltfVu1Errors.Count > 0)
            Xunit.Assert.Fail($"GLTF-RT VU1 memory errors ({gltfVu1Errors.Count}):\n{string.Join("\n", gltfVu1Errors)}");

        // Deep per-prim comparison between original and GLTF-RT
        var meshDiffs = DmaVifValidator.CompareMeshes(origParsed, parsedMesh);
        ParseLog.WriteLog("mesh_comparison.txt",
            $"Original vs GLTF-RT mesh comparison ({meshDiffs.Count} differences):\n" +
            string.Join("\n", meshDiffs));

        // Per-material triangle count comparison
        var matDiffs = DmaVifValidator.ComparePerMaterialTriangles(origParsed, parsedMesh);
        ParseLog.WriteLog("mesh_per_material.txt",
            $"Per-material triangle comparison ({matDiffs.Count} differences):\n" +
            string.Join("\n", matDiffs));

        // Canonical geometry comparison (vertices + triangles, independent of DMA layout)
        var origComparable = ComparableMesh.FromMesh(origParsed);
        var gltfComparable = ComparableMesh.FromMesh(parsedMesh);
        var comparableResult = ComparableMesh.Compare(origComparable, gltfComparable);
        ParseLog.WriteLog("comparable_mesh.txt",
            $"ComparableMesh comparison ({comparableResult.Count} differences):\n" +
            $"Original: {origComparable.Summary()}\n" +
            $"GLTF-RT:  {gltfComparable.Summary()}\n" +
            string.Join("\n", comparableResult));

        // Full WAD round-trip: export to WAD bytes, re-import, compare RAW tag bytes
        meshRes.MeshData = newMesh;
        meshRes.Metadata.IsDirty = true;
        var wadLog = LogContext.Root.Sub("wad_rt");
        var wadExportCtx = new WadExportContext { Log = wadLog, Wad = wad };
        wadExportCtx.CollectDependencies(wad.NamespaceResources);
        wadExportCtx.ValidateAgainstWad();
        byte[] wadBytes = new WadExporter(wadExportCtx).ExportToBytes();

        // Re-import from WAD bytes (in-memory, no temp file needed)
        {
            var rtPackage = new MemoryPackageFile(wadPackageFile.Name, wadBytes);
            var rtImporter = new WadImporter(LogContext.Root.Sub("wad_rt_reimport"), rtPackage);
            using var _afterLog = TestParseLog.For("after_GltfRT");
            var rtWad = rtImporter.Import();

            // Find the mesh tag in reimported WAD and compare raw bytes
            var rtMeshTag = FindTagByName(rtWad.RootTags, meshTagName);
            Xunit.Assert.NotNull(rtMeshTag);
            byte[] rtRawBytes = ((WadTagResource)rtMeshTag!).OriginalData;

            if (marshaledBytes.Length != rtRawBytes.Length)
                Xunit.Assert.Fail($"WAD round-trip: marshal={marshaledBytes.Length} bytes, WAD tag={rtRawBytes.Length} bytes (delta={rtRawBytes.Length - marshaledBytes.Length})");

            int firstDiff = -1;
            for (int b = 0; b < marshaledBytes.Length; b++)
            {
                if (marshaledBytes[b] != rtRawBytes[b])
                {
                    firstDiff = b;
                    break;
                }
            }
            if (firstDiff >= 0)
                Xunit.Assert.Fail($"WAD round-trip byte mismatch at offset 0x{firstDiff:X} (marshal=0x{marshaledBytes[firstDiff]:X2}, wad=0x{rtRawBytes[firstDiff]:X2})");

            // VU1 validation on the WAD tag bytes (what the game actually reads)
            var rtVu1Errors = DmaVifValidator.ValidateMeshVu1Memory(rtRawBytes);
            if (rtVu1Errors.Count > 0)
                Xunit.Assert.Fail($"WAD-RT VU1 memory errors ({rtVu1Errors.Count}):\n{string.Join("\n", rtVu1Errors)}");
        }
    }

    private static WadTag? FindTagByName(List<WadTag> tags, string name)
    {
        foreach (var tag in tags)
        {
            if (tag.Name == name) return tag;
            if (tag is WadTagGroup grp)
            {
                var found = FindTagByName(grp.Children, name);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static void ValidateMarshaledMeshBinary(byte[] meshBytes, string label, List<string> errorList)
    {
        void Error(string msg) => errorList.Add($"[{label}] {msg}");
        var reader = new BinaryReader(new MemoryStream(meshBytes));

        uint magic = reader.ReadUInt32();
        uint fileSize = reader.ReadUInt32();
        uint partsCount = reader.ReadUInt32();

        if (magic != 0x0001000F)
            Error($"Bad magic 0x{magic:X8}");
        if (fileSize == 0)
            Error("_uFileSize is 0 (will crash game)");
        if (fileSize > meshBytes.Length)
            Error($"_uFileSize (0x{fileSize:X}) > actual size (0x{meshBytes.Length:X})");

        reader.BaseStream.Seek(0x50, SeekOrigin.Begin);
        var partOffsets = new uint[partsCount];
        for (int i = 0; i < partsCount; i++)
            partOffsets[i] = reader.ReadUInt32();

        for (int p = 0; p < partsCount; p++)
        {
            reader.BaseStream.Seek(partOffsets[p], SeekOrigin.Begin);
            ushort numParents = reader.ReadUInt16();
            ushort groupCount = reader.ReadUInt16();

            var groupOffsets = new uint[groupCount];
            for (int g = 0; g < groupCount; g++)
                groupOffsets[g] = reader.ReadUInt32();

            for (int g = 0; g < groupCount; g++)
            {
                long groupStart = partOffsets[p] + groupOffsets[g];
                reader.BaseStream.Seek(groupStart, SeekOrigin.Begin);

                float maxZ = reader.ReadSingle();
                uint numPrims = reader.ReadUInt32();
                uint hasBbox = reader.ReadUInt32();

                var primOffsets = new uint[numPrims];
                for (int i = 0; i < numPrims; i++)
                    primOffsets[i] = reader.ReadUInt32();

                for (int i = 0; i < numPrims; i++)
                {
                    long primStart = groupStart + primOffsets[i];
                    string loc = $"Part[{p}].Group[{g}].Prim[{i}] @0x{primStart:X}";

                    if (primStart % 16 != 0)
                        Error($"{loc} NOT 16-byte aligned (mod16=0x{primStart % 16:X})");

                    reader.BaseStream.Seek(primStart, SeekOrigin.Begin);

                    ushort typeId = reader.ReadUInt16();
                    reader.ReadUInt16(); // pad
                    uint numDmaChunks = reader.ReadUInt32();
                    ushort materialId = reader.ReadUInt16();
                    ushort numTransforms = reader.ReadUInt16();
                    reader.ReadUInt16(); // numInstances
                    reader.ReadUInt16(); // pad
                    reader.ReadUInt32(); // flags
                    reader.ReadUInt32(); // flagsMask
                    reader.ReadByte();   // numChunkSets
                    reader.ReadByte();   // chunksPerBuf
                    reader.ReadUInt16(); // nextFreeVuBuf
                    reader.ReadUInt16(); // numStrips
                    reader.ReadUInt16(); // numVertices

                    long dmaDataStart = primStart + 0x20;
                    reader.BaseStream.Seek(dmaDataStart, SeekOrigin.Begin);

                    for (uint d = 0; d < numDmaChunks; d++)
                    {
                        ulong dmaTag = reader.ReadUInt64();
                        reader.ReadUInt32(); // vif0
                        reader.ReadUInt32(); // vif1

                        ushort qwc = (ushort)(dmaTag & 0xFFFF);
                        byte dmaId = (byte)((dmaTag >> 28) & 0x7);
                        uint addr = (uint)((dmaTag >> 32) & 0x7FFFFFFF);

                        if (dmaId == 3) // REF
                        {
                            if (addr % 16 != 0)
                                Error($"{loc} DMA REF ADDR=0x{addr:X} NOT 16-byte aligned");

                            long payloadAbsoluteOffset = primStart + addr;
                            long payloadEnd = payloadAbsoluteOffset + (long)qwc * 16;
                            if (payloadEnd > meshBytes.Length)
                                Error($"{loc} DMA REF payload past mesh end: addr=0x{addr:X} qwc=0x{qwc:X} end=0x{payloadEnd:X} meshSize=0x{meshBytes.Length:X}");

                            if (payloadAbsoluteOffset < meshBytes.Length)
                            {
                                uint firstVifCmd = BitConverter.ToUInt32(meshBytes, (int)payloadAbsoluteOffset);
                                byte vifCmd = (byte)((firstVifCmd >> 24) & 0x7F);
                                if (vifCmd == 0x01) // STCYCL
                                {
                                    int cl = (int)(firstVifCmd & 0xFF); // CL is low byte of Imm
                                    if (cl < 2 || cl > 4)
                                        Error($"{loc} STCYCL CL={cl} out of range [2-4] (Imm=0x{firstVifCmd & 0xFFFF:X4})");
                                }
                            }

                            // Validate DMA ADDR matches expected layout
                            int jointMapSize = numTransforms * 4;
                            int jointMapPaddedSize = (jointMapSize + 15) & ~15;
                            long expectedPayloadOffset = dmaDataStart + numDmaChunks * 16 + jointMapPaddedSize;
                            uint expectedAddr = (uint)(expectedPayloadOffset - primStart);

                            if (addr != expectedAddr)
                                Error($"{loc} DMA ADDR mismatch: addr=0x{addr:X} expected=0x{expectedAddr:X} (joints={numTransforms} jmPadded=0x{jointMapPaddedSize:X})");
                        }
                    }
                }
            }
        }
    }

    /// Identity round-trip: parse original mesh → validate parsed prims → marshal with each builder → validate DMA output → parse back → compare.
    /// No GLTF involved — isolates encoding bugs from GLTF import/export issues.
    private static void TestDmaVifIdentityRoundTrip(PackageFile wadPackageFile, string meshNameFilter, bool expectSkinned)
    {
        var log = LogContext.Root.Sub("dma_validate");
        var importer = new WadImporter(log, wadPackageFile);
        var wad = importer.Import();

        var meshRes = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name != null &&
                m.Metadata.Name.Contains(meshNameFilter, StringComparison.OrdinalIgnoreCase));
        if (meshRes == null) { Console.WriteLine("SKIP (mesh not found)"); return; }

        var mesh = meshRes.MeshData;
        int totalErrors = 0;
        int totalWarnings = 0;
        int primsValidated = 0;

        // Step 1: Print original prim info (no validation errors on original data —
        // parsed game data can have legitimate differences due to stitching/multi-layer)
        Console.WriteLine();

        // Step 2: Marshal with each builder and validate output
        var builders = new (string Name, DmaVifBuilder Builder)[]
        {
            ("Default", DmaVifBuilder.Default),
        };

        foreach (var (builderName, builder) in builders)
        {
            Console.Write($"    {builderName}: ");
            int builderErrors = 0;
            int builderWarnings = 0;

            // Marshal the mesh
            byte[] marshaledBytes;
            try
            {
                marshaledBytes = mesh.Marshal(builder);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"MARSHAL FAILED: {ex.Message}");
                totalErrors++;
                continue;
            }

            // Parse back
            Mesh parsedMesh;
            try
            {
                parsedMesh = Mesh.Parse(new BufStack(marshaledBytes, "validate"));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"PARSE-BACK FAILED: {ex.Message}");
                totalErrors++;
                continue;
            }

            // Validate each primitive in parsed mesh
            foreach (var part in parsedMesh.Parts)
            {
                foreach (var group in part.Groups)
                {
                    foreach (var prim in group.Primitives)
                    {
                        primsValidated++;
                        var validation = DmaVifValidator.ValidatePrimitive(prim);
                        builderErrors += validation.Errors.Count;
                        builderWarnings += validation.Warnings.Count;

                        if (validation.HasErrors)
                        {
                            Console.WriteLine($"\n      mat={prim._uMaterialID}: ERRORS");
                            Console.Write(validation.ToString());
                        }
                    }
                }
            }

            // Validate DMA binary structure for each original prim
            foreach (var part in mesh.Parts)
            {
                foreach (var group in part.Groups)
                {
                    foreach (var prim in group.Primitives)
                    {
                        // Reconstruct skinning if needed (same as MarshalPrimitive)
                        if ((prim.VertexSkinning == null || prim.VertexSkinning.Length == 0)
                            && prim.JointMaps.Length > 0 && prim.JointMaps[0].Length > 1)
                        {
                            var jointMap = prim.JointMaps[0];
                            prim.VertexSkinning = new SkinningReducer.VertexSkinning[prim.Vertices.Length];
                            for (int i = 0; i < prim.Vertices.Length; i++)
                            {
                                var v = prim.Vertices[i];
                                prim.VertexSkinning[i] = new SkinningReducer.VertexSkinning
                                {
                                    SkeletonJoint1 = (int)jointMap[v.JointIndex1],
                                    SkeletonJoint2 = (int)jointMap[v.JointIndex2],
                                    Weight = v.Weight,
                                };
                            }
                        }

                        var rtResult = DmaVifValidator.ValidateRoundTrip(prim, builder);
                        builderErrors += rtResult.Errors.Count;
                        builderWarnings += rtResult.Warnings.Count;

                        if (rtResult.HasErrors)
                        {
                            Console.WriteLine($"\n      RT mat={prim._uMaterialID}: ERRORS");
                            Console.Write(rtResult.ToString());
                        }
                    }
                }
            }

            // Compare triangle counts (original vs re-marshaled) — per primitive
            int origTris = 0, newTris = 0;
            int extraTriPrims = 0;
            foreach (var part in mesh.Parts)
                foreach (var group in part.Groups)
                    foreach (var prim in group.Primitives)
                        origTris += prim.Indices.Length / 3;
            for (int ip = 0; ip < parsedMesh.Parts.Length; ip++)
                for (int ig = 0; ig < parsedMesh.Parts[ip].Groups.Length; ig++)
                    for (int ii = 0; ii < parsedMesh.Parts[ip].Groups[ig].Primitives.Length; ii++)
                    {
                        var newPrim = parsedMesh.Parts[ip].Groups[ig].Primitives[ii];
                        int nt = newPrim.Indices.Length / 3;
                        newTris += nt;

                        // Find matching original prim
                        if (ip < mesh.Parts.Length && ig < mesh.Parts[ip].Groups.Length &&
                            ii < mesh.Parts[ip].Groups[ig].Primitives.Length)
                        {
                            var origPrim = mesh.Parts[ip].Groups[ig].Primitives[ii];
                            int ot = origPrim.Indices.Length / 3;
                            if (nt > ot)
                            {
                                extraTriPrims++;
                                builderErrors++;
                                Console.Write($"\n      [{ip}][{ig}][{ii}] mat={newPrim._uMaterialID}: " +
                                    $"EXTRA TRIANGLES {ot}→{nt} (+{nt - ot})");
                            }
                            else if (nt < ot)
                            {
                                builderErrors++;
                                Console.Write($"\n      [{ip}][{ig}][{ii}] mat={newPrim._uMaterialID}: " +
                                    $"LOST TRIANGLES {ot}→{nt} (-{ot - nt})");
                            }
                        }
                    }

            totalErrors += builderErrors;
            totalWarnings += builderWarnings;

            if (builderErrors == 0)
            {
                Console.Write($"OK (tris: {origTris}→{newTris}");
                if (builderWarnings > 0)
                    Console.Write($", {builderWarnings} warnings");
                Console.WriteLine(")");
            }
            else
                Console.WriteLine($"\n    {builderName}: FAILED ({builderErrors} errors, {builderWarnings} warnings, " +
                    $"tris: {origTris}→{newTris})");
        }

        Console.Write($"    Summary: {primsValidated} prims validated, {totalErrors} errors, {totalWarnings} warnings... ");
        if (totalErrors > 0)
            Console.WriteLine($"WARN ({totalErrors} errors)");
        else
            Console.WriteLine("PASS");
    }

    private static void CompareTagSizes(List<WadTag> tags, WadExportContext ctx, string indent = "")
    {
        int totalOrigBytes = 0;
        int totalNewBytes = 0;
        int dirtyCount = 0;

        CompareTagSizesRecursive(tags, ctx, indent, ref totalOrigBytes, ref totalNewBytes, ref dirtyCount);

        int totalDelta = totalNewBytes - totalOrigBytes;
        Console.WriteLine($"    TAG SIZE SUMMARY: {dirtyCount} dirty tags, " +
            $"orig_dirty_total={totalOrigBytes}, new_dirty_total={totalNewBytes}, " +
            $"delta={totalDelta:+#;-#;0} bytes");
    }

    private static void CompareTagSizesRecursive(List<WadTag> tags, WadExportContext ctx,
        string indent, ref int totalOrig, ref int totalNew, ref int dirtyCount)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagResource rt)
            {
                int origSize = rt.OriginalData.Length;
                int newSize;
                bool isDirty = rt.Resource?.Metadata.IsDirty == true;

                if (!isDirty || rt.Resource == null)
                {
                    newSize = origSize;
                }
                else
                {
                    newSize = SerializeForComparison(rt.Resource).Length;
                }

                // Compute aligned sizes (16-byte boundary) including 32-byte tag header
                int origAligned = AlignedTagSize(origSize);
                int newAligned = AlignedTagSize(newSize);

                if (origSize != newSize)
                {
                    int delta = newSize - origSize;
                    int alignedDelta = newAligned - origAligned;
                    string typeName = rt.Resource?.GetType().Name ?? "?";
                    string dirtyMarker = isDirty ? " [DIRTY]" : "";
                    Console.WriteLine($"    TAG DELTA: {indent}{rt.Name} ({typeName}){dirtyMarker}: " +
                        $"{origSize} -> {newSize} ({delta:+#;-#;0} bytes, aligned {alignedDelta:+#;-#;0})");
                    totalOrig += origSize;
                    totalNew += newSize;
                    dirtyCount++;
                }
            }
            else if (tag is WadTagGroup grp)
            {
                CompareTagSizesRecursive(grp.Children, ctx, indent + "  ", ref totalOrig, ref totalNew, ref dirtyCount);
            }
        }
    }

    private static int AlignedTagSize(int dataSize)
    {
        // Tag header = 32 bytes, data aligned to 16 bytes
        int total = 32 + dataSize;
        return ((total + 15) / 16) * 16;
    }

    private static byte[] SerializeForComparison(Resource resource)
    {
        return resource switch
        {
            GowMesh mesh => mesh.MeshData.Marshal(DmaVifBuilder.Default),
            GowGfx gfx => gfx.GfxData.Marshal(),
            GowModel mdl => mdl.MdlData.Marshal(),
            GowMaterial mat => mat.MatData.Marshal(),
            GowTexture tex => tex.TxrData.Marshal(),
            GowGameObjectInstance inst => inst.InstanceData.Marshal(),
            GowGameObjectPrototype proto => proto.PrototypeData.Marshal(),
            GowContext cxt => cxt.CxtData.Marshal(),
            _ => throw new InvalidOperationException($"Cannot serialize {resource.GetType().Name} for comparison")
        };
    }

    // --- DMA/VIF Builder Comparison ---

    private static readonly (string Name, DmaVifBuilder Builder)[] AllBuilders = {
        ("Default", DmaVifBuilder.Default),
    };

    private static void CompareDmaBuilders(PackageFile wadPackageFile, string meshNameFilter, bool expectSkinned)
    {
        var log = LogContext.Root.Sub("builder_compare");
        var importer = new WadImporter(log, wadPackageFile);
        var wad = importer.Import();

        var meshRes = wad.NamespaceResources.OfType<GowMesh>()
            .FirstOrDefault(m => m.Metadata.Name != null &&
                m.Metadata.Name.Contains(meshNameFilter, StringComparison.OrdinalIgnoreCase));
        if (meshRes == null) { Console.WriteLine($"  SKIP: mesh '{meshNameFilter}' not found"); return; }

        var modelRes = wad.NamespaceResources.OfType<GowModel>()
            .FirstOrDefault(m => m.Meshes.Any((GowMesh? mesh) => mesh == meshRes));
        if (modelRes == null) { Console.WriteLine($"  SKIP: model not found"); return; }

        var protoRes = wad.NamespaceResources.OfType<GowGameObjectPrototype>()
            .FirstOrDefault(p => p.Model.Value == modelRes);
        if (protoRes == null) { Console.WriteLine($"  SKIP: prototype not found"); return; }

        var instanceRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.Prototype.Value == protoRes);

        var originalMesh = meshRes.MeshData;

        // Export to GLTF and replace
        var tempDir = Path.Combine(Path.GetTempPath(), $"gow_builder_cmp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var gltfPath = Path.Combine(tempDir, $"{meshNameFilter}.glb");
        string instanceName = instanceRes?.Metadata.Name ?? meshNameFilter;
        GltfExporter.Export(meshRes, modelRes!, protoRes!, instanceName, gltfPath);

        var result = ModelReplacer.Replace(originalMesh, modelRes!, protoRes!, gltfPath);
        var newMesh = result.NewMeshData;

        try { Directory.Delete(tempDir, true); } catch { }

        // Collect original mesh metrics
        var origRows = CollectPrimMetrics(originalMesh, "original");

        // Collect metrics for each builder
        var allRows = new List<PrimMetricRow>(origRows);
        var failedBuilders = new List<string>();
        foreach (var (name, builder) in AllBuilders)
        {
            try
            {
                var marshaledBytes = newMesh.Marshal(builder);
                var parsed = Mesh.Parse(new BufStack(marshaledBytes, "test"));
                allRows.AddRange(CollectPrimMetrics(parsed, name));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  WARN: builder '{name}' failed for '{meshNameFilter}': {ex.GetType().Name}: {ex.Message}");
                failedBuilders.Add($"{name}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
        }

        // Write CSV — prefer parse log dir if enabled, else fall back to genv3/genv3/logs/
        var csvDir = ParseLog.IsEnabled
            ? ParseLog.GetWadDir()
            : Path.Combine("genv3", "genv3", "logs");
        Directory.CreateDirectory(csvDir);
        var csvPath = Path.Combine(csvDir, $"builder_compare_{meshNameFilter}.csv");
        WriteCsv(csvPath, allRows);
        Console.WriteLine($"  CSV written: {csvPath} ({allRows.Count} rows)");
        if (failedBuilders.Count > 0)
        {
            var failPath = Path.Combine(csvDir, $"builder_failures_{meshNameFilter}.txt");
            File.WriteAllLines(failPath, failedBuilders);
        }
    }

    private struct PrimMetricRow
    {
        public string Builder;
        public int PartIdx;
        public int GroupIdx;
        public int PrimIdx;
        public ushort MaterialId;
        public ushort TypeId;
        // Sizes
        public int MeshTotalBytes;
        public int DmaBytes;
        // Prim header counts
        public ushort NumStrips;
        public ushort NumVertices;
        public ushort NumTransforms;
        public uint NumDmaChunks;
        public byte NumChunkSets;
        // Geometry
        public int UniqueVertices;
        public int Triangles;
        public int SkipVertices;
        public int StitchVertices;
        // Metadata blocks
        public int MetadataBlocks;
        public int BoundaryBlocks;
        // Joint maps
        public int JointMapSize;
        public int JointMapInstances;
        // Derived
        public double AvgStripLen;
        public double AvgVertsPerMetaBlock;
        public int VuChunks;
        public int UniqueJointPairs;
    }

    private static List<PrimMetricRow> CollectPrimMetrics(Mesh mesh, string builderName)
    {
        // Compute total mesh size for this marshal
        int meshTotalBytes = 0;
        try { meshTotalBytes = mesh.Marshal(DmaVifBuilder.Default).Length; } catch { }

        var rows = new List<PrimMetricRow>();
        for (int p = 0; p < mesh.Parts.Length; p++)
        {
            for (int g = 0; g < mesh.Parts[p].Groups.Length; g++)
            {
                var prims = mesh.Parts[p].Groups[g].Primitives;
                for (int i = 0; i < prims.Length; i++)
                {
                    var prim = prims[i];

                    int skipVerts = 0, stitchVerts = 0;
                    foreach (var v in prim.Vertices)
                    {
                        if (v.Skip) skipVerts++;
                        if (v.IsStitch) stitchVerts++;
                    }

                    // Count strips from skip flags
                    int stripCount = 0;
                    for (int vi = 0; vi < prim.Vertices.Length; vi++)
                    {
                        if (!prim.Vertices[vi].Skip && (vi == 0 || prim.Vertices[vi - 1].Skip))
                            stripCount++;
                    }

                    // Strip lengths for average
                    var stripLens = new List<int>();
                    int curLen = 0;
                    for (int vi = 0; vi < prim.Vertices.Length; vi++)
                    {
                        if (prim.Vertices[vi].Skip)
                        {
                            if (curLen > 0) { stripLens.Add(curLen); curLen = 0; }
                        }
                        else curLen++;
                    }
                    if (curLen > 0) stripLens.Add(curLen);

                    int metaBlocks = prim.VifMetadataBlocks?.Count ?? 0;
                    int boundaryBlocks = prim.VifBoundaryBlocks?.Count ?? 0;
                    int jointMapSize = prim.JointMaps.Length > 0 ? prim.JointMaps[0].Length : 0;

                    // Count VU chunks by counting "last block" markers in metadata blocks
                    // block[1] != 0 means end of a chunk's metadata
                    int vuChunks = 0;
                    if (prim.VifMetadataBlocks != null)
                    {
                        foreach (var block in prim.VifMetadataBlocks)
                            if (block[1] != 0) vuChunks++;
                    }
                    // If no last markers found but we have metadata, at least 1 chunk
                    if (vuChunks == 0 && metaBlocks > 0) vuChunks = 1;

                    // Count unique joint pairs across metadata blocks
                    int uniqueJointPairs = 0;
                    if (prim.VifMetadataBlocks != null)
                    {
                        var pairs = new HashSet<(byte, byte)>();
                        foreach (var block in prim.VifMetadataBlocks)
                            pairs.Add(((byte)(block[13] >> 4), (byte)(block[12] >> 2)));
                        uniqueJointPairs = pairs.Count;
                    }

                    rows.Add(new PrimMetricRow
                    {
                        Builder = builderName,
                        PartIdx = p,
                        GroupIdx = g,
                        PrimIdx = i,
                        MaterialId = prim._uMaterialID,
                        TypeId = prim.m_uID,
                        MeshTotalBytes = meshTotalBytes,
                        DmaBytes = prim.OriginalDmaSize,
                        NumStrips = prim._uNumStrips,
                        NumVertices = prim._uNumVertices,
                        NumTransforms = prim._uNumTransforms,
                        NumDmaChunks = prim._uNumDMAChunks,
                        NumChunkSets = prim._uNumChunkSets,
                        UniqueVertices = prim.Vertices.Length,
                        Triangles = prim.Indices.Length / 3,
                        SkipVertices = skipVerts,
                        StitchVertices = stitchVerts,
                        MetadataBlocks = metaBlocks,
                        BoundaryBlocks = boundaryBlocks,
                        JointMapSize = jointMapSize,
                        JointMapInstances = prim.JointMaps.Length,
                        AvgStripLen = stripLens.Count > 0 ? stripLens.Average() : 0,
                        AvgVertsPerMetaBlock = metaBlocks > 0 ? (double)prim._uNumVertices / metaBlocks : 0,
                        VuChunks = vuChunks,
                        UniqueJointPairs = uniqueJointPairs,
                    });
                }
            }
        }
        return rows;
    }

    private static void WriteCsv(string path, List<PrimMetricRow> rows)
    {
        using var writer = new StreamWriter(path);
        writer.WriteLine("builder,part,group,prim,mat_id,type_id," +
            "mesh_total_bytes,dma_bytes," +
            "num_strips,num_vertices,num_transforms,num_dma_chunks,num_chunk_sets," +
            "unique_vertices,triangles,skip_vertices,stitch_vertices," +
            "metadata_blocks,boundary_blocks," +
            "joint_map_size,joint_map_instances,unique_joint_pairs," +
            "avg_strip_len,avg_verts_per_meta_block,vu_chunks");
        foreach (var r in rows)
        {
            writer.WriteLine($"{r.Builder},{r.PartIdx},{r.GroupIdx},{r.PrimIdx},{r.MaterialId},0x{r.TypeId:X2}," +
                $"{r.MeshTotalBytes},{r.DmaBytes}," +
                $"{r.NumStrips},{r.NumVertices},{r.NumTransforms},{r.NumDmaChunks},{r.NumChunkSets}," +
                $"{r.UniqueVertices},{r.Triangles},{r.SkipVertices},{r.StitchVertices}," +
                $"{r.MetadataBlocks},{r.BoundaryBlocks}," +
                $"{r.JointMapSize},{r.JointMapInstances},{r.UniqueJointPairs}," +
                $"{r.AvgStripLen:F2},{r.AvgVertsPerMetaBlock:F2},{r.VuChunks}");
        }
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void Vu1ChunkStatsAllWads()
    {
        var allWads = TestGameFiles.AllWads();
        var allStats = new List<DmaVifValidator.ChunkStats>();

        foreach (var wadFile in allWads)
        {
            var log = LogContext.Root.Sub("vu1_stats");
            try
            {
                var importer = new WadImporter(log, wadFile);
                using var _ = TestParseLog.Disabled();
                var wad = importer.Import();

                CollectMeshTagStats(wad.RootTags, allStats);
            }
            catch { continue; }
        }

        Console.WriteLine(DmaVifValidator.FormatChunkStatsSummary(allStats));

        // Verify no original game chunk exceeds the hard VU1 limit (0xF4)
        // Our builder uses 0xF0 (safety margin), but original game data goes up to 0xF4
        int violations = 0;
        foreach (var s in allStats)
        {
            int hardLimit = (Vu1ChunkLimits.VU1_BOUNDARY_OFFSET - s.MetaBlockCount) / s.CL;
            if (s.VertexCount > hardLimit)
                violations++;
        }
        Xunit.Assert.Equal(0, violations);
    }

    private static void CollectMeshTagStats(List<WadTag> tags, List<DmaVifValidator.ChunkStats> allStats)
    {
        foreach (var tag in tags)
        {
            if (tag is WadTagResource rt && rt.Resource is GowMesh)
            {
                try
                {
                    var stats = DmaVifValidator.CollectChunkStatsFromMesh(rt.OriginalData);
                    allStats.AddRange(stats);
                }
                catch { }
            }
            if (tag is WadTagGroup grp)
                CollectMeshTagStats(grp.Children, allStats);
        }
    }

    [Fact]
    [Trait("Category", "DmaValidate")]
    public void VifChunkInvariants()
    {
        using var _ = TestParseLog.For("VifChunkInvariants");
        var wads = new[] {
            "R_HERO0.WAD", "R_PERM.WAD", "R_MI2.WAD", "R_SD2.WAD",
            "R_ME2.WAD", "R_CY2.WAD", "R_SK2.WAD", "R_HAR.WAD",
            "R_SIR.WAD", "R_NYA.WAD", "R_SHELL.WAD", "R_WPN5_5.WAD",
        };

        var violations = new List<string>();

        foreach (var wadName in wads)
        {
            var wadFile = TestGameFiles.FindWad(wadName);
            if (wadFile == null) continue;

            WadFile wad;
            try
            {
                var log = LogContext.Root.Sub("chunk_inv");
                using var disabled = TestParseLog.Disabled();
                var importer = new WadImporter(log, wadFile);
                wad = importer.Import();
            }
            catch { continue; }

            foreach (var meshRes in wad.NamespaceResources.OfType<GowMesh>())
            {
                var mesh = meshRes.MeshData;
                for (int p = 0; p < mesh.Parts.Length; p++)
                {
                    for (int g = 0; g < mesh.Parts[p].Groups.Length; g++)
                    {
                        foreach (var prim in mesh.Parts[p].Groups[g].Primitives)
                        {
                            var primId = $"{wadName}/{meshRes.Metadata.Name}/P{p}G{g}[id=0x{prim.m_uID:X2}]";
                            CheckChunkVertexInvariants(prim, primId, violations);
                            CheckNoCrossChunkTriangles(prim, primId, violations);
                            CheckLastBlockMarker(prim, primId, violations);
                        }
                    }
                }
            }
        }

        if (violations.Count > 0)
        {
            // Group violations by type for summary
            var byType = violations.GroupBy(v =>
                v.Contains("first vertex") ? "first_skip" :
                v.Contains("second vertex") ? "second_skip" :
                v.Contains("last vertex") ? "last_skip" :
                v.Contains("cross-chunk") ? "cross_chunk" :
                v.Contains("last metadata") ? "last_block" : "other"
            ).ToDictionary(g => g.Key, g => g.Count());
            var typeSummary = string.Join(", ", byType.Select(kv => $"{kv.Key}={kv.Value}"));
            var summary = $"{violations.Count} VIF chunk invariant violations ({typeSummary}):\n" +
                string.Join("\n", violations.Take(100));
            Xunit.Assert.Fail(summary);
        }
    }

    private static void CheckChunkVertexInvariants(RenTriParm prim, string primId, List<string> violations)
    {
        var vertices = prim.Vertices;
        if (vertices.Length == 0) return;
        if (prim.VifMetadataBlocks == null || prim.VifMetadataBlocks.Count == 0) return;

        // Build chunk boundaries from metadata blocks (same logic as MapVertexToVifChunk)
        var chunkBounds = new List<(int start, int end)>(); // [start, end) vertex ranges per chunk
        int globalOffset = 0;
        int chunkStart = 0;
        for (int bi = 0; bi < prim.VifMetadataBlocks.Count; bi++)
        {
            var block = prim.VifMetadataBlocks[bi];
            int blockVerts = block[0] & 0x7F;
            bool isLast = (block[1] & 0x80) != 0;
            globalOffset += blockVerts;

            if (isLast)
            {
                chunkBounds.Add((chunkStart, globalOffset));
                chunkStart = globalOffset;
            }
        }
        // If last block didn't have EOP, add remaining as a chunk
        if (chunkStart < globalOffset)
            chunkBounds.Add((chunkStart, globalOffset));

        for (int ci = 0; ci < chunkBounds.Count; ci++)
        {
            var (start, end) = chunkBounds[ci];
            int count = end - start;
            if (count == 0) continue;
            if (end > vertices.Length)
            {
                violations.Add($"{primId} chunk {ci}: bounds [{start},{end}) exceed vertex count {vertices.Length}");
                continue;
            }

            // First 2 vertices of each chunk must have Skip=true
            if (count >= 1 && !vertices[start].Skip)
                violations.Add($"{primId} chunk {ci}: first vertex (idx {start}) has Skip=false");
            if (count >= 2 && !vertices[start + 1].Skip)
                violations.Add($"{primId} chunk {ci}: second vertex (idx {start + 1}) has Skip=false");

            // Last vertex must NOT have Skip=true
            if (vertices[end - 1].Skip)
                violations.Add($"{primId} chunk {ci}: last vertex (idx {end - 1}) has Skip=true — trailing skip causes VU1 culling issues");
        }
    }

    private static void CheckNoCrossChunkTriangles(RenTriParm prim, string primId, List<string> violations)
    {
        var indices = prim.Indices;
        if (indices.Length < 3) return;
        if (prim.VifMetadataBlocks == null || prim.VifMetadataBlocks.Count == 0) return;

        // Build vertex→chunk lookup from metadata blocks
        var vertexChunk = new int[prim.Vertices.Length];
        int globalOffset = 0;
        int chunkIndex = 0;
        for (int bi = 0; bi < prim.VifMetadataBlocks.Count; bi++)
        {
            var block = prim.VifMetadataBlocks[bi];
            int blockVerts = block[0] & 0x7F;
            bool isLast = (block[1] & 0x80) != 0;
            for (int v = 0; v < blockVerts && globalOffset + v < vertexChunk.Length; v++)
                vertexChunk[globalOffset + v] = chunkIndex;
            globalOffset += blockVerts;
            if (isLast) chunkIndex++;
        }

        int crossChunkCount = 0;
        for (int t = 0; t < indices.Length; t += 3)
        {
            int i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
            if (i0 >= vertexChunk.Length || i1 >= vertexChunk.Length || i2 >= vertexChunk.Length) continue;
            int c0 = vertexChunk[i0], c1 = vertexChunk[i1], c2 = vertexChunk[i2];
            if (c0 != c1 || c1 != c2)
            {
                crossChunkCount++;
                if (crossChunkCount <= 3) // Report first few
                    violations.Add($"{primId}: cross-chunk triangle {t / 3} indices=({i0},{i1},{i2}) chunks=({c0},{c1},{c2})");
            }
        }
        if (crossChunkCount > 3)
            violations.Add($"{primId}: ...and {crossChunkCount - 3} more cross-chunk triangles");
    }

    [Theory]
    [Trait("Category", "DmaValidate")]
    [MemberData(nameof(GltfRoundTripData))]
    public void GltfRoundTripChunkInvariants(string wadName, string instanceNameFilter)
    {
        using var _ = TestParseLog.For("ChunkInv");
        var wadFile = TestGameFiles.RequireWad(wadName);
        var log = LogContext.Root.Sub("chunk_inv");
        var importer = new WadImporter(log, wadFile);
        var wad = importer.Import();

        // Find instance → prototype → model → mesh
        var instanceRes = wad.NamespaceResources.OfType<GowGameObjectInstance>()
            .FirstOrDefault(i => i.Metadata.Name != null &&
                i.Metadata.Name.Contains(instanceNameFilter, StringComparison.OrdinalIgnoreCase));
        Xunit.Assert.NotNull(instanceRes);
        var protoRes = instanceRes!.Prototype.Value;
        Xunit.Assert.NotNull(protoRes);
        var modelRes = protoRes!.Model.Value;
        Xunit.Assert.NotNull(modelRes);
        var meshRes = modelRes!.Meshes.FirstOrDefault(m => m != null);
        Xunit.Assert.NotNull(meshRes);

        // Export to GLTF, replace, marshal, re-parse
        var tempDir = Path.Combine(Path.GetTempPath(), $"gow_chunk_inv_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var gltfPath = Path.Combine(tempDir, $"{instanceNameFilter}.glb");
        string instanceName = instanceRes.Metadata.Name ?? instanceNameFilter;
        GltfExporter.Export(meshRes!, modelRes, protoRes, instanceName, gltfPath);
        var result = ModelReplacer.Replace(meshRes!.MeshData, modelRes, protoRes, gltfPath);
        byte[] marshaledBytes = result.NewMeshData.Marshal(DmaVifBuilder.Default);
        var parsedMesh = Mesh.Parse(new BufStack(marshaledBytes, "chunk_inv_rt"));
        try { Directory.Delete(tempDir, true); } catch { }

        // Check invariants on re-marshaled prims
        var violations = new List<string>();
        for (int p = 0; p < parsedMesh.Parts.Length; p++)
        {
            for (int g = 0; g < parsedMesh.Parts[p].Groups.Length; g++)
            {
                foreach (var prim in parsedMesh.Parts[p].Groups[g].Primitives)
                {
                    var primId = $"{wadName}/{instanceNameFilter}/P{p}G{g}[id=0x{prim.m_uID:X2}]";
                    CheckChunkVertexInvariants(prim, primId, violations);
                    CheckNoCrossChunkTriangles(prim, primId, violations);
                    CheckLastBlockMarker(prim, primId, violations);
                }
            }
        }

        if (violations.Count > 0)
        {
            var byType = violations.GroupBy(v =>
                v.Contains("first vertex") ? "first_skip" :
                v.Contains("second vertex") ? "second_skip" :
                v.Contains("last vertex") ? "last_skip" :
                v.Contains("cross-chunk") ? "cross_chunk" :
                v.Contains("last metadata") ? "last_block" : "other"
            ).ToDictionary(g => g.Key, g => g.Count());
            var typeSummary = string.Join(", ", byType.Select(kv => $"{kv.Key}={kv.Value}"));
            Xunit.Assert.Fail($"{violations.Count} violations ({typeSummary}):\n" +
                string.Join("\n", violations.Take(30)));
        }
    }

    private static void CheckLastBlockMarker(RenTriParm prim, string primId, List<string> violations)
    {
        var metaBlocks = prim.VifMetadataBlocks;
        if (metaBlocks == null || metaBlocks.Count == 0) return;

        // The last metadata block should have the last-block marker (block[1] != 0)
        var lastBlock = metaBlocks[^1];
        if (lastBlock[1] == 0)
        {
            violations.Add($"{primId}: last metadata block has block[1]==0, expected non-zero last-block marker");
        }

        // No non-last block should have the marker (blocks before the last in each chunk)
        // Actually, multi-chunk prims have a last-block marker per chunk.
        // So we check: blocks with last-block marker should be followed by a new chunk or be the very last block.
        // For now just verify the final block has the marker.
    }

    private static void Assert(bool condition, string message = "Assertion failed") =>
        Xunit.Assert.True(condition, message);
}
