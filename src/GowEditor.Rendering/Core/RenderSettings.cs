using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Rendering.Core;

/// Unified filter for scene elements - controls both visibility and selectability
[Flags]
public enum SceneFilter
{
    None = 0,
    Models = 1,
    Collision = 2,
    Entities = 4,
    Zones = 8,
    All = Models | Collision | Entities | Zones
}

/// Common material rendering helpers
public static class MaterialRenderHelper
{
    /// Configure OpenGL blend state based on material's blend mode.
    /// Uses BlendMode property for precise blend equation and function selection.
    public static void ConfigureBlendStateForMaterial(GowMaterial? material)
    {
        if (material?.MatData == null)
        {
            // Default: opaque - use canonical implementation
            ConfigureBlendState(BlendMode.Opaque);
            return;
        }

        // Calculate sublayer and blend mode
        material.MatData.CalculateSubLayer();
        var blendMode = material.MatData.BlendMode;

        // Use canonical implementation
        ConfigureBlendState(blendMode);
    }

    /// Configure OpenGL blend state directly from a BlendMode enum.
    /// This is the canonical implementation - other methods should call this.
    /// NOTE: Depth TEST remains enabled for all modes - only depth WRITE is disabled for transparent materials.
    /// This ensures transparent objects are properly occluded by opaque geometry in front of them.
    public static void ConfigureBlendState(BlendMode blendMode)
    {
        // Always keep depth testing enabled - transparent objects should still be occluded
        // by opaque geometry. Only depth WRITING is disabled for transparent modes.
        GL.Enable(EnableCap.DepthTest);

        switch (blendMode)
        {
            case BlendMode.Opaque:
                GL.Disable(EnableCap.Blend);
                GL.BlendEquation(BlendEquationMode.FuncAdd);
                GL.DepthMask(true);
                break;

            case BlendMode.AlphaBlend:
                GL.Enable(EnableCap.Blend);
                GL.BlendEquation(BlendEquationMode.FuncAdd);
                GL.BlendFuncSeparate(
                    BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha,
                    BlendingFactorSrc.One, BlendingFactorDest.One);
                GL.DepthMask(false);
                break;

            case BlendMode.Additive:
                GL.Enable(EnableCap.Blend);
                GL.BlendEquation(BlendEquationMode.FuncAdd);
                GL.BlendFuncSeparate(
                    BlendingFactorSrc.SrcAlpha, BlendingFactorDest.One,
                    BlendingFactorSrc.One, BlendingFactorDest.One);
                GL.DepthMask(false);
                break;

            case BlendMode.Subtractive:
                GL.Enable(EnableCap.Blend);
                GL.BlendEquation(BlendEquationMode.FuncReverseSubtract);
                GL.BlendFuncSeparate(
                    BlendingFactorSrc.SrcAlpha, BlendingFactorDest.One,
                    BlendingFactorSrc.Zero, BlendingFactorDest.One);
                GL.DepthMask(false);
                break;

            case BlendMode.EnvMap:
                // (Cd-Cs)*As + Cs = Cs*(1-As) + Cd*As — reversed alpha blend for env mapping
                GL.Enable(EnableCap.Blend);
                GL.BlendEquation(BlendEquationMode.FuncAdd);
                GL.BlendFuncSeparate(
                    BlendingFactorSrc.OneMinusSrcAlpha, BlendingFactorDest.SrcAlpha,
                    BlendingFactorSrc.One, BlendingFactorDest.One);
                GL.DepthMask(false);
                break;

            default:
                GL.Enable(EnableCap.Blend);
                GL.BlendEquation(BlendEquationMode.FuncAdd);
                GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                GL.DepthMask(false);
                break;
        }
    }
}

/// Layer visibility settings for GOW's 5-layer rendering system.
/// Allows toggling visibility of individual layers and sublayers.
public class LayerVisibilitySettings
{
    /// Enable/disable each layer (0-4).
    public bool[] LayerEnabled { get; } = { true, true, true, true, true };

    /// Enable/disable sublayers per layer [layer, sublayer].
    public bool[,] SubLayerEnabled { get; }

    /// Enable camera-locked sky rendering (rotation only, no translation).
    /// When enabled, sky layer objects follow camera rotation but stay at infinite distance.
    public bool UseSkyRendering { get; set; } = true;

    /// Enable reflections in mirror surfaces.
    /// When enabled, reflection content renders into mirror surfaces via stencil buffer.
    /// When disabled, reflection content renders normally in the main scene.
    /// NOTE: Mirror reflection rendering is WIP - this flag currently just hides reflection content.
    public bool UseReflections { get; set; } = true;

    public LayerVisibilitySettings()
    {
        // Initialize all sublayers as enabled
        SubLayerEnabled = new bool[5, 8];
        for (int l = 0; l < 5; l++)
            for (int s = 0; s < 8; s++)
                SubLayerEnabled[l, s] = true;
    }

    /// Check if a specific layer is visible.
    public bool IsLayerVisible(int layer) =>
        layer >= 0 && layer < 5 && LayerEnabled[layer];

    /// Check if a specific sublayer within a layer is visible.
    public bool IsSubLayerVisible(int layer, int sublayer) =>
        IsLayerVisible(layer) &&
        sublayer >= 0 && sublayer < 8 &&
        SubLayerEnabled[layer, sublayer];

}

/// Gizmo interaction mode
public enum GizmoMode
{
    None,
    Translate,
    Rotate,
    Scale,
    Universal  // All three
}

/// Gizmo axis for picking/dragging
public enum GizmoAxis
{
    None,
    X,
    Y,
    Z
}

/// Result of a gizmo drag operation
public struct GizmoDragResult
{
    public bool IsActive;
    public GizmoMode Mode;
    public GizmoAxis Axis;
    public Vector3 TranslationDelta;
    public float RotationDeltaRadians;
}
