using System.Numerics;
using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class StrowRebakeTest(ITestOutputHelper output)
{
    [Fact]
    public void StrowRebake_MatchesOriginal_ATHN01A()
    {
        var packageFile = TestGameFiles.RequireWad("ATHN01A.WAD");
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int testedCount = 0;
        int mismatchCount = 0;
        var mismatches = new List<string>();

        foreach (var instance in wadFile.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            var proto = instance.Prototype.Value;
            if (proto?.Skeleton == null || proto.Model.Value == null) continue;
            var model = proto.Model.Value;
            var skeleton = proto.Skeleton;

            foreach (var mesh in model.Meshes)
            {
                if (mesh == null || !mesh.HasStaticStrow()) continue;

                foreach (var part in mesh.MeshData.Parts)
                {
                    // Only check parts that have static prims with STROW
                    bool hasStaticStrow = part.Groups
                        .SelectMany(g => g.Primitives)
                        .Any(p => p.m_uID == 0x1D && p.StrowBlocks != null && p.StrowBlocks.Count > 0);
                    if (!hasStaticStrow) continue;

                    // Get the original STROW from first static prim in this part
                    var firstStaticPrim = part.Groups
                        .SelectMany(g => g.Primitives)
                        .First(p => p.m_uID == 0x1D && p.StrowBlocks != null && p.StrowBlocks.Count > 0);
                    var origBytes = firstStaticPrim.StrowBlocks![0];
                    int origX = BitConverter.ToInt32(origBytes, 0);
                    int origY = BitConverter.ToInt32(origBytes, 4);
                    int origZ = BitConverter.ToInt32(origBytes, 8);

                    // Get joint world matrix
                    int jointId = part.JointId;
                    if (jointId >= skeleton.CurrentWorldMat.Length) continue;
                    var jointWorldMat = skeleton.CurrentWorldMat[jointId];
                    var combined = jointWorldMat * instance.Transform;

                    // Extract world translation
                    var worldTranslation = new Vector3(combined.M41, combined.M42, combined.M43);

                    // Extract scale from combined matrix (joint * instance)
                    float scaleX = new Vector3(combined.M11, combined.M12, combined.M13).Length();
                    float scaleY = new Vector3(combined.M21, combined.M22, combined.M23).Length();
                    float scaleZ = new Vector3(combined.M31, combined.M32, combined.M33).Length();

                    // Compute expected STROW
                    int expectedX = FixedPoint.WorldToStrow(worldTranslation.X, scaleX);
                    int expectedY = FixedPoint.WorldToStrow(worldTranslation.Y, scaleY);
                    int expectedZ = FixedPoint.WorldToStrow(worldTranslation.Z, scaleZ);

                    testedCount++;

                    // Allow ±1 tolerance for floating-point rounding in matrix math
                    if (Math.Abs(origX - expectedX) > 1 || Math.Abs(origY - expectedY) > 1 || Math.Abs(origZ - expectedZ) > 1)
                    {
                        mismatchCount++;
                        mismatches.Add(
                            $"  {instance.Metadata.Name}/{mesh.Metadata.Name} part[{part.JointId}]: " +
                            $"orig=({origX},{origY},{origZ}) expected=({expectedX},{expectedY},{expectedZ}) " +
                            $"diff=({origX - expectedX},{origY - expectedY},{origZ - expectedZ}) " +
                            $"worldTrans=({worldTranslation.X:F2},{worldTranslation.Y:F2},{worldTranslation.Z:F2}) " +
                            $"scale=({scaleX:F4},{scaleY:F4},{scaleZ:F4})");
                    }
                }
            }
        }

        output.WriteLine($"Tested {testedCount} static parts, {mismatchCount} mismatches");
        if (mismatches.Count > 0)
        {
            output.WriteLine("Mismatches:");
            foreach (var m in mismatches.Take(50))
                output.WriteLine(m);
            if (mismatches.Count > 50)
                output.WriteLine($"  ... and {mismatches.Count - 50} more");
        }

        Assert.Equal(0, mismatchCount);
    }

    [Fact]
    public void StrowRebake_ConsistentAfterPositionChange_ATHN01A()
    {
        var packageFile = TestGameFiles.RequireWad("ATHN01A.WAD");
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int testedCount = 0;
        int failCount = 0;
        var failures = new List<string>();

        foreach (var instance in wadFile.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            var proto = instance.Prototype.Value;
            if (proto?.Skeleton == null || proto.Model.Value == null) continue;
            var model = proto.Model.Value;
            var skeleton = proto.Skeleton;

            foreach (var mesh in model.Meshes)
            {
                if (mesh == null || !mesh.HasStaticStrow()) continue;

                foreach (var part in mesh.MeshData.Parts)
                {
                    bool hasStaticStrow = part.Groups
                        .SelectMany(g => g.Primitives)
                        .Any(p => p.m_uID == 0x1D && p.StrowBlocks != null && p.StrowBlocks.Count > 0);
                    if (!hasStaticStrow) continue;

                    int jointId = part.JointId;
                    if (jointId >= skeleton.Bones.Count) continue;
                    var bone = skeleton.Bones[jointId];

                    // Build the combined matrix (current state)
                    var jointWorldMat = skeleton.CurrentWorldMat[jointId];
                    var instTransform = instance.Transform;

                    // Simulate moving instance by +100 on each axis
                    // Modify the instance transform translation (row 4)
                    var newInstTransform = instTransform;
                    newInstTransform.M41 += 100;
                    newInstTransform.M42 += 100;
                    newInstTransform.M43 += 100;

                    var combined = jointWorldMat * newInstTransform;

                    // Parent world matrix for this bone
                    var parentWorldMat = (bone.ParentIndex >= 0 && bone.ParentIndex < skeleton.CurrentWorldMat.Length)
                        ? skeleton.CurrentWorldMat[bone.ParentIndex]
                        : Matrix4x4.Identity;

                    // Compute consistent STROW + adjusted bone position
                    var (newStrow, bonePositionNew) = FixedPoint.ComputeStrowConsistent(
                        combined, newInstTransform, parentWorldMat, bone.LocalPosition);

                    // Verify: static path world == dynamic path world for vertex (0,0,0)
                    // Static:  world_axis = strow_axis / 16 * columnScale_axis
                    // Dynamic: world = (0,0,0,1) * combinedNew where combinedNew uses adjusted bone
                    //
                    // The adjusted bone changes jointWorldMat, which changes combined.
                    // Rebuild the adjusted combined matrix:
                    var adjustedBindPose = Matrix4x4.CreateScale(bone.LocalScale) *
                                          Matrix4x4.CreateFromQuaternion(bone.LocalRotation) *
                                          Matrix4x4.CreateTranslation(bonePositionNew);
                    // For root bone (parentIndex < 0), jointWorldMat = BindPose
                    // For child bones, jointWorldMat = BindPose * parentWorldMat
                    // Reconstruct: replace BindPose[jointId] and recompute
                    Matrix4x4 adjustedJointWorldMat;
                    if (bone.ParentIndex >= 0 && bone.ParentIndex < skeleton.Bones.Count)
                        adjustedJointWorldMat = adjustedBindPose * skeleton.CurrentWorldMat[bone.ParentIndex];
                    else
                        adjustedJointWorldMat = adjustedBindPose;

                    var adjustedCombined = adjustedJointWorldMat * newInstTransform;

                    // Dynamic path: translation of adjusted combined matrix (vertex=0)
                    var dynamicWorld = new Vector3(adjustedCombined.M41, adjustedCombined.M42, adjustedCombined.M43);

                    // Static path: strow * columnScale
                    float csX = new Vector3(combined.M11, combined.M12, combined.M13).Length();
                    float csY = new Vector3(combined.M21, combined.M22, combined.M23).Length();
                    float csZ = new Vector3(combined.M31, combined.M32, combined.M33).Length();
                    var staticWorld = new Vector3(
                        FixedPoint.StrowToWorld(newStrow.X, csX),
                        FixedPoint.StrowToWorld(newStrow.Y, csY),
                        FixedPoint.StrowToWorld(newStrow.Z, csZ));

                    testedCount++;

                    // Tolerance: STROW quantization to 1/16 → max error per axis
                    float tolX = 0.5f / FixedPoint.GS_FIXED_POINT_8 * MathF.Abs(csX) + 1e-2f;
                    float tolY = 0.5f / FixedPoint.GS_FIXED_POINT_8 * MathF.Abs(csY) + 1e-2f;
                    float tolZ = 0.5f / FixedPoint.GS_FIXED_POINT_8 * MathF.Abs(csZ) + 1e-2f;

                    if (MathF.Abs(staticWorld.X - dynamicWorld.X) > tolX ||
                        MathF.Abs(staticWorld.Y - dynamicWorld.Y) > tolY ||
                        MathF.Abs(staticWorld.Z - dynamicWorld.Z) > tolZ)
                    {
                        failCount++;
                        failures.Add(
                            $"  {instance.Metadata.Name}/{mesh.Metadata.Name} part[{jointId}]: " +
                            $"static=({staticWorld.X:F4},{staticWorld.Y:F4},{staticWorld.Z:F4}) " +
                            $"dynamic=({dynamicWorld.X:F4},{dynamicWorld.Y:F4},{dynamicWorld.Z:F4}) " +
                            $"diff=({staticWorld.X - dynamicWorld.X:F6},{staticWorld.Y - dynamicWorld.Y:F6},{staticWorld.Z - dynamicWorld.Z:F6})");
                    }
                }
            }
        }

        output.WriteLine($"Tested {testedCount} static parts after +100 position change, {failCount} inconsistencies");
        if (failures.Count > 0)
        {
            output.WriteLine("Failures:");
            foreach (var f in failures.Take(50))
                output.WriteLine(f);
        }

        Assert.True(testedCount > 0, "Should have tested at least one static part");
        Assert.Equal(0, failCount);
    }

    [Fact]
    public void StrowRebake_BBoxIdentityPreserved_ATHN01A()
    {
        var packageFile = TestGameFiles.RequireWad("ATHN01A.WAD");
        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, packageFile);
        var wadFile = importer.Import();

        int testedBbox = 0;
        int testedBoundary = 0;
        int bboxFails = 0;
        int boundaryFails = 0;
        var failures = new List<string>();
        var processedMeshes = new HashSet<GowMesh>();

        foreach (var instance in wadFile.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            var proto = instance.Prototype.Value;
            if (proto?.Skeleton == null || proto.Model.Value == null) continue;
            var model = proto.Model.Value;
            var skeleton = proto.Skeleton;

            foreach (var mesh in model.Meshes)
            {
                if (mesh == null || !mesh.HasStaticStrow()) continue;
                if (!processedMeshes.Add(mesh)) continue; // Skip if already processed
                var currentStrow = mesh.GetCurrentStrow();
                if (!currentStrow.HasValue) continue;

                // Save original bboxes and boundaries
                var origData = new List<(string key, BoundingBox? bbox,
                    List<(float cx, float cy, float cz, float r)>? bounds)>();

                foreach (var part in mesh.MeshData.Parts)
                {
                    foreach (var group in part.Groups)
                    {
                        for (int pi = 0; pi < group.Primitives.Length; pi++)
                        {
                            var prim = group.Primitives[pi];
                            if (prim.m_uID != 0x1D) continue;

                            string key = $"{instance.Metadata.Name}/{mesh.Metadata.Name}/j{part.JointId}/p{pi}";
                            BoundingBox? bbox = (group.HasBbox && pi < group.BoundingBoxes.Length)
                                ? group.BoundingBoxes[pi] : null;
                            var bounds = prim.VifBoundaryBlocks?.Select(b => (
                                BitConverter.ToSingle(b, 0), BitConverter.ToSingle(b, 4),
                                BitConverter.ToSingle(b, 8), BitConverter.ToSingle(b, 12)
                            )).ToList();
                            origData.Add((key, bbox, bounds));
                        }
                    }
                }

                // Get combined matrix
                var firstStaticPart = mesh.MeshData.Parts
                    .FirstOrDefault(p => p.Groups.Any(g => g.Primitives.Any(pr => pr.m_uID == 0x1D)));
                if (firstStaticPart == null) continue;
                int jointId = firstStaticPart.JointId;
                if (jointId >= skeleton.CurrentWorldMat.Length) continue;
                var combined = skeleton.CurrentWorldMat[jointId] * instance.Transform;

                // Re-apply same STROW (delta=0) — everything should be unchanged
                mesh.UpdateStrow(currentStrow.Value, combined);

                // Compare
                int idx = 0;
                foreach (var part in mesh.MeshData.Parts)
                {
                    foreach (var group in part.Groups)
                    {
                        for (int pi = 0; pi < group.Primitives.Length; pi++)
                        {
                            var prim = group.Primitives[pi];
                            if (prim.m_uID != 0x1D) continue;
                            var (key, origBbox, origBounds) = origData[idx++];

                            if (origBbox.HasValue && group.HasBbox && pi < group.BoundingBoxes.Length)
                            {
                                var newBbox = group.BoundingBoxes[pi];
                                testedBbox++;
                                if (origBbox.Value.Pos != newBbox.Pos || origBbox.Value.Size != newBbox.Size)
                                {
                                    bboxFails++;
                                    failures.Add($"  BBox {key}: orig=({origBbox.Value.Pos.X:F2},{origBbox.Value.Pos.Y:F2},{origBbox.Value.Pos.Z:F2} r={origBbox.Value.Size:F2}) " +
                                        $"new=({newBbox.Pos.X:F2},{newBbox.Pos.Y:F2},{newBbox.Pos.Z:F2} r={newBbox.Size:F2})");
                                }
                            }

                            if (origBounds != null && prim.VifBoundaryBlocks != null)
                            {
                                for (int bi = 0; bi < Math.Min(origBounds.Count, prim.VifBoundaryBlocks.Count); bi++)
                                {
                                    var orig = origBounds[bi];
                                    var block = prim.VifBoundaryBlocks[bi];
                                    float ncx = BitConverter.ToSingle(block, 0);
                                    float ncy = BitConverter.ToSingle(block, 4);
                                    float ncz = BitConverter.ToSingle(block, 8);
                                    float nr = BitConverter.ToSingle(block, 12);
                                    testedBoundary++;
                                    if (orig.cx != ncx || orig.cy != ncy || orig.cz != ncz || orig.r != nr)
                                    {
                                        boundaryFails++;
                                        failures.Add($"  Boundary {key}[{bi}]: orig=({orig.cx:F2},{orig.cy:F2},{orig.cz:F2} r={orig.r:F2}) " +
                                            $"new=({ncx:F2},{ncy:F2},{ncz:F2} r={nr:F2})");
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        output.WriteLine($"Tested {testedBbox} bboxes ({bboxFails} fails), {testedBoundary} boundaries ({boundaryFails} fails)");
        if (failures.Count > 0)
        {
            output.WriteLine("Failures:");
            foreach (var f in failures.Take(20))
                output.WriteLine(f);
            if (failures.Count > 20)
                output.WriteLine($"  ... and {failures.Count - 20} more");
        }

        Assert.True(testedBbox > 0, "Should have tested at least one bbox");
        Assert.Equal(0, bboxFails);
        Assert.Equal(0, boundaryFails);
    }

    [Fact]
    public void StrowRebake_StmodBracketsOnlyPositions()
    {
        // Build a small mesh with STROW and verify STMOD(1) appears AFTER UV UNPACK
        // and STMOD(0) appears BEFORE Color UNPACK in the VIF stream.
        var positions = new[] {
            new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0),
            new Vector3(1, 1, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1),
        };
        var normals = new[] {
            Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
            Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
        };
        var uvs = new[] {
            new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1),
            new Vector2(1, 1), new Vector2(0, 0), new Vector2(1, 0),
        };
        var indices = new[] { 0, 1, 2, 2, 1, 3, 2, 3, 4, 4, 3, 5 };
        var strow = new StrowData { X = 196608, Y = 0, Z = 217088, W = 0 };

        var result = DmaVifBuilder.Default.Build(positions, normals, uvs, indices, strow: strow);

        // Scan DMA data for VIF command byte patterns at 4-byte alignment.
        // Record byte offsets of: STMOD(1), STMOD(0), UV UNPACK (0x65), Position UNPACK (0x6C), Color UNPACK (0x6E)
        var data = result.DmaData;
        int stmod1Off = -1, stmod0Off = -1;
        int uvOff = -1, posOff = -1, colorOff = -1;

        for (int off = 0; off + 4 <= data.Length; off += 4)
        {
            uint cmd = BitConverter.ToUInt32(data, off);
            if (cmd == (VifEncoder.VIF_STMOD | 1) && stmod1Off < 0)
                stmod1Off = off;
            else if (cmd == VifEncoder.VIF_STMOD && stmod1Off >= 0 && stmod0Off < 0)
                stmod0Off = off; // Only match STMOD(0) after we've seen STMOD(1)
            else if ((cmd >> 24) == 0x65 && uvOff < 0) // V2_16 UNPACK = UV
                uvOff = off;
            else if ((cmd >> 24) == 0x6D && posOff < 0) // V4_16 UNPACK = Position
                posOff = off;
            else if ((cmd >> 24) == 0x6E && colorOff < 0) // V4_8 UNPACK = Color
                colorOff = off;
        }

        Assert.True(stmod1Off >= 0, "STMOD(1) should be present");
        Assert.True(stmod0Off >= 0, "STMOD(0) should be present");
        Assert.True(uvOff >= 0, "UV UNPACK should be present");
        Assert.True(posOff >= 0, "Position UNPACK should be present");
        Assert.True(colorOff >= 0, "Color UNPACK should be present");

        // STMOD(1) must be AFTER UV UNPACK and BEFORE Position UNPACK
        Assert.True(stmod1Off > uvOff,
            $"STMOD(1) at 0x{stmod1Off:X} should be after UV UNPACK at 0x{uvOff:X}");
        Assert.True(stmod1Off < posOff,
            $"STMOD(1) at 0x{stmod1Off:X} should be before Position UNPACK at 0x{posOff:X}");

        // STMOD(0) must be AFTER Position UNPACK and BEFORE Color UNPACK
        Assert.True(stmod0Off > posOff,
            $"STMOD(0) at 0x{stmod0Off:X} should be after Position UNPACK at 0x{posOff:X}");
        Assert.True(stmod0Off < colorOff,
            $"STMOD(0) at 0x{stmod0Off:X} should be before Color UNPACK at 0x{colorOff:X}");

        output.WriteLine($"VIF order: UV@0x{uvOff:X} → STMOD(1)@0x{stmod1Off:X} → Pos@0x{posOff:X} → STMOD(0)@0x{stmod0Off:X} → Color@0x{colorOff:X}");
    }

    [Fact]
    public void StrowRebake_BoundaryIncludesStrowOffset()
    {
        // Build a mesh with STROW and verify the boundary sphere center includes STROW/16 offset
        var positions = new[] {
            new Vector3(-1, -1, -1), new Vector3(1, -1, -1), new Vector3(0, 1, -1),
            new Vector3(0, 0, 1),
        };
        var normals = new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uvs = new[] {
            new Vector2(0, 0), new Vector2(1, 0), new Vector2(0.5f, 1), new Vector2(0.5f, 0.5f),
        };
        var indices = new[] { 0, 1, 2, 0, 2, 3 };

        int strowX = 196608; // 196608/16 = 12288
        int strowZ = 217088; // 217088/16 = 13568
        var strow = new StrowData { X = strowX, Y = 0, Z = strowZ, W = 0 };
        float offsetX = strowX / FixedPoint.GS_FIXED_POINT_8;
        float offsetZ = strowZ / FixedPoint.GS_FIXED_POINT_8;

        var result = DmaVifBuilder.Default.Build(positions, normals, uvs, indices, strow: strow);

        // Scan DMA data for boundary UNPACK: V4_32 (opcode 0x6C), count=1.
        // Both metadata and boundary use V4_32. Boundary has count=1 and its ADDR
        // field (bits 9:0) ends with VU1_BOUNDARY_OFFSET (0xF4) low byte.
        var data = result.DmaData;
        float cx = 0, cy = 0, cz = 0, radius = 0;
        bool found = false;

        for (int off = 0; off + 20 <= data.Length; off += 4)
        {
            uint cmd = BitConverter.ToUInt32(data, off);
            if ((cmd >> 24) == 0x6C && ((cmd >> 16) & 0xFF) == 1) // V4_32, 1 element
            {
                float v0 = BitConverter.ToSingle(data, off + 4);
                float v1 = BitConverter.ToSingle(data, off + 8);
                float v2 = BitConverter.ToSingle(data, off + 12);
                float v3 = BitConverter.ToSingle(data, off + 16);
                // Boundary: (cx, cy, cz, radius) — radius is positive, center has STROW offset
                if (v3 > 0 && MathF.Abs(v0) > 100)
                {
                    cx = v0; cy = v1; cz = v2; radius = v3;
                    found = true;
                    break;
                }
            }
        }

        Assert.True(found, "Boundary UNPACK (V4_32 count=1) should be present in DMA data");

        output.WriteLine($"Boundary: center=({cx:F2}, {cy:F2}, {cz:F2}) radius={radius:F2}");
        output.WriteLine($"Expected STROW offset: X={offsetX}, Z={offsetZ}");

        Assert.True(cx > offsetX - 2, $"Boundary center X={cx:F2} should include STROW offset {offsetX}");
        Assert.True(cz > offsetZ - 2, $"Boundary center Z={cz:F2} should include STROW offset {offsetZ}");
    }
}
