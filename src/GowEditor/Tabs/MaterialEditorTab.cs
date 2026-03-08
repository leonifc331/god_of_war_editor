using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Editors;
using GowEditor.Rendering;
using GowEditor.Rendering.Core;
using GowEditor.Systems;
using GowEditor.UI;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Tabs;

/// Preview mesh type for material preview
public enum PreviewMeshType { Sphere, Cube, Plane }

/// Editor tab for viewing and editing materials in a WAD.
/// Shows material list, 3D preview with selectable mesh types, and inspector.
public class MaterialEditorTab : EditorTabBase
{
    public override string TabName => "Materials";
    public override string TabIcon => "[M]";

    private List<GowMaterial> _materials = new();
    private GowMaterial? _selectedMaterial;
    private string _searchFilter = "";

    // Preview mesh state
    private PreviewMeshType _previewMeshType = PreviewMeshType.Sphere;
    private PreviewMesh? _sphereMesh;
    private PreviewMesh? _cubeMesh;
    private PreviewMesh? _planeMesh;


    public MaterialEditorTab(Project project, EditorConfig config, SharedRenderResources shared) : base(project, config, shared)
    {
    }

    protected override void OnWadActivated(WadFile wad)
    {
        _materials = wad.GetResourcesOfType<GowMaterial>().ToList();
        _selectedMaterial = null;
        _searchFilter = "";

        CreatePreviewMeshes();

        Scene?.Reset();
        Scene?.AddEditorGrid();
    }

    protected override void OnWadDeactivated(WadFile wad)
    {
        _materials.Clear();
        _selectedMaterial = null;

        DisposePreviewMeshes();

        Scene?.Reset();
    }

    private void CreatePreviewMeshes()
    {
        _sphereMesh = PreviewMeshGenerator.CreateSphere(32, 16, 100f);
        _cubeMesh = PreviewMeshGenerator.CreateCube(150f);
        _planeMesh = PreviewMeshGenerator.CreatePlane(200f, 200f);
    }

    private void DisposePreviewMeshes()
    {
        _sphereMesh?.Dispose();
        _sphereMesh = null;
        _cubeMesh?.Dispose();
        _cubeMesh = null;
        _planeMesh?.Dispose();
        _planeMesh = null;
    }

    public void SelectMaterial(GowMaterial material)
    {
        if (_selectedMaterial == material) return;
        _selectedMaterial = material;
    }

    public override void OnRenderUI()
    {
        if (SplitPanel.StartFixed("matList", Config.PanelSizes, SplitSide.Left, 250))
            RenderMaterialList();
        SplitPanel.End();

        if (SplitPanel.StartFixed("matPreview", Config.PanelSizes, SplitSide.Left, 600, minSize: 200,
                childFlags: ImGuiChildFlags.None, windowFlags: ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            RenderPreview();
        SplitPanel.End();

        if (SplitPanel.StartFill("matInspector"))
            RenderInspector();
        SplitPanel.End();
    }

    private void RenderMaterialList()
    {
        ResourceListPanel.Render(
            "Materials", "material", _materials, _selectedMaterial,
            ref _searchFilter,
            m => m.Metadata.Name,
            customRenderer: (material, isSelected) =>
            {
                string blendIcon = BlendModeHelper.GetIcon(material.MatData.BlendMode);
                if (ImGui.Selectable($"{blendIcon} {material.Metadata.Name}", isSelected))
                    SelectMaterial(material);
            },
            getTooltip: m => $"Textures: {m.Textures.Count}, Layers: {m.MatData.Layers.Length}");
    }

    private void RenderPreview()
    {
        // Preview mesh type selector
        ImGui.Text("Preview Mesh:");
        ImGui.SameLine();
        if (ImGui.RadioButton("Sphere", _previewMeshType == PreviewMeshType.Sphere))
        {
            _previewMeshType = PreviewMeshType.Sphere;
        }
        ImGui.SameLine();
        if (ImGui.RadioButton("Cube", _previewMeshType == PreviewMeshType.Cube))
        {
            _previewMeshType = PreviewMeshType.Cube;
        }
        ImGui.SameLine();
        if (ImGui.RadioButton("Plane", _previewMeshType == PreviewMeshType.Plane))
        {
            _previewMeshType = PreviewMeshType.Plane;
        }

        ImGui.Separator();

        if (_selectedMaterial == null)
        {
            ImGui.TextDisabled("Select a material to preview");
            return;
        }

        // 3D viewport
        var viewportSize = ImGui.GetContentRegionAvail();
        RenderViewport(viewportSize, RenderPreviewMesh);
    }

    private void RenderPreviewMesh()
    {
        if (_selectedMaterial == null || Camera == null || Viewport == null) return;
        if (Shared?.MeshShader == null) return;

        var mesh = _previewMeshType switch
        {
            PreviewMeshType.Sphere => _sphereMesh,
            PreviewMeshType.Cube => _cubeMesh,
            PreviewMeshType.Plane => _planeMesh,
            _ => _sphereMesh
        };

        if (mesh == null) return;

        // Setup matrices
        var projection = Camera.GetProjectionMatrix(Viewport.Width, Viewport.Height);
        var view = Camera.GetViewMatrix();
        var model = Matrix4.Identity;

        // Setup shader
        Shared?.MeshShader.Use();
        Shared?.MeshShader.SetMatrix4("uProjection", projection);
        Shared?.MeshShader.SetMatrix4("uView", view);
        Shared?.MeshShader.SetMatrix4("uModel", model);
        Shared?.MeshShader.SetVector3("uLightDir", new Vector3(0.5f, 1.0f, 0.3f));
        Shared?.MeshShader.SetInt("uDebugMode", 0);
        Shared?.MeshShader.SetInt("uUseSkinning", 0);
        // Apply material properties to shader
        bool isAlphaCutout = _selectedMaterial.MatData.Layers.Length > 0 &&
            _selectedMaterial.MatData.Layers[0].MatFlagAlphaCutout;
        Shared?.MeshShader.SetInt("uAlphaCutout", isAlphaCutout ? 1 : 0);
        Shared?.MeshShader.SetInt("uUseReflection", 0);
        Shared?.MeshShader.SetInt("uTextureLayer", 0);
        Shared?.MeshShader.SetInt("uMaterialStage", 0);

        var mat = _selectedMaterial.MatData;
        var hdr = mat.m_AmbientDiffuseSpecCoeff;
        float headerAlpha = mat.m_fAlpha != 0 ? mat.m_fAlpha : mat.m_fDefaultAlpha;
        var colorUniform = new Vector4(hdr.X, hdr.Y, hdr.Z, headerAlpha);

        if (mat.Layers.Length > 0)
        {
            var col = mat.Layers[0].m_NormalisedColorOffset;
            colorUniform = new Vector4(
                colorUniform.X * col.X,
                colorUniform.Y * col.Y,
                colorUniform.Z * col.Z,
                colorUniform.W * col.W * mat.Layers[0].m_fAlpha);
        }
        Shared?.MeshShader.SetVector4("uColor", colorUniform);

        var em = mat.m_EmissiveColor;
        Shared?.MeshShader.SetVector3("uEmissiveColor", new Vector3(em.X / 128f, em.Y / 128f, em.Z / 128f));

        Shared?.MeshShader.SetVector2Array("uUVOffsets", new Vector2[4]);

        // Configure blend state based on material
        MaterialRenderHelper.ConfigureBlendStateForMaterial(_selectedMaterial);

        // Bind texture
        int textureId = 0;
        if (Shared?.TextureManager != null)
        {
            textureId = Shared.TextureManager.GetOrUploadMaterialTexture(_selectedMaterial);
        }

        if (textureId != 0)
        {
            GL.ActiveTexture(TextureUnit.Texture0);
            GL.BindTexture(TextureTarget.Texture2D, textureId);
            Shared?.MeshShader.SetInt("uTexture", 0);
            Shared?.MeshShader.SetInt("uHasTexture", 1);
        }
        else
        {
            Shared?.MeshShader.SetInt("uHasTexture", 0);
        }

        // Render mesh
        GL.Disable(EnableCap.CullFace);
        // Set default vertex color to white since preview mesh doesn't have color attribute
        GL.VertexAttrib4(3, 1.0f, 1.0f, 1.0f, 1.0f);
        mesh.Render();

        // Cleanup
        if (textureId != 0)
        {
            GL.BindTexture(TextureTarget.Texture2D, 0);
        }

        GL.Disable(EnableCap.Blend);
        GL.DepthMask(true);
    }

    public override void OnUpdate(float deltaTime)
    {
        base.OnUpdate(deltaTime);
    }

    private void RenderInspector()
    {
        if (_selectedMaterial == null)
        {
            ImGui.TextDisabled("Select a material to inspect");
            return;
        }

        MaterialInspector.Render(_selectedMaterial, Project.Commands, Shared?.TextureManager);
    }

    public override void OnKeyboardInput(ImGuiKey key, bool isPressed)
    {
    }
}

/// Simple preview mesh for material preview
public class PreviewMesh : IDisposable
{
    private int _vao;
    private int _vbo;
    private int _ebo;
    private int _indexCount;

    public PreviewMesh(float[] vertices, uint[] indices)
    {
        _indexCount = indices.Length;

        _vao = GL.GenVertexArray();
        GL.BindVertexArray(_vao);

        _vbo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * sizeof(float), vertices, BufferUsageHint.StaticDraw);

        _ebo = GL.GenBuffer();
        GL.BindBuffer(BufferTarget.ElementArrayBuffer, _ebo);
        GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(uint), indices, BufferUsageHint.StaticDraw);

        // Position (location 0)
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), 0);
        GL.EnableVertexAttribArray(0);

        // Normal (location 1)
        GL.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), 3 * sizeof(float));
        GL.EnableVertexAttribArray(1);

        // UV (location 2)
        GL.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 8 * sizeof(float), 6 * sizeof(float));
        GL.EnableVertexAttribArray(2);

        GL.BindVertexArray(0);
    }

    public void Render()
    {
        GL.BindVertexArray(_vao);
        GL.DrawElements(PrimitiveType.Triangles, _indexCount, DrawElementsType.UnsignedInt, 0);
        GL.BindVertexArray(0);
    }

    public void Dispose()
    {
        GL.DeleteBuffer(_vbo);
        GL.DeleteBuffer(_ebo);
        GL.DeleteVertexArray(_vao);
        GC.SuppressFinalize(this);
    }
}

/// Generator for preview meshes (sphere, cube, plane)
public static class PreviewMeshGenerator
{
    public static PreviewMesh CreateSphere(int segments, int rings, float radius)
    {
        var vertices = new List<float>();
        var indices = new List<uint>();

        for (int ring = 0; ring <= rings; ring++)
        {
            float phi = MathF.PI * ring / rings;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);

            for (int seg = 0; seg <= segments; seg++)
            {
                float theta = 2 * MathF.PI * seg / segments;
                float sinTheta = MathF.Sin(theta);
                float cosTheta = MathF.Cos(theta);

                float x = sinPhi * cosTheta;
                float y = cosPhi;
                float z = sinPhi * sinTheta;

                // Position
                vertices.Add(x * radius);
                vertices.Add(y * radius);
                vertices.Add(z * radius);

                // Normal
                vertices.Add(x);
                vertices.Add(y);
                vertices.Add(z);

                // UV
                vertices.Add((float)seg / segments);
                vertices.Add((float)ring / rings);
            }
        }

        for (int ring = 0; ring < rings; ring++)
        {
            for (int seg = 0; seg < segments; seg++)
            {
                uint curr = (uint)(ring * (segments + 1) + seg);
                uint next = curr + (uint)(segments + 1);

                indices.Add(curr);
                indices.Add(next);
                indices.Add(curr + 1);

                indices.Add(next);
                indices.Add(next + 1);
                indices.Add(curr + 1);
            }
        }

        return new PreviewMesh(vertices.ToArray(), indices.ToArray());
    }

    public static PreviewMesh CreateCube(float size)
    {
        float h = size / 2;

        // Each face has its own vertices for correct normals
        float[] vertices = {
            // Front face
            -h, -h,  h,  0, 0, 1,  0, 0,
             h, -h,  h,  0, 0, 1,  1, 0,
             h,  h,  h,  0, 0, 1,  1, 1,
            -h,  h,  h,  0, 0, 1,  0, 1,

            // Back face
             h, -h, -h,  0, 0, -1,  0, 0,
            -h, -h, -h,  0, 0, -1,  1, 0,
            -h,  h, -h,  0, 0, -1,  1, 1,
             h,  h, -h,  0, 0, -1,  0, 1,

            // Top face
            -h,  h,  h,  0, 1, 0,  0, 0,
             h,  h,  h,  0, 1, 0,  1, 0,
             h,  h, -h,  0, 1, 0,  1, 1,
            -h,  h, -h,  0, 1, 0,  0, 1,

            // Bottom face
            -h, -h, -h,  0, -1, 0,  0, 0,
             h, -h, -h,  0, -1, 0,  1, 0,
             h, -h,  h,  0, -1, 0,  1, 1,
            -h, -h,  h,  0, -1, 0,  0, 1,

            // Right face
             h, -h,  h,  1, 0, 0,  0, 0,
             h, -h, -h,  1, 0, 0,  1, 0,
             h,  h, -h,  1, 0, 0,  1, 1,
             h,  h,  h,  1, 0, 0,  0, 1,

            // Left face
            -h, -h, -h,  -1, 0, 0,  0, 0,
            -h, -h,  h,  -1, 0, 0,  1, 0,
            -h,  h,  h,  -1, 0, 0,  1, 1,
            -h,  h, -h,  -1, 0, 0,  0, 1,
        };

        uint[] indices = {
            0, 1, 2, 0, 2, 3,       // Front
            4, 5, 6, 4, 6, 7,       // Back
            8, 9, 10, 8, 10, 11,    // Top
            12, 13, 14, 12, 14, 15, // Bottom
            16, 17, 18, 16, 18, 19, // Right
            20, 21, 22, 20, 22, 23, // Left
        };

        return new PreviewMesh(vertices, indices);
    }

    public static PreviewMesh CreatePlane(float width, float height)
    {
        float hw = width / 2;
        float hh = height / 2;

        float[] vertices = {
            -hw, 0, -hh,  0, 1, 0,  0, 0,
             hw, 0, -hh,  0, 1, 0,  1, 0,
             hw, 0,  hh,  0, 1, 0,  1, 1,
            -hw, 0,  hh,  0, 1, 0,  0, 1,
        };

        uint[] indices = { 0, 1, 2, 0, 2, 3 };

        return new PreviewMesh(vertices, indices);
    }
}
