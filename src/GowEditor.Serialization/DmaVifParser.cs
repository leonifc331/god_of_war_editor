using System.Numerics;

namespace GowEditor.Serialization;

/// Parser for PS2 DMA/VIF packets containing vertex data
/// Extracts positions, normals, UVs, colors, and skinning information
public static class DmaVifParser
{
    private class ParserState
    {
        public List<byte[]> MetadataBlocks { get; set; } = new();
        public List<Vector3> Positions { get; set; } = new();
        public List<float> Weights { get; set; } = new();
        public List<bool> SkipFlags { get; set; } = new();
        public List<Vector3> Normals { get; set; } = new();
        public List<Vector2>[] UVs { get; set; } = Array.Empty<List<Vector2>>();
        public List<Vector4>[] Colors { get; set; } = Array.Empty<List<Vector4>>();

        public void InitializeLayers(int layerCount)
        {
            UVs = new List<Vector2>[layerCount];
            Colors = new List<Vector4>[layerCount];
            for (int i = 0; i < layerCount; i++)
            {
                UVs[i] = new List<Vector2>();
                Colors[i] = new List<Vector4>();
            }
        }
    }

    private static StreamWriter? _logWriter = null;

    private static void Log(string message)
    {
        _logWriter?.WriteLine(message);
    }

    public static void ParsePackets(BufStack buf, RenTriParm obj)
    {
        // Temporary lists for building geometry data
        var tempVertices = new List<Vertex>();
        var tempNormals = new List<Vector3>();
        var tempUVs = new List<Vector2>[obj._uNumChunkSets];
        var tempColors = new List<Vector4>[obj._uNumChunkSets]; // Instance 0 colors
        var tempIndices = new List<int>();
        var tempJointMaps = new List<uint[]>();
        ushort chunkCounter = 0;

        // Per-instance color storage: [instance][layer] -> list of colors
        var tempInstanceColors = new List<Vector4>[obj._uNumInstances][];
        for (int inst = 0; inst < obj._uNumInstances; inst++)
        {
            tempInstanceColors[inst] = new List<Vector4>[obj._uNumChunkSets];
            for (int layer = 0; layer < obj._uNumChunkSets; layer++)
                tempInstanceColors[inst][layer] = new List<Vector4>();
        }

        // Initialize VIF block lists for logging
        obj.VifMetadataBlocks = new List<byte[]>();
        obj.VifBoundaryBlocks = new List<byte[]>();

        // Initialize per-layer data
        for (int i = 0; i < obj._uNumChunkSets; i++)
        {
            tempUVs[i] = new List<Vector2>();
            tempColors[i] = new List<Vector4>();
        }

        // The buffer passed in is already positioned at the start of DMA data (after 0x20 header)
        // The buffer passed here starts at object+0x20 (after the 0x20 byte header)
        // DMA tag ADDR values are relative to the object start, so we need to subtract the header size
        const int OBJECT_HEADER_SIZE = 0x20;

        Log($"ParsePackets: buf.Pos=0x{buf.Position:X} bufLen=0x{buf.Length:X}");
        Log($"  Instances={obj._uNumInstances} Layers={obj._uNumChunkSets} DmaTagsPerPacket={obj._uNumDMAChunks}");
        DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"ParsePackets: buf.Pos=0x{buf.Position:X} bufLen=0x{buf.Length:X}");
        DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"  Instances={obj._uNumInstances} Layers={obj._uNumChunkSets} DmaTagsPerPacket={obj._uNumDMAChunks}");

        // Parse each instance's packets
        // dmaCalls = _uNumInstances * _uNumChunkSets
        var dmaCalls = obj._uNumInstances * obj._uNumChunkSets;

        // Parse JointMaps first if present (located after all DMA packets)
        if (obj._uNumTransforms > 0)
        {
            var jointMapsOffset = (int)(dmaCalls * obj._uNumDMAChunks * 0x10);
            Log($"Parsing JointMaps at offset 0x{jointMapsOffset:X}, {obj._uNumInstances} instances, {obj._uNumTransforms} elements each");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing,
                $"Parsing JointMaps: offset=0x{jointMapsOffset:X} instances={obj._uNumInstances} elements={obj._uNumTransforms}");

            buf.Seek(jointMapsOffset);
            for (uint iInstance = 0; iInstance < obj._uNumInstances; iInstance++)
            {
                var jointMap = new uint[obj._uNumTransforms];
                for (int i = 0; i < obj._uNumTransforms; i++)
                {
                    jointMap[i] = buf.ReadU32();
                }
                tempJointMaps.Add(jointMap);

                if (jointMap.Length > 0)
                {
                    var joints = string.Join(", ", jointMap);
                    Log($"  JointMap[{iInstance}]: [{joints}]");
                    DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"  JointMap[{iInstance}]: [{joints}]");
                }
            }
        }

        for (uint iDmaChain = 0; iDmaChain < dmaCalls; iDmaChain++)
        {
            // Calculate packet offset: previous DMA chains (each chain has _uNumDMAChunks tags of 16 bytes each)
            var packetOffset = (int)(iDmaChain * obj._uNumDMAChunks * 0x10);

            Log($"DMA chain {iDmaChain}: seeking to packetOffset=0x{packetOffset:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"DMA chain {iDmaChain}: seeking to packetOffset=0x{packetOffset:X}");

            if (packetOffset < 0 || packetOffset >= buf.Length)
            {
                throw new InvalidDataException($"Packet offset out of bounds: 0x{packetOffset:X} (bufLen=0x{buf.Length:X})");
            }

            buf.Seek(packetOffset);

            int instanceIndex = (int)(iDmaChain / obj._uNumChunkSets);

            // Read and process DMA tags for this chain
            for (uint tag = 0; tag < obj._uNumDMAChunks; tag++)
            {
                var dmaTagPos = buf.Position;

                // Read DMA tag (16 bytes)
                var dmaTag = buf.ReadU64();  // First 8 bytes
                var qwc = (ushort)(dmaTag & 0xFFFF);
                var dmaId = (byte)((dmaTag >> 28) & 0x7);
                var addr = (uint)((dmaTag >> 32) & 0x7FFFFFFF);  // Upper 31 bits, not 32

                // Read VIF codes embedded in DMA tag (last 8 bytes)
                var vifCode1 = buf.ReadU32();
                var vifCode2 = buf.ReadU32();

                Log($"  DMA tag {tag}: ID={dmaId} QWC={qwc} ADDR=0x{addr:X} at pos=0x{dmaTagPos:X}");
                DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"  DMA tag {tag}: ID={dmaId} QWC={qwc} ADDR=0x{addr:X} at pos=0x{dmaTagPos:X}");

                // DMA tag types:
                // 0 = CNTS/REFE, 1 = CNT, 2 = NEXT, 3 = REF, 4 = REFS, 5 = CALL, 6 = RET, 7 = END

                if (dmaId == 3)  // DMA_TAG_REF
                {
                    // Parse VIF data at referenced address
                    if (qwc > 0)
                    {
                        // ADDR is relative to object start, but buffer starts at object+0x20
                        var dataStart = (int)addr - OBJECT_HEADER_SIZE;
                        var dataEnd = dataStart + qwc * 16;

                        Log($"    REF: dataStart=0x{dataStart:X} dataEnd=0x{dataEnd:X} size=0x{dataEnd - dataStart:X}");
                        DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    Seeking to dataStart=0x{dataStart:X} (addr-0x20) dataEnd=0x{dataEnd:X}");

                        if (dataStart < 0 || dataStart >= buf.Length)
                        {
                            throw new InvalidDataException($"DMA data start out of bounds: 0x{dataStart:X} (bufLen=0x{buf.Length:X})");
                        }

                        var savedPos = buf.Position;
                        buf.Seek(dataStart);

                        ParseVifStream(buf, obj, tempVertices, tempNormals, tempUVs, tempColors,
                                     tempInstanceColors,
                                     dataEnd, instanceIndex, (int)(iDmaChain % obj._uNumChunkSets),
                                     tempJointMaps.ToArray(), ref chunkCounter);

                        buf.Seek(savedPos);
                    }
                }
                else if (dmaId == 6)  // DMA_TAG_RET
                {
                    if (qwc != 0)
                    {
                        throw new InvalidDataException($"DMA_TAG_RET with qwc != 0 ({qwc})");
                    }
                    break;
                }
                else if (dmaId == 7)  // DMA_TAG_END
                {
                    // END tag marks end of DMA chain
                    break;
                }
                else
                {
                    throw new InvalidDataException($"Unknown DMA tag ID: {dmaId} at 0x{dmaTagPos:X}");
                }
            }
        }

        // Convert temporary lists to arrays
        obj.Vertices = tempVertices.ToArray();
        obj.Normals = tempNormals.ToArray();
        obj.JointMaps = tempJointMaps.ToArray();

        // Convert UVs and Colors (instance 0)
        obj.UVs = new Vector2[tempUVs.Length][];
        for (int i = 0; i < tempUVs.Length; i++)
        {
            obj.UVs[i] = tempUVs[i].ToArray();
        }

        obj.Colors = new Vector4[tempColors.Length][];
        for (int i = 0; i < tempColors.Length; i++)
        {
            obj.Colors[i] = tempColors[i].ToArray();
        }

        // Convert per-instance colors
        obj.InstanceColors = new Vector4[obj._uNumInstances][][];
        for (int inst = 0; inst < obj._uNumInstances; inst++)
        {
            obj.InstanceColors[inst] = new Vector4[obj._uNumChunkSets][];
            for (int layer = 0; layer < obj._uNumChunkSets; layer++)
            {
                obj.InstanceColors[inst][layer] = tempInstanceColors[inst][layer].ToArray();
            }
        }

        // Build triangle indices from triangle strips
        obj.Indices = BuildIndices(obj.Vertices);
    }

    private static void ParseVifStream(BufStack buf, RenTriParm obj, List<Vertex> tempVertices, List<Vector3> tempNormals,
                                      List<Vector2>[] tempUVs, List<Vector4>[] tempColors,
                                      List<Vector4>[][] tempInstanceColors,
                                      int endPos, int instance, int layer, uint[][] jointMaps,
                                      ref ushort chunkCounter)
    {
        var state = new ParserState();
        state.InitializeLayers(layer + 1);

        while (buf.Position < endPos && buf.Position < buf.Length)
        {
            // Align to 4-byte boundary
            var pos = buf.Position;
            var aligned = ((pos + 3) / 4) * 4;
            if (aligned != pos)
            {
                buf.Seek(aligned);
            }

            if (buf.Position >= endPos)
                break;

            var vifCode = buf.ReadU32();
            var vifCmd = (byte)((vifCode >> 24) & 0xFF);

            if (vifCmd > 0x60)  // UNPACK command
            {
                Log($"    VIF UNPACK: cmd=0x{vifCmd:X2} code=0x{vifCode:X8} @ 0x{buf.Position - 4:X}");
                DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"  UNPACK: cmd=0x{vifCmd:X2} code=0x{vifCode:X8} at 0x{buf.Position - 4:X}");
                ParseUnpackCommand(buf, obj, state, instance, layer, vifCode);
            }
            else
            {
                // Handle other VIF commands (PS2 VIF instruction set)
                switch (vifCmd)
                {
                    case 0x00:  // NOP - No operation
                        Log($"    VIF NOP @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x01:  // STCYCL - Sets CYCLE register (immediate in lower 16 bits, no extra data)
                        Log($"    VIF STCYCL @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x02:  // OFFSET - Sets OFFSET register (VIF1)
                        Log($"    VIF OFFSET @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x03:  // BASE - Sets BASE register (VIF1)
                        Log($"    VIF BASE @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x04:  // ITOP - Sets ITOPS register
                        Log($"    VIF ITOP @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x05:  // STMOD - Sets MODE register
                        Log($"    VIF STMOD @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x06:  // MSKPATH3 - Mask GIF transfer (VIF1)
                        Log($"    VIF MSKPATH3 @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x07:  // MARK - Sets Mark register
                        Log($"    VIF MARK @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x10:  // FLUSHE - Wait for end of microprogram
                        Log($"    VIF FLUSHE @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x11:  // FLUSH - Wait for end of microprogram & Path 1/2 GIF xfer (VIF1)
                        Log($"    VIF FLUSH @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x13:  // FLUSHA - Wait for end of microprogram & all Path GIF xfer (VIF1)
                        Log($"    VIF FLUSHA @ 0x{buf.Position - 4:X}");
                        break;
                    case 0x14:  // MSCAL - Activate microprogram
                        Log($"    VIF MSCAL @ 0x{buf.Position - 4:X}");
                        // MSCAL triggers VPU microprogram execution, process accumulated vertices
                        if (instance == 0 && state.Positions.Count > 0)
                        {
                            ProcessVerticesWithStitching(state, tempVertices, tempNormals, instance, jointMaps, chunkCounter);
                            chunkCounter++;
                            state.Positions.Clear();
                            state.Weights.Clear();
                            state.SkipFlags.Clear();
                            state.Normals.Clear();
                            state.MetadataBlocks.Clear();
                        }
                        break;
                    case 0x15:  // MSCALF - Activate microprogram (VIF1)
                        Log($"    VIF MSCALF @ 0x{buf.Position - 4:X}");
                        // MSCALF also triggers VPU execution, process accumulated vertices
                        if (instance == 0 && state.Positions.Count > 0)
                        {
                            ProcessVerticesWithStitching(state, tempVertices, tempNormals, instance, jointMaps, chunkCounter);
                            chunkCounter++;
                            state.Positions.Clear();
                            state.Weights.Clear();
                            state.SkipFlags.Clear();
                            state.Normals.Clear();
                            state.MetadataBlocks.Clear();
                        }
                        break;
                    case 0x17:  // MSCNT - Execute microprogram continuously
                        Log($"    VIF MSCNT @ 0x{buf.Position - 4:X}");
                        // MSCNT also triggers VPU execution
                        if (instance == 0 && state.Positions.Count > 0)
                        {
                            ProcessVerticesWithStitching(state, tempVertices, tempNormals, instance, jointMaps, chunkCounter);
                            chunkCounter++;
                            state.Positions.Clear();
                            state.Weights.Clear();
                            state.SkipFlags.Clear();
                            state.Normals.Clear();
                            state.MetadataBlocks.Clear();
                        }
                        break;
                    case 0x20:  // STMASK - Sets MASK register (has 4 bytes of data)
                        Log($"    VIF STMASK @ 0x{buf.Position - 4:X}");
                        buf.Skip(0x4);  // STMASK has 4 bytes of data
                        break;
                    case 0x30:  // STROW - Sets ROW register (4x int32)
                        {
                            Log($"    VIF STROW @ 0x{buf.Position - 4:X}");
                            var strowData = buf.ReadBytes(0x10);
                            obj.StrowBlocks ??= new List<byte[]>();
                            obj.StrowBlocks.Add(strowData);
                        }
                        break;
                    case 0x31:  // STCOL - Sets COL register
                        Log($"    VIF STCOL @ 0x{buf.Position - 4:X}");
                        buf.Skip(0x10);  // STCOL has 16 bytes of data
                        break;
                    case 0x4A:  // MPG - Load microprogram
                        {
                            var num = (vifCode >> 16) & 0xFF;
                            if (num == 0) num = 256;
                            Log($"    VIF MPG: num={num} @ 0x{buf.Position - 4:X}");
                            buf.Skip((int)(num * 8));  // Skip microprogram data
                        }
                        break;
                    case 0x50:  // DIRECT - Transfer data to GIF (VIF1)
                        {
                            var imm = vifCode & 0xFFFF;
                            Log($"    VIF DIRECT: imm={imm} @ 0x{buf.Position - 4:X}");
                            buf.Skip((int)(imm * 16));  // Skip GIF data
                        }
                        break;
                    case 0x51:  // DIRECTHL - Transfer data to GIF but stall for Path 3 IMAGE mode (VIF1)
                        {
                            var imm = vifCode & 0xFFFF;
                            Log($"    VIF DIRECTHL: imm={imm} @ 0x{buf.Position - 4:X}");
                            buf.Skip((int)(imm * 16));  // Skip GIF data
                        }
                        break;
                    default:
                        // Unknown command - throw exception
                        var msg = $"Unknown VIF command: 0x{vifCmd:X2} (full code: 0x{vifCode:X8}) at 0x{buf.Position - 4:X}";
                        Log($"    VIF ERROR: {msg}");
                        DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"  ERROR: {msg}");
                        throw new InvalidDataException(msg);
                }
            }
        }

        // After parsing all VIF commands, process the collected data with stitching
        if (instance == 0 && state.Positions.Count > 0)
        {
            ProcessVerticesWithStitching(state, tempVertices, tempNormals, instance, jointMaps, chunkCounter);
            chunkCounter++;
        }

        // Merge UVs into temp arrays (only from instance 0 — UVs are shared)
        if (instance == 0)
        {
            for (int i = 0; i < state.UVs.Length && i < tempUVs.Length; i++)
            {
                tempUVs[i].AddRange(state.UVs[i]);
            }
        }
        // Merge instance 0 colors into tempColors (backwards compat)
        if (instance == 0)
        {
            for (int i = 0; i < state.Colors.Length && i < tempColors.Length; i++)
            {
                tempColors[i].AddRange(state.Colors[i]);
            }
        }
        // Store per-instance colors
        for (int i = 0; i < state.Colors.Length && instance < tempInstanceColors.Length; i++)
        {
            if (i < tempInstanceColors[instance].Length)
                tempInstanceColors[instance][i].AddRange(state.Colors[i]);
        }
    }

    private static void ParseUnpackCommand(BufStack buf, RenTriParm obj, ParserState state, int instance, int layer,
                                          uint vifCode)
    {
        var unpackType = (vifCode >> 24) & 0xF;
        var addr = vifCode & 0x3FF;
        var num = (vifCode >> 16) & 0xFF;

        if (num == 0) num = 256;

        // Calculate data size from VIF unpack command
        var vifCmd = (vifCode >> 24) & 0xFF;
        var vifComponents = ((vifCmd >> 2) & 0x3) + 1;
        var vifWidth = new uint[] { 32, 16, 8, 4 }[vifCmd & 0x3];
        var dataSize = (int)(vifComponents * ((vifWidth * num) / 8));

        // Check if we have enough data
        if (buf.Remaining < dataSize)
        {
            return;  // Skip if not enough data
        }

        var data = buf.ReadBytes(dataSize);
        var dataBuf = new BufStack(data);

        // Determine what data this contains based on width and components (matching Go implementation)
        bool handled = false;

        if (vifWidth == 16 && vifComponents == 4)
        {
            // V4-16: Position data (XYZW)
            Log($"      -> XYZW: {num} positions (V4-16) addr=0x{addr:X} size=0x{dataSize:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} positions (V4-16)");
            ParsePositions(dataBuf, state, (int)num, instance);
            handled = true;
        }
        else if (vifWidth == 8 && vifComponents == 3)
        {
            // V3-8: Normal data
            Log($"      -> NORM: {num} normals (V3-8) addr=0x{addr:X} size=0x{dataSize:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} normals (V3-8)");
            ParseNormals(dataBuf, state, (int)num);
            handled = true;
        }
        else if (vifWidth == 16 && vifComponents == 2)
        {
            // V2-16: UV data
            Log($"      -> UV16: {num} UVs (V2-16) addr=0x{addr:X} size=0x{dataSize:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} UVs (V2-16)");
            ParseUVs(dataBuf, state, (int)num, layer);
            handled = true;
        }
        else if (vifWidth == 32 && vifComponents == 2)
        {
            // V2-32: UV data (higher precision)
            Log($"      -> UV32: {num} UVs (V2-32) addr=0x{addr:X} size=0x{dataSize:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} UVs (V2-32)");
            ParseUVs32(dataBuf, state, (int)num, layer);
            handled = true;
        }
        else if (vifWidth == 8 && vifComponents == 4)
        {
            // V4-8: Color data (RGBA)
            Log($"      -> RGBA: {num} colors (V4-8) addr=0x{addr:X} size=0x{dataSize:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} colors (V4-8)");
            ParseColors(dataBuf, state, (int)num, layer);
            handled = true;
        }
        else if (vifWidth == 32 && vifComponents == 4)
        {
            // V4-32: Metadata blocks, boundaries, or extended-precision positions
            if (addr == 0x000 || addr == 0x155 || addr == 0x2ab)
            {
                Log($"      -> META: {num} metadata blocks (V4-32) addr=0x{addr:X} size=0x{dataSize:X}");
                DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} vertex metadata blocks (V4-32)");
                ParseMetadataBlocks(dataBuf, state, (int)num);
                StoreV4_32Blocks(data, (int)num, obj.VifMetadataBlocks);
            }
            else if (num == 1)
            {
                Log($"      -> BNDR: {num} boundaries (V4-32) addr=0x{addr:X} size=0x{dataSize:X} [SKIP]");
                DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Skipping {num} boundaries (V4-32)");
                StoreV4_32Blocks(data, (int)num, obj.VifBoundaryBlocks);
            }
            else
            {
                // Extended-precision positions (V4-32 instead of V4-16)
                Log($"      -> XYZW32: {num} positions (V4-32) addr=0x{addr:X} size=0x{dataSize:X}");
                DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing, $"    -> Parsing {num} positions (V4-32, extended precision)");
                ParsePositions32(dataBuf, state, (int)num, instance);
            }
            handled = true;
        }

        if (!handled)
        {
            Log($"      -> UNKN: width={vifWidth} comp={vifComponents} num={num} addr=0x{addr:X} size=0x{dataSize:X}");
            DebugFlags.Write("DMA/VIF", DebugFlags.DmaVifParsing,
                $"    -> Skipping unknown: width={vifWidth} components={vifComponents} addr=0x{addr:X}");
            throw new InvalidDataException($"Unknown vif: width={vifWidth} comp={vifComponents} num={num} addr=0x{addr:X} size=0x{dataSize:X}");
        }
    }

    private static void ParsePositions(BufStack buf, ParserState state, int count, int instance)
    {
        // Only parse positions for first instance (shared geometry)
        if (instance > 0)
        {
            buf.Skip(count * 8); // Skip V4-16 data
            return;
        }

        // V4-16 format: 4 signed shorts (x, y, z, flags)
        for (int i = 0; i < count; i++)
        {
            short x = buf.ReadI16();
            short y = buf.ReadI16();
            short z = buf.ReadI16();
            ushort flags = buf.ReadU16();

            var position = new Vector3(
                FixedPoint.PositionToFloat(x),
                FixedPoint.PositionToFloat(y),
                FixedPoint.PositionToFloat(z)
            );

            var weight = FixedPoint.WeightToFloat((ushort)(flags & 0x7FFF));
            var skip = FixedPoint.HasSkipFlag(flags);

            state.Positions.Add(position);
            state.Weights.Add(weight);
            state.SkipFlags.Add(skip);
        }
    }

    private static void ParsePositions32(BufStack buf, ParserState state, int count, int instance)
    {
        if (instance > 0)
        {
            buf.Skip(count * 16); // Skip V4-32 data
            return;
        }

        // V4-32 format: 4 signed ints (x, y, z, flags)
        for (int i = 0; i < count; i++)
        {
            int x = buf.ReadI32();
            int y = buf.ReadI32();
            int z = buf.ReadI32();
            int flags = buf.ReadI32();

            var position = new Vector3(
                x / FixedPoint.GS_FIXED_POINT_8,
                y / FixedPoint.GS_FIXED_POINT_8,
                z / FixedPoint.GS_FIXED_POINT_8
            );

            var weight = FixedPoint.WeightToFloat32(flags);
            var skip = (flags & unchecked((int)0x80000000)) != 0;

            state.Positions.Add(position);
            state.Weights.Add(weight);
            state.SkipFlags.Add(skip);
        }
    }

    private static void ParseNormals(BufStack buf, ParserState state, int count)
    {
        // V3-8: 3 signed bytes (nx, ny, nz) - NO padding
        for (int i = 0; i < count; i++)
        {
            sbyte x = buf.ReadI8();
            sbyte y = buf.ReadI8();
            sbyte z = buf.ReadI8();

            var normal = new Vector3(
                FixedPoint.NormalToFloat(x),
                FixedPoint.NormalToFloat(y),
                FixedPoint.NormalToFloat(z)
            );

            state.Normals.Add(Vector3.Normalize(normal));
        }
    }

    private static void ParseUVs(BufStack buf, ParserState state, int count, int layer)
    {
        if (layer >= state.UVs.Length) return;

        // V2-16: 2 signed shorts per UV
        for (int i = 0; i < count; i++)
        {
            var u16 = buf.ReadI16();
            var v16 = buf.ReadI16();
            state.UVs[layer].Add(new Vector2(
                    FixedPoint.UVToFloat(u16),
                    FixedPoint.UVToFloat(v16)
                ));
        }
    }

    private static void ParseUVs32(BufStack buf, ParserState state, int count, int layer)
    {
        if (layer >= state.UVs.Length) return;

        // V2-32: 2 signed ints per UV (higher precision)
        for (int i = 0; i < count; i++)
        {
            var u32 = buf.ReadI32();
            var v32 = buf.ReadI32();
            state.UVs[layer].Add(new Vector2(
                    FixedPoint.UVToFloat(u32),
                    FixedPoint.UVToFloat(v32)
                ));
        }
    }

    private static void ParseColors(BufStack buf, ParserState state, int count, int layer)
    {
        if (layer >= state.Colors.Length) return;

        for (int i = 0; i < count; i++)
        {
            byte r = buf.ReadU8();
            byte g = buf.ReadU8();
            byte b = buf.ReadU8();
            byte a = buf.ReadU8();

            state.Colors[layer].Add(FixedPoint.ColorBytesToFloat(r, g, b, a));
        }
    }

    private static void ParseMetadataBlocks(BufStack buf, ParserState state, int count)
    {
        // Each metadata block is 16 bytes (V4-32)
        for (int i = 0; i < count; i++)
        {
            var block = buf.ReadBytes(16);
            state.MetadataBlocks.Add(block);
        }
    }

    private static void StoreV4_32Blocks(byte[] data, int count, List<byte[]>? targetList)
    {
        if (targetList == null) return;
        // Each V4-32 block is 16 bytes
        for (int i = 0; i < count; i++)
        {
            var block = new byte[16];
            Array.Copy(data, i * 16, block, 0, 16);
            targetList.Add(block);
        }
    }

    private static (byte, byte) GetJointIndexesFromMetaBlock(byte[] block)
    {
        // From Go implementation: [2]uint8{block[13] >> 4, block[12] >> 2}
        byte joint1 = (byte)(block[13] >> 4);
        byte joint2 = (byte)(block[12] >> 2);
        return (joint1, joint2);
    }


    private static void ProcessVerticesWithStitching(ParserState state, List<Vertex> tempVertices,
                                                    List<Vector3> tempNormals, int instance, uint[][] jointMaps,
                                                    ushort chunkId)
    {
        if (state.Positions.Count == 0) return;

        // Get JointMap for this instance
        var jointMap = (instance < jointMaps.Length) ? jointMaps[instance] : Array.Empty<uint>();

        // If no metadata blocks, create vertices without stitching
        if (state.MetadataBlocks.Count == 0)
        {
            DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing, "No metadata blocks - creating vertices without joint info");
            for (int i = 0; i < state.Positions.Count; i++)
            {
                tempVertices.Add(new Vertex(state.Positions[i], 1.0f, 0, 0, false, false, chunkId));
            }
            tempNormals.AddRange(state.Normals);
            return;
        }

        DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
            $"Processing {state.Positions.Count} vertices with {state.MetadataBlocks.Count} metadata blocks");

        int stichPushIndex = 0;
        int vertnum = 0;

        for (int iBlock = 0; iBlock < state.MetadataBlocks.Count; iBlock++)
        {
            var block = state.MetadataBlocks[iBlock];
            int blockVersCount = block[0]; // Number of vertices affected by this block

            if (blockVersCount == 0)
            {
                DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing, $"Block {iBlock} has 0 vertices, skipping");
                continue;
            }

            var blockJointIndexes = GetJointIndexesFromMetaBlock(block);

            // Validate metadata block flags: known bits: 0x40=first block, 0x20=STITCH_ACTIVE (Y bit 13), 0x10=STITCH_PUSH (Y bit 12)
            // Combined: 0x30=PUSH (entering stitch zone), 0x20=POP (exiting stitch zone)
            var validFlagMask = 0x70; // 0x40 | 0x20 | 0x10
            if ((block[5] & ~validFlagMask) != 0)
            {
                throw new InvalidDataException($"Unknown metadata block[5] flags: 0x{block[5]:X2} (unknown bits: 0x{(block[5] & ~validFlagMask):X2})");
            }

            DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
                $"Block {iBlock}: {blockVersCount} verts, joints=[{blockJointIndexes.Item1},{blockJointIndexes.Item2}], " +
                $"flags=0x{block[5]:X2}");

            for (int j = 0; j < blockVersCount; j++)
            {
                int t = vertnum + j;
                if (t >= state.Positions.Count)
                {
                    DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
                        $"Vertex index {t} exceeds position count {state.Positions.Count}");
                    break;
                }

                var currentVertexJointIndexes = blockJointIndexes;
                bool isStitchVertex = false;

                // Stitching logic from Go implementation
                if ((block[5] & 0x20) != 0)  // Stitching active
                {
                    if ((block[5] & 0x10) != 0)  // PUSH mode
                    {
                        // Inside stitch - every second vertex uses next block's joints
                        if (stichPushIndex % 2 != 0 && iBlock + 1 < state.MetadataBlocks.Count)
                        {
                            currentVertexJointIndexes = GetJointIndexesFromMetaBlock(state.MetadataBlocks[iBlock + 1]);
                            isStitchVertex = true;
                            DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
                                $"  PUSH stitch v{t}: using next block joints [{currentVertexJointIndexes.Item1},{currentVertexJointIndexes.Item2}]");
                        }
                        stichPushIndex++;
                    }
                    else  // POP mode
                    {
                        // Exit stitch - use saved indexes from previous block
                        stichPushIndex--;
                        if (stichPushIndex % 2 != 0 && iBlock > 0)
                        {
                            currentVertexJointIndexes = GetJointIndexesFromMetaBlock(state.MetadataBlocks[iBlock - 1]);
                            isStitchVertex = true;
                            DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
                                $"  POP stitch v{t}: using prev block joints [{currentVertexJointIndexes.Item1},{currentVertexJointIndexes.Item2}]");
                        }
                    }
                }

                // Create vertex with LOCAL joint indices (NOT mapped through JointMap)
                // The shader will index into a matrix buffer that's filled using jointMap at render time
                // This matches the Go implementation which keeps local indices in vertices
                float weight = (t < state.Weights.Count) ? state.Weights[t] : 1.0f;
                bool skip = state.SkipFlags[t];

                // Store local joint indices directly - they'll be used as indices into the
                // per-primitive matrix buffer that's filled from jointMap at render time
                tempVertices.Add(new Vertex(
                    state.Positions[t],
                    weight,
                    currentVertexJointIndexes.Item1,
                    currentVertexJointIndexes.Item2,
                    skip,
                    isStitchVertex,
                    chunkId
                ));
            }

            vertnum += blockVersCount;

            // Check for last block marker
            if (block[1] != 0)
            {
                if (iBlock != state.MetadataBlocks.Count - 1)
                {
                    DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
                        $"Warning: Last block marker at {iBlock} but not at end ({state.MetadataBlocks.Count - 1})");
                }
                break;
            }
        }

        // Add normals
        tempNormals.AddRange(state.Normals);

        DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
            $"Created {tempVertices.Count} vertices from {vertnum} processed, stichPushIndex={stichPushIndex}");

        // Check if all positions were processed
        if (vertnum != state.Positions.Count)
        {
            DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
                $"WARNING: Vertex count mismatch! Processed {vertnum} but parsed {state.Positions.Count} positions, adding {state.Positions.Count - vertnum} vertices without joint info");

            // Add remaining vertices without joint assignments
            for (int i = vertnum; i < state.Positions.Count; i++)
            {
                float weight = (i < state.Weights.Count) ? state.Weights[i] : 1.0f;
                bool skip = (i < state.SkipFlags.Count) ? state.SkipFlags[i] : false;

                tempVertices.Add(new Vertex(state.Positions[i], weight, 0, 0, skip, false, chunkId));
            }
        }

    }

    private static int[] BuildIndices(Vertex[] vertices)
    {
        // Convert triangle strips to indexed triangles.
        // Skip flag on a vertex means "don't emit a triangle at this vertex".
        // When skip=false at position i (with i >= 2), emit triangle [i-2, i-1, i].
        // Vertices at i-2 and i-1 may themselves be skip-flagged — they still contribute
        // position data to the triangle (matching PS2 GS TRISTRIP behavior).
        //
        // Winding alternation is based on distance from the last skip vertex, tracking
        // position within the current strip. The PS2 GS alternates winding per-vertex
        // in the strip, resetting when a new strip starts (marked by skip flags).

        if (vertices.Length < 3) return Array.Empty<int>();

        var indices = new List<int>();
        int skippedCount = 0;
        int stripVertIndex = 0; // 0-based index within current strip (resets on skip)

        for (int i = 0; i < vertices.Length; i++)
        {
            if (vertices[i].Skip)
            {
                skippedCount++;
                stripVertIndex = 0;
                continue;
            }

            if (i >= 2)
            {
                // Alternate winding based on strip-relative vertex index.
                // stripVertIndex 0 = first non-skip vertex after restart.
                // First triangle at stripVertIndex=2 (even → normal winding).
                if (stripVertIndex % 2 == 0)
                {
                    indices.Add(i - 2);
                    indices.Add(i - 1);
                    indices.Add(i);
                }
                else
                {
                    indices.Add(i - 2);
                    indices.Add(i);
                    indices.Add(i - 1);
                }
            }

            stripVertIndex++;
        }

        DebugFlags.Write("DMA/VIF", DebugFlags.MeshParsing,
            $"BuildIndices: {vertices.Length} verts, {skippedCount} skipped, {indices.Count / 3} triangles");

        return indices.ToArray();
    }
}
