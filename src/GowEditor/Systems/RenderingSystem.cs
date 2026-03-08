using GowEditor.Rendering;
using GowEditor.Rendering.Core;
using GowEditor.Systems.Scene;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Systems;

/// Rendering options for a scene
public class RenderOptions
{
    public bool ShowGrid { get; set; } = true;
    public bool ShowWireframe { get; set; } = false;
    public bool EnableTextures { get; set; } = true;
    public bool ShowOutlines { get; set; } = true;
    public int DebugMode { get; set; } = 0;
    public Vector4 WireframeColor { get; set; } = new Vector4(0.0f, 1.0f, 0.0f, 1.0f);
}

/// Coordinates rendering for an editor tab.
/// Manages shaders, mesh renderer, texture manager, and renders scenes.
public class RenderingSystem : IDisposable
{
    private ShaderProgram? _shader;
    private MeshRenderer? _meshRenderer;
    private TextureManager? _textureManager;
    private LineBatcher? _lineBatcher;
    private OutlineRenderer? _outlineRenderer;
    private bool _initialized;
    private bool _ownsSharedResources;

    public ShaderProgram? Shader => _shader;
    public TextureManager? TextureManager => _textureManager;

    public void Initialize(SharedRenderResources? shared = null)
    {
        if (_initialized) return;

        if (shared != null)
        {
            _shader = shared.MeshShader;
            _meshRenderer = shared.MeshRenderer;
            _textureManager = shared.TextureManager;
            _ownsSharedResources = false;
        }
        else
        {
            var shaderPath = Path.Combine(AppContext.BaseDirectory, "shaders");
            _shader = ShaderProgram.FromFiles(
                Path.Combine(shaderPath, "mesh/unified.vert"),
                Path.Combine(shaderPath, "mesh/unified.frag"));
            _meshRenderer = new MeshRenderer();
            _textureManager = new TextureManager();
            _ownsSharedResources = true;
        }

        _lineBatcher = new LineBatcher();
        _outlineRenderer = new OutlineRenderer(_meshRenderer);

        _initialized = true;
    }

    /// Render scene using DrawCallCollector for proper GOW rendering order.
    /// Iterates scene objects, collects draw calls, then executes them.
    public void RenderSceneWithDrawCalls(EditorViewport viewport, EditorScene scene, EditorCamera camera,
        DrawCallCollector collector, RenderOptions options)
    {
        if (!_initialized || _shader == null || _meshRenderer == null || _textureManager == null)
            return;

        var projection = camera.GetProjectionMatrix(viewport.Width, viewport.Height);
        var view = camera.GetViewMatrix();

        if (options.ShowGrid && scene.Grid != null)
        {
            scene.Grid.Render(projection, view);
        }

        // Collect draw calls from scene objects
        collector.Clear();
        foreach (var obj in scene.GetVisibleObjects())
        {
            if (obj is IRenderableSceneObject renderable)
            {
                renderable.CollectDrawCalls(collector, _meshRenderer, _textureManager);
            }
        }

        _shader.Use();

        // Execute collected draw calls with proper layer/sublayer ordering
        var layerVisibility = new LayerVisibilitySettings();
        collector.Execute(_meshRenderer, _shader, view, projection, layerVisibility);

        // Wireframe overlay pass
        if (options.ShowWireframe)
        {
            _shader.Use();
            _shader.SetMatrix4("uProjection", projection);
            _shader.SetMatrix4("uView", view);

            GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Line);
            GL.LineWidth(2.0f);
            GL.PolygonOffset(-1.0f, -1.0f);
            GL.Enable(EnableCap.PolygonOffsetLine);
            _shader.SetInt("uHasTexture", 0);
            _shader.SetInt("uUseSkinning", 0);
            _shader.SetVector4("uColor", options.WireframeColor);

            foreach (var obj in scene.GetVisibleObjects())
            {
                if (obj is IRenderableSceneObject renderable)
                {
                    RenderWireframe(renderable);
                }
            }

            GL.Disable(EnableCap.PolygonOffsetLine);
            GL.PolygonMode(TriangleFace.FrontAndBack, PolygonMode.Fill);
        }

        // Reset state
        GL.Disable(EnableCap.Blend);
        GL.DepthMask(true);
    }

    private void RenderWireframe(IRenderableSceneObject obj)
    {
        if (_shader == null || _meshRenderer == null) return;

        if (obj is ModelSceneObject modelObj)
        {
            foreach (var mesh in modelObj.Model.Meshes)
            {
                if (mesh?.MeshData == null) continue;
                _meshRenderer.RenderMesh(mesh, modelObj.Transform, _shader);
            }
        }
        else if (obj is MeshSceneObject meshObj)
        {
            if (meshObj.Mesh?.MeshData == null) return;
            _meshRenderer.RenderMesh(meshObj.Mesh, meshObj.Transform, _shader);
        }
    }

    public void Dispose()
    {
        if (_ownsSharedResources)
        {
            _shader?.Dispose();
            _meshRenderer?.Dispose();
            _textureManager?.Dispose();
        }
        _lineBatcher?.Dispose();
        _outlineRenderer?.Dispose();

        _shader = null;
        _meshRenderer = null;
        _textureManager = null;
        _lineBatcher = null;
        _outlineRenderer = null;
        _initialized = false;

        GC.SuppressFinalize(this);
    }
}
