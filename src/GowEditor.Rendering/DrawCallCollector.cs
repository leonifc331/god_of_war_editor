using GowEditor.Core;
using GowEditor.Core.Animation;
using GowEditor.Core.Resources;
using GowEditor.Rendering.Core;
using GowEditor.Serialization;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;

namespace GowEditor.Rendering;

/// Represents a single draw call with all rendering state.
/// Game renders each material stage as separate draw call.
public class DrawCall
{
    public GowMesh Mesh { get; set; } = null!;
    public MeshRenderer.PrimitiveRange PrimitiveRange { get; set; } = null!;
    public Matrix4 Transform { get; set; }

    // Material state
    public GowMaterial? Material { get; set; }
    public int MaterialStageIndex { get; set; } // Which stage of multi-stage material (0-3)
    public int UVLayerIndex { get; set; }       // Which UV layer to use (from StageToUVLayerMapping)
    public int TextureId { get; set; }          // OpenGL texture ID
    public BlendMode BlendMode { get; set; }

    // Render ordering (from GOW Ghidra analysis)
    public int View { get; set; }               // 0=Main scene, 1=Mirror/Reflection scene
    public int Layer { get; set; }              // 0=Background/Mirror, 1=Sky, 2=Main, 3=Overlay, 4=UI
    public int SubLayer { get; set; }           // 0-7: 0=Opaque, 1=AlphaCutout, 2=OpaqueAA, 3=NS, 4=AlphaBlend, 5=Additive, 6=AlphaBlend2, 7=FX

    // Alpha cutout flag (enables alpha test in shader)
    public bool IsAlphaCutout { get; set; }

    // Depth write control (from MatFlagDisableDepthWrite, bit 19)
    public bool DisableDepthWrite { get; set; }

    // Material stage index for multi-layer depth handling
    // Layers > 0 need DepthFunc.Lequal to render on top of layer 0
    public bool IsSecondaryLayer { get; set; }

    // Animation state
    public Vector4 MaterialColor { get; set; } = Vector4.One;
    public Vector3 EmissiveColor { get; set; }
    public Vector2[] UVOffsets { get; set; } = new Vector2[4];

    // Skinning state
    public bool UseSkinning { get; set; }
    public System.Numerics.Matrix4x4[]? BoneMatrices { get; set; }
    public System.Numerics.Matrix4x4[]? InvBoneMatrices { get; set; }

    // Joint mapping for proper skinning (maps local joint indices to skeleton indices)
    public uint[] JointMap { get; set; } = Array.Empty<uint>();
    public uint MeshSkeletonJointsCount { get; set; }
    public BlendJoint[] BlendJoints { get; set; } = Array.Empty<BlendJoint>();
    public bool UseInvertedMatrix { get; set; }

    // Sort key for ordering within same layer/sublayer
    public uint SortKey { get; set; }

    // Reflection/environment mapping
    public bool IsReflection { get; set; }  // Use spheremap UV from view-space normal
}

/// Collects and organizes draw calls by view, layer, and sublayer for proper ordering.
///
/// GOW Rendering Architecture (from Ghidra reverse engineering):
///
/// Views (from renGROB::SetViewID):
///   View 0: Main scene
///   View 1: Mirror/Reflection scene
///
/// Layers (from renPrimMaster::ProcessServer):
///   Layer 0: Background/Mirror surfaces
///   Layer 1: Sky (camera-locked, rotation only)
///   Layer 2: Main world geometry
///   Layer 3: Overlay/Foreground effects
///   Layer 4: UI/Flash
///
/// SubLayers:
///   SubLayer 0: Opaque (fully opaque, no alpha)
///   SubLayer 1: AlphaCutout (opaque with alpha test)
///   SubLayer 2: OpaqueAA (opaque with anti-aliasing)
///   SubLayer 3: NonSortedOpaque
///   SubLayer 4: AlphaBlend (standard alpha blend / subtractive)
///   SubLayer 5: Additive
///   SubLayer 6: AlphaBlend2 (secondary alpha / env map)
///   SubLayer 7: FX (effects/particles)
///
/// View assignment (MDL GROBFlagsHigh):
///   - IsMirrorOnly (bit 57): Model renders ONLY in view 1 (mirror)
///   - IsBothViews (bit 61): Model renders in BOTH view 0 and view 1
///   - Neither: Model renders only in view 0 (main)
public class DrawCallCollector : IDisposable
{
    // Draw calls organized by [view][layer][sublayer]
    private readonly List<DrawCall>[,,] _drawCalls;
    private const int ViewCount = 2;      // 0=Main, 1=Mirror
    private const int LayerCount = 5;     // 0-4
    private const int SubLayerCount = 8;  // 0-7

    // Mirror surfaces collected for stencil-based rendering
    private readonly Dictionary<Guid, MirrorSurface> _mirrorSurfaces = new();

    // Mesh sort ID mapping (Guid → compact int for sort key)
    private readonly Dictionary<Guid, int> _meshSortIds = new();
    private int _nextMeshSortId;

    // GPU batching
    private readonly GpuDrawDataManager _gpuData = new();
    private GLStateTracker _stateTracker;

    public DrawCallCollector()
    {
        _drawCalls = new List<DrawCall>[ViewCount, LayerCount, SubLayerCount];
        for (int view = 0; view < ViewCount; view++)
        {
            for (int layer = 0; layer < LayerCount; layer++)
            {
                for (int sublayer = 0; sublayer < SubLayerCount; sublayer++)
                {
                    _drawCalls[view, layer, sublayer] = new List<DrawCall>();
                }
            }
        }
    }

    public void Dispose()
    {
        _gpuData.Dispose();
        GC.SuppressFinalize(this);
    }

    public void Clear()
    {
        for (int view = 0; view < ViewCount; view++)
        {
            for (int layer = 0; layer < LayerCount; layer++)
            {
                for (int sublayer = 0; sublayer < SubLayerCount; sublayer++)
                {
                    _drawCalls[view, layer, sublayer].Clear();
                }
            }
        }
        _mirrorSurfaces.Clear();
        _meshSortIds.Clear();
        _nextMeshSortId = 0;
    }

    public void Add(DrawCall drawCall)
    {
        int view = Math.Clamp(drawCall.View, 0, ViewCount - 1);
        int layer = Math.Clamp(drawCall.Layer, 0, LayerCount - 1);
        int sublayer = Math.Clamp(drawCall.SubLayer, 0, SubLayerCount - 1);
        _drawCalls[view, layer, sublayer].Add(drawCall);
    }

    /// Add draw call to specific views based on view mask.
    /// Mask: 0b01 = view 0 only, 0b10 = view 1 only, 0b11 = both views.
    public void AddToViews(DrawCall drawCall, int viewMask)
    {
        int layer = Math.Clamp(drawCall.Layer, 0, LayerCount - 1);
        int sublayer = Math.Clamp(drawCall.SubLayer, 0, SubLayerCount - 1);

        if ((viewMask & 0b01) != 0)
        {
            var copy = drawCall;
            copy.View = 0;
            _drawCalls[0, layer, sublayer].Add(copy);
        }
        if ((viewMask & 0b10) != 0)
        {
            var copy = drawCall;
            copy.View = 1;
            _drawCalls[1, layer, sublayer].Add(copy);
        }
    }

    /// Determine which views a model should render in based on MDL flags.
    /// From renGROB::SetViewID logic in Ghidra.
    private static int DetermineViewMask(GowModel model)
    {
        if (model.MdlData.IsMirrorOnly)
            return 0b10;  // Only view 1 (mirror)
        else if (model.MdlData.IsBothViews)
            return 0b11;  // Both views
        else
            return 0b01;  // Only view 0 (main)
    }

    /// Add draw calls for a single mesh without model/prototype/instance context.
    /// Simplified entry point for tabs that render individual meshes (e.g. MeshEditorTab).
    /// Uses sensible defaults: layer 2 (Main), no animation, no skinning.
    public void AddMesh(
        GowMesh mesh,
        GowMaterial? material,
        Matrix4 transform,
        MeshRenderer meshRenderer,
        TextureManager textureManager)
    {
        if (mesh?.MeshData == null) return;

        meshRenderer.GetOrUploadMesh(mesh);

        var primitiveRanges = meshRenderer.GetPrimitiveRanges(mesh);
        if (primitiveRanges == null || primitiveRanges.Count == 0) return;

        foreach (var primitiveRange in primitiveRanges)
        {
            int stageCount = material?.MatData?.Layers?.Length ?? 1;
            if (stageCount == 0) stageCount = 1;

            for (int stageIdx = 0; stageIdx < stageCount; stageIdx++)
            {
                var drawCall = CreateDrawCall(
                    project: null,
                    mesh,
                    primitiveRange,
                    transform,
                    material,
                    stageIdx,
                    layer: 2, // Main layer
                    textureManager,
                    uvOffsets: new Vector2[4],
                    materialColor: Vector4.One,
                    useSkinning: false,
                    boneMatrices: null,
                    invBoneMatrices: null,
                    blendJoints: Array.Empty<BlendJoint>());

                Add(drawCall);
            }
        }
    }

    /// Add draw calls for a model (simplified, no prototype/instance/animation).
    /// Resolves per-primitive materials from the model's material list.
    /// Used by ModelEditorTab for simple model preview.
    public void AddModelSimple(
        GowModel model,
        Matrix4 transform,
        MeshRenderer meshRenderer,
        TextureManager textureManager)
    {
        foreach (var mesh in model.Meshes)
        {
            if (mesh?.MeshData == null) continue;

            meshRenderer.GetOrUploadMesh(mesh);

            var primitiveRanges = meshRenderer.GetPrimitiveRanges(mesh);
            if (primitiveRanges == null || primitiveRanges.Count == 0) continue;

            foreach (var primitiveRange in primitiveRanges)
            {
                GowMaterial? material = null;
                if (primitiveRange.MaterialId < model.Materials.Count)
                    material = model.Materials[primitiveRange.MaterialId];

                int stageCount = material?.MatData?.Layers?.Length ?? 1;
                if (stageCount == 0) stageCount = 1;

                for (int stageIdx = 0; stageIdx < stageCount; stageIdx++)
                {
                    var drawCall = CreateDrawCall(
                        project: null,
                        mesh,
                        primitiveRange,
                        transform,
                        material,
                        stageIdx,
                        layer: 2, // Main layer
                        textureManager,
                        uvOffsets: new Vector2[4],
                        materialColor: Vector4.One,
                        useSkinning: false,
                        boneMatrices: null,
                        invBoneMatrices: null,
                        blendJoints: Array.Empty<BlendJoint>());

                    Add(drawCall);
                }
            }
        }
    }

    /// Add draw calls for a model with all its meshes and materials.
    /// Handles multi-stage materials by creating separate draw calls per stage.
    /// Routes draw calls to appropriate view bins based on MirrorOnly/BothViews flags.
    public void AddModel(
        Project project,
        GowModel model,
        GowGameObjectPrototype? obj,
        GowGameObjectInstance? gameObject,
        Matrix4 transform,
        MeshRenderer meshRenderer,
        TextureManager textureManager,
        AnimationManager? animationManager,
        LayerVisibilitySettings layerVisibility,
        bool isSkyPass = false,
        bool isMirrorPass = false)
    {
        bool isMirrorSurface = (gameObject?.IsMirror() == true) || model.IsMirror();

        // Determine which views this model should render in (0b01=main, 0b10=mirror, 0b11=both)
        int viewMask = DetermineViewMask(model);

        // When reflections are disabled, force all models to render in main view only
        if (!layerVisibility.UseReflections)
            viewMask = 0b01;

        // Get animation state for this instance
        var animState = gameObject != null ? animationManager?.GetState(gameObject.Id) : null;

        // Calculate default UV offsets from animation
        Vector2[] defaultUvOffsets = new Vector2[4];
        if (animState != null && (animState.TextureUValues.Count > 0 || animState.TextureVValues.Count > 0))
        {
            var offsets = animState.GetUVOffsetsForShader(4);
            for (int i = 0; i < 4; i++)
            {
                defaultUvOffsets[i] = new Vector2(offsets[i].X, offsets[i].Y);
            }
        }

        // Calculate material color from animation
        Vector4 defaultMaterialColor = Vector4.One;
        if (animState?.HasMaterialColor == true)
        {
            var c = animState.GetMaterialColorForShader();
            defaultMaterialColor = new Vector4(c.X, c.Y, c.Z, c.W);
        }

        // Prepare skinning data
        bool hasSkeleton = obj?.Skeleton != null && obj.Skeleton.Bones.Count > 0;
        System.Numerics.Matrix4x4[]? boneMatrices = null;
        System.Numerics.Matrix4x4[]? invBoneMatrices = null;
        System.Numerics.Matrix4x4[]? skyBoneMatrices = null; // Modified matrices for sky layer

        if (hasSkeleton)
        {
            // Apply animation state to skeleton - only once per frame per instance
            // Multiple meshes may share the same skeleton, so check if already updated
            if (animState != null && animState.IsPlaying && !animState.SkeletonUpdatedThisFrame)
            {
                animState.ApplyToSkeleton(obj!.Skeleton!);
                animState.SkeletonUpdatedThisFrame = true;
            }
            boneMatrices = obj!.Skeleton!.CurrentWorldMat;
            invBoneMatrices = obj.Skeleton.InverseBindPose;
        }

        // Process each mesh in the model
        foreach (var mesh in model.Meshes)
        {
            if (mesh?.MeshData == null) continue;

            // Ensure mesh is uploaded to GPU
            meshRenderer.GetOrUploadMesh(mesh);

            var primitiveRanges = meshRenderer.GetPrimitiveRanges(mesh);
            if (primitiveRanges == null || primitiveRanges.Count == 0) continue;

            // Process each primitive
            foreach (var primitiveRange in primitiveRanges)
            {
                GowMaterial? material = null;
                if (primitiveRange.MaterialId < model.Materials.Count)
                {
                    material = model.Materials[primitiveRange.MaterialId];
                }

                // Determine layer
                int layer = DetermineLayer(project, model, gameObject, material);

                // Handle sky pass filtering (for separate sky-only rendering passes)
                if (isSkyPass && layer != 1) continue;

                // Skip if layer not visible
                if (!layerVisibility.IsLayerVisible(layer)) continue;

                // For sky layer (layer 1): determine if object transform should be zeroed
                // SCR_Sky: ignores object transform (renders at identity) - zeros translation
                // SCR_AresSky: uses object transform normally - keeps translation
                // Both still use sky layer rendering (rotation-only camera view)
                Matrix4 effectiveTransform = transform;
                System.Numerics.Matrix4x4[]? effectiveBoneMatrices = boneMatrices;

                // Check if this is a sky object that should keep its transform (SCR_AresSky)
                bool isSkyWithTransform = (gameObject?.IsSkyWithTransform() == true) || model.IsSkyWithTransform();

                if (layer == 1 && layerVisibility.UseSkyRendering && !isSkyWithTransform)
                {
                    // SCR_Sky: Keep rotation/scale but zero translation for instance
                    effectiveTransform = new Matrix4(
                        transform.Row0,
                        transform.Row1,
                        transform.Row2,
                        new OpenTK.Mathematics.Vector4(0, 0, 0, 1));

                    // Also zero translation in bone matrices for sky
                    // GOW zeros field_0x50 (translation row) in SkyGrob for ALL world matrices
                    if (boneMatrices != null)
                    {
                        // Create modified bone matrices if not already done
                        if (skyBoneMatrices == null)
                        {
                            skyBoneMatrices = new System.Numerics.Matrix4x4[boneMatrices.Length];
                            for (int i = 0; i < boneMatrices.Length; i++)
                            {
                                var m = boneMatrices[i];
                                // Zero out translation (M41, M42, M43), keep M44=1
                                skyBoneMatrices[i] = new System.Numerics.Matrix4x4(
                                    m.M11, m.M12, m.M13, m.M14,
                                    m.M21, m.M22, m.M23, m.M24,
                                    m.M31, m.M32, m.M33, m.M34,
                                    0, 0, 0, 1);
                            }
                        }
                        effectiveBoneMatrices = skyBoneMatrices;
                    }
                }

                // Get per-material animation state (UV and color can differ per material)
                var matAnimState = gameObject != null
                    ? animationManager?.GetMaterialState(gameObject.Id, primitiveRange.MaterialId)
                    : null;

                // Use per-material animation if available, otherwise instance defaults
                Vector2[] uvOffsetsToUse = defaultUvOffsets;
                Vector4 materialColorToUse = defaultMaterialColor;

                if (matAnimState != null)
                {
                    if (matAnimState.TextureUValues.Count > 0 || matAnimState.TextureVValues.Count > 0)
                    {
                        var offsets = matAnimState.GetUVOffsetsForShader(4);
                        uvOffsetsToUse = new Vector2[4];
                        for (int i = 0; i < 4; i++)
                        {
                            uvOffsetsToUse[i] = new Vector2(offsets[i].X, offsets[i].Y);
                        }
                    }

                    if (matAnimState.HasMaterialColor)
                    {
                        var c = matAnimState.GetMaterialColorForShader();
                        materialColorToUse = new Vector4(c.X, c.Y, c.Z, c.W);
                    }
                }

                // Get material stages count
                int stageCount = material?.MatData?.Layers?.Length ?? 1;
                if (stageCount == 0) stageCount = 1;

                // Create draw call for each material stage
                // Game renders multi-stage materials as multiple draw calls
                for (int stageIdx = 0; stageIdx < stageCount; stageIdx++)
                {
                    var drawCall = CreateDrawCall(
                        project,
                        mesh,
                        primitiveRange,
                        effectiveTransform,
                        material,
                        stageIdx,
                        layer,
                        textureManager,
                        uvOffsetsToUse,
                        materialColorToUse,
                        hasSkeleton,
                        effectiveBoneMatrices,
                        invBoneMatrices,
                        mesh.MeshData?.BlendJoints ?? Array.Empty<BlendJoint>());

                    // Route draw call to appropriate view bins based on view mask
                    // Mirror surfaces are also collected separately for stencil rendering
                    if (isMirrorSurface && layerVisibility.UseReflections)
                    {
                        // Collect mirror surface for stencil rendering
                        Guid mirrorId = gameObject?.Id ?? model.Id;
                        if (!_mirrorSurfaces.TryGetValue(mirrorId, out var mirrorSurface))
                        {
                            mirrorSurface = MirrorSurface.FromTransform(transform, mirrorId);
                            _mirrorSurfaces[mirrorId] = mirrorSurface;
                        }
                        mirrorSurface.DrawCalls.Add(drawCall);
                    }

                    // Add to view bins (main and/or mirror based on viewMask)
                    AddToViews(drawCall, viewMask);
                }
            }
        }
    }

    private DrawCall CreateDrawCall(
        Project? project,
        GowMesh mesh,
        MeshRenderer.PrimitiveRange primitiveRange,
        Matrix4 transform,
        GowMaterial? material,
        int stageIndex,
        int layer,
        TextureManager textureManager,
        Vector2[] uvOffsets,
        Vector4 materialColor,
        bool useSkinning,
        System.Numerics.Matrix4x4[]? boneMatrices,
        System.Numerics.Matrix4x4[]? invBoneMatrices,
        BlendJoint[] blendJoints)
    {
        // Get UV layer index from stage-to-UV mapping (inline array is always 4 elements)
        var uvLayerIndex = (stageIndex < 4) ? primitiveRange.StageToUVLayerMapping[stageIndex] : 0;

        var drawCall = new DrawCall
        {
            Mesh = mesh,
            PrimitiveRange = primitiveRange,
            Transform = transform,
            Material = material,
            MaterialStageIndex = stageIndex,
            UVLayerIndex = uvLayerIndex,
            Layer = layer,
            UVOffsets = uvOffsets,
            MaterialColor = materialColor,
            UseSkinning = useSkinning,
            BoneMatrices = boneMatrices,
            InvBoneMatrices = invBoneMatrices,
            // Joint mapping for proper skinning
            JointMap = primitiveRange.JointMap,
            MeshSkeletonJointsCount = primitiveRange.MeshSkeletonJointsCount,
            BlendJoints = blendJoints,
            UseInvertedMatrix = primitiveRange.UseInvertedMatrix
        };

        // Mark secondary layers (stageIndex > 0) for depth function adjustment
        // Secondary layers render on top of layer 0 at same depth, need Lequal
        drawCall.IsSecondaryLayer = stageIndex > 0;

        // Apply material header color (m_AmbientDiffuseSpecCoeff) and alpha
        // Game formula: materialColor = header * animation * stage
        if (material?.MatData != null)
        {
            var mat = material.MatData;
            var hdr = mat.m_AmbientDiffuseSpecCoeff;
            float headerAlpha = mat.m_fAlpha != 0 ? mat.m_fAlpha : mat.m_fDefaultAlpha;

            drawCall.MaterialColor = new Vector4(
                drawCall.MaterialColor.X * hdr.X,
                drawCall.MaterialColor.Y * hdr.Y,
                drawCall.MaterialColor.Z * hdr.Z,
                drawCall.MaterialColor.W * headerAlpha);

            var em = mat.m_EmissiveColor;
            drawCall.EmissiveColor = new Vector3(em.X / 128f, em.Y / 128f, em.Z / 128f);
        }

        // Get material stage for this draw call
        RenMaterialStage? stage = null;
        if (material?.MatData?.Layers != null && stageIndex < material.MatData.Layers.Length)
        {
            stage = material.MatData.Layers[stageIndex];
        }

        // Set reflection flag from material stage
        if (stage != null)
        {
            drawCall.IsReflection = stage.MatFlagBlendStrange;
        }

        // Determine blend mode and sublayer from stage flags
        // SubLayers: 0=Opaque, 1=AlphaCutout, 2=OpaqueAA, 3=NS, 4=AlphaBlend, 5=Additive, 6=AlphaBlend2, 7=FX
        if (stage != null)
        {
            if (stage.MatFlagBlendAdditive)
            {
                drawCall.BlendMode = BlendMode.Additive;
                drawCall.SubLayer = 5;  // Additive sublayer
            }
            else if (stage.MatFlagBlendSubtract)
            {
                drawCall.BlendMode = BlendMode.Subtractive;
                drawCall.SubLayer = 4;  // AlphaBlend sublayer
            }
            else if (stage.MatFlagBlendStrange)
            {
                // Environment map: (Cd-Cs)*As + Cs = Cs*(1-As) + Cd*As
                drawCall.BlendMode = BlendMode.EnvMap;
                drawCall.SubLayer = 6;  // AlphaBlend2 sublayer
            }
            else if (stage.MatFlagDisableDepthWrite || stage.m_fAlpha < 1.0f)
            {
                // DisableDepthWrite or layer alpha < 1.0 indicates transparency
                drawCall.BlendMode = BlendMode.AlphaBlend;
                drawCall.SubLayer = 4;  // AlphaBlend sublayer
            }
            else if (stage.MatFlagAlphaCutout)
            {
                // Alpha cutout - opaque blend with alpha test in shader
                // Note: MatFlagBlendAlpha (bit 26) is NOT checked here — it's part of the
                // GS ALPHA register byte (0x44), not a standalone blend enable flag.
                // 86.6% of game materials have it set, including plain opaque ones.
                drawCall.BlendMode = BlendMode.Opaque;
                drawCall.SubLayer = 1;  // AlphaCutout sublayer
                drawCall.IsAlphaCutout = true;
            }
            else
            {
                // Fully opaque
                drawCall.BlendMode = BlendMode.Opaque;
                drawCall.SubLayer = 0;
            }

            drawCall.MaterialColor = new Vector4(
                drawCall.MaterialColor.X * stage.m_NormalisedColorOffset.X,
                drawCall.MaterialColor.Y * stage.m_NormalisedColorOffset.Y,
                drawCall.MaterialColor.Z * stage.m_NormalisedColorOffset.Z,
                drawCall.MaterialColor.W * stage.m_NormalisedColorOffset.W);

            // Apply layer alpha to material color
            if (stage.m_fAlpha < 1.0f)
            {
                drawCall.MaterialColor = new Vector4(
                    drawCall.MaterialColor.X,
                    drawCall.MaterialColor.Y,
                    drawCall.MaterialColor.Z,
                    drawCall.MaterialColor.W * stage.m_fAlpha);
            }

            // Store depth write flag from material layer (bit 19 = ZBUF.ZMSK)
            drawCall.DisableDepthWrite = stage.MatFlagDisableDepthWrite;
        }
        else
        {
            // No stage info - default to opaque with depth write enabled
            drawCall.BlendMode = BlendMode.Opaque;
            drawCall.SubLayer = 0;
            drawCall.DisableDepthWrite = false;
        }

        // Get texture for this stage by index.
        // material.Textures[] is populated during name resolution in layer order,
        // so stageIndex maps directly to the texture list index.
        GowTexture? resolvedTexture = null;
        if (material != null && stageIndex < material.Textures.Count)
        {
            resolvedTexture = material.Textures[stageIndex];
            if (resolvedTexture != null)
            {
                drawCall.TextureId = textureManager.GetOrUploadTexture(resolvedTexture);
            }
        }

        // Fall back to first texture if stage index is out of range
        if (resolvedTexture == null && material != null && material.Textures.Count > 0)
        {
            resolvedTexture = material.Textures[0];
            if (resolvedTexture != null)
            {
                drawCall.TextureId = textureManager.GetOrUploadTexture(resolvedTexture);
            }
        }

        // If blend mode is opaque but texture has transparent pixels, switch to alpha cutout
        // This handles cases where material flags don't indicate transparency but texture does
        if (drawCall.BlendMode == BlendMode.Opaque && !drawCall.IsAlphaCutout && resolvedTexture != null)
        {
            if (resolvedTexture.HasTransparentPixels())
            {
                // Use alpha cutout (alpha test) rather than alpha blend
                drawCall.SubLayer = 1; // AlphaCutout sublayer
                drawCall.IsAlphaCutout = true;
            }
        }

        // Calculate sort key for batching (includes mesh ID for VAO grouping)
        if (!_meshSortIds.TryGetValue(mesh.Id, out int meshSortId))
        {
            meshSortId = _nextMeshSortId++;
            _meshSortIds[mesh.Id] = meshSortId;
        }
        drawCall.SortKey = CalculateSortKey(drawCall, meshSortId);

        return drawCall;
    }

    private static int DetermineLayer(
        Project? project,
        GowModel model,
        GowGameObjectInstance? gameObject,
        GowMaterial? material)
    {
        // Priority: MDL HasLayerID > Script attachments > Material flags

        if (model.MdlData.HasLayerID)
        {
            return (int)Math.Min(model.MdlData.LayerID, 4);
        }

        if (gameObject != null && gameObject.IsSky())
            return 1;
        if (model.IsSky())
            return 1;

        // Mirror surfaces should render in Main layer (2), not Background (0)
        // They need to be occluded by and occlude other scene geometry properly.
        // Note: True background elements use HasLayerID, not script detection.
        // Mirror surfaces with SCR_Mirror scripts are floor/wall reflections in the scene.
        // if (gameObject != null && gameObject.IsMirror(project))
        //     return 0;
        // if (model.IsMirror(project))
        //     return 0;

        if (material?.MatData != null)
        {
            material.MatData.CalculateLayerFromFlags();
            return material.MatData._uLayerID;
        }

        return 2; // Default to main layer
    }

    private static uint CalculateSortKey(DrawCall drawCall, int meshSortId)
    {
        // Sort by mesh (VAO) first for batching, then texture, then blend mode
        uint key = (uint)(meshSortId & 0xFFF);
        key = (key << 16) | ((uint)drawCall.TextureId & 0xFFFF);
        key = (key << 4) | (uint)drawCall.BlendMode;
        return key;
    }

    /// Execute all draw calls in proper order (view 0 only - main scene).
    /// Use ExecuteWithMirrors for full mirror/reflection support.
    public void Execute(
        MeshRenderer meshRenderer,
        ShaderProgram shader,
        Matrix4 view,
        Matrix4 projection,
        LayerVisibilitySettings layerVisibility,
        Matrix4? skyView = null,
        Vector3? cameraPosition = null)
    {
        shader.Use();
        shader.SetMatrix4("uProjection", projection);

        // GOW uses double-sided meshes due to triangle strip compression
        GL.Disable(EnableCap.CullFace);

        _stateTracker.Reset();

        // Render view 0 (main scene) only
        RenderView(0, meshRenderer, shader, view, skyView, layerVisibility, cameraPosition ?? Vector3.Zero);

        // Restore state
        GL.Disable(EnableCap.Blend);
        GL.BlendEquation(BlendEquationMode.FuncAdd);
        GL.DepthMask(true);
        shader.SetInt("uUseSsbo", 0);
    }

    /// Render a single view's content with layer/sublayer filtering.
    private void RenderView(int viewIdx, MeshRenderer meshRenderer, ShaderProgram shader, Matrix4 view, Matrix4? skyView, LayerVisibilitySettings layerVisibility, Vector3 cameraPosition)
    {
        RenderViewSublayers(viewIdx, meshRenderer, shader, view, skyView, layerVisibility, 0, SubLayerCount - 1, false, cameraPosition);
    }

    /// Render a range of sublayers for a view.
    private void RenderViewSublayers(int viewIdx, MeshRenderer meshRenderer, ShaderProgram shader, Matrix4 view, Matrix4? skyView, LayerVisibilitySettings layerVisibility, int minSublayer, int maxSublayer, bool skipSkyLayer = false, Vector3 cameraPosition = default)
    {
        for (int layer = 0; layer < LayerCount; layer++)
        {
            if (!layerVisibility.IsLayerVisible(layer)) continue;

            bool isSkyLayer = layer == 1;
            bool useSkyMode = isSkyLayer && skyView.HasValue && layerVisibility.UseSkyRendering;

            if (skipSkyLayer && isSkyLayer) continue;

            if (useSkyMode)
                shader.SetMatrix4("uView", skyView!.Value);
            else
                shader.SetMatrix4("uView", view);

            int actualMinSublayer = isSkyLayer && useSkyMode ? 0 : minSublayer;
            int actualMaxSublayer = isSkyLayer && useSkyMode ? SubLayerCount - 1 : maxSublayer;

            for (int sublayer = actualMinSublayer; sublayer <= actualMaxSublayer; sublayer++)
            {
                if (!layerVisibility.IsSubLayerVisible(layer, sublayer)) continue;

                var drawCalls = _drawCalls[viewIdx, layer, sublayer];
                if (drawCalls.Count == 0) continue;

                drawCalls.Sort((a, b) => a.SortKey.CompareTo(b.SortKey));

                // Use SSBO+MDI batched path
                ExecuteBatched(drawCalls, meshRenderer, shader);
            }

            if (useSkyMode)
            {
                GL.DepthMask(true);
                GL.ClearDepth(1.0);
                GL.Clear(ClearBufferMask.DepthBufferBit);
                _stateTracker.Reset();
            }
        }
    }

    /// SSBO+MDI batched execution: upload all draw data to SSBO, then issue MDI calls per batch.
    private void ExecuteBatched(List<DrawCall> drawCalls, MeshRenderer meshRenderer, ShaderProgram shader)
    {
        var batches = _gpuData.PrepareFrame(drawCalls, meshRenderer);

        shader.Use();
        shader.SetInt("uUseSsbo", 1);
        shader.SetInt("uTexture", 0); // texture always on unit 0

        _gpuData.BindIndirectBuffer();

        int lastVao = -1;

        foreach (var batch in batches)
        {
            // GL state changes with tracking
            _stateTracker.ApplyBlendMode(batch.BlendMode);
            // Depth mask: blend mode sets a default, DisableDepthWrite overrides to false.
            // Non-opaque blend modes default to no depth write; opaque defaults to depth write.
            bool wantDepthWrite = (batch.BlendMode == BlendMode.Opaque) && !batch.DisableDepthWrite;
            _stateTracker.ApplyDepthMask(wantDepthWrite);
            _stateTracker.ApplyDepthFunc(batch.IsSecondaryLayer ? DepthFunction.Lequal : DepthFunction.Less);
            _stateTracker.ApplyTexture(batch.TextureId, shader);

            // Bind VAO if changed
            if (batch.VaoHandle != lastVao)
            {
                GL.BindVertexArray(batch.VaoHandle);
                lastVao = batch.VaoHandle;
            }

            // Individual draws reading per-draw data from SSBO
            // (MDI with gl_DrawID would avoid per-draw uniform, but requires driver extension)
            for (int i = 0; i < batch.DrawCount; i++)
            {
                int drawIdx = batch.FirstDrawIndex + i;
                shader.SetInt("uDrawIndex", drawIdx);

                var dc = drawCalls[drawIdx];
                IntPtr indexOffset = new IntPtr(dc.PrimitiveRange.IndexOffset * sizeof(int));
                GL.DrawElements(PrimitiveType.Triangles, dc.PrimitiveRange.IndexCount,
                    DrawElementsType.UnsignedInt, indexOffset);
            }
        }

        GL.BindVertexArray(0);
        _gpuData.UnbindIndirectBuffer();
    }

    /// Execute all draw calls. Mirror reflection rendering is currently disabled.
    /// Just renders view 0 (main scene) normally.
    /// <param name="cameraPosition">Camera position for distance-based sorting of transparent objects</param>
    public void ExecuteWithMirrors(
        MeshRenderer meshRenderer,
        ShaderProgram shader,
        Matrix4 view,
        Matrix4 projection,
        LayerVisibilitySettings layerVisibility,
        Matrix4? skyView,
        Vector3? cameraPosition = null)
    {
        // Simply delegate to Execute - mirror rendering is disabled for now
        Execute(meshRenderer, shader, view, projection, layerVisibility, skyView, cameraPosition);
    }

}
