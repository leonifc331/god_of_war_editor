using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Rendering;

/// Renders God of War MESH resources using OpenGL
/// Optimized with UBOs for bone matrices.
public class MeshRenderer : IDisposable
{
    private readonly Dictionary<Guid, MeshGpuData> _meshCache = new();

    // UBOs for bone matrices - single upload instead of 256+ uniform calls
    private int _boneUbo;
    private int _invBoneUbo;
    private bool _ubosInitialized;

    // Pre-allocated buffer to avoid allocations every frame (256 matrices * 16 floats)
    private readonly float[] _boneMatrixBuffer = new float[256 * 16];
    // UBO binding points
    private const int BoneMatricesBinding = 0;
    private const int InvBoneMatricesBinding = 1;

    private void InitializeUBOs()
    {
        if (_ubosInitialized) return;

        // Create UBO for bone matrices
        GL.GenBuffers(1, out _boneUbo);
        GL.BindBuffer(BufferTarget.UniformBuffer, _boneUbo);
        GL.BufferData(BufferTarget.UniformBuffer, 256 * 64, IntPtr.Zero, BufferUsageHint.DynamicDraw);

        // Create UBO for inverse bone matrices
        GL.GenBuffers(1, out _invBoneUbo);
        GL.BindBuffer(BufferTarget.UniformBuffer, _invBoneUbo);
        GL.BufferData(BufferTarget.UniformBuffer, 256 * 64, IntPtr.Zero, BufferUsageHint.DynamicDraw);

        GL.BindBuffer(BufferTarget.UniformBuffer, 0);
        _ubosInitialized = true;
    }

    /// Binds the bone matrix UBOs to a shader program.
    /// Call this once when the shader is first used.
    public void BindUBOsToShader(ShaderProgram shader)
    {
        InitializeUBOs();

        // Get UBO block indices
        int boneBlockIndex = GL.GetUniformBlockIndex(shader.Handle, "BoneMatrices");
        int invBoneBlockIndex = GL.GetUniformBlockIndex(shader.Handle, "InvBoneMatrices");

        // Bind UBO blocks to binding points
        if (boneBlockIndex != -1)
        {
            GL.UniformBlockBinding(shader.Handle, boneBlockIndex, BoneMatricesBinding);
        }
        if (invBoneBlockIndex != -1)
        {
            GL.UniformBlockBinding(shader.Handle, invBoneBlockIndex, InvBoneMatricesBinding);
        }

        // Bind UBOs to binding points
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, BoneMatricesBinding, _boneUbo);
        GL.BindBufferBase(BufferRangeTarget.UniformBuffer, InvBoneMatricesBinding, _invBoneUbo);
    }

    /// Sets bone matrices for skinning using Go-style approach:
    /// - Iterates through jointMap
    /// - For each local index, looks up the mapped skeleton/blend joint
    /// - Fills matrix buffer at LOCAL positions (0, 1, 2...)
    /// - Uploads only jointMap.Length matrices
    /// Vertices store LOCAL joint indices (0, 1, 2...) that index into this buffer
    public void SetBoneMatricesFromJointMap(
        ShaderProgram shader,
        System.Numerics.Matrix4x4[] skeletonMatrices,
        System.Numerics.Matrix4x4[] invBindPose,
        uint[] jointMap,
        uint meshSkeletonJointsCount,
        BlendJoint[] blendJoints,
        bool useInvertedMatrix)
    {
        InitializeUBOs();

        int skeletonBoneCount = skeletonMatrices.Length;

        // Helper to compute bone matrix with optional InvBindPose multiplication
        System.Numerics.Matrix4x4 ComputeBoneMatrix(int jointId)
        {
            if (jointId < 0 || jointId >= skeletonBoneCount || jointId >= invBindPose.Length)
                return System.Numerics.Matrix4x4.Identity;

            if (useInvertedMatrix)
            {
                // Go: glRenderJoints[j] = joint.ObjectToJoint.Mul4(joint.BindToJointMat)
                // Due to matrix transpose during file read (column-major file to row-major C#),
                // we need reversed multiplication order to get equivalent result
                var inv = invBindPose[jointId];
                var world = skeletonMatrices[jointId];
                return inv * world;
            }
            else
            {
                return skeletonMatrices[jointId];
            }
        }

        // Helper to write matrix to buffer in ROW-MAJOR order
        void WriteMatrix(int index, System.Numerics.Matrix4x4 mat)
        {
            if (index < 0 || index >= 256) return;
            int offset = index * 16;
            _boneMatrixBuffer[offset + 0] = mat.M11;
            _boneMatrixBuffer[offset + 1] = mat.M12;
            _boneMatrixBuffer[offset + 2] = mat.M13;
            _boneMatrixBuffer[offset + 3] = mat.M14;
            _boneMatrixBuffer[offset + 4] = mat.M21;
            _boneMatrixBuffer[offset + 5] = mat.M22;
            _boneMatrixBuffer[offset + 6] = mat.M23;
            _boneMatrixBuffer[offset + 7] = mat.M24;
            _boneMatrixBuffer[offset + 8] = mat.M31;
            _boneMatrixBuffer[offset + 9] = mat.M32;
            _boneMatrixBuffer[offset + 10] = mat.M33;
            _boneMatrixBuffer[offset + 11] = mat.M34;
            _boneMatrixBuffer[offset + 12] = mat.M41;
            _boneMatrixBuffer[offset + 13] = mat.M42;
            _boneMatrixBuffer[offset + 14] = mat.M43;
            _boneMatrixBuffer[offset + 15] = mat.M44;
        }

        int matrixCount = Math.Min(jointMap.Length, 256);

        for (int iJoint = 0; iJoint < matrixCount; iJoint++)
        {
            uint mappedJoint = jointMap[iJoint];

            if (mappedJoint < meshSkeletonJointsCount)
            {
                // Regular skeleton joint
                var mat = ComputeBoneMatrix((int)mappedJoint);
                WriteMatrix(iJoint, mat);
            }
            else
            {
                // Blend joint
                int blendIndex = (int)(mappedJoint - meshSkeletonJointsCount);
                if (blendIndex >= 0 && blendIndex < blendJoints.Length)
                {
                    var blendJoint = blendJoints[blendIndex];
                    var blendedMat = new System.Numerics.Matrix4x4();

                    for (int j = 0; j < blendJoint.JointIds.Length; j++)
                    {
                        int jointId = (int)blendJoint.JointIds[j];
                        float weight = blendJoint.Weights[j];
                        var jointMat = ComputeBoneMatrix(jointId);

                        blendedMat.M11 += jointMat.M11 * weight;
                        blendedMat.M12 += jointMat.M12 * weight;
                        blendedMat.M13 += jointMat.M13 * weight;
                        blendedMat.M14 += jointMat.M14 * weight;
                        blendedMat.M21 += jointMat.M21 * weight;
                        blendedMat.M22 += jointMat.M22 * weight;
                        blendedMat.M23 += jointMat.M23 * weight;
                        blendedMat.M24 += jointMat.M24 * weight;
                        blendedMat.M31 += jointMat.M31 * weight;
                        blendedMat.M32 += jointMat.M32 * weight;
                        blendedMat.M33 += jointMat.M33 * weight;
                        blendedMat.M34 += jointMat.M34 * weight;
                        blendedMat.M41 += jointMat.M41 * weight;
                        blendedMat.M42 += jointMat.M42 * weight;
                        blendedMat.M43 += jointMat.M43 * weight;
                        blendedMat.M44 += jointMat.M44 * weight;
                    }
                    WriteMatrix(iJoint, blendedMat);
                }
                else
                {
                    WriteMatrix(iJoint, System.Numerics.Matrix4x4.Identity);
                }
            }
        }

        GL.BindBuffer(BufferTarget.UniformBuffer, _boneUbo);
        GL.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, matrixCount * 64, _boneMatrixBuffer);

        shader.Use();
        shader.SetInt("uUseSkinning", 1);
    }

    public void RenderMesh(GowMesh mesh, Matrix4 transform, ShaderProgram shader)
    {
        if (mesh.MeshData == null) return;

        // Get or create GPU data for this mesh
        if (!_meshCache.TryGetValue(mesh.Id, out var gpuData))
        {
            gpuData = UploadMeshToGpu(mesh);
            _meshCache[mesh.Id] = gpuData;
        }

        if (gpuData.VertexCount == 0) return;

        shader.SetMatrix4("uModel", transform);
        // Note: uColor and uHasTexture should be set by caller before calling RenderMesh

        GL.BindVertexArray(gpuData.Vao);

        int triangleCount = 0;
        if (gpuData.IndexCount > 0)
        {
            GL.DrawElements(PrimitiveType.Triangles, gpuData.IndexCount, DrawElementsType.UnsignedInt, 0);
            triangleCount = gpuData.IndexCount / 3;
        }
        else
        {
            GL.DrawArrays(PrimitiveType.Triangles, 0, gpuData.VertexCount);
            triangleCount = gpuData.VertexCount / 3;
        }

        GL.BindVertexArray(0);
    }

    public MeshGpuData UploadMeshToGpu(GowMesh mesh)
    {
        var data = new MeshGpuData();

        // Pre-calculate total counts for capacity allocation
        int totalVertices = 0;
        int totalIndices = 0;
        foreach (var part in mesh.MeshData.Parts)
        {
            foreach (var group in part.Groups)
            {
                foreach (var obj in group.Primitives)
                {
                    totalVertices += obj.Vertices.Length;
                    totalIndices += obj.Indices?.Length ?? 0;
                }
            }
        }

        // Pre-allocate with known capacity
        var positions = new List<Vector3>(totalVertices);
        var normals = new List<Vector3>(totalVertices);
        var uvs0 = new List<Vector2>(totalVertices);
        var uvs1 = new List<Vector2>(totalVertices);
        var colors = new List<Vector4>(totalVertices);
        var indices = new List<int>(totalIndices);

        int vertexOffset = 0;
        int partIndex = 0;

        foreach (var part in mesh.MeshData.Parts)
        {
            int groupIndex = 0;
            foreach (var group in part.Groups)
            {
                int primIndex = 0;
                foreach (var obj in group.Primitives)
                {
                    int primitiveStartIndex = indices.Count;
                    int currentPartIndex = partIndex;

                    // Add vertices
                    foreach (var vertex in obj.Vertices)
                    {
                        positions.Add(new Vector3(
                            vertex.Position.X,
                            vertex.Position.Y,
                            vertex.Position.Z
                        ));
                    }

                    // Add normals (or default if not available)
                    if (obj.Normals.Length > 0)
                    {
                        foreach (var normal in obj.Normals)
                        {
                            normals.Add(new Vector3(normal.X, normal.Y, normal.Z));
                        }
                    }
                    else
                    {
                        // Default normals
                        for (int i = 0; i < obj.Vertices.Length; i++)
                        {
                            normals.Add(Vector3.UnitY);
                        }
                    }

                    // Add UVs for 2 layers (GOW uses max 2 UV layers)
                    for (int vertIdx = 0; vertIdx < obj.Vertices.Length; vertIdx++)
                    {
                        // Layer 0
                        if (obj.UVs.Length > 0 && obj.UVs[0].Length > vertIdx)
                            uvs0.Add(new Vector2(obj.UVs[0][vertIdx].X, obj.UVs[0][vertIdx].Y));
                        else
                            uvs0.Add(Vector2.Zero);

                        // Layer 1
                        if (obj.UVs.Length > 1 && obj.UVs[1].Length > vertIdx)
                            uvs1.Add(new Vector2(obj.UVs[1][vertIdx].X, obj.UVs[1][vertIdx].Y));
                        else if (obj.UVs.Length > 0 && obj.UVs[0].Length > vertIdx)
                            uvs1.Add(new Vector2(obj.UVs[0][vertIdx].X, obj.UVs[0][vertIdx].Y)); // Fall back to layer 0
                        else
                            uvs1.Add(Vector2.Zero);
                    }

                    // Add colors (first layer or default white)
                    if (obj.Colors.Length > 0 && obj.Colors[0].Length > 0)
                    {
                        foreach (var color in obj.Colors[0])
                        {
                            colors.Add(new Vector4(color.X, color.Y, color.Z, color.W));
                        }
                    }
                    else
                    {
                        for (int i = 0; i < obj.Vertices.Length; i++)
                        {
                            colors.Add(Vector4.One);
                        }
                    }

                    // Add indices with offset and validation
                    if (obj.Indices != null && obj.Indices.Length > 0)
                    {
                        foreach (var index in obj.Indices)
                        {
                            // Validate index is within bounds
                            if (index >= 0 && index < obj.Vertices.Length)
                            {
                                indices.Add(vertexOffset + index);
                            }
                            else
                            {
                                // Invalid index - skip it
                                Console.WriteLine($"Warning: Invalid index {index} (vertex count: {obj.Vertices.Length})");
                            }
                        }
                    }

                    // Record this primitive's range
                    int primitiveIndexCount = indices.Count - primitiveStartIndex;
                    if (primitiveIndexCount > 0)
                    {
                        // For multi-instance prims with different JointMaps (Pattern A: multi-parent placement),
                        // emit one PrimitiveRange per instance so each renders at a different skeleton joint.
                        bool jointMapsDiffer = false;
                        if (obj.JointMaps.Length > 1)
                        {
                            var first = obj.JointMaps[0];
                            for (int i = 1; i < obj.JointMaps.Length; i++)
                            {
                                if (!first.SequenceEqual(obj.JointMaps[i])) { jointMapsDiffer = true; break; }
                            }
                        }

                        if (jointMapsDiffer)
                        {
                            for (int inst = 0; inst < obj.JointMaps.Length; inst++)
                            {
                                data.PrimitiveRanges.Add(new PrimitiveRange
                                {
                                    IndexOffset = primitiveStartIndex,
                                    IndexCount = primitiveIndexCount,
                                    MaterialId = obj._uMaterialID,
                                    UseInvertedMatrix = obj.UseInvertedMatrix,
                                    JointMap = obj.JointMaps[inst],
                                    MeshSkeletonJointsCount = mesh.MeshData.SkeletonJointsCount,
                                    StageToUVLayerMapping = obj.StageToUVLayerMapping,
                                    PartIndex = currentPartIndex,
                                    GroupIndex = groupIndex,
                                    PrimitiveIndex = primIndex
                                });
                            }
                        }
                        else
                        {
                            var jointMap = obj.JointMaps.Length > 0 ? obj.JointMaps[0] : Array.Empty<uint>();
                            data.PrimitiveRanges.Add(new PrimitiveRange
                            {
                                IndexOffset = primitiveStartIndex,
                                IndexCount = primitiveIndexCount,
                                MaterialId = obj._uMaterialID,
                                UseInvertedMatrix = obj.UseInvertedMatrix,
                                JointMap = jointMap,
                                MeshSkeletonJointsCount = mesh.MeshData.SkeletonJointsCount,
                                StageToUVLayerMapping = obj.StageToUVLayerMapping,
                                PartIndex = currentPartIndex,
                                GroupIndex = groupIndex,
                                PrimitiveIndex = primIndex
                            });
                        }
                    }

                    vertexOffset += obj.Vertices.Length;
                    primIndex++;
                }
                groupIndex++;
            }
            partIndex++;
        }

        if (positions.Count == 0) return data;

        // Collect bone data from vertices (pre-allocated)
        var boneIndices = new List<Vector2>(totalVertices);
        var boneWeights = new List<float>(totalVertices);

        foreach (var part in mesh.MeshData.Parts)
        {
            foreach (var group in part.Groups)
            {
                foreach (var obj in group.Primitives)
                {
                    foreach (var vertex in obj.Vertices)
                    {
                        boneIndices.Add(new Vector2(vertex.JointIndex1, vertex.JointIndex2));
                        boneWeights.Add(vertex.Weight);
                    }
                }
            }
        }

        // Create interleaved vertex buffer with skinning data and 2 UV layers
        // Layout: position(3) + normal(3) + uv0(2) + uv1(2) + color(4) + boneIndices(2) + boneWeight(1) = 17 floats
        var vertexData = new List<float>(positions.Count * 17);
        for (int i = 0; i < positions.Count; i++)
        {
            // Position (location 0)
            vertexData.Add(positions[i].X);
            vertexData.Add(positions[i].Y);
            vertexData.Add(positions[i].Z);

            // Normal (location 1)
            if (i < normals.Count)
            {
                vertexData.Add(normals[i].X);
                vertexData.Add(normals[i].Y);
                vertexData.Add(normals[i].Z);
            }
            else
            {
                vertexData.Add(0);
                vertexData.Add(1);
                vertexData.Add(0);
            }

            // UV Layer 0 (location 2)
            vertexData.Add(i < uvs0.Count ? uvs0[i].X : 0);
            vertexData.Add(i < uvs0.Count ? uvs0[i].Y : 0);

            // UV Layer 1 (location 7)
            vertexData.Add(i < uvs1.Count ? uvs1[i].X : 0);
            vertexData.Add(i < uvs1.Count ? uvs1[i].Y : 0);

            // Color (location 3)
            if (i < colors.Count)
            {
                vertexData.Add(colors[i].X);
                vertexData.Add(colors[i].Y);
                vertexData.Add(colors[i].Z);
                vertexData.Add(colors[i].W);
            }
            else
            {
                vertexData.Add(1);
                vertexData.Add(1);
                vertexData.Add(1);
                vertexData.Add(1);
            }

            // Bone indices (location 4: vec2)
            if (i < boneIndices.Count)
            {
                vertexData.Add(boneIndices[i].X);
                vertexData.Add(boneIndices[i].Y);
            }
            else
            {
                vertexData.Add(0);
                vertexData.Add(0);
            }

            // Bone weight (location 5: float)
            if (i < boneWeights.Count)
            {
                vertexData.Add(boneWeights[i]);
            }
            else
            {
                vertexData.Add(0);
            }
        }

        // Create VAO
        GL.GenVertexArrays(1, out int vao);
        GL.BindVertexArray(vao);

        // Create VBO
        GL.GenBuffers(1, out int vbo);
        GL.BindBuffer(BufferTarget.ArrayBuffer, vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertexData.Count * sizeof(float),
            vertexData.ToArray(), BufferUsageHint.StaticDraw);

        // Vertex layout stride: 17 floats
        // position(3) + normal(3) + uv0(2) + uv1(2) + color(4) + boneIndices(2) + boneWeight(1)
        int stride = 17 * sizeof(float);

        // Position attribute (location = 0)
        GL.EnableVertexAttribArray(0);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, 0);

        // Normal attribute (location = 1)
        GL.EnableVertexAttribArray(1);
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, 3 * sizeof(float));

        // UV Layer 0 attribute (location = 2)
        GL.EnableVertexAttribArray(2);
        GL.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, 6 * sizeof(float));

        // UV Layer 1 attribute (location = 7)
        GL.EnableVertexAttribArray(7);
        GL.VertexAttribPointer(7, 2, VertexAttribPointerType.Float, false, stride, 8 * sizeof(float));

        // Color attribute (location = 3)
        GL.EnableVertexAttribArray(3);
        GL.VertexAttribPointer(3, 4, VertexAttribPointerType.Float, false, stride, 10 * sizeof(float));

        // Bone indices attribute (location = 4)
        GL.EnableVertexAttribArray(4);
        GL.VertexAttribPointer(4, 2, VertexAttribPointerType.Float, false, stride, 14 * sizeof(float));

        // Bone weight attribute (location = 5)
        GL.EnableVertexAttribArray(5);
        GL.VertexAttribPointer(5, 1, VertexAttribPointerType.Float, false, stride, 16 * sizeof(float));

        // Create EBO if we have indices
        int ebo = 0;
        if (indices.Count > 0)
        {
            GL.GenBuffers(1, out ebo);
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, ebo);
            GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Count * sizeof(int),
                indices.ToArray(), BufferUsageHint.StaticDraw);
        }

        GL.BindVertexArray(0);

        data.Vao = vao;
        data.Vbo = vbo;
        data.Ebo = ebo;
        data.VertexCount = positions.Count;
        data.IndexCount = indices.Count;

        return data;
    }

    /// Get primitive ranges for a mesh (for per-primitive material rendering)
    public List<PrimitiveRange>? GetPrimitiveRanges(GowMesh mesh)
    {
        if (_meshCache.TryGetValue(mesh.Id, out var gpuData))
        {
            return gpuData.PrimitiveRanges;
        }
        return null;
    }

    /// Render mesh geometry only (no shader setup, for outline/stencil passes).
    /// Assumes shader is already bound and uniforms set.
    public void RenderMeshGeometryOnly(GowMesh mesh)
    {
        if (mesh.MeshData == null) return;

        // Get or create GPU data for this mesh
        if (!_meshCache.TryGetValue(mesh.Id, out var gpuData))
        {
            gpuData = UploadMeshToGpu(mesh);
            _meshCache[mesh.Id] = gpuData;
        }

        if (gpuData.VertexCount == 0) return;

        GL.BindVertexArray(gpuData.Vao);

        if (gpuData.IndexCount > 0)
        {
            GL.DrawElements(PrimitiveType.Triangles, gpuData.IndexCount, DrawElementsType.UnsignedInt, 0);
        }
        else
        {
            GL.DrawArrays(PrimitiveType.Triangles, 0, gpuData.VertexCount);
        }

        GL.BindVertexArray(0);
    }

    /// Render a specific primitive's geometry only (no shader setup).
    /// Assumes shader is already bound and uniforms set.
    public void RenderPrimitiveGeometryOnly(GowMesh mesh, PrimitiveRange range)
    {
        if (!_meshCache.TryGetValue(mesh.Id, out var gpuData))
        {
            gpuData = UploadMeshToGpu(mesh);
            _meshCache[mesh.Id] = gpuData;
        }

        if (gpuData.VertexCount == 0 || range.IndexCount == 0) return;

        GL.BindVertexArray(gpuData.Vao);

        IntPtr offset = new IntPtr(range.IndexOffset * sizeof(int));
        GL.DrawElements(PrimitiveType.Triangles, range.IndexCount, DrawElementsType.UnsignedInt, offset);

        GL.BindVertexArray(0);
    }

    public void Dispose()
    {
        foreach (var data in _meshCache.Values)
        {
            data.Dispose();
        }
        _meshCache.Clear();

        if (_ubosInitialized)
        {
            GL.DeleteBuffer(_boneUbo);
            GL.DeleteBuffer(_invBoneUbo);
            _ubosInitialized = false;
        }

        GC.SuppressFinalize(this);
    }

    public class PrimitiveRange
    {
        public int IndexOffset;      // Offset in index buffer (in indices, not bytes)
        public int IndexCount;       // Number of indices for this primitive
        public ushort MaterialId;    // Material index for this primitive
        public bool UseInvertedMatrix; // Whether this primitive uses inverted bone matrices
        public uint[] JointMap = Array.Empty<uint>(); // Maps local joint indices to skeleton/blend joint indices
        public uint MeshSkeletonJointsCount; // Threshold for skeleton vs blend joints
        public StageToUVMapping StageToUVLayerMapping; // Maps stage index (0-3) to UV layer index
        public int PartIndex;        // Which mesh part this primitive belongs to
        public int GroupIndex;       // Which LOD group within the part
        public int PrimitiveIndex;   // Which primitive within the group
    }

    public class MeshGpuData : IDisposable
    {
        public int Vao;
        public int Vbo;
        public int Ebo;
        public int VertexCount;
        public int IndexCount;
        public List<PrimitiveRange> PrimitiveRanges = new(); // Track each primitive's range

        public void Dispose()
        {
            if (Vao != 0) GL.DeleteVertexArray(Vao);
            if (Vbo != 0) GL.DeleteBuffer(Vbo);
            if (Ebo != 0) GL.DeleteBuffer(Ebo);
        }
    }

    public MeshGpuData? GetMeshGpuData(GowMesh mesh)
    {
        if (mesh.MeshData == null) return null;
        _meshCache.TryGetValue(mesh.Id, out var gpuData);
        return gpuData;
    }

    public MeshGpuData? GetOrUploadMesh(GowMesh mesh)
    {
        if (mesh.MeshData == null) return null;

        if (_meshCache.TryGetValue(mesh.Id, out var gpuData))
        {
            if (mesh.GeometryDirty)
            {
                gpuData.Dispose();
                gpuData = UploadMeshToGpu(mesh);
                _meshCache[mesh.Id] = gpuData;
                mesh.GeometryDirty = false;
            }
        }
        else
        {
            gpuData = UploadMeshToGpu(mesh);
            _meshCache[mesh.Id] = gpuData;
            mesh.GeometryDirty = false;
        }

        return gpuData;
    }
}
