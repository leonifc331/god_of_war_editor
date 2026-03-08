namespace GowEditor.Serialization;

/// MDL file - model manifest that references meshes and materials
/// Maps to renModelLoadParm / renModel runtime container (GOW2)
/// Magic: 0x0002000f
/// Size: 0x48 bytes (72 bytes)
public class Mdl
{
    public const uint MAGIC = 0x0002000f;

    // Header fields (0x48 bytes) - matches renModelLoadParm structure
    public uint Magic { get; set; }                    // 0x00: Magic number (0x0002000f)
    public uint Unk04 { get; set; }                    // 0x04: Unknown (always 0)
    public float[] LodRanges { get; set; } = new float[3]; // 0x08-0x10: LOD distance ranges (_fSkinLODZDist, _fFadeOffNearDist, _fFadeOffFarDist)
    public uint MaterialCount { get; set; }             // 0x14: Number of textures (_uNumMaterials)
    public uint MeshCount { get; set; }                // 0x18: Number of mesh parts (_uNumChunks)
    public uint JointsCount { get; set; }              // 0x1C: Number of joints (_uNumJoints)
    public uint ModelFlags { get; set; }               // 0x20: _uModelFlags
    public uint LayerID { get; set; }                  // 0x24: _uLayerID

    // renGROBJFlags (16 bytes at 0x28-0x37)
    public uint GROBFlagsLow { get; set; }             // 0x28: renGROBJFlags._Flags (low 32 bits)
    public uint GROBFlagsHigh { get; set; }            // 0x2C: renGROBJFlags._Flags (high 32 bits) - MirrorOnly/BothViews here!
    public uint GROBFlagsMaskLow { get; set; }         // 0x30: renGROBJFlags._FlagsMask (low 32 bits)
    public uint GROBFlagsMaskHigh { get; set; }        // 0x34: renGROBJFlags._FlagsMask (high 32 bits)

    // NOTE: Fields 0x38 and 0x44 contain Maya export garbage (ASCII string fragments from scene paths)
    // They are NOT QuantOffset floats as in GOW2. Typical values: "visu", "isua", "orse", etc.
    public uint MayaGarbage38 { get; set; }           // 0x38: Maya path fragment (e.g. "visu" = 0x75736976)
    public uint Unk3c { get; set; }                    // 0x3C: _uNumScripts probably, Usually 0 or 1 (bool?)
    public uint AnimatedLayerCount { get; set; }       // 0x40: Number of animated layers (_uNumUVCoordAnimBuffers)
    public uint MayaGarbage44 { get; set; }           // 0x44: Maya path fragment or small value

    // Full 64-bit flags (renGROBJFlags._Flags)
    public ulong GROBFlags => ((ulong)GROBFlagsHigh << 32) | GROBFlagsLow;
    public ulong GROBFlagsMask => ((ulong)GROBFlagsMaskHigh << 32) | GROBFlagsMaskLow;

    // Parsed _uModelFlags properties (0x20)
    public bool IsAnimated => (ModelFlags & 0x08) != 0;
    public bool HasInverseBindMatrices => (ModelFlags & 0x10) != 0; // enables CalcSkinHierarchy: allocates args[3] with inverse bind matrices for prim flag 0x40. Also computes blend joints if _uNumBindMatrices > 0.
    public bool HasLayerID => (ModelFlags & 0x20) != 0;
    public bool IsBreakable => (ModelFlags & 0x40) != 0;
    public bool UseDualBlending => (ModelFlags & 0x80) != 0;
    public bool HasGroupVisFlags => (ModelFlags & 0x100) != 0;

    // View ID flags (renGROBJFlags high 32 bits at 0x2C) - controls which view(s) the model renders in
    // Bit 57 (0x0200000000000000) = Mirror-only view - renders ONLY in mirror/portal views
    // Bit 61 (0x2000000000000000) = Both views - renders in main AND mirror views
    public bool IsMirrorOnly => (GROBFlagsHigh & 0x02000000) != 0;  // Bit 57 = high bit 25
    public bool IsBothViews => (GROBFlagsHigh & 0x20000000) != 0;   // Bit 61 = high bit 29

    public static Mdl Parse(BufStack buf)
    {
        var headerBuf = buf.SubBuf("MDL_Header", 0).SetSize(0x48);

        var mdl = new Mdl
        {
            Magic = headerBuf.ReadU32()
        };

        if (mdl.Magic != MAGIC)
        {
            throw new InvalidDataException($"Invalid MDL magic: 0x{mdl.Magic:X8}");
        }

        mdl.Unk04 = headerBuf.ReadU32();          // 0x04
        mdl.LodRanges[0] = headerBuf.ReadF32();   // 0x08
        mdl.LodRanges[1] = headerBuf.ReadF32();   // 0x0C
        mdl.LodRanges[2] = headerBuf.ReadF32();   // 0x10
        mdl.MaterialCount = headerBuf.ReadU32();   // 0x14
        mdl.MeshCount = headerBuf.ReadU32();      // 0x18
        mdl.JointsCount = headerBuf.ReadU32();    // 0x1C
        mdl.ModelFlags = headerBuf.ReadU32();     // 0x20: _uModelFlags
        mdl.LayerID = headerBuf.ReadU32();        // 0x24: _uLayerID
        mdl.GROBFlagsLow = headerBuf.ReadU32();   // 0x28: renGROBJFlags._Flags low
        mdl.GROBFlagsHigh = headerBuf.ReadU32();  // 0x2C: renGROBJFlags._Flags high
        mdl.GROBFlagsMaskLow = headerBuf.ReadU32();  // 0x30: renGROBJFlags._FlagsMask low
        mdl.GROBFlagsMaskHigh = headerBuf.ReadU32(); // 0x34: renGROBJFlags._FlagsMask high
        mdl.MayaGarbage38 = headerBuf.ReadU32();  // 0x38: Maya export garbage
        mdl.Unk3c = headerBuf.ReadU32();          // 0x3C
        mdl.AnimatedLayerCount = headerBuf.ReadU32();  // 0x40
        mdl.MayaGarbage44 = headerBuf.ReadU32();  // 0x44: Maya export garbage

        return mdl;
    }

    public byte[] Marshal()
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        writer.Write(MAGIC);
        writer.Write(Unk04);
        writer.Write(LodRanges[0]);
        writer.Write(LodRanges[1]);
        writer.Write(LodRanges[2]);
        writer.Write(MaterialCount);
        writer.Write(MeshCount);
        writer.Write(JointsCount);
        writer.Write(ModelFlags);
        writer.Write(LayerID);
        writer.Write(GROBFlagsLow);
        writer.Write(GROBFlagsHigh);
        writer.Write(GROBFlagsMaskLow);
        writer.Write(GROBFlagsMaskHigh);
        writer.Write(MayaGarbage38);
        writer.Write(Unk3c);
        writer.Write(AnimatedLayerCount);
        writer.Write(MayaGarbage44);

        return ms.ToArray();
    }

    public override string ToString()
    {
        return $"MDL: meshes={MeshCount}, textures={MaterialCount}, joints={JointsCount}, flags=0x{GROBFlags:X16}";
    }
}
