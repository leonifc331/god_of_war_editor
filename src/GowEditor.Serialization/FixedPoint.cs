using System.Numerics;

namespace GowEditor.Serialization;

/// Fixed-point arithmetic conversion utilities for PS2 data formats
public static class FixedPoint
{
    // PS2 GS (Graphics Synthesizer) fixed-point constants
    public const float GS_FIXED_POINT_8 = 16.0f;      // For positions (divide by 16)
    public const float GS_FIXED_POINT_24 = 4096.0f;   // For UVs and weights (divide by 4096)
    public const float Q14_DIVISOR = 16384.0f;        // Q.14 fixed-point (divide by 16384)

    /// Create quaternion from Euler angles using ZYX order.
    /// Used for bone/joint rotations in OBJ and animations.
    public static Quaternion CreateFromEulerZYX(float radX, float radY, float radZ)
    {
        var qZ = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radZ);
        var qY = Quaternion.CreateFromAxisAngle(Vector3.UnitY, radY);
        var qX = Quaternion.CreateFromAxisAngle(Vector3.UnitX, radX);
        return qZ * qY * qX;
    }

    /// Create quaternion from Euler angles using the same formula as Go's utils.EulerToQuat.
    /// Used for instance transforms (INST file).
    public static Quaternion CreateFromEulerAngles(float radX, float radY, float radZ)
    {
        // Direct port of Go's utils.EulerToQuat formula
        float sx = MathF.Sin(radX * 0.5f);
        float cx = MathF.Cos(radX * 0.5f);
        float sy = MathF.Sin(radY * 0.5f);
        float cy = MathF.Cos(radY * 0.5f);
        float sz = MathF.Sin(radZ * 0.5f);
        float cz = MathF.Cos(radZ * 0.5f);

        return new Quaternion(
            sx * cy * cz - cx * sy * sz,  // X
            cx * sy * cz + sx * cy * sz,  // Y
            cx * cy * sz - sx * sy * cz,  // Z
            cx * cy * cz + sx * sy * sz   // W
        );
    }

    /// Convert int16 position to float (GS fixed-point 8)
    public static float PositionToFloat(short value)
    {
        return value / GS_FIXED_POINT_8;
    }

    /// Convert int16 UV coordinate to float (GS fixed-point 24)
    public static float UVToFloat(short value)
    {
        return value / GS_FIXED_POINT_24;
    }

    /// Convert int32 UV coordinate to float (GS fixed-point 24)
    public static float UVToFloat(int value)
    {
        return value / GS_FIXED_POINT_24;
    }

    /// Convert int8 normal component to float (signed, range -1 to 1)
    public static float NormalToFloat(sbyte value)
    {
        return value / 127.0f;
    }

    /// Convert int16 weight to float (range 0 to 1)
    public static float WeightToFloat(ushort value)
    {
        // Weight is stored in lower 15 bits (bit 15 is skip flag)
        ushort weightValue = (ushort)(value & 0x7FFF);
        return weightValue / GS_FIXED_POINT_24;
    }

    /// Convert int32 weight to float (range 0 to 1). Bit 31 is skip flag.
    public static float WeightToFloat32(int value)
    {
        int weightValue = value & 0x7FFFFFFF;
        return weightValue / GS_FIXED_POINT_24;
    }

    /// Extract skip flag from position flags
    public static bool HasSkipFlag(ushort flags)
    {
        return (flags & 0x8000) != 0;
    }

    /// Convert PS2 color component to float (range 0 to 1).
    /// PS2 GS uses 0-128 range where 0x80 = full intensity (1.0).
    /// Values > 128 are clamped to 1.0.
    public static float ColorToFloat(byte value)
    {
        return Math.Min(value / 128.0f, 1.0f);
    }

    /// Convert Vector4 of bytes to Vector4 of floats (RGBA color).
    /// PS2 GS uses 0-128 range for ALL channels (RGBA) where 0x80 = full intensity.
    /// Default white on PS2 is 0x80808080, not 0xFFFFFFFF.
    public static Vector4 ColorBytesToFloat(byte r, byte g, byte b, byte a)
    {
        return new Vector4(
            ColorToFloat(r),
            ColorToFloat(g),
            ColorToFloat(b),
            ColorToFloat(a)
        );
    }

    /// Convert world-space translation to STROW int32 value.
    /// STROW = worldTranslation * 16 / jointScale (VU1 model-space).
    public static int WorldToStrow(float worldTranslation, float jointScale)
    {
        if (MathF.Abs(jointScale) < 1e-6f) return 0;
        return (int)MathF.Round(worldTranslation * GS_FIXED_POINT_8 / jointScale);
    }

    /// Convert STROW int32 value to world-space translation.
    public static float StrowToWorld(int strowValue, float jointScale)
    {
        return strowValue / GS_FIXED_POINT_8 * jointScale;
    }

    /// Compute consistent STROW and adjusted bone local position from the combined matrix.
    ///
    /// combined = jointWorldMat * instanceTransform (full matrix product)
    /// Static path:  world = (vertex + strow) * combined_upper3x3
    /// Dynamic path: world = vertex * combined (full matrix with translation)
    /// For both to agree: strow * combined_upper3x3 = combined_translation
    ///
    /// STROW is quantized per-axis: strowInt = round(combined.M4x * 16 / columnScale_x)
    /// Quantization error in combined translation is compensated by adjusting bone local position.
    ///
    /// parentWorldMat is the parent bone's world matrix (Identity for root bones).
    /// Changing bone local position by delta_local changes combined.Translation by
    /// delta_local * parentWorldMat_upper3x3 * instTransform_upper3x3.
    public static (StrowData strow, Vector3 bonePositionNew) ComputeStrowConsistent(
        Matrix4x4 combined, Matrix4x4 instanceTransform, Matrix4x4 parentWorldMat,
        Vector3 bonePosition)
    {
        // Column scales of combined matrix
        float csX = new Vector3(combined.M11, combined.M12, combined.M13).Length();
        float csY = new Vector3(combined.M21, combined.M22, combined.M23).Length();
        float csZ = new Vector3(combined.M31, combined.M32, combined.M33).Length();

        // Compute and quantize STROW per axis
        int strowIntX = WorldToStrow(combined.M41, csX);
        int strowIntY = WorldToStrow(combined.M42, csY);
        int strowIntZ = WorldToStrow(combined.M43, csZ);

        // Back-compute what combined translation the quantized STROW actually produces
        var actualCombinedTrans = new Vector3(
            StrowToWorld(strowIntX, csX),
            StrowToWorld(strowIntY, csY),
            StrowToWorld(strowIntZ, csZ));

        // Error in combined translation from quantization
        var desiredCombinedTrans = new Vector3(combined.M41, combined.M42, combined.M43);
        var error = actualCombinedTrans - desiredCombinedTrans;

        // combined.Translation = boneLocalPos * parentWorld_3x3 * inst_3x3 + ...
        // delta_local * parentWorld_3x3 * inst_3x3 = error
        // => delta_local = error * inverse(parentWorld_3x3 * inst_3x3)
        var propagation = new Matrix4x4(
            parentWorldMat.M11, parentWorldMat.M12, parentWorldMat.M13, 0,
            parentWorldMat.M21, parentWorldMat.M22, parentWorldMat.M23, 0,
            parentWorldMat.M31, parentWorldMat.M32, parentWorldMat.M33, 0,
            0, 0, 0, 1) * new Matrix4x4(
            instanceTransform.M11, instanceTransform.M12, instanceTransform.M13, 0,
            instanceTransform.M21, instanceTransform.M22, instanceTransform.M23, 0,
            instanceTransform.M31, instanceTransform.M32, instanceTransform.M33, 0,
            0, 0, 0, 1);

        if (Matrix4x4.Invert(propagation, out var propagationInv))
        {
            var delta = Vector3.Transform(error, propagationInv);
            return (new StrowData { X = strowIntX, Y = strowIntY, Z = strowIntZ, W = 0 },
                    bonePosition + delta);
        }

        // Propagation matrix is singular — can't compensate, just return STROW as-is
        return (new StrowData { X = strowIntX, Y = strowIntY, Z = strowIntZ, W = 0 },
                bonePosition);
    }
}
