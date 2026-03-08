using System.Numerics;

namespace GowEditor.Core.Import;

public class GltfImportData
{
    public List<GltfMeshData> Meshes { get; set; } = new();
    public List<GltfMaterialData> Materials { get; set; } = new();
    public List<GltfTextureData> Textures { get; set; } = new();
    public List<GltfNodeData> Nodes { get; set; } = new();
    public List<GltfSkinData> Skins { get; set; } = new();
    public string SourcePath { get; set; } = "";
}

public class GltfMeshData
{
    public string Name { get; set; } = "";
    public List<GltfPrimitiveData> Primitives { get; set; } = new();
}

public class GltfPrimitiveData
{
    public Vector3[] Positions { get; set; } = Array.Empty<Vector3>();
    public Vector3[] Normals { get; set; } = Array.Empty<Vector3>();
    public Vector2[] UVs { get; set; } = Array.Empty<Vector2>();
    public Vector4[] Colors { get; set; } = Array.Empty<Vector4>();    // [vertexCount] from COLOR_0
    public int[] Indices { get; set; } = Array.Empty<int>();
    public int MaterialIndex { get; set; } = -1;
    public int[][] JointIndices { get; set; } = Array.Empty<int[]>();   // [vertexCount][4] from JOINTS_0
    public float[][] JointWeights { get; set; } = Array.Empty<float[]>(); // [vertexCount][4] from WEIGHTS_0
}

public class GltfMaterialData
{
    public string Name { get; set; } = "";
    public Vector4 BaseColor { get; set; } = Vector4.One;
    public float Roughness { get; set; } = 1.0f;
    public Vector3 EmissiveColor { get; set; } = Vector3.Zero;
    public int TextureIndex { get; set; } = -1;
    public GltfAlphaMode AlphaMode { get; set; } = GltfAlphaMode.Opaque;
}

public enum GltfAlphaMode
{
    Opaque,
    Mask,
    Blend,
}

public class GltfTextureData
{
    public string Name { get; set; } = "";
    public byte[] PixelsRGBA { get; set; } = Array.Empty<byte>();
    public int Width { get; set; }
    public int Height { get; set; }
}

public class GltfNodeData
{
    public string Name { get; set; } = "";
    public int ParentIndex { get; set; } = -1;
    public int[] ChildIndices { get; set; } = Array.Empty<int>();
    public Vector3 Translation { get; set; } = Vector3.Zero;
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public Vector3 Scale { get; set; } = Vector3.One;
    public int SkinIndex { get; set; } = -1;
    public int MeshIndex { get; set; } = -1;
}

public class GltfSkinData
{
    public string Name { get; set; } = "";
    public int[] JointNodeIndices { get; set; } = Array.Empty<int>();
    public Matrix4x4[] InverseBindMatrices { get; set; } = Array.Empty<Matrix4x4>();
}

public enum TextureImportMode
{
    Palette256,
    Direct32bpp,
}
