namespace GowEditor.Rendering;

public class SharedRenderResources : IDisposable
{
    public TextureManager TextureManager { get; }
    public MeshRenderer MeshRenderer { get; }
    public ShaderProgram MeshShader { get; }

    public SharedRenderResources()
    {
        var shaderPath = Path.Combine(AppContext.BaseDirectory, "shaders");
        MeshShader = ShaderProgram.FromFiles(
            Path.Combine(shaderPath, "mesh/unified.vert"),
            Path.Combine(shaderPath, "mesh/unified.frag"));
        MeshRenderer = new MeshRenderer();
        TextureManager = new TextureManager();
    }

    public void Dispose()
    {
        MeshShader.Dispose();
        MeshRenderer.Dispose();
        TextureManager.Dispose();
        GC.SuppressFinalize(this);
    }
}
