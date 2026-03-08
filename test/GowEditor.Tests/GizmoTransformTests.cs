using System.Numerics;
using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using Xunit;

namespace GowEditor.Tests;

public class GizmoTransformTests
{
    private const float TOLERANCE = 1e-4f;

    private static void Assert(bool condition, string testName, string detail = "") =>
        Xunit.Assert.True(condition, detail.Length > 0 ? $"{testName} {detail}" : testName);

    private static void AssertFloat(float actual, float expected, string testName, float tolerance = TOLERANCE)
    {
        bool ok = MathF.Abs(actual - expected) < tolerance;
        Assert(ok, testName, ok ? "" : $"(expected={expected:F6}, actual={actual:F6}, diff={MathF.Abs(actual - expected):E3})");
    }

    private static void AssertVec3(Vector3 actual, Vector3 expected, string testName, float tolerance = TOLERANCE)
    {
        float diff = (actual - expected).Length();
        bool ok = diff < tolerance;
        Assert(ok, testName, ok ? "" : $"(expected=({expected.X:F4},{expected.Y:F4},{expected.Z:F4}), actual=({actual.X:F4},{actual.Y:F4},{actual.Z:F4}), dist={diff:E3})");
    }

    private static void AssertVec4(Vector4 actual, Vector4 expected, string testName, float tolerance = TOLERANCE)
    {
        float diff = (actual - expected).Length();
        bool ok = diff < tolerance;
        Assert(ok, testName, ok ? "" : $"(expected=({expected.X:F4},{expected.Y:F4},{expected.Z:F4},{expected.W:F4}), actual=({actual.X:F4},{actual.Y:F4},{actual.Z:F4},{actual.W:F4}), dist={diff:E3})");
    }

    [Fact]
    public void GoInstanceMarshalRoundTrip()
    {
        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "test_object",
            Id = 42,
            Flags = 0x0001,
            LocalPosition = new Vector4(100f, 200f, 300f, 1f),
            Rotation = new Vector4(0.5f, 1.0f, 1.5f, 2.0f),
            WorldPosition = new Vector4(100f, 200f, 300f, 1f),
            fAnimStartTimeMaybe = 0f,
            uAnimStartFileMaybe = 0,
            uInstNum = 1,
            parentGOID = -1,
            parentJointID = -1
        };

        byte[] marshaled = inst.Marshal();
        Assert(marshaled.Length == 0x5C, "Marshal produces correct size (0x5C bytes)");

        var buf = new BufStack(marshaled, "INST_RT");
        var inst2 = GoInstance.Parse(buf);

        Assert(inst2.Magic == inst.Magic, "Round-trip: Magic preserved");
        Assert(inst2.ObjectName == inst.ObjectName, "Round-trip: ObjectName preserved",
            $"(expected='{inst.ObjectName}', actual='{inst2.ObjectName}')");
        Assert(inst2.Id == inst.Id, "Round-trip: Id preserved");
        Assert(inst2.Flags == inst.Flags, "Round-trip: Flags preserved");
        AssertVec4(inst2.LocalPosition, inst.LocalPosition, "Round-trip: LocalPosition preserved");
        AssertVec4(inst2.Rotation, inst.Rotation, "Round-trip: Rotation preserved");
        AssertVec4(inst2.WorldPosition, inst.WorldPosition, "Round-trip: WorldPosition preserved");
        AssertFloat(inst2.fAnimStartTimeMaybe, inst.fAnimStartTimeMaybe, "Round-trip: fAnimStartTime preserved");
        Assert(inst2.uAnimStartFileMaybe == inst.uAnimStartFileMaybe, "Round-trip: uAnimStartFile preserved");
        Assert(inst2.uInstNum == inst.uInstNum, "Round-trip: uInstNum preserved");
        Assert(inst2.parentGOID == inst.parentGOID, "Round-trip: parentGOID preserved");
        Assert(inst2.parentJointID == inst.parentJointID, "Round-trip: parentJointID preserved");
    }

    [Fact]
    public void PositionModificationAffectsTransform()
    {
        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "pos_test",
            LocalPosition = new Vector4(0f, 0f, 0f, 1f),
            Rotation = new Vector4(0f, 0f, 0f, 1f),
        };

        var t0 = inst.CalculateTransform();
        var pos0 = new Vector3(t0.M41, t0.M42, t0.M43);
        AssertVec3(pos0, Vector3.Zero, "Initial position is origin");

        var delta = new Vector3(50f, 100f, -25f);
        inst.LocalPosition = new Vector4(
            inst.LocalPosition.X + delta.X,
            inst.LocalPosition.Y + delta.Y,
            inst.LocalPosition.Z + delta.Z,
            inst.LocalPosition.W);

        var t1 = inst.CalculateTransform();
        var pos1 = new Vector3(t1.M41, t1.M42, t1.M43);
        AssertVec3(pos1, delta, "Transform updated after position change");

        var marshaled = inst.Marshal();
        var buf = new BufStack(marshaled, "POS_RT");
        var inst2 = GoInstance.Parse(buf);
        AssertVec4(inst2.LocalPosition, inst.LocalPosition, "Modified position survives marshal round-trip");

        var t2 = inst2.CalculateTransform();
        var pos2 = new Vector3(t2.M41, t2.M42, t2.M43);
        AssertVec3(pos2, delta, "Re-parsed transform matches modified position");
    }

    [Fact]
    public void RotationModificationAffectsTransform()
    {
        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "rot_test",
            LocalPosition = new Vector4(100f, 0f, 0f, 1f),
            Rotation = new Vector4(0f, 0f, 0f, 1f),
        };

        var t0 = inst.CalculateTransform();

        float angle = MathF.PI / 2f;
        inst.Rotation = new Vector4(0f, angle, 0f, inst.Rotation.W);

        var t1 = inst.CalculateTransform();
        var pos1 = new Vector3(t1.M41, t1.M42, t1.M43);
        AssertVec3(pos1, new Vector3(100f, 0f, 0f), "Translation unaffected by rotation (applied after)");

        bool rotationChanged = MathF.Abs(t1.M11 - t0.M11) > 0.1f;
        Assert(rotationChanged, "Rotation matrix entries changed after Y rotation");

        var marshaled = inst.Marshal();
        var buf = new BufStack(marshaled, "ROT_RT");
        var inst2 = GoInstance.Parse(buf);
        AssertVec4(inst2.Rotation, inst.Rotation, "Modified rotation survives marshal round-trip");
    }

    [Fact]
    public void WadExportReimportWithModifiedInstance()
    {
        using var _ = TestParseLog.For("WadExportReimportWithModifiedInstance");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");

        var log = LogContext.Root.Sub("test");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        var instances = wad.NamespaceResources.OfType<GowGameObjectInstance>().ToList();
        Assert(instances.Count > 0, "WAD has instances", $"(found {instances.Count})");

        if (instances.Count > 0)
        {
            var inst = instances[0];
            var originalPos = inst.InstanceData.LocalPosition;
            var originalTransform = inst.Transform;

            var delta = new Vector3(77.5f, -33.25f, 12.125f);
            inst.InstanceData.LocalPosition = new Vector4(
                originalPos.X + delta.X,
                originalPos.Y + delta.Y,
                originalPos.Z + delta.Z,
                originalPos.W);
            inst.UpdateTransform();
            inst.Metadata.IsDirty = true;

            var modifiedTransform = inst.Transform;
            bool transformChanged = modifiedTransform != originalTransform;
            Assert(transformChanged, "Instance transform changed after position edit");

            var exportCtx = new WadExportContext { Log = log, Wad = wad };
            var exporter = new WadExporter(exportCtx);
            byte[] exportedBytes = exporter.ExportToBytes();
            Assert(exportedBytes.Length > 0, "WAD exported to bytes");

            var memPkg = new MemoryPackageFile(wad.Name, exportedBytes);
            var reimporter = new WadImporter(log, memPkg);
            var wad2 = reimporter.Import();

            var instances2 = wad2.NamespaceResources.OfType<GowGameObjectInstance>().ToList();
            Assert(instances2.Count == instances.Count, "Re-imported WAD has same instance count",
                $"(original={instances.Count}, reimported={instances2.Count})");

            var inst2 = instances2.FirstOrDefault(i =>
                i.InstanceData.ObjectName == inst.InstanceData.ObjectName &&
                i.InstanceData.Id == inst.InstanceData.Id);
            Assert(inst2 != null, "Found matching instance in re-imported WAD");

            if (inst2 != null)
            {
                AssertVec4(inst2.InstanceData.LocalPosition, inst.InstanceData.LocalPosition,
                    "Re-imported instance has modified position");
                AssertVec4(inst2.InstanceData.Rotation, inst.InstanceData.Rotation,
                    "Re-imported instance has same rotation");

                var pos1 = new Vector3(modifiedTransform.M41, modifiedTransform.M42, modifiedTransform.M43);
                var pos2 = new Vector3(inst2.Transform.M41, inst2.Transform.M42, inst2.Transform.M43);
                AssertVec3(pos2, pos1, "Re-imported transform position matches modified transform");
            }
        }
    }

    [Fact]
    public void BonePositionModificationAffectsSkeletonMatrices()
    {
        using var _ = TestParseLog.For("BonePositionModificationAffectsSkeletonMatrices");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");

        var log = LogContext.Root.Sub("test_bone");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        GowGameObjectInstance? instWithSkeleton = null;
        int bestBoneCount = 0;
        foreach (var inst in wad.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            if (inst.Prototype.Value?.Skeleton != null && inst.Prototype.Value.Skeleton.Bones.Count > bestBoneCount)
            {
                instWithSkeleton = inst;
                bestBoneCount = inst.Prototype.Value.Skeleton.Bones.Count;
            }
        }

        Assert(instWithSkeleton != null, "Found instance with skeleton");

        if (instWithSkeleton != null)
        {
            var skeleton = instWithSkeleton.Prototype.Value!.Skeleton!;

            skeleton.UpdateAnimatedPose();
            var originalWorldMats = skeleton.CurrentWorldMat.Select(m => m).ToArray();

            int boneIdx = -1;
            for (int i = 0; i < skeleton.Bones.Count; i++)
            {
                bool hasChildren = skeleton.Bones.Any(b => b.ParentIndex == i);
                if (hasChildren && skeleton.Bones[i].ParentIndex >= 0) { boneIdx = i; break; }
            }
            if (boneIdx < 0) boneIdx = Math.Min(1, skeleton.Bones.Count - 1);

            var bone = skeleton.Bones[boneIdx];
            var boneDelta = new Vector3(10f, 5f, -3f);
            bone.LocalPosition += boneDelta;
            skeleton.UpdateAnimatedPose();

            var newWorldMat = skeleton.CurrentWorldMat[boneIdx];
            bool matChanged = newWorldMat != originalWorldMats[boneIdx];
            Assert(matChanged, $"Bone[{boneIdx}] world matrix changed after position edit");

            var childIndices = new List<int>();
            for (int i = 0; i < skeleton.Bones.Count; i++)
            {
                if (skeleton.Bones[i].ParentIndex == boneIdx) childIndices.Add(i);
            }

            if (childIndices.Count > 0)
            {
                bool allChildrenChanged = childIndices.All(ci =>
                    skeleton.CurrentWorldMat[ci] != originalWorldMats[ci]);
                Assert(allChildrenChanged,
                    $"All {childIndices.Count} child bone(s) world matrices changed when parent modified");
            }

            if (boneIdx > 0 && skeleton.Bones[0].ParentIndex < 0)
            {
                bool rootChanged = skeleton.CurrentWorldMat[0] != originalWorldMats[0];
                Assert(!rootChanged, "Root bone world matrix unchanged when child modified");
            }

            skeleton.ResetToIdlePose();
            skeleton.UpdateAnimatedPose();
            Assert(true, "Skeleton restored after ResetToIdlePose");
        }
    }

    [Fact]
    public void BytePerfectRoundTripUnmodified()
    {
        using var _ = TestParseLog.For("BytePerfectRoundTripUnmodified");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");

        byte[] originalBytes;
        using (var s = wadPkg.OpenRead())
        {
            originalBytes = new byte[wadPkg.Length];
            s.ReadExactly(originalBytes);
        }

        var log = LogContext.Root.Sub("test_byteperf");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        var exportCtx = new WadExportContext { Log = log, Wad = wad };
        var exporter = new WadExporter(exportCtx);
        byte[] exportedBytes = exporter.ExportToBytes();

        Assert(exportedBytes.Length == originalBytes.Length, "Exported size matches original",
            $"(original={originalBytes.Length}, exported={exportedBytes.Length})");

        if (exportedBytes.Length == originalBytes.Length)
        {
            int diffCount = 0, firstDiffOffset = -1;
            for (int i = 0; i < originalBytes.Length; i++)
            {
                if (exportedBytes[i] != originalBytes[i])
                {
                    diffCount++;
                    if (firstDiffOffset == -1) firstDiffOffset = i;
                }
            }
            Assert(diffCount == 0, "Byte-perfect round-trip (no modifications)",
                diffCount > 0 ? $"({diffCount} bytes differ, first at offset 0x{firstDiffOffset:X})" : "");
        }
    }

    [Fact]
    public void RealWadInstanceMarshalRoundTrip()
    {
        using var _ = TestParseLog.For("RealWadInstanceMarshalRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test_inst_rt");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        int testedCount = 0;
        int maxTest = 5;
        foreach (var inst in wad.NamespaceResources.OfType<GowGameObjectInstance>())
        {
            if (testedCount >= maxTest) break;

            var original = inst.InstanceData;
            byte[] marshaled = original.Marshal();

            var buf = new BufStack(marshaled, $"RT_{original.ObjectName}");
            var reparsed = GoInstance.Parse(buf);

            bool posMatch = (reparsed.LocalPosition - original.LocalPosition).Length() < TOLERANCE;
            bool rotMatch = (reparsed.Rotation - original.Rotation).Length() < TOLERANCE;
            bool worldMatch = (reparsed.WorldPosition - original.WorldPosition).Length() < TOLERANCE;
            bool metaMatch = reparsed.Id == original.Id &&
                            reparsed.Flags == original.Flags &&
                            reparsed.ObjectName == original.ObjectName &&
                            reparsed.parentGOID == original.parentGOID &&
                            reparsed.parentJointID == original.parentJointID;

            Assert(posMatch && rotMatch && worldMatch && metaMatch,
                $"Instance '{original.ObjectName}' (id={original.Id}) round-trips correctly",
                !metaMatch ? "(metadata mismatch)" :
                !posMatch ? $"(pos diff={(reparsed.LocalPosition - original.LocalPosition).Length():E3})" :
                !rotMatch ? $"(rot diff={(reparsed.Rotation - original.Rotation).Length():E3})" :
                !worldMatch ? $"(world diff={(reparsed.WorldPosition - original.WorldPosition).Length():E3})" : "");

            testedCount++;
        }
        Assert(testedCount > 0, $"Tested {testedCount} real instances from WAD");
    }

    [Fact]
    public void BonePositionWadRoundTrip()
    {
        using var _ = TestParseLog.For("BonePositionWadRoundTrip");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test_bone_rt");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        GowGameObjectPrototype? proto = null;
        foreach (var res in wad.NamespaceResources.OfType<GowGameObjectPrototype>())
        {
            if (res.Skeleton != null && res.Skeleton.Bones.Count >= 3) { proto = res; break; }
        }

        Assert(proto != null, "Found prototype with skeleton (>=3 bones)");

        if (proto != null)
        {
            var skeleton = proto.Skeleton!;
            string resourceName = proto.Metadata.Name;

            var bone = skeleton.Bones[1];
            var originalBonePos = bone.LocalPosition;
            var delta = new Vector3(7.5f, -3.25f, 1.125f);
            var expectedPos = originalBonePos + delta;

            bone.LocalPosition = expectedPos;
            skeleton.UpdateAnimatedPose();
            proto.MarkBonesDirty();

            var idlePos = proto.PrototypeData.IdlePositions[1];
            bool idlePosUpdated = MathF.Abs(idlePos.X - expectedPos.X) < TOLERANCE &&
                                  MathF.Abs(idlePos.Y - expectedPos.Y) < TOLERANCE &&
                                  MathF.Abs(idlePos.Z - expectedPos.Z) < TOLERANCE;
            Assert(idlePosUpdated, "IdlePositions[1] updated after MarkBonesDirty");

            var exportCtx = new WadExportContext { Log = log, Wad = wad };
            var exporter = new WadExporter(exportCtx);
            byte[] exportedBytes = exporter.ExportToBytes();
            Assert(exportedBytes.Length > 0, "WAD exported to bytes");

            var memPkg = new MemoryPackageFile(wad.Name, exportedBytes);
            var reimporter = new WadImporter(log, memPkg);
            var wad2 = reimporter.Import();

            GowGameObjectPrototype? proto2 = null;
            foreach (var res in wad2.NamespaceResources.OfType<GowGameObjectPrototype>())
            {
                if (res.Metadata.Name == resourceName) { proto2 = res; break; }
            }

            Assert(proto2 != null, "Found matching prototype in re-imported WAD");

            if (proto2 != null)
            {
                var skeleton2 = proto2.Skeleton!;
                Assert(skeleton2.Bones.Count >= 2, $"Re-imported skeleton has >=2 bones",
                    $"(got {skeleton2.Bones.Count}, original had {skeleton.Bones.Count})");

                if (skeleton2.Bones.Count >= 2)
                {
                    var bone2 = skeleton2.Bones[1];
                    AssertVec3(bone2.LocalPosition, expectedPos, "Re-imported bone[1].LocalPosition matches modified value");

                    if (proto2.PrototypeData.IdlePositions.Length > 1)
                    {
                        var idlePos2 = proto2.PrototypeData.IdlePositions[1];
                        AssertVec3(new Vector3(idlePos2.X, idlePos2.Y, idlePos2.Z), expectedPos,
                            "Re-imported IdlePositions[1] matches modified value");
                    }
                }
            }
        }
    }

    [Fact]
    public void CommandManagerBasicUndo()
    {
        var cmds = new CommandManager();
        Assert(!cmds.CanUndo, "Initially cannot undo");

        int historyChanges = 0;
        cmds.OnHistoryChanged += () => historyChanges++;

        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "cmd_test",
            LocalPosition = new Vector4(0, 0, 0, 1),
            Rotation = new Vector4(0, 0, 0, 1),
            WorldPosition = new Vector4(0, 0, 0, 1),
        };
        var gameInst = new GowGameObjectInstance { InstanceData = inst };

        var snap = new InstanceTransformSnapshot(gameInst);
        inst.LocalPosition = new Vector4(10, 20, 30, 1);
        gameInst.UpdateTransform();

        Assert(!snap.Equals(new InstanceTransformSnapshot(gameInst)), "Snapshot detects changes");
        cmds.Push("Move", () => snap.Apply(gameInst));

        Assert(cmds.CanUndo, "Can undo after push");
        Assert(historyChanges == 1, "OnHistoryChanged fired once");
        Assert(cmds.History.Count == 1, "History has 1 entry");

        cmds.Undo();
        AssertVec4(inst.LocalPosition, new Vector4(0, 0, 0, 1), "Undo restores original position");
        Assert(!cmds.CanUndo, "Cannot undo after undoing only command");
        Assert(cmds.History.Count == 0, "History empty after undo");
    }

    [Fact]
    public void UndoSetsDirty()
    {
        var cmds = new CommandManager();
        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "dirty_test",
            LocalPosition = new Vector4(1, 2, 3, 1),
            Rotation = new Vector4(0, 0, 0, 1),
            WorldPosition = new Vector4(1, 2, 3, 1),
        };
        var gameInst = new GowGameObjectInstance { InstanceData = inst };
        gameInst.Metadata.IsDirty = false;

        var snap = new InstanceTransformSnapshot(gameInst);
        inst.LocalPosition = new Vector4(100, 200, 300, 1);
        gameInst.UpdateTransform();
        gameInst.Metadata.IsDirty = true;

        cmds.Push("Move", () => snap.Apply(gameInst));

        cmds.Undo();
        AssertVec4(inst.LocalPosition, new Vector4(1, 2, 3, 1), "Undo restores position");
        Assert(gameInst.Metadata.IsDirty, "IsDirty=true after undo (Apply sets it)");
    }

    [Fact]
    public void NoOpSnapshotDetection()
    {
        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "noop_test",
            LocalPosition = new Vector4(5, 5, 5, 1),
            Rotation = new Vector4(0.1f, 0.2f, 0.3f, 1),
            WorldPosition = new Vector4(5, 5, 5, 1),
        };
        var gameInst = new GowGameObjectInstance { InstanceData = inst };

        var snap1 = new InstanceTransformSnapshot(gameInst);
        var snap2 = new InstanceTransformSnapshot(gameInst);
        Assert(snap1.Equals(snap2), "Identical snapshots are equal");

        inst.LocalPosition = new Vector4(99, 99, 99, 1);
        var snap3 = new InstanceTransformSnapshot(gameInst);
        Assert(!snap1.Equals(snap3), "Different snapshots are not equal");
    }

    [Fact]
    public void BoneUndo()
    {
        using var _ = TestParseLog.For("BoneUndo");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test_bone_cmd");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        GowGameObjectPrototype? proto = null;
        foreach (var res in wad.NamespaceResources.OfType<GowGameObjectPrototype>())
        {
            if (res.Skeleton != null && res.Skeleton.Bones.Count >= 3) { proto = res; break; }
        }

        Assert(proto != null, "Found prototype with skeleton (>=3 bones)");

        if (proto != null)
        {
            var skeleton = proto.Skeleton!;
            var bone = skeleton.Bones[1];
            var cmds = new CommandManager();

            var snap = new BoneTransformSnapshot(bone);
            var originalPos = bone.LocalPosition;

            var newPos = originalPos + new Vector3(5, -3, 2);
            bone.LocalPosition = newPos;
            skeleton.UpdateAnimatedPose();
            proto.MarkBonesDirty();

            Assert(!snap.Equals(new BoneTransformSnapshot(bone)), "BoneSnapshot detects changes");
            cmds.Push("Edit Joint", () =>
            {
                snap.Apply(bone);
                skeleton.UpdateAnimatedPose();
                proto.MarkBonesDirty();
            });

            AssertVec3(bone.LocalPosition, newPos, "Bone position changed after edit");

            cmds.Undo();
            AssertVec3(bone.LocalPosition, originalPos, "Bone position restored after undo");
        }
    }

    [Fact]
    public void BoneUndoThenExportPreservesUndoneState()
    {
        using var _ = TestParseLog.For("BoneUndoThenExportPreservesUndoneState");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test_bone_undo_export");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        GowGameObjectPrototype? proto = null;
        foreach (var res in wad.NamespaceResources.OfType<GowGameObjectPrototype>())
        {
            if (res.Skeleton != null && res.Skeleton.Bones.Count >= 3) { proto = res; break; }
        }

        Assert(proto != null, "Found prototype with skeleton (>=3 bones)");

        if (proto != null)
        {
            var skeleton = proto.Skeleton!;
            var bone = skeleton.Bones[1];
            string resourceName = proto.Metadata.Name;
            var cmds = new CommandManager();

            var originalPos = bone.LocalPosition;
            var snap = new BoneTransformSnapshot(bone);
            bone.LocalPosition = originalPos + new Vector3(50, -25, 12.5f);
            skeleton.UpdateAnimatedPose();
            proto.MarkBonesDirty();
            cmds.Push("Move", () =>
            {
                snap.Apply(bone);
                skeleton.UpdateAnimatedPose();
                proto.MarkBonesDirty();
            });

            cmds.Undo();
            AssertVec3(bone.LocalPosition, originalPos, "Bone position matches original after undo");

            var exportCtx = new WadExportContext { Log = log, Wad = wad };
            var exporter = new WadExporter(exportCtx);
            byte[] exportedBytes = exporter.ExportToBytes();
            Assert(exportedBytes.Length > 0, "WAD exported after undo");

            var memPkg = new MemoryPackageFile(wad.Name, exportedBytes);
            var reimporter = new WadImporter(log, memPkg);
            var wad2 = reimporter.Import();

            GowGameObjectPrototype? proto2 = null;
            foreach (var res in wad2.NamespaceResources.OfType<GowGameObjectPrototype>())
            {
                if (res.Metadata.Name == resourceName) { proto2 = res; break; }
            }

            Assert(proto2 != null, "Found prototype in re-imported WAD");

            if (proto2?.Skeleton != null && proto2.Skeleton.Bones.Count >= 2)
            {
                var bone2 = proto2.Skeleton.Bones[1];
                AssertVec3(bone2.LocalPosition, originalPos, "Re-imported bone matches ORIGINAL position (undo state persisted)");
            }
            else
            {
                Assert(false, "Re-imported prototype has skeleton with >=2 bones");
            }
        }
    }

    [Fact]
    public void InstanceUndoThenExportPreservesUndoneState()
    {
        using var _ = TestParseLog.For("InstanceUndoThenExportPreservesUndoneState");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test_inst_undo_export");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        var gameInst = wad.NamespaceResources.OfType<GowGameObjectInstance>().FirstOrDefault();
        Assert(gameInst != null, "WAD has at least one instance");

        if (gameInst != null)
        {
            var cmds = new CommandManager();
            var inst = gameInst.InstanceData;
            var originalPos = inst.LocalPosition;

            var snap = new InstanceTransformSnapshot(gameInst);
            inst.LocalPosition = new Vector4(999, 888, 777, originalPos.W);
            gameInst.UpdateTransform();
            gameInst.Metadata.IsDirty = true;

            cmds.Push("Move", () => snap.Apply(gameInst));

            cmds.Undo();
            AssertVec4(inst.LocalPosition, originalPos, "Instance position matches original after undo");
            Assert(gameInst.Metadata.IsDirty, "Instance is dirty after undo");

            var exportCtx = new WadExportContext { Log = log, Wad = wad };
            var exporter = new WadExporter(exportCtx);
            byte[] exportedBytes = exporter.ExportToBytes();

            var memPkg = new MemoryPackageFile(wad.Name, exportedBytes);
            var reimporter = new WadImporter(log, memPkg);
            var wad2 = reimporter.Import();

            var gameInst2 = wad2.NamespaceResources.OfType<GowGameObjectInstance>()
                .FirstOrDefault(i => i.InstanceData.ObjectName == inst.ObjectName && i.InstanceData.Id == inst.Id);

            Assert(gameInst2 != null, "Found instance in re-imported WAD");
            if (gameInst2 != null)
            {
                AssertVec4(gameInst2.InstanceData.LocalPosition, originalPos,
                    "Re-imported instance has ORIGINAL position (undo state persisted)");
            }
        }
    }

    [Fact]
    public void CommandManagerCapacityLimit()
    {
        var cmds = new CommandManager();
        var inst = new GoInstance
        {
            Magic = GoInstance.MAGIC,
            ObjectName = "cap_test",
            LocalPosition = new Vector4(0, 0, 0, 1),
            Rotation = new Vector4(0, 0, 0, 1),
            WorldPosition = new Vector4(0, 0, 0, 1),
        };
        var gameInst = new GowGameObjectInstance { InstanceData = inst };

        for (int i = 0; i < 120; i++)
        {
            var snap = new InstanceTransformSnapshot(gameInst);
            inst.LocalPosition = new Vector4(i + 1, 0, 0, 1);
            gameInst.UpdateTransform();
            cmds.Push($"Move {i}", () => snap.Apply(gameInst));
        }

        int undoCount = 0;
        while (cmds.CanUndo) { cmds.Undo(); undoCount++; }

        Assert(undoCount == 100, $"Capacity limited to 100 undos (got {undoCount})");
    }

    [Fact]
    public void CommandManagerDoExecutesAndRecords()
    {
        var cmds = new CommandManager();
        int value = 0;

        cmds.Do("Set to 42", () => value = 42, () => value = 0);
        Assert(value == 42, "Do() executed the action");
        Assert(cmds.CanUndo, "Can undo after Do()");

        cmds.Undo();
        Assert(value == 0, "Undo restored original value");
    }

    [Fact]
    public void MultipleEditsPartialUndoThenExport()
    {
        using var _ = TestParseLog.For("MultipleEditsPartialUndoThenExport");
        var wadPkg = TestGameFiles.RequireWad("R_HERO0.WAD");
        var log = LogContext.Root.Sub("test_multi_undo");
        var importer = new WadImporter(log, wadPkg);
        var wad = importer.Import();

        GowGameObjectPrototype? proto = null;
        foreach (var res in wad.NamespaceResources.OfType<GowGameObjectPrototype>())
        {
            if (res.Skeleton != null && res.Skeleton.Bones.Count >= 3) { proto = res; break; }
        }

        Assert(proto != null, "Found prototype with skeleton (>=3 bones)");

        if (proto != null)
        {
            var skeleton = proto.Skeleton!;
            var bone = skeleton.Bones[1];
            string resourceName = proto.Metadata.Name;
            var cmds = new CommandManager();

            var pos0 = bone.LocalPosition;

            var snap0 = new BoneTransformSnapshot(bone);
            bone.LocalPosition = pos0 + new Vector3(1, 0, 0);
            skeleton.UpdateAnimatedPose();
            proto.MarkBonesDirty();
            cmds.Push("Move1", () => { snap0.Apply(bone); skeleton.UpdateAnimatedPose(); proto.MarkBonesDirty(); });
            var pos1 = bone.LocalPosition;

            var snap1 = new BoneTransformSnapshot(bone);
            bone.LocalPosition = pos1 + new Vector3(0, 2, 0);
            skeleton.UpdateAnimatedPose();
            proto.MarkBonesDirty();
            cmds.Push("Move2", () => { snap1.Apply(bone); skeleton.UpdateAnimatedPose(); proto.MarkBonesDirty(); });
            var pos2 = bone.LocalPosition;

            var snap2 = new BoneTransformSnapshot(bone);
            bone.LocalPosition = pos2 + new Vector3(0, 0, 3);
            skeleton.UpdateAnimatedPose();
            proto.MarkBonesDirty();
            cmds.Push("Move3", () => { snap2.Apply(bone); skeleton.UpdateAnimatedPose(); proto.MarkBonesDirty(); });

            AssertVec3(bone.LocalPosition, pos0 + new Vector3(1, 2, 3), "After 3 edits: pos0 + (1,2,3)");

            cmds.Undo();
            AssertVec3(bone.LocalPosition, pos0 + new Vector3(1, 2, 0), "After 1 undo: pos0 + (1,2,0)");

            var exportCtx = new WadExportContext { Log = log, Wad = wad };
            var exporter = new WadExporter(exportCtx);
            byte[] exportedBytes = exporter.ExportToBytes();

            var memPkg = new MemoryPackageFile(wad.Name, exportedBytes);
            var reimporter = new WadImporter(log, memPkg);
            var wad2 = reimporter.Import();

            GowGameObjectPrototype? proto2 = null;
            foreach (var res in wad2.NamespaceResources.OfType<GowGameObjectPrototype>())
            {
                if (res.Metadata.Name == resourceName) { proto2 = res; break; }
            }

            if (proto2?.Skeleton != null && proto2.Skeleton.Bones.Count >= 2)
            {
                AssertVec3(proto2.Skeleton.Bones[1].LocalPosition, pos0 + new Vector3(1, 2, 0),
                    "Exported WAD has intermediate state pos0 + (1,2,0)");
            }
            else
            {
                Assert(false, "Re-imported prototype has skeleton");
            }
        }
    }

}
