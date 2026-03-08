using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GowEditor.Rendering.Core;
using GowEditor.Serialization;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Rendering;

/// Per-draw material data for SSBO (std430 layout, 192 bytes).
/// Indexed by gl_DrawID (MDI) or uDrawIndex uniform (fallback).
[StructLayout(LayoutKind.Sequential)]
public struct GpuDrawMaterialData
{
    public Matrix4 Model;           // 64 bytes
    public Vector4 NormalMatRow0;   // 16 bytes (xyz used, w=0)
    public Vector4 NormalMatRow1;   // 16 bytes
    public Vector4 NormalMatRow2;   // 16 bytes
    public Vector4 Color;           // 16 bytes
    public Vector4 EmissiveAndPad;  // 16 bytes (xyz=emissive, w=unused)
    public Vector4 UVOffsets01;     // 16 bytes (xy=stage0, zw=stage1)
    public Vector4 UVOffsets23;     // 16 bytes (xy=stage2, zw=stage3)
    public uint PackedFlags;        // 4 bytes
    public int BoneSetIndex;        // 4 bytes (-1 = no skinning)
    public uint _pad0;              // 4 bytes
    public uint _pad1;              // 4 bytes
    // Total: 192 bytes, 16-byte aligned

    // PackedFlags layout:
    //   bit 0:    hasTexture
    //   bit 1:    textureLayer (0 or 1)
    //   bits 2-3: materialStage (0-3)
    //   bit 4:    useSkinning
    //   bit 5:    useReflection
    //   bit 6:    alphaCutout

    public static uint PackFlags(bool hasTexture, int textureLayer, int materialStage,
        bool useSkinning, bool useReflection, bool alphaCutout)
    {
        return (hasTexture ? 1u : 0u)
            | ((uint)(textureLayer & 1) << 1)
            | ((uint)(materialStage & 3) << 2)
            | (useSkinning ? 1u << 4 : 0u)
            | (useReflection ? 1u << 5 : 0u)
            | (alphaCutout ? 1u << 6 : 0u);
    }
}

/// MDI indirect draw command (matches GL spec layout).
[StructLayout(LayoutKind.Sequential)]
public struct DrawElementsIndirectCommand
{
    public uint Count;          // index count
    public uint InstanceCount;  // always 1
    public uint FirstIndex;     // index offset (in indices, not bytes)
    public int BaseVertex;      // 0 (indices already offset)
    public uint BaseInstance;   // unused by us (we use gl_DrawID + offset)
    // 20 bytes per command
}

/// A batch of consecutive draws sharing the same GL state, issuable as one MDI call.
public struct DrawBatch
{
    public int FirstDrawIndex;   // index into the flat sorted draw list
    public int DrawCount;        // number of draws in this batch
    public int VaoHandle;        // shared VAO for all draws
    public BlendMode BlendMode;
    public bool IsSecondaryLayer;
    public bool DisableDepthWrite;
    public int TextureId;
}

/// Manages GPU buffers for batched rendering: material SSBO, bone SSBO, indirect command buffer.
public class GpuDrawDataManager : IDisposable
{
    // SSBO binding points (0,1 used by bone UBOs in legacy path)
    public const int DrawDataBinding = 2;
    public const int BoneDataBinding = 3;

    // GPU buffers
    private int _drawDataSsbo;
    private int _boneDataSsbo;
    private int _indirectBuffer;
    private bool _initialized;

    // CPU staging buffers (reused across frames)
    private GpuDrawMaterialData[] _drawDataStaging = new GpuDrawMaterialData[256];
    private float[] _boneDataStaging = new float[256 * 16]; // starts at 1 bone set
    private DrawElementsIndirectCommand[] _indirectStaging = new DrawElementsIndirectCommand[256];

    // GPU buffer capacities (in element count, not bytes)
    private int _gpuDrawDataCapacity = 256;
    private int _gpuBoneDataCapacity = 256 * 16; // in floats
    private int _gpuIndirectCapacity = 256;

    // Bone set deduplication
    private readonly Dictionary<BoneSetKey, int> _boneSetCache = new();
    private int _boneSetCount;
    private int _boneDataIdentityFilled; // How many floats are pre-filled with identity

    // Current frame draw count
    private int _drawCount;

    // gl_DrawID extension support
    public bool HasShaderDrawParameters { get; private set; }

    private struct BoneSetKey : IEquatable<BoneSetKey>
    {
        private readonly int _boneMatricesHash;
        private readonly int _invBoneHash;
        private readonly int _jointMapHash;
        private readonly bool _useInverted;

        public BoneSetKey(System.Numerics.Matrix4x4[] bones, System.Numerics.Matrix4x4[] inv,
            uint[] jointMap, bool useInverted)
        {
            _boneMatricesHash = RuntimeHelpers.GetHashCode(bones);
            _invBoneHash = RuntimeHelpers.GetHashCode(inv);
            _jointMapHash = RuntimeHelpers.GetHashCode(jointMap);
            _useInverted = useInverted;
        }

        public bool Equals(BoneSetKey other) =>
            _boneMatricesHash == other._boneMatricesHash &&
            _invBoneHash == other._invBoneHash &&
            _jointMapHash == other._jointMapHash &&
            _useInverted == other._useInverted;

        public override int GetHashCode() =>
            HashCode.Combine(_boneMatricesHash, _invBoneHash, _jointMapHash, _useInverted);

        public override bool Equals(object? obj) => obj is BoneSetKey k && Equals(k);
    }

    public void Initialize()
    {
        if (_initialized) return;

        // Check for GL_ARB_shader_draw_parameters
        int numExtensions = GL.GetInteger(GetPName.NumExtensions);
        for (int i = 0; i < numExtensions; i++)
        {
            string ext = GL.GetString(StringNameIndexed.Extensions, i);
            if (ext == "GL_ARB_shader_draw_parameters")
            {
                HasShaderDrawParameters = true;
                break;
            }
        }
        Console.WriteLine($"[GpuDrawData] GL_ARB_shader_draw_parameters: {HasShaderDrawParameters}");

        // Create SSBOs
        GL.GenBuffers(1, out _drawDataSsbo);
        GL.GenBuffers(1, out _boneDataSsbo);
        GL.GenBuffers(1, out _indirectBuffer);

        // Initial allocation (matches _gpu*Capacity fields)
        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _drawDataSsbo);
        GL.BufferData(BufferTarget.ShaderStorageBuffer,
            _gpuDrawDataCapacity * Marshal.SizeOf<GpuDrawMaterialData>(),
            IntPtr.Zero, BufferUsageHint.DynamicDraw);

        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _boneDataSsbo);
        GL.BufferData(BufferTarget.ShaderStorageBuffer,
            _gpuBoneDataCapacity * sizeof(float),
            IntPtr.Zero, BufferUsageHint.DynamicDraw);

        GL.BindBuffer((BufferTarget)0x8F3F, _indirectBuffer); // GL_DRAW_INDIRECT_BUFFER
        GL.BufferData((BufferTarget)0x8F3F,
            _gpuIndirectCapacity * Marshal.SizeOf<DrawElementsIndirectCommand>(),
            IntPtr.Zero, BufferUsageHint.DynamicDraw);

        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

        _initialized = true;
    }

    /// Prepare all GPU data for one frame's draw calls.
    /// Returns the list of batches to execute.
    public List<DrawBatch> PrepareFrame(
        List<DrawCall> sortedDrawCalls,
        MeshRenderer meshRenderer)
    {
        Initialize();

        _boneSetCache.Clear();
        _boneSetCount = 0;
        _drawCount = sortedDrawCalls.Count;

        if (_drawCount == 0)
            return new List<DrawBatch>();

        // Ensure staging buffers are large enough
        if (_drawDataStaging.Length < _drawCount)
        {
            int newSize = Math.Max(_drawCount, _drawDataStaging.Length * 2);
            _drawDataStaging = new GpuDrawMaterialData[newSize];
            _indirectStaging = new DrawElementsIndirectCommand[newSize];
        }

        // Fill draw data and indirect commands
        for (int i = 0; i < _drawCount; i++)
        {
            var dc = sortedDrawCalls[i];
            FillDrawData(i, dc, meshRenderer);
            FillIndirectCommand(i, dc);
        }

        // Upload draw data SSBO (resize GPU buffer if needed)
        int drawDataElemSize = Marshal.SizeOf<GpuDrawMaterialData>();
        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _drawDataSsbo);
        if (_drawCount > _gpuDrawDataCapacity)
        {
            _gpuDrawDataCapacity = Math.Max(_drawCount, _gpuDrawDataCapacity * 2);
            GL.BufferData(BufferTarget.ShaderStorageBuffer,
                _gpuDrawDataCapacity * drawDataElemSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
        }
        GL.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero,
            _drawCount * drawDataElemSize, _drawDataStaging);

        // Upload bone data SSBO
        if (_boneSetCount > 0)
        {
            int boneFloats = _boneSetCount * 256 * 16;
            GL.BindBuffer(BufferTarget.ShaderStorageBuffer, _boneDataSsbo);
            if (boneFloats > _gpuBoneDataCapacity)
            {
                _gpuBoneDataCapacity = Math.Max(boneFloats, _gpuBoneDataCapacity * 2);
                GL.BufferData(BufferTarget.ShaderStorageBuffer,
                    _gpuBoneDataCapacity * sizeof(float), IntPtr.Zero, BufferUsageHint.DynamicDraw);
            }
            GL.BufferSubData(BufferTarget.ShaderStorageBuffer, IntPtr.Zero,
                boneFloats * sizeof(float), _boneDataStaging);
        }

        // Upload indirect commands
        int indirectElemSize = Marshal.SizeOf<DrawElementsIndirectCommand>();
        GL.BindBuffer((BufferTarget)0x8F3F, _indirectBuffer);
        if (_drawCount > _gpuIndirectCapacity)
        {
            _gpuIndirectCapacity = Math.Max(_drawCount, _gpuIndirectCapacity * 2);
            GL.BufferData((BufferTarget)0x8F3F,
                _gpuIndirectCapacity * indirectElemSize, IntPtr.Zero, BufferUsageHint.DynamicDraw);
        }
        GL.BufferSubData((BufferTarget)0x8F3F, IntPtr.Zero,
            _drawCount * indirectElemSize, _indirectStaging);

        GL.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

        // Bind SSBOs
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, DrawDataBinding, _drawDataSsbo);
        GL.BindBufferBase(BufferRangeTarget.ShaderStorageBuffer, BoneDataBinding, _boneDataSsbo);

        // Build batches
        return BuildBatches(sortedDrawCalls, meshRenderer);
    }

    private void FillDrawData(int index, DrawCall dc, MeshRenderer meshRenderer)
    {
        ref var data = ref _drawDataStaging[index];

        // OpenTK Matrix4 is row-major. std430 mat4 reads column-major from same memory layout.
        // This matches GL.UniformMatrix4(loc, false, ref m) behavior — no transpose needed.
        data.Model = dc.Transform;

        // Pre-compute normal matrix: mat3(transpose(inverse(model)))
        var xform = dc.Transform;
        Matrix4.Invert(in xform, out var inv);
        var normalMat = Matrix4.Transpose(inv);
        data.NormalMatRow0 = new Vector4(normalMat.Row0.X, normalMat.Row0.Y, normalMat.Row0.Z, 0);
        data.NormalMatRow1 = new Vector4(normalMat.Row1.X, normalMat.Row1.Y, normalMat.Row1.Z, 0);
        data.NormalMatRow2 = new Vector4(normalMat.Row2.X, normalMat.Row2.Y, normalMat.Row2.Z, 0);

        data.Color = dc.MaterialColor;
        data.EmissiveAndPad = new Vector4(dc.EmissiveColor.X, dc.EmissiveColor.Y, dc.EmissiveColor.Z, 0);

        // Pack UV offsets
        var uv = dc.UVOffsets;
        data.UVOffsets01 = new Vector4(
            uv.Length > 0 ? uv[0].X : 0, uv.Length > 0 ? uv[0].Y : 0,
            uv.Length > 1 ? uv[1].X : 0, uv.Length > 1 ? uv[1].Y : 0);
        data.UVOffsets23 = new Vector4(
            uv.Length > 2 ? uv[2].X : 0, uv.Length > 2 ? uv[2].Y : 0,
            uv.Length > 3 ? uv[3].X : 0, uv.Length > 3 ? uv[3].Y : 0);

        bool hasSkinning = dc.UseSkinning && dc.BoneMatrices != null && dc.InvBoneMatrices != null
                          && dc.JointMap.Length > 0;

        data.PackedFlags = GpuDrawMaterialData.PackFlags(
            hasTexture: dc.TextureId != 0,
            textureLayer: dc.UVLayerIndex,
            materialStage: dc.MaterialStageIndex,
            useSkinning: hasSkinning,
            useReflection: dc.IsReflection,
            alphaCutout: dc.IsAlphaCutout);

        // Bone set
        if (hasSkinning)
        {
            data.BoneSetIndex = GetOrCreateBoneSet(dc);
        }
        else
        {
            data.BoneSetIndex = -1;
        }

        data._pad0 = 0;
        data._pad1 = 0;
    }

    private void FillIndirectCommand(int index, DrawCall dc)
    {
        ref var cmd = ref _indirectStaging[index];
        cmd.Count = (uint)dc.PrimitiveRange.IndexCount;
        cmd.InstanceCount = 1;
        cmd.FirstIndex = (uint)dc.PrimitiveRange.IndexOffset;
        cmd.BaseVertex = 0;
        cmd.BaseInstance = 0; // unused
    }

    private int GetOrCreateBoneSet(DrawCall dc)
    {
        var key = new BoneSetKey(dc.BoneMatrices!, dc.InvBoneMatrices!, dc.JointMap, dc.UseInvertedMatrix);

        if (_boneSetCache.TryGetValue(key, out int existingIndex))
            return existingIndex;

        int setIndex = _boneSetCount++;

        // Ensure bone staging buffer is large enough
        int requiredFloats = _boneSetCount * 256 * 16;
        if (requiredFloats > _boneDataStaging.Length)
        {
            int newSize = Math.Max(requiredFloats, _boneDataStaging.Length * 2);
            Array.Resize(ref _boneDataStaging, newSize);
            _boneDataIdentityFilled = 0; // Need to re-fill identity after resize
        }

        // Pre-fill new region with identity matrices (avoids per-set identity loop)
        if (requiredFloats > _boneDataIdentityFilled)
        {
            PreFillIdentity(_boneDataIdentityFilled, requiredFloats);
            _boneDataIdentityFilled = requiredFloats;
        }

        // Compute bone matrices (logic extracted from MeshRenderer.SetBoneMatricesFromJointMap)
        ComputeBoneMatrices(dc, setIndex);

        _boneSetCache[key] = setIndex;
        return setIndex;
    }

    private void PreFillIdentity(int fromFloat, int toFloat)
    {
        // Fill bone staging buffer with identity matrices (16 floats per matrix, stride=16)
        // Identity: [1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1]
        // First zero everything, then set diagonals
        Array.Clear(_boneDataStaging, fromFloat, toFloat - fromFloat);
        for (int off = fromFloat; off < toFloat; off += 16)
        {
            _boneDataStaging[off + 0] = 1;
            _boneDataStaging[off + 5] = 1;
            _boneDataStaging[off + 10] = 1;
            _boneDataStaging[off + 15] = 1;
        }
    }

    private void ComputeBoneMatrices(DrawCall dc, int setIndex)
    {
        var skeletonMatrices = dc.BoneMatrices!;
        var invBindPose = dc.InvBoneMatrices!;
        var jointMap = dc.JointMap;
        uint meshSkeletonJointsCount = dc.MeshSkeletonJointsCount;
        var blendJoints = dc.BlendJoints;
        bool useInverted = dc.UseInvertedMatrix;
        int skeletonBoneCount = skeletonMatrices.Length;

        System.Numerics.Matrix4x4 ComputeBoneMatrix(int jointId)
        {
            if (jointId < 0 || jointId >= skeletonBoneCount || jointId >= invBindPose.Length)
                return System.Numerics.Matrix4x4.Identity;
            if (useInverted)
                return invBindPose[jointId] * skeletonMatrices[jointId];
            return skeletonMatrices[jointId];
        }

        int baseOffset = setIndex * 256 * 16;
        int matrixCount = Math.Min(jointMap.Length, 256);

        for (int iJoint = 0; iJoint < matrixCount; iJoint++)
        {
            uint mappedJoint = jointMap[iJoint];
            System.Numerics.Matrix4x4 mat;

            if (mappedJoint < meshSkeletonJointsCount)
            {
                mat = ComputeBoneMatrix((int)mappedJoint);
            }
            else
            {
                int blendIndex = (int)(mappedJoint - meshSkeletonJointsCount);
                if (blendIndex >= 0 && blendIndex < blendJoints.Length)
                {
                    var blendJoint = blendJoints[blendIndex];
                    mat = new System.Numerics.Matrix4x4();
                    for (int j = 0; j < blendJoint.JointIds.Length; j++)
                    {
                        int jointId = (int)blendJoint.JointIds[j];
                        float weight = blendJoint.Weights[j];
                        var jointMat = ComputeBoneMatrix(jointId);
                        mat.M11 += jointMat.M11 * weight; mat.M12 += jointMat.M12 * weight;
                        mat.M13 += jointMat.M13 * weight; mat.M14 += jointMat.M14 * weight;
                        mat.M21 += jointMat.M21 * weight; mat.M22 += jointMat.M22 * weight;
                        mat.M23 += jointMat.M23 * weight; mat.M24 += jointMat.M24 * weight;
                        mat.M31 += jointMat.M31 * weight; mat.M32 += jointMat.M32 * weight;
                        mat.M33 += jointMat.M33 * weight; mat.M34 += jointMat.M34 * weight;
                        mat.M41 += jointMat.M41 * weight; mat.M42 += jointMat.M42 * weight;
                        mat.M43 += jointMat.M43 * weight; mat.M44 += jointMat.M44 * weight;
                    }
                }
                else
                {
                    mat = System.Numerics.Matrix4x4.Identity;
                }
            }

            // Write row-major (same as UBO path — GL interprets as column-major, matching uniform behavior)
            int off = baseOffset + iJoint * 16;
            _boneDataStaging[off + 0] = mat.M11; _boneDataStaging[off + 1] = mat.M12;
            _boneDataStaging[off + 2] = mat.M13; _boneDataStaging[off + 3] = mat.M14;
            _boneDataStaging[off + 4] = mat.M21; _boneDataStaging[off + 5] = mat.M22;
            _boneDataStaging[off + 6] = mat.M23; _boneDataStaging[off + 7] = mat.M24;
            _boneDataStaging[off + 8] = mat.M31; _boneDataStaging[off + 9] = mat.M32;
            _boneDataStaging[off + 10] = mat.M33; _boneDataStaging[off + 11] = mat.M34;
            _boneDataStaging[off + 12] = mat.M41; _boneDataStaging[off + 13] = mat.M42;
            _boneDataStaging[off + 14] = mat.M43; _boneDataStaging[off + 15] = mat.M44;
        }

        // Remaining slots already pre-filled with identity by PreFillIdentity()
    }

    private List<DrawBatch> BuildBatches(List<DrawCall> sortedDrawCalls, MeshRenderer meshRenderer)
    {
        var batches = new List<DrawBatch>();
        if (_drawCount == 0) return batches;

        int batchStart = 0;
        var firstDc = sortedDrawCalls[0];
        int firstVao = GetVaoForDraw(firstDc, meshRenderer);

        for (int i = 1; i <= _drawCount; i++)
        {
            bool breakBatch = (i == _drawCount);
            if (!breakBatch)
            {
                var dc = sortedDrawCalls[i];
                int vao = GetVaoForDraw(dc, meshRenderer);
                var prevDc = sortedDrawCalls[i - 1];

                breakBatch = vao != firstVao
                    || dc.BlendMode != prevDc.BlendMode
                    || dc.IsSecondaryLayer != prevDc.IsSecondaryLayer
                    || dc.DisableDepthWrite != prevDc.DisableDepthWrite
                    || dc.TextureId != prevDc.TextureId;
            }

            if (breakBatch)
            {
                var batchDc = sortedDrawCalls[batchStart];
                batches.Add(new DrawBatch
                {
                    FirstDrawIndex = batchStart,
                    DrawCount = i - batchStart,
                    VaoHandle = firstVao,
                    BlendMode = batchDc.BlendMode,
                    IsSecondaryLayer = batchDc.IsSecondaryLayer,
                    DisableDepthWrite = batchDc.DisableDepthWrite,
                    TextureId = batchDc.TextureId
                });

                if (i < _drawCount)
                {
                    batchStart = i;
                    firstDc = sortedDrawCalls[i];
                    firstVao = GetVaoForDraw(firstDc, meshRenderer);
                }
            }
        }

        return batches;
    }

    private static int GetVaoForDraw(DrawCall dc, MeshRenderer meshRenderer)
    {
        var gpuData = meshRenderer.GetMeshGpuData(dc.Mesh);
        return gpuData?.Vao ?? 0;
    }

    /// Bind the indirect buffer for MDI calls.
    public void BindIndirectBuffer()
    {
        GL.BindBuffer((BufferTarget)0x8F3F, _indirectBuffer);
    }

    /// Unbind the indirect buffer.
    public void UnbindIndirectBuffer()
    {
        GL.BindBuffer((BufferTarget)0x8F3F, 0);
    }

    public void Dispose()
    {
        if (!_initialized) return;
        GL.DeleteBuffer(_drawDataSsbo);
        GL.DeleteBuffer(_boneDataSsbo);
        GL.DeleteBuffer(_indirectBuffer);
        _initialized = false;
        GC.SuppressFinalize(this);
    }
}

/// Tracks GL state to skip redundant calls between draw batches.
public struct GLStateTracker
{
    private BlendMode _blendMode;
    private bool _depthMaskEnabled;
    private DepthFunction _depthFunc;
    private int _textureId;
    private bool _initialized;

    public void Reset()
    {
        _blendMode = (BlendMode)(-1);
        _depthMaskEnabled = true;
        _depthFunc = (DepthFunction)0;
        _textureId = -1;
        _initialized = true;
    }

    public void ApplyBlendMode(BlendMode mode)
    {
        if (_initialized && _blendMode == mode) return;
        _blendMode = mode;
        MaterialRenderHelper.ConfigureBlendState(mode);
    }

    public void ApplyDepthFunc(DepthFunction func)
    {
        if (_initialized && _depthFunc == func) return;
        _depthFunc = func;
        GL.DepthFunc(func);
    }

    public void ApplyDepthMask(bool enableWrite)
    {
        if (_initialized && _depthMaskEnabled == enableWrite) return;
        _depthMaskEnabled = enableWrite;
        GL.DepthMask(enableWrite);
    }

    public void ApplyTexture(int textureId, ShaderProgram shader)
    {
        if (_initialized && _textureId == textureId) return;
        _textureId = textureId;
        if (textureId != 0)
        {
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, textureId);
        }
        else
        {
            GL.BindTexture(TextureTarget.Texture2D, 0);
        }
    }
}
