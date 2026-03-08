using System.Text;

namespace GowEditor.Serialization;

/// Human-readable text dump of mesh DMA/VIF data for debug comparison with game data
public static class DmaVifDumper
{
    public static string DumpMesh(Mesh mesh, string name)
    {
        var sb = new StringBuilder();
        var flagsDescription = mesh.Flags switch
        {
            0x00 => "GUI", 0x08 => "unk_0x08", 0x10 => "static", 0x12 => "unk_0x12",
            0x14 => "unk_0x14", 0x18 => "unk_0x18", 0x24 => "dynamic",
            0x25 => "dynamic_0x25", 0x26 => "dynamic_0x26", _ => "unknown"
        };

        sb.AppendLine($"=== MESH DUMP: {name} ===");
        sb.AppendLine($"--- Header (0x50 bytes) ---");
        sb.AppendLine($"  +0x00 Magic:            0x{mesh.Magic:X8}");
        sb.AppendLine($"  +0x04 CommentOffset:    0x{mesh.CommentOffset:X8}");
        sb.AppendLine($"  +0x08 PartsCount:       {mesh.PartsCount}");
        sb.AppendLine($"  +0x0C TotalTriangles:   {mesh.TotalTriangles}");
        sb.AppendLine($"  +0x10 TotalVertices:    {mesh.TotalVertices}");
        sb.AppendLine($"  +0x14 TotalStrips:      {mesh.TotalStrips}");
        sb.AppendLine($"  +0x18 VectorsCount:     {mesh.VectorsCount}");
        sb.AppendLine($"  +0x1C Pad1c:            0x{mesh.Pad1c:X8}");
        sb.AppendLine($"  +0x20 Flags:            0x{mesh.Flags:X8} ({flagsDescription})");
        sb.AppendLine($"  +0x24 Pad24:            0x{mesh.Pad24:X8}");
        sb.AppendLine($"  +0x28 SkeletonJoints:   {mesh.SkeletonJointsCount}");
        sb.AppendLine($"  +0x2C BlendJoints:      {mesh.BlendJointsCount}");
        sb.AppendLine($"  +0x30 Unk30:            0x{mesh.Unk30:X8}");
        sb.AppendLine($"  +0x34 BaseBoneIndex:    {mesh.BaseBoneIndex}");
        sb.AppendLine($"  +0x38 RootJointName:    \"{mesh.RootJointName}\"");
        if (mesh.CustomAttributes.Count > 0)
        {
            sb.AppendLine($"  CustomAttributes: [{string.Join(", ", mesh.CustomAttributes.Select(a => $"\"{a}\""))}]");
            sb.AppendLine($"  IsReflectionOnly: {mesh.IsReflectionOnly}");
        }
        sb.AppendLine();

        if (mesh.Vectors.Length > 0)
        {
            sb.AppendLine($"--- Vectors ({mesh.Vectors.Length}) ---");
            for (int i = 0; i < mesh.Vectors.Length; i++)
            {
                var v = mesh.Vectors[i];
                sb.AppendLine($"  [{i:D3}] part={v.PartIndex,3} inst={v.InstanceIndex,3}  " +
                    $"r={v.Radius,12:F4} x={v.X,12:F4} y={v.Y,12:F4} z={v.Z,12:F4}");
            }
            sb.AppendLine();
        }

        if (mesh.BlendJoints.Length > 0)
        {
            sb.AppendLine($"--- BlendJoints ({mesh.BlendJoints.Length}) ---");
            for (int i = 0; i < mesh.BlendJoints.Length; i++)
            {
                var bj = mesh.BlendJoints[i];
                var joints = string.Join(",", bj.JointIds);
                var weights = string.Join(",", bj.Weights.Select(w => $"{w:F4}"));
                sb.AppendLine($"  [{i}] joints=[{joints}] weights=[{weights}]");
            }
            sb.AppendLine();
        }

        for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
        {
            var part = mesh.Parts[partIdx];
            sb.AppendLine($"--- Part[{partIdx}] ---");
            sb.AppendLine($"  _uNumParents: {part._uNumParents}");
            sb.AppendLine($"  JointId:      {part.JointId}");
            sb.AppendLine($"  Groups:       {part.Groups.Length}");

            for (int groupIdx = 0; groupIdx < part.Groups.Length; groupIdx++)
            {
                var group = part.Groups[groupIdx];
                sb.AppendLine($"  Group[{groupIdx}]");
                sb.AppendLine($"    _fMaxZ:     {group._fMaxZ:F6}");
                sb.AppendLine($"    _uNumPrims: {group._uNumPrims}");
                sb.AppendLine($"    _uFlags:    0x{group._uFlags:X4} (hasBbox={group.HasBbox})");

                if (group.HasBbox)
                {
                    for (int i = 0; i < group.BoundingBoxes.Length; i++)
                    {
                        var bb = group.BoundingBoxes[i];
                        sb.AppendLine($"    BBox[{i}] pos=({bb.Pos.X:F6},{bb.Pos.Y:F6},{bb.Pos.Z:F6}) size={bb.Size:F6}");
                    }
                }

                for (int primIdx = 0; primIdx < group.Primitives.Length; primIdx++)
                {
                    sb.AppendLine(DumpPrimitive(group.Primitives[primIdx], primIdx));
                }
            }
        }

        return sb.ToString();
    }

    public static string DumpPrimitive(RenTriParm prim, int index)
    {
        var typeDesc = prim.m_uID switch { 0x1D => "static", 0x0E => "dynamic", _ => "unknown" };
        var sb = new StringBuilder();
        sb.AppendLine($"    Prim[{index}] --- RenTriParm Header (0x20 bytes) ---");
        sb.AppendLine($"      +0x00 m_uID:              0x{prim.m_uID:X4} ({typeDesc})");
        sb.AppendLine($"      +0x04 _uNumDMAChunks:     {prim._uNumDMAChunks}");
        sb.AppendLine($"      +0x08 _uMaterialID:       {prim._uMaterialID}");
        sb.AppendLine($"      +0x0A _uNumTransforms:    {prim._uNumTransforms}");
        sb.AppendLine($"      +0x0C _uNumInstances:     {prim._uNumInstances}");
        sb.AppendLine($"      +0x10 _Flags:             0x{prim._Flags:X8} (invertedMatrix={prim.UseInvertedMatrix})");
        sb.AppendLine($"      +0x14 _FlagsMask:         0x{prim._FlagsMask:X8}");
        sb.AppendLine($"      +0x18 _uNumChunkSets:     {prim._uNumChunkSets}");
        sb.AppendLine($"      +0x19 _uChunksPerVU1Buff: {prim._uChunksPerVU1Buff}");
        sb.AppendLine($"      +0x1A _uNextFreeVuBufferId: {prim._uNextFreeVuBufferId}");
        sb.AppendLine($"      +0x1C _uNumStrips:        {prim._uNumStrips}");
        sb.AppendLine($"      +0x1E _uNumVertices:      {prim._uNumVertices}");
        sb.AppendLine($"      StageToUVMapping:          [{prim.StageToUVLayerMapping[0]},{prim.StageToUVLayerMapping[1]},{prim.StageToUVLayerMapping[2]},{prim.StageToUVLayerMapping[3]}]");
        sb.AppendLine($"      --- Parsed geometry ---");
        sb.AppendLine($"      parsedVerts={prim.Vertices.Length} parsedNorms={prim.Normals.Length} " +
            $"parsedIndices={prim.Indices.Length} uvLayers={prim.UVs.Length} colorLayers={prim.Colors.Length}");

        // Joint maps
        if (prim.JointMaps.Length > 0)
        {
            for (int i = 0; i < prim.JointMaps.Length; i++)
            {
                var joints = string.Join(",", prim.JointMaps[i]);
                sb.AppendLine($"      JointMap[{i}]: [{joints}]");
            }
        }

        // Metadata blocks
        if (prim.VifMetadataBlocks != null && prim.VifMetadataBlocks.Count > 0)
        {
            sb.AppendLine($"      MetadataBlocks ({prim.VifMetadataBlocks.Count}):");
            for (int i = 0; i < prim.VifMetadataBlocks.Count; i++)
            {
                var b = prim.VifMetadataBlocks[i];
                var hex = FormatHex(b);
                byte vertCount = b[0];
                byte lastFlag = b[1];
                byte stitchFlags = b[5];
                byte joint2 = (byte)(b[12] >> 2);
                byte joint1 = (byte)(b[13] >> 4);
                sb.AppendLine($"        [{i}] {hex}  verts={vertCount} last={lastFlag:X2} stitch=0x{stitchFlags:X2} j1={joint1} j2={joint2}");
            }
        }

        // Boundary blocks
        if (prim.VifBoundaryBlocks != null && prim.VifBoundaryBlocks.Count > 0)
        {
            sb.AppendLine($"      BoundaryBlocks ({prim.VifBoundaryBlocks.Count}):");
            for (int i = 0; i < prim.VifBoundaryBlocks.Count; i++)
            {
                var b = prim.VifBoundaryBlocks[i];
                var hex = FormatHex(b);
                float f0 = BitConverter.ToSingle(b, 0);
                float f1 = BitConverter.ToSingle(b, 4);
                float f2 = BitConverter.ToSingle(b, 8);
                float f3 = BitConverter.ToSingle(b, 12);
                sb.AppendLine($"        [{i}] {hex}  floats=({f0:F4},{f1:F4},{f2:F4},{f3:F4})");
            }
        }

        // Per-vertex data
        if (prim.Vertices.Length > 0)
        {
            sb.AppendLine($"      --- Vertices ({prim.Vertices.Length}) ---");
            for (int i = 0; i < prim.Vertices.Length; i++)
            {
                var v = prim.Vertices[i];
                var uvStr = "";
                if (prim.UVs.Length > 0 && i < prim.UVs[0].Length)
                {
                    uvStr = $" uv=({prim.UVs[0][i].X:F4},{prim.UVs[0][i].Y:F4})";
                    for (int layer = 1; layer < prim.UVs.Length; layer++)
                    {
                        if (i < prim.UVs[layer].Length)
                            uvStr += $" uv{layer}=({prim.UVs[layer][i].X:F4},{prim.UVs[layer][i].Y:F4})";
                    }
                }
                var normStr = i < prim.Normals.Length
                    ? $" n=({prim.Normals[i].X:F4},{prim.Normals[i].Y:F4},{prim.Normals[i].Z:F4})"
                    : "";
                var colorStr = "";
                if (prim.Colors.Length > 0 && i < prim.Colors[0].Length)
                {
                    var c = prim.Colors[0][i];
                    colorStr = $" rgba=({c.X:F0},{c.Y:F0},{c.Z:F0},{c.W:F0})";
                }
                sb.AppendLine($"        v{i:D4} j[{v.JointIndex1:D2} {v.JointIndex2:D2}] " +
                    $"x={v.Position.X:F6} y={v.Position.Y:F6} z={v.Position.Z:F6} " +
                    $"skip={v.Skip,-5} jw={v.Weight:F6} stitch={v.IsStitch}" +
                    uvStr + normStr + colorStr);
            }
        }

        return sb.ToString();
    }

    /// Dump raw binary DMA/VIF packet data with parsed structure annotations.
    /// Format matches Go mesh log (logs/R_SKD.WAD/0094-SKD_0.mesh.log) for easy comparison.
    public static string DumpDmaRawHex(byte[] dmaData, RenTriParm prim, int primIndex)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== RAW DMA HEX: Prim[{primIndex}] ===");
        sb.AppendLine($"  type: 0x{prim.m_uID:X4}  dmaChunks: {prim._uNumDMAChunks} materialId: {prim._uMaterialID} joints: {prim._uNumTransforms}");
        sb.AppendLine($"  instances: {prim._uNumInstances} flags: 0x{prim._Flags:X8} mask: 0x{prim._FlagsMask:X8}");
        sb.AppendLine($"  chunkSets: {prim._uNumChunkSets} chunksPerBuf: {prim._uChunksPerVU1Buff} nextFreeVuBuf: 0x{prim._uNextFreeVuBufferId:X4}");
        sb.AppendLine($"  strips: 0x{prim._uNumStrips:X4} verts: 0x{prim._uNumVertices:X4}");
        sb.AppendLine($"  DMA data size: 0x{dmaData.Length:X} ({dmaData.Length} bytes)");
        sb.AppendLine();

        int pos = 0;
        int dmaTagCount = 0;
        var refEntries = new List<(int qwc, uint addr, int tagIndex)>();

        // For multi-instance meshes, there are N * chunkSets DMA chains, each with _uNumDMAChunks tags.
        // Dump all chains but only collect REF entries from chain 0 (shared geometry).
        var dmaCalls = prim._uNumInstances * prim._uNumChunkSets;
        for (int iChain = 0; iChain < dmaCalls; iChain++)
        {
            if (iChain > 0)
                sb.AppendLine($"  --- DMA chain {iChain} (instance {iChain / prim._uNumChunkSets}, layer {iChain % prim._uNumChunkSets}) ---");

            for (uint iTag = 0; iTag < prim._uNumDMAChunks && pos + 16 <= dmaData.Length; iTag++)
            {
                ulong tag = BitConverter.ToUInt64(dmaData, pos);
                uint vif1 = BitConverter.ToUInt32(dmaData, pos + 8);
                uint vif2 = BitConverter.ToUInt32(dmaData, pos + 12);

                ushort qwc = (ushort)(tag & 0xFFFF);
                byte dmaId = (byte)((tag >> 28) & 0x7);
                bool spr = ((tag >> 31) & 1) != 0;
                bool irq = ((tag >> 63) & 1) != 0;
                uint addr = (uint)((tag >> 32) & 0x7FFFFFFF);

                string idName = dmaId switch
                {
                    0 => "refe", 1 => "cnt", 2 => "next", 3 => "ref",
                    4 => "refs", 5 => "call", 6 => "ret", 7 => "end",
                    _ => $"?{dmaId}"
                };

                sb.AppendLine($"  DmaTag{{ID:{idName,-9}; Addr:0x{addr:X4}; QWC:0x{qwc:X}; SPR:{spr.ToString().ToLower()}; IRQ:{irq.ToString().ToLower()}}} dma+0x{pos:X}");
                sb.AppendLine($"  {FormatVifCode(vif1)} dma+0x{pos + 8:X}");
                sb.AppendLine($"  {FormatVifCode(vif2)} dma+0x{pos + 12:X}");

                // Only collect REF entries from chain 0 for VIF payload dump
                if (iChain == 0 && (dmaId == 3 || dmaId == 4))
                    refEntries.Add((qwc, addr, dmaTagCount));

                dmaTagCount++;
                pos += 16;

                if (dmaId == 6 || dmaId == 7 || dmaId == 0) // RET, END, or REFE
                    break;
            }
        }

        // JointMap (between DMA tags and VIF payloads)
        if (prim._uNumTransforms > 0)
        {
            sb.AppendLine($"  JointMap @0x{pos:X4} ({prim._uNumTransforms} entries x {prim._uNumInstances} instances):");
            for (int inst = 0; inst < prim._uNumInstances; inst++)
            {
                sb.Append($"    Instance[{inst}]: ");
                for (int j = 0; j < prim._uNumTransforms && pos + 4 <= dmaData.Length; j++)
                {
                    uint jointIdx = BitConverter.ToUInt32(dmaData, pos);
                    sb.Append($"{jointIdx} ");
                    pos += 4;
                }
                sb.AppendLine();
            }
            // Align to 16
            int aligned = (pos + 15) & ~15;
            pos = aligned;
        }

        // VIF payloads referenced by REF tags (from chain 0)
        int packetIdx = 0;
        foreach (var (qwc, addr, tagIdx) in refEntries)
        {
            int dataStart = (int)addr - 0x20; // ADDR is relative to object start, DMA data starts at +0x20
            int dataSize = qwc * 16;
            sb.AppendLine($"  --- vif payload packet {packetIdx} @0x{dataStart:X4} size=0x{dataSize:X} (QWC=0x{qwc:X}) ---");

            if (dataStart < 0 || dataStart + dataSize > dmaData.Length)
            {
                sb.AppendLine($"    ERROR: out of bounds (dmaData.Length=0x{dmaData.Length:X})");
                packetIdx++;
                continue;
            }

            // Parse VIF commands within the payload
            int vifPos = dataStart;
            int vifEnd = dataStart + dataSize;
            while (vifPos + 4 <= vifEnd)
            {
                uint vifCode = BitConverter.ToUInt32(dmaData, vifPos);
                byte vifCmd = (byte)((vifCode >> 24) & 0x7F); // mask out IRQ bit
                bool vifIrq = (vifCode & 0x80000000) != 0;

                if (vifCmd >= 0x60) // UNPACK
                {
                    uint unpackAddr = vifCode & 0x3FF;
                    bool sign = (vifCode & 0x4000) == 0;  // bit 14: USN=0 means signed
                    bool tops = (vifCode & 0x8000) != 0;   // bit 15: FLG=1 means use TOPS
                    uint num = (vifCode >> 16) & 0xFF;
                    if (num == 0) num = 256;

                    uint vifComponents = (uint)(((vifCmd >> 2) & 0x3) + 1);
                    uint vifWidth = new uint[] { 32, 16, 8, 4 }[vifCmd & 0x3];
                    int blockSize = (int)(vifComponents * vifWidth * num / 8);

                    // Determine handler name (matching Go log format)
                    string handler = (vifWidth, vifComponents) switch
                    {
                        (32, 4) when unpackAddr == 0x000 || unpackAddr == 0x155 || unpackAddr == 0x2ab => "vmta",
                        (32, 4) => "bndr",
                        (16, 4) => "xyzw",
                        (8, 3) => "norm",
                        (16, 2) => " uv2",
                        (32, 2) => " uv4",
                        (8, 4) => "rgba",
                        _ => "????"
                    };

                    sb.AppendLine($"  [{handler}] + unpack: 0x{vifPos:X} cmd: 0x{vifCmd:X2} elements: 0x{num:X2} " +
                        $"components: {vifComponents} width: {vifWidth:D2} target: 0x{unpackAddr:X3} " +
                        $"sign: {sign.ToString().ToLower()} tops: {tops.ToString().ToLower()} size: {blockSize:X6} dma+0x{vifPos:X}");

                    vifPos += 4;
                    int dataEnd = Math.Min(vifPos + blockSize, vifEnd);

                    // For metadata blocks, decode inline
                    if (handler == "vmta" && blockSize >= 16)
                    {
                        int metaCount = blockSize / 16;
                        sb.AppendLine($"    Vertex Meta ({metaCount} blocks):");
                        for (int m = 0; m < metaCount && vifPos + (m + 1) * 16 <= dataEnd; m++)
                        {
                            int mOff = vifPos + m * 16;
                            ushort w0 = BitConverter.ToUInt16(dmaData, mOff);
                            ushort w1 = BitConverter.ToUInt16(dmaData, mOff + 2);
                            ushort w2 = BitConverter.ToUInt16(dmaData, mOff + 4);
                            ushort w3 = BitConverter.ToUInt16(dmaData, mOff + 6);
                            ushort w4 = BitConverter.ToUInt16(dmaData, mOff + 8);
                            ushort w5 = BitConverter.ToUInt16(dmaData, mOff + 10);
                            ushort w6 = BitConverter.ToUInt16(dmaData, mOff + 12);
                            ushort w7 = BitConverter.ToUInt16(dmaData, mOff + 14);
                            uint d0 = BitConverter.ToUInt32(dmaData, mOff);
                            uint d1 = BitConverter.ToUInt32(dmaData, mOff + 4);
                            uint d2 = BitConverter.ToUInt32(dmaData, mOff + 8);
                            uint d3 = BitConverter.ToUInt32(dmaData, mOff + 12);
                            sb.AppendLine($"      {w0:X4} {w1:X4}  {w2:X4} {w3:X4}   {w4:X4} {w5:X4}  {w6:X4} {w7:X4}   |  {d0:X8} {d1:X8} {d2:X8} {d3:X8}");
                        }
                    }
                    else if (handler == "bndr" && blockSize >= 16)
                    {
                        int bndrCount = blockSize / 16;
                        for (int b = 0; b < bndrCount && vifPos + (b + 1) * 16 <= dataEnd; b++)
                        {
                            float f0 = BitConverter.ToSingle(dmaData, vifPos + b * 16);
                            float f1 = BitConverter.ToSingle(dmaData, vifPos + b * 16 + 4);
                            float f2 = BitConverter.ToSingle(dmaData, vifPos + b * 16 + 8);
                            float f3 = BitConverter.ToSingle(dmaData, vifPos + b * 16 + 12);
                            sb.AppendLine($"    Boundaries: [{f0} {f1} {f2} {f3}]");
                        }
                    }
                    else
                    {
                        // Show hex dump of payload data (first 64 bytes + last 16 if larger)
                        int showBytes = Math.Min(dataEnd - vifPos, 64);
                        for (int off = 0; off < showBytes; off += 16)
                        {
                            int lineLen = Math.Min(16, showBytes - off);
                            sb.AppendLine($"    +0x{off:X3}: {FormatHexLine(dmaData, vifPos + off, lineLen)}");
                        }
                        if (dataEnd - vifPos > 64)
                        {
                            sb.AppendLine($"    ... ({dataEnd - vifPos - 64} more bytes)");
                            int tailStart = dataEnd - 16;
                            if (tailStart > vifPos + 64)
                            {
                                int tailLen = dataEnd - tailStart;
                                sb.AppendLine($"    +0x{tailStart - vifPos:X3}: {FormatHexLine(dmaData, tailStart, tailLen)}");
                            }
                        }
                    }

                    vifPos = dataEnd;
                    // Align to 4 after normals (V3-8)
                    if (vifWidth == 8)
                        vifPos = (vifPos + 3) & ~3;
                }
                else
                {
                    sb.AppendLine($"  {FormatVifCode(vifCode)} dma+0x{vifPos:X}");
                    vifPos += 4;
                    // STMASK has 4 bytes of data following
                    if (vifCmd == 0x20 && vifPos + 4 <= vifEnd)
                    {
                        uint mask = BitConverter.ToUInt32(dmaData, vifPos);
                        sb.AppendLine($"    MASK=0x{mask:X8}");
                        vifPos += 4;
                    }
                    // STROW has 16 bytes of data
                    else if (vifCmd == 0x30 && vifPos + 16 <= vifEnd)
                    {
                        sb.AppendLine($"    ROW: {FormatHexLine(dmaData, vifPos, 16)}");
                        vifPos += 16;
                    }
                    // STCOL has 16 bytes of data
                    else if (vifCmd == 0x31 && vifPos + 16 <= vifEnd)
                    {
                        sb.AppendLine($"    COL: {FormatHexLine(dmaData, vifPos, 16)}");
                        vifPos += 16;
                    }
                }
            }
            packetIdx++;
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string FormatVifCode(uint code)
    {
        byte cmd = (byte)((code >> 24) & 0x7F);
        byte num = (byte)((code >> 16) & 0xFF);
        ushort imm = (ushort)(code & 0xFFFF);
        bool irq = (code & 0x80000000) != 0;
        string cmdName = cmd switch
        {
            0x00 => "NOP", 0x01 => "STCYCL", 0x02 => "OFFSET", 0x03 => "BASE",
            0x04 => "ITOP", 0x05 => "STMOD", 0x06 => "MSKPATH3", 0x07 => "MARK",
            0x10 => "FLUSHE", 0x11 => "FLUSH", 0x13 => "FLUSHA",
            0x14 => "MSCAL", 0x15 => "MSCALF", 0x17 => "MSCNT",
            0x20 => "STMASK", 0x30 => "STROW", 0x31 => "STCOL",
            0x4A => "MPG", 0x50 => "DIRECT", 0x51 => "DIRECTHL",
            _ when cmd >= 0x60 => "UNPACK",
            _ => $"CMD_0x{cmd:X2}"
        };
        return $"# vif VifCode{{Cmd:0x{cmd:X2}({cmdName}); Num:0x{num:X2}; Imm:0x{imm:X4}; IRQ:{irq.ToString().ToLower()}}}";
    }

    /// Dump DMA data for all primitives directly from raw MESH binary bytes.
    /// This preserves the exact binary layout including JointMap placement.
    public static string DumpMeshDmaRawFromBytes(byte[] meshBytes, Mesh mesh, string name)
    {
        var sb = new StringBuilder();

        // Read part offsets from the serialized binary
        int headerSize = 0x50;
        int partOffsetsStart = headerSize;
        var partOffsets = new uint[mesh.PartsCount];
        for (int i = 0; i < mesh.PartsCount; i++)
            partOffsets[i] = BitConverter.ToUInt32(meshBytes, partOffsetsStart + i * 4);

        int primIdx = 0;
        for (int partIdx = 0; partIdx < mesh.Parts.Length; partIdx++)
        {
            var part = mesh.Parts[partIdx];
            int partOffset = (int)partOffsets[partIdx];

            // Part header: _uNumParents(2) + groupCount(2) + groupOffsets(groupCount*4) + jointId(2)
            int groupCount = part.Groups.Length;
            int groupOffsetsStart = partOffset + 4;
            var groupOffsets = new uint[groupCount];
            for (int g = 0; g < groupCount; g++)
                groupOffsets[g] = BitConverter.ToUInt32(meshBytes, groupOffsetsStart + g * 4);

            for (int groupIdx = 0; groupIdx < part.Groups.Length; groupIdx++)
            {
                var group = part.Groups[groupIdx];
                int groupAbsOffset = partOffset + (int)groupOffsets[groupIdx];

                // Group header: _fMaxZ(4) + _uNumPrims(4) + hasBbox(4) = 12
                int numPrims = group.Primitives.Length;
                int primOffsetsStart = groupAbsOffset + 12;
                var primOffsets = new uint[numPrims];
                for (int p = 0; p < numPrims; p++)
                    primOffsets[p] = BitConverter.ToUInt32(meshBytes, primOffsetsStart + p * 4);

                for (int pi = 0; pi < group.Primitives.Length; pi++)
                {
                    var prim = group.Primitives[pi];
                    int primAbsOffset = groupAbsOffset + (int)primOffsets[pi];

                    // Calculate primitive size
                    int primSize;
                    // Read actual commentOffset from serialized bytes (offset 0x04)
                    uint actualCommentOffset = BitConverter.ToUInt32(meshBytes, 4);
                    if (pi < numPrims - 1)
                        primSize = (int)primOffsets[pi + 1] - (int)primOffsets[pi];
                    else
                    {
                        int partEnd;
                        if (partIdx < mesh.Parts.Length - 1)
                            partEnd = (int)partOffsets[partIdx + 1];
                        else
                            partEnd = (actualCommentOffset > 0 ? (int)actualCommentOffset : meshBytes.Length);

                        if (groupIdx < part.Groups.Length - 1)
                            primSize = partOffset + (int)groupOffsets[groupIdx + 1] - primAbsOffset;
                        else
                            primSize = partEnd - primAbsOffset;
                    }

                    // DMA data starts at primOffset + 0x20
                    int dmaStart = primAbsOffset + 0x20;
                    int dmaSize = primSize - 0x20;
                    if (dmaSize > 0 && dmaStart + dmaSize <= meshBytes.Length)
                    {
                        byte[] dmaData = new byte[dmaSize];
                        Array.Copy(meshBytes, dmaStart, dmaData, 0, dmaSize);
                        sb.AppendLine($"Part[{partIdx}].Group[{groupIdx}].Prim[{pi}] @meshOffset=0x{primAbsOffset:X}:");
                        sb.AppendLine(DumpDmaRawHex(dmaData, prim, primIdx));
                    }
                    else
                    {
                        sb.AppendLine($"Part[{partIdx}].Group[{groupIdx}].Prim[{pi}]: ERROR out of bounds (dmaSize=0x{dmaSize:X} dmaStart=0x{dmaStart:X} meshLen=0x{meshBytes.Length:X})");
                    }
                    primIdx++;
                }
            }
        }

        return sb.ToString();
    }

    private static string FormatHexLine(byte[] data, int offset, int length)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append(' ');
            sb.Append($"{data[offset + i]:X2}");
        }
        // Pad to fixed width for alignment
        int expectedChars = length * 2 + (length - 1) / 4;
        int fullLineChars = 16 * 2 + 3; // 32 hex chars + 3 spaces
        while (sb.Length < fullLineChars)
            sb.Append(' ');
        // ASCII representation
        sb.Append("  |");
        for (int i = 0; i < length; i++)
        {
            byte b = data[offset + i];
            sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
        }
        sb.Append('|');
        return sb.ToString();
    }

    private static string FormatHex(byte[] data)
    {
        if (data.Length < 16) return BitConverter.ToString(data).Replace("-", " ");
        return $"{BitConverter.ToUInt32(data, 0):X8} {BitConverter.ToUInt32(data, 4):X8} " +
               $"{BitConverter.ToUInt32(data, 8):X8} {BitConverter.ToUInt32(data, 12):X8}";
    }

}
