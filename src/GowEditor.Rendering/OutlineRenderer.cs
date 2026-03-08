using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Rendering;

/// Renders outlines for selected objects using screen-space edge detection.
/// Uses a selection ID pass followed by post-process Sobel edge detection.
public class OutlineRenderer : IDisposable
{
    private ShaderProgram? _selectionIdShader;  // For selection ID pass
    private ShaderProgram? _postProcessShader;  // For edge detection and compositing
    private int _fullscreenVao;                 // Empty VAO for full-screen triangle
    private bool _fullscreenVaoInitialized;
    private readonly MeshRenderer _meshRenderer;
    private bool _disposed;

    // Skinning data (must be set before rendering skinned meshes)
    private System.Numerics.Matrix4x4[]? _boneMatrices;
    private System.Numerics.Matrix4x4[]? _invBindPose;
    private uint[]? _jointMap;
    private BlendJoint[]? _blendJoints;

    public OutlineRenderer(MeshRenderer meshRenderer)
    {
        _meshRenderer = meshRenderer;
    }

    /// Clear skinning data (for non-skinned meshes)
    public void ClearSkinningData()
    {
        _boneMatrices = null;
        _invBindPose = null;
        _jointMap = null;
        _blendJoints = null;
    }

    private void EnsureSelectionIdShader()
    {
        if (_selectionIdShader != null) return;

        var vertSource = LoadShaderSource("shaders/editor/selection_id.vert");
        var fragSource = LoadShaderSource("shaders/editor/selection_id.frag");
        _selectionIdShader = new ShaderProgram(vertSource, fragSource);

        // Bind UBOs to selection ID shader for skinning support
        _meshRenderer.BindUBOsToShader(_selectionIdShader);
    }

    private void EnsurePostProcessShader()
    {
        if (_postProcessShader != null) return;

        var vertSource = LoadShaderSource("shaders/editor/outline_post.vert");
        var fragSource = LoadShaderSource("shaders/editor/outline_post.frag");
        _postProcessShader = new ShaderProgram(vertSource, fragSource);
    }

    private void EnsureFullscreenVao()
    {
        if (_fullscreenVaoInitialized) return;

        // Create an empty VAO for the full-screen triangle
        // The vertex shader generates positions using gl_VertexID
        GL.GenVertexArrays(1, out _fullscreenVao);
        _fullscreenVaoInitialized = true;
    }

    private static string LoadShaderSource(string relativePath)
    {
        var fullPath = Path.Combine(AppContext.BaseDirectory, relativePath);
        if (File.Exists(fullPath))
        {
            return File.ReadAllText(fullPath);
        }

        throw new FileNotFoundException($"Shader not found: {fullPath}");
    }

    /// Render a mesh to the selection buffer with selection ID = 1.0
    public void RenderSelectionId(
        GowMesh mesh,
        Matrix4 modelTransform,
        Matrix4 viewMatrix,
        Matrix4 projectionMatrix,
        bool useSkinning = false)
    {
        if (mesh.MeshData == null) return;

        EnsureSelectionIdShader();
        if (_selectionIdShader == null) return;

        // Upload skinning data if available
        bool hasSkinning = useSkinning && _boneMatrices != null && _invBindPose != null && _jointMap != null;
        if (hasSkinning)
        {
            _meshRenderer.SetBoneMatricesFromJointMap(
                _selectionIdShader,
                _boneMatrices!,
                _invBindPose!,
                _jointMap!,
                0,
                _blendJoints ?? Array.Empty<BlendJoint>(),
                false);
        }

        _selectionIdShader.Use();
        _selectionIdShader.SetMatrix4("uProjection", projectionMatrix);
        _selectionIdShader.SetMatrix4("uView", viewMatrix);
        _selectionIdShader.SetMatrix4("uModel", modelTransform);
        _selectionIdShader.SetInt("uUseSkinning", hasSkinning ? 1 : 0);
        _selectionIdShader.SetFloat("uSelectionId", 1.0f);  // Selected = 1.0

        _meshRenderer.RenderMeshGeometryOnly(mesh);
    }

    /// Render a specific primitive to the selection buffer with proper skinning.
    public void RenderSelectionIdPrimitive(
        GowMesh mesh,
        MeshRenderer.PrimitiveRange primitiveRange,
        Matrix4 modelTransform,
        Matrix4 viewMatrix,
        Matrix4 projectionMatrix,
        System.Numerics.Matrix4x4[] boneMatrices,
        System.Numerics.Matrix4x4[] invBindPose,
        BlendJoint[] blendJoints)
    {
        if (mesh.MeshData == null) return;

        EnsureSelectionIdShader();
        if (_selectionIdShader == null) return;

        // Upload skinning data for this primitive's joint map
        bool hasSkinning = primitiveRange.JointMap.Length > 0;
        if (hasSkinning)
        {
            _meshRenderer.SetBoneMatricesFromJointMap(
                _selectionIdShader,
                boneMatrices,
                invBindPose,
                primitiveRange.JointMap,
                primitiveRange.MeshSkeletonJointsCount,
                blendJoints,
                primitiveRange.UseInvertedMatrix);
        }

        _selectionIdShader.Use();
        _selectionIdShader.SetMatrix4("uProjection", projectionMatrix);
        _selectionIdShader.SetMatrix4("uView", viewMatrix);
        _selectionIdShader.SetMatrix4("uModel", modelTransform);
        _selectionIdShader.SetInt("uUseSkinning", hasSkinning ? 1 : 0);
        _selectionIdShader.SetFloat("uSelectionId", 1.0f);  // Selected = 1.0

        _meshRenderer.RenderPrimitiveGeometryOnly(mesh, primitiveRange);
    }

    /// Apply the post-process outline effect using edge detection.
    /// Reads from the color and selection textures, writes back to the main framebuffer.
    public void ApplyOutlinePostProcess(
        int mainFramebuffer,
        int colorTexture,
        int selectionTexture,
        int width,
        int height,
        Vector4 outlineColor,
        float outlineWidth)
    {
        EnsurePostProcessShader();
        EnsureFullscreenVao();

        if (_postProcessShader == null) return;

        // Bind main framebuffer for output
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, mainFramebuffer);
        GL.Viewport(0, 0, width, height);

        // Disable depth testing for full-screen pass
        GL.Disable(EnableCap.DepthTest);

        // Bind textures
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, colorTexture);
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, selectionTexture);

        _postProcessShader.Use();
        _postProcessShader.SetInt("uColorTexture", 0);
        _postProcessShader.SetInt("uSelectionTexture", 1);
        _postProcessShader.SetVector2("uTexelSize", new Vector2(1.0f / width, 1.0f / height));
        _postProcessShader.SetVector4("uOutlineColor", outlineColor);
        _postProcessShader.SetFloat("uOutlineWidth", outlineWidth);

        // Draw full-screen triangle
        GL.BindVertexArray(_fullscreenVao);
        GL.DrawArrays(PrimitiveType.Triangles, 0, 3);
        GL.BindVertexArray(0);

        // Restore depth testing
        GL.Enable(EnableCap.DepthTest);

        // Unbind textures
        GL.ActiveTexture(TextureUnit.Texture1);
        GL.BindTexture(TextureTarget.Texture2D, 0);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _selectionIdShader?.Dispose();
        _postProcessShader?.Dispose();
        if (_fullscreenVaoInitialized)
        {
            GL.DeleteVertexArray(_fullscreenVao);
        }
        GC.SuppressFinalize(this);
    }
}
