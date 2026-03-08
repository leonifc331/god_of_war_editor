using System.Numerics;

namespace GowEditor.Serialization;

/// Blend modes for material rendering (maps to PS2 GS ALPHA register values)
public enum BlendMode
{
    ///No blending, full opacity (ALPHA=0x40)
    Opaque = 0,

    ///Standard alpha blend: (Cs-Cd)*As + Cd (ALPHA=0x44)
    AlphaBlend = 1,

    ///Additive: (Cs-0)*As + Cd = Cs*As + Cd (ALPHA=0x48)
    Additive = 2,

    ///Subtractive: (0-Cs)*As + Cd = Cd - Cs*As (ALPHA=0x42)
    Subtractive = 3,

    Substractive2 = 4,

    ///Environment map: (Cd-Cs)*As + Cs = Cs*(1-As) + Cd*As (ALPHA=0x01)
    EnvMap = 5,
}

/// MAT (Material) file - defines surface properties and texture layers.
/// GOW2: renMaterial (80 bytes runtime, 0x38 bytes file header)
/// Magic: 0x00000008
public class Mat
{
    public const uint MAT_MAGIC = 0x00000008;
    public const int HEADER_SIZE = 0x38;   // 56 bytes
    public const int LAYER_SIZE = 0x40;    // 64 bytes

    public uint Unk0x04 { get; set; } = 0; // 0x04: Unknown

    // Header fields (0x38 bytes) - maps to renMaterial in GOW2
    public Vector3 m_AmbientDiffuseSpecCoeff { get; set; }       // 0x08: Ambient/Diffuse/Spec coefficient RGB
    public float m_fSpecularFocusCoeff { get; set; }             // 0x14: Specular focus coefficient
    public Vector3 m_EmissiveColor { get; set; }                 // 0x18: Emissive/Self-illumination color RGB
    public float m_fAlpha { get; set; }                          // 0x24: Alpha value (was Reflectivity2)
    public float m_fDefaultAlpha { get; set; }                   // 0x28: Default alpha (was FloatAnimRelated0x28)
    public float Unk0x2c { get; set; }                           // 0x2C: Unknown float
    public uint Unk0x30 { get; set; }                            // 0x30: Unknown

    public RenMaterialStage[] Layers { get; set; } = Array.Empty<RenMaterialStage>(); // m_pStages - Material stages

    /// Runtime sublayer values assigned by renMasterServer::SeparateMaterialsByFlags_perView @ 0x155ab0.
    /// These determine the render bucket order within each view.
    /// Verified against runtime data: only values 1, 2, 4 observed on Olymp04.
    /// The sort initialization function assigns sublayers based on:
    ///   - GS ALPHA byte (bits 24-31): determines blend mode
    ///   - MatFlagDisableDepthWrite (bit 19): separates transparent from opaque
    /// Note: sublayer 0 is reserved for skybox/background in the boundary table.
    public enum SubLayer
    {
        Background = 0,           // Reserved for skybox/background (view boundary base)
        OpaqueDefault = 1,        // GS=0x44 opaque (with or without AlphaCutout) — vast majority
        SubtractiveBlend = 2,     // GS=0x42 subtractive blend (Cd - Cs*As) — shadows, lava
        Unused3 = 3,              // Not observed in runtime data
        AdditiveBlend = 4,        // GS=0x48 additive blend (Cs*As + Cd) — glows, fire, trails
        Unused5 = 5,              // Not observed in runtime data
        Unused6 = 6,              // Not observed in runtime data
        Unused7 = 7,              // Not observed in runtime data
    };

    // Runtime rendering properties (calculated from material properties)
    public ushort m_uSortKey { get; set; }
    public SubLayer m_uTransparencySubLayer { get; set; }
    // 0 = Background, 1 = Sky, 2 = Main (default), 3 = Overlay, 4 = UI/Flash
    public int _uLayerID { get; set; } = 2;

    // Blend mode for OpenGL rendering (calculated from sublayer)
    public BlendMode BlendMode => m_uTransparencySubLayer switch
    {
        SubLayer.AdditiveBlend => BlendMode.Additive,
        SubLayer.SubtractiveBlend => BlendMode.Subtractive,
        SubLayer.OpaqueDefault => BlendMode.Opaque,
        _ => BlendMode.Opaque
    };

    /// Calculate sort key for rendering order (placeholder - actual sort keys assigned at runtime)
    public void CalculateSortKey()
    {
        // Sort key is determined by FixSortKeys at runtime based on layer and sublayer
        // Here we just set a default value; actual rendering order uses layer + sublayer
        m_uSortKey = (ushort)(_uLayerID * 1000 + (int)m_uTransparencySubLayer);
    }

    /// Determines material sublayer for rendering order.
    /// Verified against GOW1 runtime: renMasterServer::SeparateMaterialsByFlags_perView @ 0x155ab0
    /// assigns sublayers based on the GS ALPHA byte (bits 24-31) + NoZWrite (bit 19).
    ///
    /// Runtime mapping (from Olymp04, 348 materials):
    ///   GS=0x44, noZWrite=0 → SubLayer 1 (OpaqueDefault) — 277 materials
    ///   GS=0x42, noZWrite=1 → SubLayer 2 (SubtractiveBlend) — 4 materials
    ///   GS=0x48, noZWrite=1 → SubLayer 4 (AdditiveBlend) — 67 materials
    ///
    /// Note: AlphaCutout (bit 2) does NOT change the sublayer — both opaque and alpha-cutout
    /// materials with GS=0x44 are in sublayer 1. The AlphaCutout flag affects the VU1 microcode
    /// selection (via RenTriParm._Flags) and GS TEST register, not the render order.
    public void CalculateSubLayer()
    {
        m_uTransparencySubLayer = SubLayer.OpaqueDefault;

        if (Layers.Length == 0)
            return;

        var layer = Layers[0];

        // Additive (GS=0x48): Cs*As + Cd — glows, fire, trails
        if (layer.MatFlagBlendAdditive)
        {
            m_uTransparencySubLayer = SubLayer.AdditiveBlend;
            return;
        }

        // Subtractive (GS=0x42): Cd - Cs*As — shadows, lava
        if (layer.MatFlagBlendSubtract)
        {
            m_uTransparencySubLayer = SubLayer.SubtractiveBlend;
            return;
        }

        // TODO: env map (GS=0x01, MatFlagBlendStrange) — only appears on 2nd layers,
        // never as primary stage. Needs investigation for sublayer assignment.
        // if (layer.MatFlagBlendStrange) { ... }
    }

    /// Determine which render layer this material belongs to from flags.
    /// Based on GOW layer system (from reverse engineering):
    /// Layer assignment is stored in bits 32-39 of material flags (Flags[1] bits 0-7).
    ///
    /// Flag patterns from FixSortKeysByLayer:
    /// 0x01 (bit 0) = Layer 0 (Background)
    /// 0x02 (bit 1) = Layer 1 (Sky)
    /// 0x04 (bit 2) = Layer 2 (Main geometry) - DEFAULT
    /// 0x08 (bit 3) = Layer 3 (Effects/Overlay)
    /// 0x10 (bit 4) = Layer 4 (UI/Flash)
    public void CalculateLayerFromFlags()
    {
        // Default to Layer 2 (main geometry)
        _uLayerID = 2;

        if (Layers.Length == 0) return;

        // Check bits 32-39 of first layer's flags
        // m_MaterialFlags._Flags bits 32-63 (stored as Flags[1] bits 0-31)
        uint layerFlags = Layers[0].MatFlagLayerSelection;

        // Check from highest priority to lowest
        if ((layerFlags & 0x10) != 0)
            _uLayerID = 4;
        else if ((layerFlags & 0x08) != 0)
            _uLayerID = 3;
        else if ((layerFlags & 0x04) != 0)
            _uLayerID = 2;
        else if ((layerFlags & 0x02) != 0)
            _uLayerID = 1;
        else if ((layerFlags & 0x01) != 0)
            _uLayerID = 0;
    }

    public static Mat Parse(BufStack buf)
    {
        var headerBuf = buf.SubBuf("MAT_Header", 0).SetSize(HEADER_SIZE);

        var magic = headerBuf.ReadU32();
        if (magic != MAT_MAGIC)
        {
            throw new InvalidDataException($"Invalid MAT magic: 0x{magic:X8}, expected 0x{MAT_MAGIC:X8}");
        }

        var mat = new Mat
        {
            Unk0x04 = headerBuf.ReadU32(),
            m_AmbientDiffuseSpecCoeff = new Vector3(headerBuf.ReadF32(), headerBuf.ReadF32(), headerBuf.ReadF32()),
            m_fSpecularFocusCoeff = headerBuf.ReadF32(),
            m_EmissiveColor = new Vector3(headerBuf.ReadF32(), headerBuf.ReadF32(), headerBuf.ReadF32()),
            m_fAlpha = headerBuf.ReadF32(),
            m_fDefaultAlpha = headerBuf.ReadF32(),
            Unk0x2c = headerBuf.ReadF32(),
            Unk0x30 = headerBuf.ReadU32()
        };

        var layerCount = headerBuf.ReadU32();

        // Read layers (renMaterialStage)
        mat.Layers = new RenMaterialStage[layerCount];
        for (int i = 0; i < layerCount; i++)
        {
            var layerBuf = buf.SubBuf($"MAT_Layer[{i}]", HEADER_SIZE + i * LAYER_SIZE).SetSize(LAYER_SIZE);

            var layer = new RenMaterialStage
            {
                _Flags = layerBuf.ReadU64(),
                _FlagsMask = layerBuf.ReadU64(),
                Texture = layerBuf.ReadFixedString(24),
                m_NormalisedColorOffset = new Vector4(
                    layerBuf.ReadF32(),
                    layerBuf.ReadF32(),
                    layerBuf.ReadF32(),
                    layerBuf.ReadF32()
                ),
                m_fAlpha = layerBuf.ReadF32(),
                _uFlags = layerBuf.ReadU32()
            };

            layer.ParseFlags();
            mat.Layers[i] = layer;
        }

        // Validate stage count (max 4 stages supported by StageToUVLayerMapping)
        if (layerCount > 4)
        {
            throw new InvalidDataException($"Material has {layerCount} stages (> 4 not supported)");
        }

        return mat;
    }

    public byte[] Marshal()
    {
        var totalSize = HEADER_SIZE + (Layers.Length * LAYER_SIZE);
        var result = new byte[totalSize];
        var ms = new MemoryStream(result);
        var writer = new BinaryWriter(ms);

        // Write header
        writer.Write(MAT_MAGIC);
        writer.Write(Unk0x04);
        writer.Write(m_AmbientDiffuseSpecCoeff.X);
        writer.Write(m_AmbientDiffuseSpecCoeff.Y);
        writer.Write(m_AmbientDiffuseSpecCoeff.Z);
        writer.Write(m_fSpecularFocusCoeff);
        writer.Write(m_EmissiveColor.X);
        writer.Write(m_EmissiveColor.Y);
        writer.Write(m_EmissiveColor.Z);
        writer.Write(m_fAlpha);
        writer.Write(m_fDefaultAlpha);
        writer.Write(Unk0x2c);
        writer.Write(Unk0x30);
        writer.Write((uint)Layers.Length);

        // Write layers
        foreach (var layer in Layers)
        {
            writer.Write(layer._Flags);
            writer.Write(layer._FlagsMask);

            var textureBytes = new byte[24];
            if (!string.IsNullOrEmpty(layer.Texture))
            {
                var strBytes = System.Text.Encoding.ASCII.GetBytes(layer.Texture);
                var copyLen = Math.Min(strBytes.Length, 23);
                Array.Copy(strBytes, textureBytes, copyLen);
            }
            writer.Write(textureBytes);

            writer.Write(layer.m_NormalisedColorOffset.X);
            writer.Write(layer.m_NormalisedColorOffset.Y);
            writer.Write(layer.m_NormalisedColorOffset.Z);
            writer.Write(layer.m_NormalisedColorOffset.W);
            writer.Write(layer.m_fAlpha);
            writer.Write(layer._uFlags);
        }

        return result;
    }

    public override string ToString()
    {
        return $"MAT: m_AmbientDiffuseSpecCoeff=({m_AmbientDiffuseSpecCoeff.X:F2},{m_AmbientDiffuseSpecCoeff.Y:F2},{m_AmbientDiffuseSpecCoeff.Z:F2}), layers={Layers.Length}";
    }
}

/// Material layer (texture stage).
/// GOW2: renMaterialStage (72 bytes runtime, 0x40 bytes file)
public class RenMaterialStage
{
    // Header fields (0x40 bytes) - maps to renMaterialStage in GOW2
    public ulong _Flags { get; set; } = 0;              // 0x00: m_MaterialFlags._Flags (renMaterialFlags)
    public ulong _FlagsMask { get; set; } = 0;              // 0x08: m_MaterialFlags._FlagsMask (renMaterialFlags)
    public string Texture { get; set; } = string.Empty;           // 0x10: Texture name (24 bytes, null-terminated)
    public Vector4 m_NormalisedColorOffset { get; set; }          // 0x28: Normalized color offset RGBA
    public float m_fAlpha { get; set; }                           // 0x38: Alpha value
    public uint _uFlags { get; set; }               // 0x3C: Default render flags (UV anim, color anim)

    public bool MatFlagClipping { get; set; } = false; // bit 1 = 0x02
    public bool MatFlagAlphaCutout { get; set; } = false; // bit 2 = 0x04 - enables alpha test/cutout
    public bool MatFlagMaybeVertexColors { get; set; } = false; // bit 6 = 0x40
    public bool MatFlagHaveTexture { get; set; } = false; // bit 7 = 0x80
    public bool MatFlagUnk8 { get; set; } = false; // bit 8 = 0x0100
    public bool MatFlagUnk9 { get; set; } = false; // bit 9 = 0x0200
    public bool MatFlagUnk10 { get; set; } = false; // bit 10 = 0x0400
    public bool MatFlagDynamicLight { get; set; } = false; // bit 11 = 0x0800
    public bool MatFlagForceTransparency { get; set; } = false; // bit 12 = 0x1000
    public bool MatFlagFilterLinear { get; set; } = false; // bit 16 = 0x1_0000
    public bool MatFlagMaybeAlphaBlendEnable { get; set; } = false; // bit 17 = 0x2000
    public bool MatFlagMaybeAdditiveEnable { get; set; } = false; // bit 18 = 0x4000
    public bool MatFlagDisableDepthWrite { get; set; } = false; // bit 19 = 0x08_0000 // ZBUF.ZMSK
    public bool MatFlagKeyNotSortedAlphaBlend { get; set; } = false; // bit 20 = 0x10_0000
    public bool MatFlagKeyNotSortedSubAlpha { get; set; } = false; // bit 21 = 0x20_0000
    public bool MatFlagKeyNotSortedAddAlpha { get; set; } = false; // bit 22 = 0x30_0000
    public bool MatFlagKeyNotSubAlpha2 { get; set; } = false; // bit 23 = 0x80_0000

    // Only ONE of these should be set at a time
    public bool MatFlagBlendStrange { get; set; } = false;   // bit 24 = 0x0100_0000 (environment map/reflection)
    public bool MatFlagBlendSubtract { get; set; } = false;  // bit 25 = 0x0200_0000 (subtractive blend)
    public bool MatFlagBlendAlpha { get; set; } = false;     // bit 26 = 0x0400_0000 (alpha blend / "usual")
    public bool MatFlagBlendAdditive { get; set; } = false;  // bit 27 = 0x0800_0000 (additive blend)

    // Bits 24-31 map directly to PS2 GS ALPHA register {A[1:0],B[3:2],C[5:4],D[7:6]}
    // Formula: Output = (A-B)*C>>7 + D, where A/B/D={Cs,Cd,0}, C={As,Ad,FIX}
    // FIX is always 0x80 (1.0) at runtime, set by RenderLayer GIF init
    // 0x00 = (Cs-Cs)*As + Cs = Cs (source copy)
    // 0x40 = (Cs-Cs)*As + Cd = Cd (dest only)
    // 0x42 = ( 0-Cs)*As + Cd = Cd - Cs*As (subtractive)
    // 0x44 = (Cs-Cd)*As + Cd (standard alpha blend) — MOST COMMON in GOW1
    // 0x48 = (Cs- 0)*As + Cd = Cs*As + Cd (additive)
    public byte MatFlagGSAlphaRegister { get; set; } = 0; // bits 24-31 = 0xff00_0000
    // 0x10 - Layer4Top
    // 0x08 - Layer3Top
    // 0x04 - Layer2Top
    // 0x02 - Layer1Top
    // 0x01 - Layer1Bottom
    public byte MatFlagLayerSelection { get; set; } = 0; // bits 32-36 =  0x1f_0000_0000
    public bool MatFlagUnkSortSpecial44 { get; set; } = false; // bit 44 = 0x1000_0000_0000
    public bool MatFlagUnkSortSpecial50 { get; set; } = false; // bit 50 = 0x04_0000_0000_0000
    public bool MatFlagBillboard { get; set; } = false; // bit 52 = 0x10_0000_0000_0000
    public bool MatFlagUnkSortSpecial56 { get; set; } = false; // bit 56 = 0x0100_0000_0000_0000
    public bool MatFlagMirrorViewOnly { get; set; } = false; // bit 57 = 0x0200_0000_0000_0000
    public bool MatFlagSortSecond { get; set; } = false; // bit 58 = 0x1000_0000_0000_0000 - Globally second in queue
    public bool MatFlagSortFirst { get; set; } = false; // bit 60 = 0x1000_0000_0000_0000 - Globally first in queue
    public bool MatFlagBothViews { get; set; } = false; // bit 61 = 0x2000_0000_0000_0000
    public bool MatFlagFaceCamera { get; set; } = false; // bit 62 = 0x4000_0000_0000_0000
    public bool MatFlagZBias { get; set; } = false; // bit 63 = 0x8000_0000_0000_0000

    public bool FlagAnimationUVEnabled { get; set; } = false;
    public bool FlagAnimationColorEnabled { get; set; } = false;

    // Compatibility: Flags array access (splits _Flags and _FlagsMask into dwords)
    public uint[] Flags => new uint[]
    {
        (uint)(_Flags & 0xFFFFFFFF),
        (uint)((_Flags >> 32) & 0xFFFFFFFF),
        (uint)(_FlagsMask & 0xFFFFFFFF),
        (uint)((_FlagsMask >> 32) & 0xFFFFFFFF)
    };


    public void ParseFlags()
    {
        MatFlagClipping = ((_Flags >> 1) & 1) != 0;
        MatFlagAlphaCutout = ((_Flags >> 2) & 1) != 0; // bit 2 = 0x04 - alpha test/cutout

        MatFlagMaybeVertexColors = ((_Flags >> 6) & 1) != 0;
        MatFlagHaveTexture = ((_Flags >> 7) & 1) != 0;
        MatFlagUnk8 = ((_Flags >> 8) & 1) != 0;
        MatFlagUnk9 = ((_Flags >> 9) & 1) != 0;
        MatFlagUnk10 = ((_Flags >> 10) & 1) != 0;
        MatFlagDynamicLight = ((_Flags >> 11) & 1) != 0;
        MatFlagForceTransparency = ((_Flags >> 12) & 1) != 0;
        // bit 13-15 unknown
        MatFlagFilterLinear = ((_Flags >> 16) & 1) != 0; // bit 16 = 0x1_0000 (confirmed from golang)
        MatFlagMaybeAlphaBlendEnable = ((_Flags >> 17) & 1) != 0;
        MatFlagMaybeAdditiveEnable = ((_Flags >> 18) & 1) != 0;
        MatFlagDisableDepthWrite = ((_Flags >> 19) & 1) != 0;
        MatFlagKeyNotSortedAlphaBlend = ((_Flags >> 20) & 1) != 0;
        MatFlagKeyNotSortedSubAlpha = ((_Flags >> 21) & 1) != 0;
        MatFlagKeyNotSortedAddAlpha = ((_Flags >> 22) & 1) != 0;
        MatFlagKeyNotSubAlpha2 = ((_Flags >> 23) & 1) != 0;

        // GOW1: bits 24-27 are individual blend mode flags
        MatFlagBlendStrange = ((_Flags >> 24) & 1) != 0;   // bit 24 = environment map
        MatFlagBlendSubtract = ((_Flags >> 25) & 1) != 0;  // bit 25 = subtractive
        MatFlagBlendAlpha = ((_Flags >> 26) & 1) != 0;     // bit 26 = alpha blend
        MatFlagBlendAdditive = ((_Flags >> 27) & 1) != 0;  // bit 27 = additive

        // GOW2: bits 24-31 as packed GS ALPHA register value
        MatFlagGSAlphaRegister = (byte)((_Flags >> 24) & 0xff);

        MatFlagLayerSelection = (byte)((_Flags >> 32) & 0x1f);

        MatFlagUnkSortSpecial44 = ((_Flags >> 44) & 1) != 0;

        MatFlagUnkSortSpecial50 = ((_Flags >> 50) & 1) != 0;
        MatFlagBillboard = ((_Flags >> 52) & 1) != 0;
        MatFlagUnkSortSpecial56 = ((_Flags >> 56) & 1) != 0;
        MatFlagMirrorViewOnly = ((_Flags >> 57) & 1) != 0;
        MatFlagSortSecond = ((_Flags >> 58) & 1) != 0;

        MatFlagSortFirst = ((_Flags >> 60) & 1) != 0;
        MatFlagBothViews = ((_Flags >> 61) & 1) != 0;
        MatFlagFaceCamera = ((_Flags >> 62) & 1) != 0;
        MatFlagZBias = ((_Flags >> 63) & 1) != 0;

        FlagAnimationUVEnabled = (_uFlags & 1) != 0;
        FlagAnimationColorEnabled = (_uFlags & 2) != 0;

        // GOW1 and GOW2 have different flag layouts. In GOW2, bits 24-31 map to GS ALPHA register
        // (0x40=opaque, 0x42=sub, 0x44=blend, 0x48=add). GOW1 uses different bit assignments.
        // Don't validate strictly - allow any value for cross-game compatibility.
    }

    public void BuildFlags()
    {
        _Flags = 0;
        if (MatFlagClipping)              _Flags |= (1UL << 1);
        if (MatFlagAlphaCutout)           _Flags |= (1UL << 2);
        if (MatFlagMaybeVertexColors)     _Flags |= (1UL << 6);
        if (MatFlagHaveTexture)           _Flags |= (1UL << 7);
        if (MatFlagUnk8)                  _Flags |= (1UL << 8);
        if (MatFlagUnk9)                  _Flags |= (1UL << 9);
        if (MatFlagUnk10)                 _Flags |= (1UL << 10);
        if (MatFlagDynamicLight)          _Flags |= (1UL << 11);
        if (MatFlagForceTransparency)     _Flags |= (1UL << 12);
        if (MatFlagFilterLinear)          _Flags |= (1UL << 16);
        if (MatFlagMaybeAlphaBlendEnable) _Flags |= (1UL << 17);
        if (MatFlagMaybeAdditiveEnable)   _Flags |= (1UL << 18);
        if (MatFlagDisableDepthWrite)     _Flags |= (1UL << 19);
        if (MatFlagKeyNotSortedAlphaBlend)_Flags |= (1UL << 20);
        if (MatFlagKeyNotSortedSubAlpha)  _Flags |= (1UL << 21);
        if (MatFlagKeyNotSortedAddAlpha)  _Flags |= (1UL << 22);
        if (MatFlagKeyNotSubAlpha2)       _Flags |= (1UL << 23);
        _Flags |= ((ulong)MatFlagGSAlphaRegister << 24);
        _Flags |= ((ulong)(MatFlagLayerSelection & 0x1f) << 32);
        if (MatFlagUnkSortSpecial44)      _Flags |= (1UL << 44);
        if (MatFlagUnkSortSpecial50)      _Flags |= (1UL << 50);
        if (MatFlagBillboard)             _Flags |= (1UL << 52);
        if (MatFlagUnkSortSpecial56)      _Flags |= (1UL << 56);
        if (MatFlagMirrorViewOnly)        _Flags |= (1UL << 57);
        if (MatFlagSortSecond)            _Flags |= (1UL << 58);
        if (MatFlagSortFirst)             _Flags |= (1UL << 60);
        if (MatFlagBothViews)             _Flags |= (1UL << 61);
        if (MatFlagFaceCamera)            _Flags |= (1UL << 62);
        if (MatFlagZBias)                 _Flags |= (1UL << 63);

        _uFlags = 0;
        if (FlagAnimationUVEnabled)    _uFlags |= 1;
        if (FlagAnimationColorEnabled) _uFlags |= 2;
    }

    public override string ToString()
    {
        return $"Layer[0x{_Flags:X16}-0x{_uFlags:X8}]";
    }
}
