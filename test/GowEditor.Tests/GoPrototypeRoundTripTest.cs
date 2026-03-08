using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using System.Numerics;
using Xunit;

namespace GowEditor.Tests;

public class GoPrototypeRoundTripTest
{
    /// Hull-like object: 1 joint, no bind matrices, no external matrices, no pivots.
    /// Reproduces the bug where NonBakeablePivotBitfield and BindMatrixBitfield were
    /// missing from marshaled output, causing "Size 32 at offset N exceeds parent size N"
    /// on reimport.
    [Fact]
    public void SingleJointNoBind_RoundTrip()
    {
        var original = new GoPrototype
        {
            Magic = GoPrototype.MAGIC,
            JointsCount = 1,
            Flags = 0,
            Name = "",
            GameObjectAnimJoint = -1,
            Joints = new[]
            {
                new AnmJoint
                {
                    _uFlags = 0x00000000,
                    _sChildIdx = -1,
                    _sSiblingIdx = -1,
                    _sParentIdx = -1,
                    _sJOIndex = -1,
                    _fMaxZ = BitConverter.Int32BitsToSingle(unchecked((int)0xCF000000)),
                    Name = "Hull1"
                }
            },
            ParentToJointMatrices = new[]
            {
                new Matrix4x4(
                    0.125f, 0, 0, 0,
                    0, 0.125f, 0, 0,
                    0, 0, 0.125f, 0,
                    -3424f, 0, 1168f, 1f)
            },
            ExternalMatrices = Array.Empty<Matrix4x4>(),
            InvBindPoseMatrices = Array.Empty<Matrix4x4>(),
            IdlePositions = new[] { new Vector4(-3424f, 0, 1168f, 1f) },
            IdleRotations = new[] { new Vector4Int(0, 0, 0, 0) },
            IdleScales = new[] { new Vector4(0.125f, 0.125f, 0.125f, 1f) },
            NonBakeablePivots = Array.Empty<Vector4>(),
        };

        var marshaled = original.Marshal();
        var parsed = GoPrototype.Parse(new BufStack(marshaled));

        Assert.Equal(original.JointsCount, parsed.JointsCount);
        Assert.Equal(original.Flags, parsed.Flags);
        Assert.Equal(original.GameObjectAnimJoint, parsed.GameObjectAnimJoint);
        Assert.Equal(original.Joints.Length, parsed.Joints.Length);
        Assert.Equal(original.ParentToJointMatrices.Length, parsed.ParentToJointMatrices.Length);
        Assert.Equal(original.ExternalMatrices.Length, parsed.ExternalMatrices.Length);
        Assert.Equal(original.InvBindPoseMatrices.Length, parsed.InvBindPoseMatrices.Length);
        Assert.Equal(original.IdlePositions.Length, parsed.IdlePositions.Length);
        Assert.Equal(original.IdleRotations.Length, parsed.IdleRotations.Length);
        Assert.Equal(original.IdleScales.Length, parsed.IdleScales.Length);
        Assert.Equal(original.NonBakeablePivots.Length, parsed.NonBakeablePivots.Length);

        AssertMatrix4x4Equal(original.ParentToJointMatrices[0], parsed.ParentToJointMatrices[0]);
        AssertVector4Equal(original.IdlePositions[0], parsed.IdlePositions[0]);
        AssertVector4Equal(original.IdleScales[0], parsed.IdleScales[0]);
    }

    /// Object with skinned joints, bind matrices, and non-bakeable pivots.
    [Fact]
    public void SkinnedWithPivots_RoundTrip()
    {
        var original = new GoPrototype
        {
            Magic = GoPrototype.MAGIC,
            JointsCount = 2,
            Flags = 0,
            Name = "TestObj",
            GameObjectAnimJoint = 0,
            Joints = new[]
            {
                new AnmJoint
                {
                    _uFlags = 0x80 | 0x20, // IsSkinned | IsJoint
                    _sChildIdx = 1,
                    _sSiblingIdx = -1,
                    _sParentIdx = -1,
                    _sJOIndex = -1,
                    _fMaxZ = BitConverter.Int32BitsToSingle(unchecked((int)0xCF000000)),
                    Name = "root",
                    InvId = 0
                },
                new AnmJoint
                {
                    _uFlags = 0x80 | 0x20, // IsSkinned | IsJoint
                    _sChildIdx = -1,
                    _sSiblingIdx = -1,
                    _sParentIdx = 0,
                    _sJOIndex = -1,
                    _fMaxZ = BitConverter.Int32BitsToSingle(unchecked((int)0xCF000000)),
                    Name = "child",
                    InvId = 1
                }
            },
            ParentToJointMatrices = new[] { Matrix4x4.Identity, Matrix4x4.Identity },
            ExternalMatrices = Array.Empty<Matrix4x4>(),
            InvBindPoseMatrices = new[] { Matrix4x4.Identity, Matrix4x4.Identity },
            IdlePositions = new[] { new Vector4(0, 0, 0, 1), new Vector4(10, 0, 0, 1) },
            IdleRotations = new[] { new Vector4Int(0, 0, 0, 0), new Vector4Int(0, 0, 0, 0) },
            IdleScales = new[] { new Vector4(1, 1, 1, 1), new Vector4(1, 1, 1, 1) },
            NonBakeablePivots = new[] { new Vector4(1, 2, 3, 0) },
        };

        var marshaled = original.Marshal();
        var parsed = GoPrototype.Parse(new BufStack(marshaled));

        Assert.Equal(original.JointsCount, parsed.JointsCount);
        Assert.Equal(original.InvBindPoseMatrices.Length, parsed.InvBindPoseMatrices.Length);
        Assert.Equal(original.NonBakeablePivots.Length, parsed.NonBakeablePivots.Length);
        AssertVector4Equal(original.NonBakeablePivots[0], parsed.NonBakeablePivots[0]);
    }

    /// Verify Marshal() output is byte-identical when re-marshaled.
    [Fact]
    public void DoubleMarshal_ByteIdentical()
    {
        var proto = new GoPrototype
        {
            Magic = GoPrototype.MAGIC,
            JointsCount = 1,
            Flags = 0,
            Name = "",
            GameObjectAnimJoint = -1,
            Joints = new[]
            {
                new AnmJoint
                {
                    _uFlags = 0,
                    _sChildIdx = -1,
                    _sSiblingIdx = -1,
                    _sParentIdx = -1,
                    _sJOIndex = -1,
                    _fMaxZ = -2.1474836E+09f,
                    Name = "Hull1"
                }
            },
            ParentToJointMatrices = new[] { Matrix4x4.Identity },
            ExternalMatrices = Array.Empty<Matrix4x4>(),
            InvBindPoseMatrices = Array.Empty<Matrix4x4>(),
            IdlePositions = new[] { new Vector4(0, 0, 0, 1) },
            IdleRotations = new[] { new Vector4Int(0, 0, 0, 0) },
            IdleScales = new[] { new Vector4(1, 1, 1, 1) },
            NonBakeablePivots = Array.Empty<Vector4>(),
        };

        var bytes1 = proto.Marshal();
        var parsed = GoPrototype.Parse(new BufStack(bytes1));
        var bytes2 = parsed.Marshal();

        Assert.Equal(bytes1.Length, bytes2.Length);

        int firstDiff = -1;
        for (int i = 0; i < bytes1.Length; i++)
        {
            if (bytes1[i] != bytes2[i]) { firstDiff = i; break; }
        }

        Assert.True(firstDiff < 0, $"Double-marshal mismatch at offset 0x{firstDiff:X}");
    }

    /// Verify original game WAD OBJ resources round-trip through Marshal/Parse.
    [Fact]
    public void AllGameObjResources_RoundTrip()
    {
        using var _ = TestParseLog.Disabled();
        TwkHasher.Initialize();

        var allWads = TestGameFiles.AllWads();
        int tested = 0, failed = 0;

        foreach (var wadPkg in allWads)
        {
            try
            {
                var log = LogContext.Root.Sub(wadPkg.Name);
                var importer = new WadImporter(log, wadPkg);
                var wad = importer.Import();

                foreach (var proto in wad.NamespaceResources.OfType<GowGameObjectPrototype>())
                {
                    if (proto.PrototypeData.Magic != GoPrototype.MAGIC) continue;

                    tested++;
                    try
                    {
                        var marshaled = proto.PrototypeData.Marshal();
                        GoPrototype.Parse(new BufStack(marshaled));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"FAIL {wadPkg.Name}/{proto.Metadata.Name}: {ex.Message}");
                        failed++;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR loading {wadPkg.Name}: {ex.Message}");
            }
        }

        Console.WriteLine($"GoPrototype round-trip: {tested} tested, {failed} failed");
        Assert.Equal(0, failed);
    }

    private static void AssertMatrix4x4Equal(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 0.0001f)
    {
        Assert.True(MathF.Abs(expected.M11 - actual.M11) < tolerance, $"M11: {expected.M11} != {actual.M11}");
        Assert.True(MathF.Abs(expected.M12 - actual.M12) < tolerance, $"M12: {expected.M12} != {actual.M12}");
        Assert.True(MathF.Abs(expected.M13 - actual.M13) < tolerance, $"M13: {expected.M13} != {actual.M13}");
        Assert.True(MathF.Abs(expected.M14 - actual.M14) < tolerance, $"M14: {expected.M14} != {actual.M14}");
        Assert.True(MathF.Abs(expected.M21 - actual.M21) < tolerance, $"M21: {expected.M21} != {actual.M21}");
        Assert.True(MathF.Abs(expected.M22 - actual.M22) < tolerance, $"M22: {expected.M22} != {actual.M22}");
        Assert.True(MathF.Abs(expected.M23 - actual.M23) < tolerance, $"M23: {expected.M23} != {actual.M23}");
        Assert.True(MathF.Abs(expected.M24 - actual.M24) < tolerance, $"M24: {expected.M24} != {actual.M24}");
        Assert.True(MathF.Abs(expected.M31 - actual.M31) < tolerance, $"M31: {expected.M31} != {actual.M31}");
        Assert.True(MathF.Abs(expected.M32 - actual.M32) < tolerance, $"M32: {expected.M32} != {actual.M32}");
        Assert.True(MathF.Abs(expected.M33 - actual.M33) < tolerance, $"M33: {expected.M33} != {actual.M33}");
        Assert.True(MathF.Abs(expected.M34 - actual.M34) < tolerance, $"M34: {expected.M34} != {actual.M34}");
        Assert.True(MathF.Abs(expected.M41 - actual.M41) < tolerance, $"M41: {expected.M41} != {actual.M41}");
        Assert.True(MathF.Abs(expected.M42 - actual.M42) < tolerance, $"M42: {expected.M42} != {actual.M42}");
        Assert.True(MathF.Abs(expected.M43 - actual.M43) < tolerance, $"M43: {expected.M43} != {actual.M43}");
        Assert.True(MathF.Abs(expected.M44 - actual.M44) < tolerance, $"M44: {expected.M44} != {actual.M44}");
    }

    private static void AssertVector4Equal(Vector4 expected, Vector4 actual, float tolerance = 0.0001f)
    {
        Assert.True(MathF.Abs(expected.X - actual.X) < tolerance, $"X: {expected.X} != {actual.X}");
        Assert.True(MathF.Abs(expected.Y - actual.Y) < tolerance, $"Y: {expected.Y} != {actual.Y}");
        Assert.True(MathF.Abs(expected.Z - actual.Z) < tolerance, $"Z: {expected.Z} != {actual.Z}");
        Assert.True(MathF.Abs(expected.W - actual.W) < tolerance, $"W: {expected.W} != {actual.W}");
    }
}
