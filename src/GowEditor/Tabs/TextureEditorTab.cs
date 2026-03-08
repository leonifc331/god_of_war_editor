using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Rendering;
using GowEditor.Serialization;
using GowEditor.UI;
using GowEditor.Widgets;
using ImGuiNET;
using OpenTK.Graphics.OpenGL4;
using StbImageSharp;

namespace GowEditor.Tabs;

/// Editor tab for viewing textures in a WAD.
/// Full-panel mode - shows texture list and preview.
public class TextureEditorTab : IEditorTab
{
    private readonly Project _project;
    private readonly EditorConfig _config;
    private readonly SharedRenderResources? _shared;
    private TextureManager? _textureManager;

    public string TabName => "Textures";
    public string TabIcon => "[T]";
    public bool IsDirty => false;
    public WadFile? CurrentWad { get; private set; }

    private List<GowTexture> _textures = new();
    private GowTexture? _selectedTexture;
    private string _searchFilter = "";
    private float _zoomLevel = 1.0f;
    private bool _autoZoom = true;
    private int _checkerboardTexture = 0;
    private string _replacePath = "";
    private string _replaceStatus = "";

    public TextureEditorTab(Project project, EditorConfig config, SharedRenderResources? shared = null)
    {
        _project = project;
        _config = config;
        _shared = shared;
    }

    public void OnActivate(WadFile wad)
    {
        CurrentWad = wad;
        _textureManager = _shared?.TextureManager ?? new TextureManager();
        _textures = wad.GetResourcesOfType<GowTexture>().ToList();
        _selectedTexture = null;
        _searchFilter = "";
        _zoomLevel = 1.0f;
        _autoZoom = true;

        CreateCheckerboardTexture();
    }

    private void CreateCheckerboardTexture()
    {
        if (_checkerboardTexture != 0)
        {
            GL.DeleteTexture(_checkerboardTexture);
        }

        byte[] data = new byte[16 * 16 * 4];
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                bool isLight = ((x / 8) + (y / 8)) % 2 == 0;
                byte c = isLight ? (byte)200 : (byte)150;
                int i = (y * 16 + x) * 4;
                data[i] = data[i + 1] = data[i + 2] = c;
                data[i + 3] = 255;
            }
        }

        _checkerboardTexture = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _checkerboardTexture);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba,
            16, 16, 0, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        GL.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void OnDeactivate()
    {
        _textures.Clear();
        _selectedTexture = null;
        if (_shared == null)
            _textureManager?.Dispose();
        _textureManager = null;
        CurrentWad = null;

        if (_checkerboardTexture != 0)
        {
            GL.DeleteTexture(_checkerboardTexture);
            _checkerboardTexture = 0;
        }
    }

    public void OnRenderUI()
    {
        if (SplitPanel.StartFixed("texList", _config.PanelSizes, SplitSide.Left, 250))
            RenderTextureList();
        SplitPanel.End();

        if (SplitPanel.StartFill("texPreview"))
            RenderTexturePreview();
        SplitPanel.End();
    }

    private void RenderTextureList()
    {
        ResourceListPanel.Render(
            "Textures", "texture", _textures, _selectedTexture,
            ref _searchFilter,
            t => t.Metadata.Name,
            customRenderer: (texture, isSelected) =>
            {
                if (_textureManager != null)
                {
                    int glTexId = _textureManager.GetOrUploadTexture(texture);
                    if (glTexId != 0)
                    {
                        ImGui.Image((IntPtr)glTexId, new System.Numerics.Vector2(32, 32));
                        ImGui.SameLine();
                    }
                }

                if (ImGui.Selectable(texture.Metadata.Name, isSelected))
                {
                    _selectedTexture = texture;
                    _autoZoom = true;
                }
            });
    }

    private void RenderTexturePreview()
    {
        if (_selectedTexture == null)
        {
            ImGui.TextDisabled("Select a texture to preview");
            return;
        }

        ImGui.Text($"{_selectedTexture.Metadata.Name}");
        ImGui.Separator();

        var txrData = _selectedTexture.TxrData;
        var gfxData = _selectedTexture.Gfx.Value?.GfxData;

        if (gfxData != null)
        {
            ImGui.Text($"Width: {gfxData.Width}");
            ImGui.SameLine();
            ImGui.Text($"Height: {gfxData.RealHeight}");
            ImGui.SameLine();
            ImGui.Text($"BPP: {gfxData.Bpi}");
            ImGui.SameLine();
            ImGui.Text($"PSM: {gfxData.GetPSM()}");

            // Auto-zoom: scale so smallest dimension is at least 256px
            if (_autoZoom)
            {
                float minDim = Math.Min(gfxData.Width, gfxData.Height);
                _zoomLevel = Math.Max(1.0f, 256.0f / minDim);
                _zoomLevel = Math.Min(_zoomLevel, 8.0f);
                _autoZoom = false;
            }
        }
        else
        {
            ImGui.TextDisabled("No GFX data");
        }

        RenderTextureInfo(txrData, gfxData);

        ImGui.Spacing();

        ImGui.Text("Zoom:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderFloat("##zoom", ref _zoomLevel, 0.25f, 8.0f, "%.2fx"))
        {
            _autoZoom = false;
        }
        ImGui.SameLine();
        if (ImGui.Button("1:1"))
        {
            _zoomLevel = 1.0f;
            _autoZoom = false;
        }
        ImGui.SameLine();
        if (ImGui.Button("Fit"))
        {
            _autoZoom = true;
        }

        ImGui.Spacing();
        RenderReplaceControls();

        ImGui.Separator();

        ImGui.BeginChild("TextureImage", ImGui.GetContentRegionAvail(), ImGuiChildFlags.None,
            ImGuiWindowFlags.HorizontalScrollbar);

        if (_textureManager != null && gfxData != null)
        {
            int glTexId = _textureManager.GetOrUploadTexture(_selectedTexture);
            if (glTexId != 0)
            {
                var displaySize = new System.Numerics.Vector2(
                    gfxData.Width * _zoomLevel,
                    gfxData.Height * _zoomLevel);

                // Draw checkerboard background for transparency
                var cursorPos = ImGui.GetCursorScreenPos();
                var drawList = ImGui.GetWindowDrawList();

                if (_checkerboardTexture != 0)
                {
                    // Draw checkerboard with UV tiling
                    float checkerScale = 16.0f;
                    var uvMax = new System.Numerics.Vector2(displaySize.X / checkerScale, displaySize.Y / checkerScale);
                    drawList.AddImage((IntPtr)_checkerboardTexture, cursorPos,
                        new System.Numerics.Vector2(cursorPos.X + displaySize.X, cursorPos.Y + displaySize.Y),
                        System.Numerics.Vector2.Zero, uvMax);
                }

                drawList.AddImage((IntPtr)glTexId, cursorPos,
                    new System.Numerics.Vector2(cursorPos.X + displaySize.X, cursorPos.Y + displaySize.Y));

                // Invisible button for interaction
                ImGui.InvisibleButton("##texPreview", displaySize);

                if (ImGui.IsItemHovered())
                {
                    var io = ImGui.GetIO();
                    if (io.MouseWheel != 0)
                    {
                        _zoomLevel = Math.Clamp(_zoomLevel + io.MouseWheel * 0.25f, 0.25f, 8.0f);
                        _autoZoom = false;
                    }
                }
            }
        }

        ImGui.EndChild();
    }

    private void RenderTextureInfo(Txr txrData, Gfx? gfxData)
    {
        if (!ImGui.CollapsingHeader("Texture Info"))
            return;

        // GFX section
        if (ImGui.TreeNodeEx("GFX", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Text($"Resource: {txrData.GfxName}");
            if (gfxData != null)
            {
                ImGui.Text($"PSM: {gfxData.GetPSM()}");
                if (gfxData.RealHeight != gfxData.Height)
                    ImGui.Text($"Size: {gfxData.Width}x{gfxData.RealHeight} (total height: {gfxData.Height})");
                else
                    ImGui.Text($"Size: {gfxData.Width}x{gfxData.RealHeight}");
                bool isLinear = (gfxData.Encoding & 2) != 0;
                ImGui.Text($"Encoding: 0x{gfxData.Encoding:X} ({(isLinear ? "linear" : "swizzled")})");
                ImGui.Text($"Sub-images: {gfxData.Data.Length}");
                ImGui.Text($"Data size: {gfxData.DataSize} bytes");
            }
            else
            {
                ImGui.TextDisabled("Not resolved");
            }
            ImGui.TreePop();
        }

        // PAL section
        var palGfx = _selectedTexture?.Pal.Value?.GfxData;
        if (ImGui.TreeNodeEx("PAL", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (palGfx != null)
            {
                ImGui.Text($"Resource: {txrData.PalName}");
                uint colorCount = palGfx.Width * palGfx.RealHeight;
                ImGui.Text($"Colors: {colorCount}");
                ImGui.Text($"Palette variants: {palGfx.Data.Length}");
                ImGui.Text($"Data size: {palGfx.DataSize} bytes");
            }
            else if (!string.IsNullOrEmpty(txrData.PalName))
            {
                ImGui.Text($"Resource: {txrData.PalName}");
                ImGui.TextDisabled("Not resolved");
            }
            else
            {
                ImGui.TextDisabled("No palette (direct color)");
            }
            ImGui.TreePop();
        }

        // TXR Flags section
        if (ImGui.TreeNodeEx("TXR Flags", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Text($"Flags: 0x{txrData.Flags:X8}");
            ImGui.Text($"Min filter: {(txrData.FilterReducedNearest ? "Nearest" : "Linear")}");
            ImGui.Text($"Mag filter: {(txrData.FilterExpandedNearest ? "Nearest" : "Linear")}");
            ImGui.Text($"Wrap H: {(txrData.ClampHorizontal ? "Clamp" : "Repeat")}");
            ImGui.Text($"Wrap V: {(txrData.ClampVertical ? "Clamp" : "Repeat")}");
            if (!string.IsNullOrEmpty(txrData.SubTxrName))
            {
                ImGui.Text($"LOD texture: {txrData.SubTxrName}");
                ImGui.Text($"LOD K: {txrData.LODParamK}  Multiplier: {txrData.LODMultiplier}");
            }
            if (_selectedTexture != null)
                ImGui.Text($"Has transparency: {_selectedTexture.HasTransparentPixels()}");
            ImGui.TreePop();
        }
    }

    private void RenderReplaceControls()
    {
        if (_selectedTexture == null) return;

        PathInputWithHistory.Render("Replace", ref _replacePath,
            PathInputWithHistory.DialogMode.OpenFile, "png,jpg,bmp,tga", "texture_replace");

        ImGui.SameLine();
        bool canReplace = !string.IsNullOrEmpty(_replacePath) && File.Exists(_replacePath);
        if (!canReplace) ImGui.BeginDisabled();
        if (ImGui.Button("Apply"))
        {
            try
            {
                var imageBytes = File.ReadAllBytes(_replacePath);
                var decoded = ImageResult.FromMemory(imageBytes, ColorComponents.RedGreenBlueAlpha);

                var gfxRes = _selectedTexture.Gfx.Value;
                var palRes = _selectedTexture.Pal.Value;
                if (gfxRes == null)
                {
                    _replaceStatus = "Error: texture has no GFX resource";
                }
                else
                {
                    bool usePalette = gfxRes.GfxData.Bpi <= 8 && palRes != null;
                    string texName = _selectedTexture.Metadata.Name;

                    var oldGfxData = gfxRes.GfxData;
                    var oldPalData = palRes?.GfxData;
                    var texForUndo = _selectedTexture;

                    var converted = TextureConverter.ConvertRGBA(
                        decoded.Data, decoded.Width, decoded.Height, texName, usePalette);

                    gfxRes.GfxData = converted.TextureGfx;
                    gfxRes.Metadata.IsDirty = true;

                    if (usePalette && converted.PaletteGfx != null && palRes != null)
                    {
                        palRes.GfxData = converted.PaletteGfx;
                        palRes.Metadata.IsDirty = true;
                    }

                    _selectedTexture.ResetTransparencyCache();
                    _textureManager?.InvalidateTexture(_selectedTexture.Id);
                    _autoZoom = true;

                    var capturedPalRes = palRes;
                    _project.Commands.Push("Replace Texture", () =>
                    {
                        gfxRes.GfxData = oldGfxData;
                        gfxRes.Metadata.IsDirty = true;
                        if (capturedPalRes != null && oldPalData != null)
                        {
                            capturedPalRes.GfxData = oldPalData;
                            capturedPalRes.Metadata.IsDirty = true;
                        }
                        texForUndo.ResetTransparencyCache();
                        _textureManager?.InvalidateTexture(texForUndo.Id);
                    });

                    _replaceStatus = $"Replaced: {decoded.Width}x{decoded.Height} → " +
                        $"{converted.TextureGfx.Width}x{converted.TextureGfx.RealHeight} " +
                        (usePalette ? "palette" : "32bpp");
                }
            }
            catch (Exception ex)
            {
                _replaceStatus = $"Error: {ex.Message}";
                Console.WriteLine($"Texture replace error: {ex}");
            }
        }
        if (!canReplace) ImGui.EndDisabled();

        if (!string.IsNullOrEmpty(_replaceStatus))
        {
            ImGui.SameLine();
            var color = _replaceStatus.StartsWith("Error")
                ? new System.Numerics.Vector4(1, 0.3f, 0.3f, 1)
                : new System.Numerics.Vector4(0.3f, 1, 0.3f, 1);
            ImGui.TextColored(color, _replaceStatus);
        }
    }

    public void OnUpdate(float deltaTime)
    {
    }

    public void OnKeyboardInput(ImGuiKey key, bool isPressed)
    {
    }

    public bool CanClose()
    {
        return true;
    }

    public void Dispose()
    {
        OnDeactivate();
        GC.SuppressFinalize(this);
    }
}
