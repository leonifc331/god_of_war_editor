using System.Numerics;

namespace GowEditor.Serialization;

/// Validates raw DMA/VIF binary data for PS2 correctness.
/// Checks DMA tag structure, VIF commands, VU1 memory layout,
/// metadata blocks, and UNPACK consistency.
public static class DmaVifValidator
{
    // VU1 triple-buffer constants (must match DmaVifBuilder)
    private static readonly uint[] CHUNK_META_BASE = { 0x000, 0x155, 0x2ab };
    private const uint VU1_BOUNDARY_OFFSET = 0xF4;
    // MSCAL entry points for triple-buffer slots (Entry0=0, Entry1=3, Entry2=6)
    // Each entry point is at offset slot*3 in the VU1 microcode
    private static readonly int[] MSCAL_ENTRY_POINTS = { 0, 3, 6 };

    // Known GIF register descriptor values per NREG (from mat_mesh_correlations.md)
    // These are the REGS field packed into block[8..11] as little-endian uint32
    // Doc column "Z (REGS)" values match the uint32 read directly from block bytes
    private static readonly Dictionary<(byte gifNreg, ushort gifPrim), uint[]> KNOWN_GIF_REGS = new()
    {
        // NREG=4, PRIM=0x2E (0x5C = TriStrip+IIP+TME+ABE): ST→NOP→RGBAQ→XYZ2
        { (4, 0x2E), new uint[] { 0x000051F2 } },
        // NREG=3, PRIM=0x2E (0x5C): ST→RGBAQ→XYZ2
        { (3, 0x2E), new uint[] { 0x00000512 } },
        // NREG=3, PRIM=0x26 (0x4C = TriStrip+IIP+ABE): NOP→RGBAQ→XYZ2
        { (3, 0x26), new uint[] { 0x0000051F } },
        // NREG=3, PRIM=0x4E (0x9C = TriStrip+IIP+TME+AA1): ST→RGBAQ→XYZ2
        { (3, 0x4E), new uint[] { 0x00000512 } },
        // NREG=2, PRIM=0x2E: ST→XYZ2
        { (2, 0x2E), new uint[] { 0x00000052 } },
        // NREG=2, PRIM=0x26: RGBAQ→XYZ2
        { (2, 0x26), new uint[] { 0x00000051 } },
        // NREG=1, PRIM=0x26: XYZ2
        { (1, 0x26), new uint[] { 0x00000005 } },
        // NREG=1, PRIM=0x22 (0x44 = TriStrip+ABE, no Gouraud): XYZ2
        { (1, 0x22), new uint[] { 0x00000005 } },
    };

    public class ValidationResult
    {
        public List<string> Errors { get; } = new();
        public List<string> Warnings { get; } = new();
        public int ChunksValidated { get; set; }
        public int MetaBlocksValidated { get; set; }
        public int TotalVerticesFound { get; set; }
        public int TotalStripsFound { get; set; }

        public bool HasErrors => Errors.Count > 0;

        public void AddError(string msg) => Errors.Add(msg);
        public void AddWarning(string msg) => Warnings.Add(msg);

        public override string ToString()
        {
            var sb = new System.Text.StringBuilder();
            if (Errors.Count > 0)
            {
                sb.AppendLine($"  ERRORS ({Errors.Count}):");
                foreach (var e in Errors) sb.AppendLine($"    - {e}");
            }
            if (Warnings.Count > 0)
            {
                sb.AppendLine($"  WARNINGS ({Warnings.Count}):");
                foreach (var w in Warnings) sb.AppendLine($"    - {w}");
            }
            sb.AppendLine($"  Chunks={ChunksValidated} MetaBlocks={MetaBlocksValidated} Verts={TotalVerticesFound} Strips={TotalStripsFound}");
            return sb.ToString();
        }
    }

    /// Per-chunk statistics collected from original game data for deriving VU1 limits.
    public struct ChunkStats
    {
        public int MetaBlockCount;
        public int VertexCount;
        public int CL;
        public bool HasBoundary;
        public int InputFootprint; // M + CL*N
    }

    /// Collect per-chunk statistics from ValidateVifStream results.
    /// Populated during validation when stats list is provided.
    public static List<ChunkStats> CollectChunkStatsFromMesh(byte[] meshBytes)
    {
        var stats = new List<ChunkStats>();
        var reader = new BinaryReader(new MemoryStream(meshBytes));

        uint magic = reader.ReadUInt32();
        if (magic != Mesh.MESH_MAGIC) return stats;

        reader.ReadUInt32(); // fileSize
        uint partsCount = reader.ReadUInt32();

        reader.BaseStream.Seek(0x50, SeekOrigin.Begin);
        var partOffsets = new uint[partsCount];
        for (int i = 0; i < partsCount; i++)
            partOffsets[i] = reader.ReadUInt32();

        for (int p = 0; p < partsCount; p++)
        {
            reader.BaseStream.Seek(partOffsets[p], SeekOrigin.Begin);
            reader.ReadUInt16(); // numParents
            ushort groupCount = reader.ReadUInt16();

            var groupOffsets = new uint[groupCount];
            for (int g = 0; g < groupCount; g++)
                groupOffsets[g] = reader.ReadUInt32();

            for (int g = 0; g < groupCount; g++)
            {
                long groupStart = partOffsets[p] + groupOffsets[g];
                reader.BaseStream.Seek(groupStart, SeekOrigin.Begin);

                reader.ReadSingle(); // maxZ
                uint numPrims = reader.ReadUInt32();
                reader.ReadUInt32(); // hasBbox

                var primOffsets = new uint[numPrims];
                for (int i = 0; i < numPrims; i++)
                    primOffsets[i] = reader.ReadUInt32();

                for (int i = 0; i < numPrims; i++)
                {
                    long primStart = groupStart + primOffsets[i];
                    reader.BaseStream.Seek(primStart, SeekOrigin.Begin);

                    reader.ReadUInt16(); // typeId
                    reader.ReadUInt16(); // pad
                    uint numDmaChunks = reader.ReadUInt32();
                    reader.ReadUInt16(); // materialId
                    ushort numTransforms = reader.ReadUInt16();
                    reader.ReadUInt16(); // numInstances
                    reader.ReadUInt16(); // pad
                    uint flags = reader.ReadUInt32();
                    reader.ReadUInt32(); // flagsMask
                    reader.ReadByte(); // numChunkSets
                    reader.ReadByte(); // chunksPerBuf
                    reader.ReadUInt16(); // nextFreeVuBuf
                    reader.ReadUInt16(); // numStrips
                    reader.ReadUInt16(); // numVertices

                    long dmaStart = primStart + 0x20;
                    reader.BaseStream.Seek(dmaStart, SeekOrigin.Begin);
                    ulong dmaTag = reader.ReadUInt64();
                    byte dmaId = (byte)((dmaTag >> 28) & 0x7);
                    uint addr = (uint)((dmaTag >> 32) & 0x7FFFFFFF);
                    ushort qwc = (ushort)(dmaTag & 0xFFFF);

                    if (dmaId != 3) continue;

                    long payloadOffset = primStart + addr;
                    int payloadSize = qwc * 16;
                    if (payloadOffset + payloadSize > meshBytes.Length) continue;

                    CollectChunkStatsFromVifStream(meshBytes, (int)payloadOffset,
                        (int)(payloadOffset + payloadSize), stats);
                }
            }
        }

        return stats;
    }

    private static void CollectChunkStatsFromVifStream(byte[] data, int start, int end, List<ChunkStats> stats)
    {
        int pos = start;
        int currentCL = 1;
        int chunkPosCount = -1;
        int chunkCL = -1;
        int chunkMetaCount = 0;
        bool chunkHasBoundary = false;

        while (pos < end)
        {
            pos = (pos + 3) & ~3;
            if (pos >= end) break;

            uint vifCode = BitConverter.ToUInt32(data, pos);
            byte vifCmd = (byte)(vifCode >> 24);
            pos += 4;

            if (vifCmd > 0x60) // UNPACK
            {
                uint unpackAddr = vifCode & 0x3FF;
                uint num = (vifCode >> 16) & 0xFF;
                if (num == 0) num = 256;

                byte vn = (byte)((vifCmd >> 2) & 0x3);
                byte vl = (byte)(vifCmd & 0x3);
                int components = vn + 1;
                int width = new[] { 32, 16, 8, 4 }[vl];
                int dataSize = components * ((width * (int)num) / 8);

                if (width == 32 && components == 4)
                {
                    bool isMeta = (unpackAddr == 0x000 || unpackAddr == 0x155 || unpackAddr == 0x2AB);
                    if (isMeta)
                        chunkMetaCount = (int)num;
                    else
                        chunkHasBoundary = true;
                }
                else if (width == 16 && components == 4) // Position
                {
                    chunkPosCount = (int)num;
                    if (chunkCL < 0) chunkCL = currentCL;
                }
                else if (chunkCL < 0 && (width == 16 && components == 2 || width == 8 && components == 3 || width == 8 && components == 4))
                {
                    chunkCL = currentCL;
                }

                pos += dataSize;
                if (width == 8 && components == 3) pos = (pos + 3) & ~3;
            }
            else if (vifCmd == 0x14 || vifCmd == 0x15 || vifCmd == 0x17) // MSCAL/MSCALF/MSCNT
            {
                if (chunkPosCount >= 0 && chunkCL > 0)
                {
                    stats.Add(new ChunkStats
                    {
                        MetaBlockCount = chunkMetaCount,
                        VertexCount = chunkPosCount,
                        CL = chunkCL,
                        HasBoundary = chunkHasBoundary,
                        InputFootprint = chunkMetaCount + chunkCL * chunkPosCount,
                    });
                }
                chunkPosCount = -1;
                chunkCL = -1;
                chunkMetaCount = 0;
                chunkHasBoundary = false;
            }
            else if (vifCmd == 0x01) // STCYCL
            {
                currentCL = (int)(vifCode & 0xFF);
            }
            else if (vifCmd == 0x30) // STROW
            {
                pos += 16;
            }
            else if (vifCmd == 0x20) // STMASK
            {
                pos += 4;
            }
            // NOP and other commands: no data
        }

        // Final chunk (no trailing MSCAL)
        if (chunkPosCount >= 0 && chunkCL > 0)
        {
            stats.Add(new ChunkStats
            {
                MetaBlockCount = chunkMetaCount,
                VertexCount = chunkPosCount,
                CL = chunkCL,
                HasBoundary = chunkHasBoundary,
                InputFootprint = chunkMetaCount + chunkCL * chunkPosCount,
            });
        }
    }

    /// Format a summary of chunk statistics for logging.
    public static string FormatChunkStatsSummary(List<ChunkStats> stats)
    {
        if (stats.Count == 0) return "No chunks found.";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Total chunks: {stats.Count}");

        // Max values
        int maxM = stats.Max(s => s.MetaBlockCount);
        int maxN = stats.Max(s => s.VertexCount);
        int maxFootprint = stats.Max(s => s.InputFootprint);

        sb.AppendLine($"Max meta blocks (M): {maxM}");
        sb.AppendLine($"Max vertex count (N): {maxN}");
        sb.AppendLine($"Max input footprint (M+CL*N): {maxFootprint} / {Vu1ChunkLimits.VU1_SLOT_SIZE} slot size");

        // Per-CL breakdown
        foreach (int cl in new[] { 1, 2, 3, 4 })
        {
            var clStats = stats.Where(s => s.CL == cl).ToList();
            if (clStats.Count == 0) continue;
            int clMaxN = clStats.Max(s => s.VertexCount);
            int clMaxFoot = clStats.Max(s => s.InputFootprint);
            int dynamicLimit = Vu1ChunkLimits.MaxVertsForChunk(1, cl);
            int withBndr = clStats.Count(s => s.HasBoundary);
            int withoutBndr = clStats.Count - withBndr;
            sb.AppendLine($"  CL={cl}: {clStats.Count} chunks, maxN={clMaxN} (dynamic limit={dynamicLimit}), maxFootprint={clMaxFoot}, withBndr={withBndr}, noBndr={withoutBndr}");
        }

        // Histogram: vertex count distribution per CL
        foreach (int cl in new[] { 1, 2, 3, 4 })
        {
            var clStats = stats.Where(s => s.CL == cl).ToList();
            if (clStats.Count == 0) continue;
            var buckets = new[] { 10, 20, 30, 40, 50, 55, 56, 57, 58, 59, 60, 70, 80, 90, 100, 121 };
            sb.Append($"  CL={cl} N histogram:");
            int prev = 0;
            foreach (int b in buckets)
            {
                int count = clStats.Count(s => s.VertexCount > prev && s.VertexCount <= b);
                if (count > 0) sb.Append($" {prev + 1}-{b}:{count}");
                prev = b;
            }
            int over = clStats.Count(s => s.VertexCount > buckets[^1]);
            if (over > 0) sb.Append($" >{buckets[^1]}:{over}");
            sb.AppendLine();
        }

        // Per-M breakdown (show top observed M values)
        var mGroups = stats.GroupBy(s => s.MetaBlockCount).OrderBy(g => g.Key);
        foreach (var mg in mGroups)
        {
            int mMaxN = mg.Max(s => s.VertexCount);
            sb.AppendLine($"  M={mg.Key}: {mg.Count()} chunks, maxN={mMaxN}");
        }

        // Check if any chunk exceeds dynamic limits (0xF0 with safety margin)
        int violations = 0;
        // Also check against the hard game limit (0xF4) for informational purposes
        int gameViolations = 0;
        foreach (var s in stats)
        {
            int limit = Vu1ChunkLimits.MaxVertsForChunk(s.MetaBlockCount, s.CL);
            if (s.VertexCount > limit)
            {
                violations++;
                if (violations <= 5)
                    sb.AppendLine($"  VIOLATION (0xF0): M={s.MetaBlockCount} N={s.VertexCount} CL={s.CL} footprint={s.InputFootprint} limit={limit}");
            }
            int hardLimit = (Vu1ChunkLimits.VU1_BOUNDARY_OFFSET - s.MetaBlockCount) / s.CL;
            if (s.VertexCount > hardLimit)
            {
                gameViolations++;
                if (gameViolations <= 5)
                    sb.AppendLine($"  VIOLATION (0xF4): M={s.MetaBlockCount} N={s.VertexCount} CL={s.CL} footprint={s.InputFootprint} hardLimit={hardLimit}");
            }
        }
        sb.AppendLine($"  Violations vs 0xF0 limit: {violations}, vs 0xF4 hard limit: {gameViolations}");

        return sb.ToString();
    }

    // VU1 memory write record for overlap detection
    private struct Vu1Write
    {
        public uint StartAddr;
        public uint EndAddr; // exclusive (for non-strided writes only)
        public string Source;
        public int CL; // stride (1 for metadata/boundary, >1 for vertex data)
        public int Count; // number of elements
    }

    /// Validate raw DMA data blob against primitive header fields.
    /// dmaData is the raw bytes after the 0x20 primitive header.
    public static ValidationResult Validate(
        byte[] dmaData, uint numDmaChunks, uint numInstances,
        byte numChunkSets, ushort numTransforms, ushort numStrips,
        ushort numVertices, ushort m_uID, uint flags)
    {
        var result = new ValidationResult();
        var buf = new BufStack(dmaData, "validator");

        bool isSkinned = (flags & RenTriParm.FLAG_SKIN) != 0;
        uint dmaCalls = numInstances * numChunkSets;

        // Validate basic header constraints
        if (numDmaChunks == 0)
            result.AddError("numDmaChunks == 0");
        if (numVertices == 0)
            result.AddError("numVertices == 0");
        if (numStrips == 0)
            result.AddError("numStrips == 0");
        if (numInstances == 0)
            result.AddError("numInstances == 0");

        // --- DMA Tag Validation ---
        int dmaTagsSize = (int)(dmaCalls * numDmaChunks * 16);
        if (dmaTagsSize > dmaData.Length)
        {
            result.AddError($"DMA tags size ({dmaTagsSize}) exceeds data ({dmaData.Length})");
            return result;
        }

        // Validate DMA data total size is 16-byte aligned
        if (dmaData.Length % 16 != 0)
            result.AddError($"DMA data total size 0x{dmaData.Length:X} is not 16-byte aligned");

        // Parse JointMap (after DMA tags)
        int jointMapOffset = dmaTagsSize;
        uint[]? jointMap = null;
        if (numTransforms > 0)
        {
            int jointMapSize = numTransforms * 4;
            if (jointMapOffset + jointMapSize > dmaData.Length)
            {
                result.AddError($"JointMap at 0x{jointMapOffset:X} + {jointMapSize} exceeds data");
                return result;
            }
            jointMap = new uint[numTransforms];
            buf.Seek(jointMapOffset);
            for (int i = 0; i < numTransforms; i++)
                jointMap[i] = buf.ReadU32();

            // Validate JointMap is padded to 16-byte boundary
            int jointMapEnd = jointMapOffset + jointMapSize;
            int jointMapPaddedEnd = (jointMapEnd + 15) & ~15;
            for (int padPos = jointMapEnd; padPos < jointMapPaddedEnd && padPos < dmaData.Length; padPos++)
            {
                if (dmaData[padPos] != 0)
                    result.AddWarning($"Non-zero JointMap padding at offset 0x{padPos:X}: 0x{dmaData[padPos]:X2}");
            }
        }

        // Parse each DMA chain
        for (uint iChain = 0; iChain < dmaCalls; iChain++)
        {
            int chainOffset = (int)(iChain * numDmaChunks * 16);
            buf.Seek(chainOffset);

            bool hasRef = false;
            bool hasRet = false;

            for (uint tag = 0; tag < numDmaChunks; tag++)
            {
                ulong dmaTag = buf.ReadU64();
                uint vif1 = buf.ReadU32();
                uint vif2 = buf.ReadU32();

                ushort qwc = (ushort)(dmaTag & 0xFFFF);
                byte dmaId = (byte)((dmaTag >> 28) & 0x7);
                uint addr = (uint)((dmaTag >> 32) & 0x7FFFFFFF);

                if (dmaId == 3) // REF
                {
                    hasRef = true;
                    int dataStart = (int)addr - 0x20; // ADDR includes 0x20 object header
                    int dataEnd = dataStart + qwc * 16;

                    if (dataStart < 0)
                        result.AddError($"Chain {iChain} tag {tag}: REF ADDR 0x{addr:X} - 0x20 = negative offset 0x{dataStart:X}");
                    else if (dataStart >= dmaData.Length)
                        result.AddError($"Chain {iChain} tag {tag}: REF data start 0x{dataStart:X} exceeds data ({dmaData.Length})");
                    else if (dataEnd > dmaData.Length)
                        result.AddError($"Chain {iChain} tag {tag}: REF data end 0x{dataEnd:X} exceeds data ({dmaData.Length})");

                    // Validate VIF1/VIF2 in REF tag are NOPs
                    if (vif1 != 0 || vif2 != 0)
                        result.AddWarning($"Chain {iChain} tag {tag}: REF VIF fields not NOP: vif1=0x{vif1:X8} vif2=0x{vif2:X8}");

                    // Validate ADDR alignment (must be 16-byte aligned for DMA)
                    if ((addr & 0xF) != 0)
                        result.AddError($"Chain {iChain} tag {tag}: REF ADDR 0x{addr:X} not 16-byte aligned");

                    // Parse VIF stream within this REF payload
                    if (dataStart >= 0 && dataEnd <= dmaData.Length && iChain == 0)
                    {
                        ValidateVifStream(dmaData, dataStart, dataEnd, result, jointMap,
                            numTransforms, isSkinned, flags, m_uID);
                    }
                }
                else if (dmaId == 6) // RET
                {
                    hasRet = true;
                    if (qwc != 0)
                        result.AddError($"Chain {iChain} tag {tag}: RET has qwc={qwc} (expected 0)");

                    // VIF1 should have MSCAL
                    byte vif1Cmd = (byte)(vif1 >> 24);
                    if (vif1Cmd != 0x14 && vif1Cmd != 0x00)
                        result.AddWarning($"Chain {iChain} tag {tag}: RET VIF1 cmd=0x{vif1Cmd:X2} (expected MSCAL=0x14 or NOP=0x00)");

                    // Check 6: RET tag MSCAL immediate should match last chunk slot
                    if (vif1Cmd == 0x14)
                    {
                        ushort retMscalImm = (ushort)(vif1 & 0xFFFF);
                        // The last chunk in the VIF stream (before RET) has index = numDmaChunks - 2
                        // (tag index 0..N-2 are REFs, tag N-1 is RET, and RET's MSCAL is for the last chunk)
                        int lastChunkIdx = (int)tag - 1; // tag is 0-based, last REF is tag-1
                        if (lastChunkIdx >= 0)
                        {
                            int expectedSlot = lastChunkIdx % 3;
                            int expectedImm = MSCAL_ENTRY_POINTS[expectedSlot];
                            if (retMscalImm != expectedImm)
                                result.AddError($"Chain {iChain} tag {tag}: RET MSCAL immediate={retMscalImm} (expected {expectedImm} for last chunk slot {expectedSlot})");
                        }
                    }

                    break; // RET ends chain
                }
                else
                {
                    result.AddError($"Chain {iChain} tag {tag}: Unknown DMA tag ID {dmaId}");
                }
            }

            if (!hasRef)
                result.AddError($"Chain {iChain}: No REF tag found");
            if (!hasRet)
                result.AddError($"Chain {iChain}: No RET tag found");
        }

        return result;
    }

    private static void ValidateVifStream(byte[] data, int start, int end,
        ValidationResult result, uint[]? jointMap, ushort numTransforms,
        bool isSkinned, uint flags, ushort m_uID = 0)
    {
        int pos = start;
        int chunkIdx = 0;
        var vu1Writes = new List<Vu1Write>();

        int totalVerts = 0;
        int totalStrips = 0;

        // Per-chunk tracking
        int chunkUvCount = -1, chunkNormCount = -1, chunkPosCount = -1, chunkColCount = -1;
        var chunkMetaBlocks = new List<byte[]>();
        uint currentMetaBase = uint.MaxValue;

        // VU1 state tracking
        int currentCL = 1;
        int currentWL = 1;
        int chunkCL = -1; // CL used for vertex data in current chunk

        bool hasUV = (flags & RenTriParm.FLAG_NRMUV) == 0; // NRMUV means normal-UV, but presence of UV data depends on material
        bool hasSkin = (flags & RenTriParm.FLAG_SKIN) != 0;
        bool hasNrmUv = (flags & RenTriParm.FLAG_NRMUV) != 0;

        while (pos < end)
        {
            // Align to 4 bytes
            pos = (pos + 3) & ~3;
            if (pos >= end) break;

            uint vifCode = BitConverter.ToUInt32(data, pos);
            byte vifCmd = (byte)(vifCode >> 24);
            pos += 4;

            if (vifCmd > 0x60) // UNPACK
            {
                uint unpackAddr = vifCode & 0x3FF;
                uint num = (vifCode >> 16) & 0xFF;
                if (num == 0) num = 256;
                bool flg = (vifCode & 0x8000) != 0;
                bool usn = (vifCode & 0x4000) != 0;

                byte vn = (byte)((vifCmd >> 2) & 0x3); // components - 1
                byte vl = (byte)(vifCmd & 0x3);
                int components = vn + 1;
                int width = new[] { 32, 16, 8, 4 }[vl];
                int dataSize = components * ((width * (int)num) / 8);

                // Validate UNPACK address has FLG set (TOPS-relative)
                if (!flg)
                    result.AddWarning($"Chunk {chunkIdx}: UNPACK at 0x{pos - 4:X} has FLG=0 (not TOPS-relative)");

                // Validate data fits
                if (pos + dataSize > end)
                {
                    result.AddError($"Chunk {chunkIdx}: UNPACK at 0x{pos - 4:X} data size {dataSize} exceeds stream end");
                    return;
                }

                // Identify data type and track VU1 writes
                if (width == 32 && components == 4) // V4-32: metadata or boundary
                {
                    bool isMeta = (unpackAddr == 0x000 || unpackAddr == 0x155 || unpackAddr == 0x2AB);
                    if (isMeta)
                    {
                        currentMetaBase = unpackAddr;

                        // Parse and validate metadata blocks
                        for (int i = 0; i < (int)num; i++)
                        {
                            byte[] block = new byte[16];
                            Array.Copy(data, pos + i * 16, block, 0, 16);
                            chunkMetaBlocks.Add(block);
                            result.MetaBlocksValidated++;

                            byte prevFlags5 = i > 0 ? chunkMetaBlocks[i - 1][5] : (byte)0;
                            ValidateMetaBlock(block, i, (int)num, jointMap, numTransforms, result, chunkIdx, hasSkin, prevFlags5);
                        }

                        vu1Writes.Add(new Vu1Write
                        {
                            StartAddr = unpackAddr,
                            EndAddr = unpackAddr + num,
                            Source = $"Metadata({num} blocks)",
                            CL = 1, Count = (int)num,
                        });
                    }
                    else
                    {
                        // Boundary block
                        vu1Writes.Add(new Vu1Write
                        {
                            StartAddr = unpackAddr,
                            EndAddr = unpackAddr + num,
                            Source = $"Boundary",
                            CL = 1, Count = (int)num,
                        });

                        // Validate boundary address: must be at currentMetaBase + 0xF4
                        if (currentMetaBase != uint.MaxValue)
                        {
                            uint expectedBoundaryAddr = currentMetaBase + VU1_BOUNDARY_OFFSET;
                            if (unpackAddr != expectedBoundaryAddr)
                                result.AddError($"Chunk {chunkIdx}: Boundary UNPACK addr=0x{unpackAddr:X} (expected 0x{expectedBoundaryAddr:X} = metaBase 0x{currentMetaBase:X} + 0xF4)");
                        }

                        // Validate boundary doesn't overlap vertex data
                        // (should only exist for single-meta-block chunks)
                        if (chunkMetaBlocks.Count > 1)
                            result.AddWarning($"Chunk {chunkIdx}: Boundary emitted with {chunkMetaBlocks.Count} meta blocks (may overlap vertex data)");

                        // Check 7: Boundary block contains bounding sphere (x,y,z,radius) as floats
                        if (num >= 1)
                        {
                            float bx = BitConverter.ToSingle(data, pos + 0);
                            float by = BitConverter.ToSingle(data, pos + 4);
                            float bz = BitConverter.ToSingle(data, pos + 8);
                            float br = BitConverter.ToSingle(data, pos + 12);

                            if (!float.IsFinite(bx) || !float.IsFinite(by) || !float.IsFinite(bz) || !float.IsFinite(br))
                                result.AddError($"Chunk {chunkIdx}: Boundary has non-finite float: ({bx}, {by}, {bz}, {br})");
                            else if (br <= 0)
                                result.AddWarning($"Chunk {chunkIdx}: Boundary radius={br} <= 0");
                        }
                    }
                }
                else if (width == 16 && components == 2) // V2-16: UV
                {
                    chunkUvCount = (int)num;
                    if (chunkCL < 0) chunkCL = currentCL;
                    vu1Writes.Add(new Vu1Write { StartAddr = unpackAddr, EndAddr = 0, Source = "UV", CL = currentCL, Count = (int)num });
                }
                else if (width == 8 && components == 3) // V3-8: Normal
                {
                    chunkNormCount = (int)num;
                    vu1Writes.Add(new Vu1Write { StartAddr = unpackAddr, EndAddr = 0, Source = "Normal", CL = currentCL, Count = (int)num });
                }
                else if (width == 16 && components == 4) // V4-16: Position
                {
                    chunkPosCount = (int)num;
                    if (chunkCL < 0) chunkCL = currentCL;
                    vu1Writes.Add(new Vu1Write { StartAddr = unpackAddr, EndAddr = 0, Source = "Position", CL = currentCL, Count = (int)num });

                    // Position data weights are 15-bit (0-0x7FFF) representing 0.0-1.0 via ITOF15
                    // No range check needed — the 0x7FFF mask in the format inherently limits to valid range
                }
                else if (width == 8 && components == 4) // V4-8: Color
                {
                    chunkColCount = (int)num;
                    vu1Writes.Add(new Vu1Write { StartAddr = unpackAddr, EndAddr = 0, Source = "Color", CL = currentCL, Count = (int)num });
                }

                // Advance past data (with padding for V3-8)
                pos += dataSize;
                if (width == 8 && components == 3)
                {
                    // V3-8 needs padding to 4-byte alignment
                    pos = (pos + 3) & ~3;
                }
            }
            else if (vifCmd == 0x14 || vifCmd == 0x15 || vifCmd == 0x17) // MSCAL/MSCALF/MSCNT
            {
                // Check 6: MSCAL immediate value must cycle 0,3,6,0,3,6...
                if (vifCmd == 0x14) // MSCAL only (not MSCNT/MSCALF)
                {
                    ushort mscalImm = (ushort)(vifCode & 0xFFFF);
                    int expectedSlot = chunkIdx % 3;
                    int expectedImm = MSCAL_ENTRY_POINTS[expectedSlot];
                    if (mscalImm != expectedImm)
                        result.AddError($"Chunk {chunkIdx}: MSCAL immediate={mscalImm} (expected {expectedImm} for slot {expectedSlot})");
                }

                // MSCAL must be at offset 0xC within a QW (last dword of a 16-byte boundary).
                // The game always places MSCAL at the end of a QW so VIF completes all
                // prior commands before starting VU1, and the next chunk starts QW-aligned.
                int mscalStreamOffset = (pos - 4) - start; // offset within VIF payload
                int mscalQwOffset = mscalStreamOffset % 16;
                if (mscalQwOffset != 12)
                    result.AddError($"Chunk {chunkIdx}: MSCAL at payload offset 0x{mscalStreamOffset:X} has QW offset {mscalQwOffset} (expected 12/0xC)");

                // Check 1/3: gifNreg must match CL for all metadata blocks in this chunk
                if (chunkCL > 0 && chunkMetaBlocks.Count > 0)
                    ValidateGifVsCL(chunkMetaBlocks, chunkCL, flags, result, chunkIdx);

                // Validate chunk consistency before moving to next
                ValidateChunkConsistency(chunkUvCount, chunkNormCount, chunkPosCount,
                    chunkColCount, chunkMetaBlocks, result, chunkIdx, ref totalVerts, ref totalStrips, chunkCL);

                // Check VU1 memory overlaps within this chunk
                CheckVu1Overlaps(vu1Writes, result, chunkIdx);

                // TOPS simulation: validate UNPACK addresses resolve to correct slot
                if (vifCmd == 0x14)
                {
                    ushort mscalImmForTops = (ushort)(vifCode & 0xFFFF);
                    ValidateTopsCycling(vu1Writes, chunkIdx, mscalImmForTops, result);
                }

                // Verify next chunk starts at QW boundary (pos after MSCAL should be QW-aligned)
                int nextChunkStreamOffset = pos - start;
                if (nextChunkStreamOffset % 16 != 0 && pos < end)
                    result.AddError($"Chunk {chunkIdx + 1}: starts at payload offset 0x{nextChunkStreamOffset:X} which is not 16-byte aligned");

                // Reset for next chunk
                chunkIdx++;
                result.ChunksValidated++;
                chunkUvCount = chunkNormCount = chunkPosCount = chunkColCount = -1;
                chunkCL = -1;
                chunkMetaBlocks.Clear();
                vu1Writes.Clear();
            }
            else if (vifCmd == 0x01) // STCYCL
            {
                currentCL = (int)(vifCode & 0xFF);
                currentWL = (int)((vifCode >> 8) & 0xFF);
                if (currentWL != 1)
                    result.AddError($"Chunk {chunkIdx}: STCYCL WL={currentWL} (expected 1)");
            }
            else if (vifCmd == 0x05) // STMOD
            {
                uint mode = vifCode & 0x3;
                if (mode > 1)
                    result.AddError($"Chunk {chunkIdx}: STMOD mode={mode} (expected 0 or 1)");
            }
            else if (vifCmd == 0x30) // STROW
            {
                if (m_uID != 0x1D && m_uID != 0)
                    result.AddError($"Chunk {chunkIdx}: STROW in non-static mesh (m_uID=0x{m_uID:X4}, expected 0x1D)");
                pos += 16; // 4x int32
            }
            else if (vifCmd == 0x20) // STMASK
            {
                pos += 4;
            }
            else if (vifCmd == 0x00) // NOP
            {
                // Nothing
            }
            else
            {
                result.AddError($"Chunk {chunkIdx}: Unknown VIF command 0x{vifCmd:X2} at offset 0x{pos - 4:X}");
                return;
            }
        }

        // Validate last chunk (no trailing MSCAL — triggered by RET tag)
        if (chunkPosCount >= 0)
        {
            if (chunkCL > 0 && chunkMetaBlocks.Count > 0)
                ValidateGifVsCL(chunkMetaBlocks, chunkCL, flags, result, chunkIdx);
            ValidateChunkConsistency(chunkUvCount, chunkNormCount, chunkPosCount,
                chunkColCount, chunkMetaBlocks, result, chunkIdx, ref totalVerts, ref totalStrips, chunkCL);
            CheckVu1Overlaps(vu1Writes, result, chunkIdx);

            // TOPS simulation for last chunk (MSCAL is in the RET DMA tag, not VIF stream)
            int lastChunkSlot = chunkIdx % 3;
            ushort lastMscalImm = (ushort)MSCAL_ENTRY_POINTS[lastChunkSlot];
            ValidateTopsCycling(vu1Writes, chunkIdx, lastMscalImm, result);

            result.ChunksValidated++;
        }

        // Validate VIF payload is QW-aligned (16-byte)
        int payloadSize = end - start;
        if (payloadSize % 16 != 0)
            result.AddError($"VIF payload size 0x{payloadSize:X} is not 16-byte aligned (remainder={payloadSize % 16})");

        // Validate remaining bytes after last chunk are zero padding (NOPs = 0x00000000)
        for (int padPos = pos; padPos < end; padPos += 4)
        {
            uint padWord = BitConverter.ToUInt32(data, padPos);
            if (padWord != 0)
                result.AddWarning($"Non-zero padding at payload offset 0x{padPos - start:X}: 0x{padWord:X8} (expected NOP/zero)");
        }

        result.TotalVerticesFound = totalVerts;
        result.TotalStripsFound = totalStrips;
    }

    private static void ValidateMetaBlock(byte[] block, int blockIdx, int totalBlocks,
        uint[]? jointMap, ushort numTransforms, ValidationResult result, int chunkIdx, bool hasSkin = false, byte prevBlockFlags5 = 0)
    {
        int vertCount = block[0];
        if (vertCount == 0)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: vertex count == 0");

        // block[1]: last block marker (only 0x00 and 0x80 are valid)
        if (block[1] != 0x00 && block[1] != 0x80)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: block[1]=0x{block[1]:X2} (expected 0x00 or 0x80)");
        bool isLast = block[1] != 0;
        if (totalBlocks > 0) // Only check when totalBlocks is known
        {
            if (isLast && blockIdx != totalBlocks - 1)
                result.AddWarning($"Chunk {chunkIdx} block {blockIdx}: IsLast=true but not the last block ({totalBlocks - 1})");
            if (!isLast && blockIdx == totalBlocks - 1)
                result.AddError($"Chunk {chunkIdx} block {blockIdx}: Last block missing IsLast marker");
        }

        // block[5] flags: valid bits are 0x40 (first), 0x30 (PUSH), 0x20 (POP)
        byte flags5 = block[5];
        byte knownFlags = (byte)(flags5 & 0x70);
        if (flags5 != knownFlags)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: Unknown block[5] flags 0x{flags5:X2} (known mask 0x70)");

        // First block should have 0x40 flag
        if (blockIdx == 0 && (flags5 & 0x40) == 0)
            result.AddError($"Chunk {chunkIdx} block 0: Missing first-block flag 0x40 (got 0x{flags5:X2})");
        bool isStitchPopAfterFirstPush = blockIdx == 1 && (flags5 & 0x30) == 0x20 && (prevBlockFlags5 & 0x70) == 0x70;
        if (blockIdx > 0 && (flags5 & 0x40) != 0 && !isStitchPopAfterFirstPush)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: First-block flag 0x40 set on non-first block");

        // Joint indices
        byte joint1 = (byte)(block[13] >> 4);
        byte joint2 = (byte)(block[12] >> 2);

        if (numTransforms > 0)
        {
            if (joint1 >= numTransforms)
                result.AddError($"Chunk {chunkIdx} block {blockIdx}: joint1={joint1} >= numTransforms={numTransforms}");
            if (joint2 >= numTransforms)
                result.AddError($"Chunk {chunkIdx} block {blockIdx}: joint2={joint2} >= numTransforms={numTransforms}");
        }

        // block[15]: single-chunk flag
        // Skinned meshes never set META_SINGLE_CHUNK — VU1 frustum culling with bind-pose
        // boundaries is invalid when bones move, so the game skips per-chunk culling entirely.
        byte flag15 = block[15];
        if (totalBlocks == 1 && !hasSkin && flag15 != 0x80)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: Single block but block[15]=0x{flag15:X2} (expected 0x80)");
        if (totalBlocks == 1 && hasSkin && flag15 != 0x00)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: Skinned single block but block[15]=0x{flag15:X2} (expected 0x00)");
        if (totalBlocks > 1 && flag15 != 0x00)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: Multi-block but block[15]=0x{flag15:X2} (expected 0x00)");

        // GIF configuration: block[4] low nibble=gifNreg, high nibble=stitch push flag; block[6]=gifPrim
        byte gifNreg = (byte)(block[4] & 0x0F);
        byte stitchPushFlag = (byte)(block[4] >> 4);
        byte gifPrim = block[6];
        if (gifNreg < 1 || gifNreg > 4)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: gifNreg={gifNreg} (expected 1-4)");
        // Known gifPrim values: 0x2E (textured), 0x26 (untextured), 0x4E (AA1), 0x22 (flat, no Gouraud)
        if (gifPrim != 0x2E && gifPrim != 0x26 && gifPrim != 0x4E && gifPrim != 0x22)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: gifPrim=0x{gifPrim:X2} (expected 0x2E, 0x26, 0x4E, or 0x22)");

        // Stitch push flag in byte 4 hi must match PUSH flag in byte 5
        bool hasPushStitch = (block[5] & 0x30) == 0x30;
        if ((stitchPushFlag != 0) != hasPushStitch)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: stitch push flag mismatch: block[4] hi=0x{stitchPushFlag:X}, block[5]&0x30=0x{block[5] & 0x30:X2}");

        // block[7] hi nibble = gifNreg (lower nibble of block[4])
        byte expected7 = (byte)(gifNreg << 4);
        if (block[7] != expected7)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: block[7]=0x{block[7]:X2} (expected 0x{expected7:X2} = gifNreg<<4)");

        // Check 2: GIF register descriptors (block[8..11]) must match known patterns for this gifNreg+gifPrim
        uint regs = BitConverter.ToUInt32(block, 8);
        if (KNOWN_GIF_REGS.TryGetValue((gifNreg, gifPrim), out var knownRegsArray))
        {
            bool regsMatch = false;
            foreach (var kr in knownRegsArray)
            {
                if (regs == kr) { regsMatch = true; break; }
            }
            if (!regsMatch)
                result.AddError($"Chunk {chunkIdx} block {blockIdx}: GIF REGS=0x{regs:X8} doesn't match known values for gifNreg={gifNreg} gifPrim=0x{gifPrim:X2} (expected: {string.Join(" or ", knownRegsArray.Select(r => $"0x{r:X8}"))})");
        }

        // Validate padding bytes are zero (bytes 2, 3, 10, 11, 14)
        if (block[2] != 0 || block[3] != 0 || block[10] != 0 || block[11] != 0 || block[14] != 0)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: non-zero padding bytes: [2]=0x{block[2]:X2} [3]=0x{block[3]:X2} [10]=0x{block[10]:X2} [11]=0x{block[11]:X2} [14]=0x{block[14]:X2}");

        // Validate joint index encoding: lower bits must be zero
        // Joint1 = block[13] >> 4, so block[13] & 0x0F must be 0
        // Joint2 = block[12] >> 2, so block[12] & 0x03 must be 0
        if ((block[13] & 0x0F) != 0)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: block[13] lower nibble=0x{(block[13] & 0x0F):X} (expected 0, joint1 encoding)");
        if ((block[12] & 0x03) != 0)
            result.AddError($"Chunk {chunkIdx} block {blockIdx}: block[12] lower 2 bits=0x{(block[12] & 0x03):X} (expected 0, joint2 encoding)");
    }

    /// Check 1+3: Validate gifNreg matches CL, and NRMUV flag consistency.
    private static void ValidateGifVsCL(
        List<byte[]> metaBlocks, int chunkCL, uint primFlags,
        ValidationResult result, int chunkIdx)
    {
        if (metaBlocks.Count == 0) return;

        byte gifNreg = (byte)(metaBlocks[0][4] & 0x0F);
        byte gifPrim = metaBlocks[0][6];

        // Check 1: gifNreg must equal CL
        if (gifNreg != chunkCL)
            result.AddError($"Chunk {chunkIdx}: gifNreg={gifNreg} != CL={chunkCL}");

        // Check 1: gifPrim must be consistent with CL
        // CL>=4 → textured+normal slot → gifPrim=0x2E (or 0x4E for AA1)
        // CL=3 → textured (no normal) or untextured → gifPrim=0x2E or 0x26
        // CL=2 → 2-reg configs
        // CL=1 → position-only configs
        // (We don't enforce gifPrim↔CL strictly because there are legitimate combos
        //  e.g. CL=3 with both 0x2E and 0x26. The gifNreg==CL check is the primary invariant.)

        // Note: NRMUV generates UVs from normals — it doesn't require CL=4.
        // CL=3 with Normal+Color+Position is valid with NRMUV.
        // CL=4 without NRMUV is also valid (materials may provide NRMUV at runtime via mask).

        // Validate all blocks in chunk have same GIF configuration (lower nibble only)
        for (int i = 1; i < metaBlocks.Count; i++)
        {
            byte blkNreg = (byte)(metaBlocks[i][4] & 0x0F);
            byte blkPrim = metaBlocks[i][6];
            if (blkNreg != gifNreg)
                result.AddError($"Chunk {chunkIdx} block {i}: gifNreg={blkNreg} != block 0 gifNreg={gifNreg}");
            if (blkPrim != gifPrim)
                result.AddError($"Chunk {chunkIdx} block {i}: gifPrim=0x{blkPrim:X2} != block 0 gifPrim=0x{gifPrim:X2}");
        }
    }

    private static void ValidateChunkConsistency(
        int uvCount, int normCount, int posCount, int colCount,
        List<byte[]> metaBlocks, ValidationResult result, int chunkIdx,
        ref int totalVerts, ref int totalStrips, int chunkCL = -1)
    {
        if (posCount < 0) return; // No position data in this chunk

        // All vertex attribute counts must match
        if (uvCount >= 0 && uvCount != posCount)
            result.AddError($"Chunk {chunkIdx}: UV count ({uvCount}) != Position count ({posCount})");
        if (normCount >= 0 && normCount != posCount)
            result.AddError($"Chunk {chunkIdx}: Normal count ({normCount}) != Position count ({posCount})");
        if (colCount >= 0 && colCount != posCount)
            result.AddError($"Chunk {chunkIdx}: Color count ({colCount}) != Position count ({posCount})");

        // Metadata vertex count sum must equal position count
        int metaVertSum = 0;
        foreach (var block in metaBlocks)
            metaVertSum += block[0];

        if (metaBlocks.Count > 0 && metaVertSum != posCount)
            result.AddError($"Chunk {chunkIdx}: Metadata vertex sum ({metaVertSum}) != Position count ({posCount})");

        // VU1 slot capacity check: M + CL*N must fit in slot
        // Use actual CL from STCYCL if available, otherwise derive from attribute presence
        int derivedCL = 2; // minimum: color + position
        if (uvCount >= 0) derivedCL++;
        if (normCount >= 0) derivedCL++;
        int cl = (chunkCL > 0) ? chunkCL : derivedCL;
        if (chunkCL > 0 && derivedCL != chunkCL)
            result.AddWarning($"Chunk {chunkIdx}: Derived CL={derivedCL} != STCYCL CL={chunkCL}");
        int inputFootprint = metaBlocks.Count + cl * posCount;
        // Validate against the hard VU1 limit (0xF4 = 244 QWs), not the soft builder limit.
        // The builder may slightly exceed its soft limit to avoid creating tiny chunks that
        // cause VU1 clip subdivision to hang.
        int hardMaxVerts = (Vu1ChunkLimits.VU1_BOUNDARY_OFFSET - metaBlocks.Count) / cl;
        if (posCount > hardMaxVerts)
            result.AddError($"Chunk {chunkIdx}: VU1 slot overflow: M={metaBlocks.Count} N={posCount} CL={cl} footprint={inputFootprint} > hard limit 0xF4 (maxN={hardMaxVerts})");

        totalVerts += posCount;

        // Count strips from skip flags (would need position data, but we can estimate from metadata)
        // Strips are counted from the header, not here
    }

    private static void CheckVu1Overlaps(List<Vu1Write> writes, ValidationResult result, int chunkIdx)
    {
        // VU1 memory occupancy: track which source owns each QW address
        const int VU1_SIZE = 0x400;
        var occupancy = new string?[VU1_SIZE];

        uint slotBase = CHUNK_META_BASE[chunkIdx % CHUNK_META_BASE.Length];
        uint slotEnd = (chunkIdx % CHUNK_META_BASE.Length < 2)
            ? CHUNK_META_BASE[(chunkIdx % CHUNK_META_BASE.Length) + 1]
            : (uint)VU1_SIZE;

        foreach (var w in writes)
        {
            // Enumerate actual QW addresses written by this UNPACK
            for (int i = 0; i < w.Count; i++)
            {
                uint addr = w.StartAddr + (uint)(i * w.CL);
                if (addr >= VU1_SIZE)
                {
                    result.AddError($"Chunk {chunkIdx}: {w.Source} writes VU1[0x{addr:X}] >= 0x{VU1_SIZE:X} (overflow)");
                    continue;
                }
                if (addr >= slotEnd)
                {
                    result.AddError($"Chunk {chunkIdx}: {w.Source} writes VU1[0x{addr:X}] past slot end 0x{slotEnd:X}");
                    continue;
                }
                if (addr < slotBase)
                {
                    result.AddError($"Chunk {chunkIdx}: {w.Source} writes VU1[0x{addr:X}] before slot start 0x{slotBase:X}");
                    continue;
                }
                if (occupancy[addr] != null && occupancy[addr] != w.Source)
                {
                    result.AddError($"Chunk {chunkIdx}: VU1[0x{addr:X}] collision: '{occupancy[addr]}' vs '{w.Source}'");
                }
                occupancy[addr] = w.Source;
            }
        }
    }

    /// TOPS simulation: validates that all UNPACK addresses in a chunk, when combined with
    /// the simulated TOPS register value, produce effective VU1 addresses within the
    /// expected triple-buffer slot. Also validates context data reachability.
    ///
    /// PS2 VIF behavior: UNPACK with FLG=1 writes to effective_addr = TOPS + unpack_addr.
    /// The game uses TOPS=0 (double-buffering disabled via BASE=0), so effective addresses
    /// equal the raw UNPACK addresses. This check verifies that assumption holds.
    ///
    /// MSCAL entry points set vi01 (output base): MSCAL 0→0x000, MSCAL 3→0x155, MSCAL 6→0x2AB.
    /// XITOP vi12 reads ITOP which the VIF sets from TOP. With TOPS=0, the VU1 context base
    /// (vi12) can serve as the bone matrix / projection parameter base for that slot.
    private static void ValidateTopsCycling(List<Vu1Write> writes, int chunkIdx,
        ushort mscalImm, ValidationResult result)
    {
        const int VU1_SIZE = 0x400;
        const uint TOPS = 0; // Game uses TOPS=0 (double-buffering disabled)

        // Determine expected slot from MSCAL immediate
        int expectedSlot = mscalImm switch
        {
            0 => 0,
            3 => 1,
            6 => 2,
            _ => -1,
        };
        if (expectedSlot < 0)
        {
            result.AddError($"Chunk {chunkIdx}: MSCAL immediate={mscalImm} doesn't map to a known slot");
            return;
        }

        uint slotBase = CHUNK_META_BASE[expectedSlot];
        uint slotEnd = (expectedSlot < 2) ? CHUNK_META_BASE[expectedSlot + 1] : (uint)VU1_SIZE;

        foreach (var w in writes)
        {
            // Effective address = TOPS + UNPACK_addr (when FLG=1)
            uint effectiveStart = TOPS + w.StartAddr;
            uint effectiveLast = TOPS + w.StartAddr + (uint)((w.Count - 1) * w.CL);

            // Slot containment check
            if (effectiveStart < slotBase)
                result.AddError($"Chunk {chunkIdx}: TOPS sim: {w.Source} effective start 0x{effectiveStart:X} < slot base 0x{slotBase:X}");

            if (effectiveLast >= slotEnd)
                result.AddError($"Chunk {chunkIdx}: TOPS sim: {w.Source} effective last addr 0x{effectiveLast:X} >= slot end 0x{slotEnd:X} (count={w.Count} CL={w.CL})");

            if (effectiveLast >= VU1_SIZE)
                result.AddError($"Chunk {chunkIdx}: TOPS sim: {w.Source} effective addr 0x{effectiveLast:X} wraps VU1 memory (0x{VU1_SIZE:X})");
        }

        // Context data reachability: VU1 accesses vi12+16..vi12+85
        // vi12 = ITOP, which with TOPS=0 is the slot base set by MSCAL entry
        uint itop = slotBase;
        uint contextEnd = itop + 86; // offsets 0..85 inclusive
        if (contextEnd > VU1_SIZE)
            result.AddError($"Chunk {chunkIdx}: TOPS sim: context data ITOP=0x{itop:X}+85=0x{contextEnd - 1:X} exceeds VU1 memory");

        // NOTE: Vertex UNPACK data intentionally overlaps the context data area (offsets 16-85).
        // Context data (bone matrices, projection params) is written by the CPU via separate DMA
        // `call` packets, NOT by UNPACK commands. VU1 reads context data at chunk init time,
        // before the variant loop processes vertex data at those same addresses. No conflict.
    }

    /// Validate VU1 memory for all primitives in a marshaled MESH binary.
    /// Walks VIF commands per-prim, simulates VU1 memory writes with CL stride,
    /// detects slot overflow and write collisions.
    public static List<string> ValidateMeshVu1Memory(byte[] meshBytes)
    {
        var errors = new List<string>();
        var reader = new BinaryReader(new MemoryStream(meshBytes));

        uint magic = reader.ReadUInt32();
        if (magic != Mesh.MESH_MAGIC) { errors.Add($"Bad magic 0x{magic:X8}"); return errors; }

        reader.ReadUInt32(); // fileSize
        uint partsCount = reader.ReadUInt32();

        reader.BaseStream.Seek(0x50, SeekOrigin.Begin);
        var partOffsets = new uint[partsCount];
        for (int i = 0; i < partsCount; i++)
            partOffsets[i] = reader.ReadUInt32();

        for (int p = 0; p < partsCount; p++)
        {
            reader.BaseStream.Seek(partOffsets[p], SeekOrigin.Begin);
            reader.ReadUInt16(); // numParents
            ushort groupCount = reader.ReadUInt16();

            var groupOffsets = new uint[groupCount];
            for (int g = 0; g < groupCount; g++)
                groupOffsets[g] = reader.ReadUInt32();

            for (int g = 0; g < groupCount; g++)
            {
                long groupStart = partOffsets[p] + groupOffsets[g];
                reader.BaseStream.Seek(groupStart, SeekOrigin.Begin);

                reader.ReadSingle(); // maxZ
                uint numPrims = reader.ReadUInt32();
                reader.ReadUInt32(); // hasBbox

                var primOffsets = new uint[numPrims];
                for (int i = 0; i < numPrims; i++)
                    primOffsets[i] = reader.ReadUInt32();

                for (int i = 0; i < numPrims; i++)
                {
                    long primStart = groupStart + primOffsets[i];
                    reader.BaseStream.Seek(primStart, SeekOrigin.Begin);

                    ushort typeId = reader.ReadUInt16();
                    reader.ReadUInt16(); // pad
                    uint numDmaChunks = reader.ReadUInt32();
                    ushort materialId = reader.ReadUInt16();
                    ushort numTransforms = reader.ReadUInt16();
                    ushort numInstances = reader.ReadUInt16();
                    reader.ReadUInt16(); // pad
                    uint flags = reader.ReadUInt32();
                    reader.ReadUInt32(); // flagsMask
                    reader.ReadByte(); // numChunkSets
                    reader.ReadByte(); // chunksPerBuf
                    reader.ReadUInt16(); // nextFreeVuBuf
                    reader.ReadUInt16(); // numStrips
                    reader.ReadUInt16(); // numVertices

                    string loc = $"P[{p}]G[{g}]Prim[{i}] mat={materialId}";

                    // Find VIF payload: DMA tags at primStart+0x20, then JointMap, then payload
                    long dmaStart = primStart + 0x20;

                    // Read first DMA tag to find payload
                    reader.BaseStream.Seek(dmaStart, SeekOrigin.Begin);
                    ulong dmaTag = reader.ReadUInt64();
                    byte dmaId = (byte)((dmaTag >> 28) & 0x7);
                    uint addr = (uint)((dmaTag >> 32) & 0x7FFFFFFF);
                    ushort qwc = (ushort)(dmaTag & 0xFFFF);

                    if (dmaId != 3) continue; // Skip if not REF

                    long payloadOffset = primStart + addr;
                    int payloadSize = qwc * 16;
                    if (payloadOffset + payloadSize > meshBytes.Length) continue;

                    // Run VU1 validation on this payload
                    bool isSkinned = (flags & RenTriParm.FLAG_SKIN) != 0;
                    var result = new ValidationResult();
                    ValidateVifStream(meshBytes, (int)payloadOffset, (int)(payloadOffset + payloadSize),
                        result, null, numTransforms, isSkinned, flags, typeId);

                    foreach (var e in result.Errors)
                        errors.Add($"{loc}: {e}");
                }
            }
        }

        return errors;
    }

    /// Validate a primitive's DMA data by parsing it and checking invariants.
    /// Returns errors/warnings. Throws nothing.
    public static ValidationResult ValidatePrimitive(RenTriParm prim)
    {
        // Re-construct raw DMA data from the primitive's parsed state
        // by reading the original DMA data (if available via OriginalDmaSize)
        // For now, validate the parsed metadata blocks
        var result = new ValidationResult();

        // Validate metadata blocks consistency
        if (prim.VifMetadataBlocks != null)
        {
            int metaVertSum = 0;
            int chunkVertSum = 0;
            int chunkIdx = 0;
            var chunkBlocks = new List<byte[]>();

            for (int i = 0; i < prim.VifMetadataBlocks.Count; i++)
            {
                var block = prim.VifMetadataBlocks[i];
                int vertCount = block[0];
                metaVertSum += vertCount;
                chunkVertSum += vertCount;
                chunkBlocks.Add(block);

                byte prevFlags5 = chunkBlocks.Count > 1 ? chunkBlocks[chunkBlocks.Count - 2][5] : (byte)0;
                ValidateMetaBlock(block, chunkBlocks.Count - 1, -1, // totalBlocks unknown until last marker
                    null, prim._uNumTransforms, result, chunkIdx, prevBlockFlags5: prevFlags5);

                // Check for last block marker
                if (block[1] != 0)
                {
                    chunkIdx++;
                    chunkBlocks.Clear();
                    chunkVertSum = 0;
                }
            }

            if (metaVertSum != prim._uNumVertices)
                result.AddError($"Metadata vertex sum ({metaVertSum}) != header numVertices ({prim._uNumVertices})");
        }

        // Validate vertex data consistency
        if (prim.Vertices.Length != prim._uNumVertices)
            result.AddError($"Parsed vertex count ({prim.Vertices.Length}) != header numVertices ({prim._uNumVertices})");

        // Validate strip count
        int computedStrips = 0;
        for (int i = 0; i < prim.Vertices.Length; i++)
        {
            if (!prim.Vertices[i].Skip && (i == 0 || prim.Vertices[i - 1].Skip))
                computedStrips++;
        }
        if (computedStrips != prim._uNumStrips)
            result.AddError($"Computed strip count ({computedStrips}) != header numStrips ({prim._uNumStrips})");

        // Validate joint indices within JointMap bounds
        if (prim.JointMaps.Length > 0 && prim.JointMaps[0].Length > 0)
        {
            int jointMapSize = prim.JointMaps[0].Length;
            foreach (var v in prim.Vertices)
            {
                if (v.JointIndex1 >= jointMapSize)
                    result.AddError($"Vertex joint1={v.JointIndex1} >= jointMapSize={jointMapSize}");
                if (v.JointIndex2 >= jointMapSize)
                    result.AddError($"Vertex joint2={v.JointIndex2} >= jointMapSize={jointMapSize}");
            }
        }

        // Validate weight range
        foreach (var v in prim.Vertices)
        {
            if (v.Weight < -0.01f || v.Weight > 1.01f)
                result.AddError($"Vertex weight {v.Weight} outside [0,1] range");
        }

        // Check 3: SKIN flag consistency with JointMaps
        bool skinFlagSet = (prim._Flags & RenTriParm.FLAG_SKIN) != 0;
        if (prim.JointMaps.Length > 0)
        {
            int jointMapSize = prim.JointMaps[0].Length;
            if (skinFlagSet && jointMapSize <= 1)
                result.AddError($"SKIN flag (0x40) set but JointMap has {jointMapSize} entries (expected >1 for skinned mesh)");
            if (!skinFlagSet && jointMapSize > 1)
                result.AddWarning($"SKIN flag not set but JointMap has {jointMapSize} entries");
        }

        // Check 3: m_uID consistency with SKIN flag
        if (skinFlagSet && prim.m_uID != 0x0E)
            result.AddError($"SKIN flag set but m_uID=0x{prim.m_uID:X4} (expected 0x0E for dynamic/skinned)");

        return result;
    }

    /// Full round-trip validation: marshal → parse → compare.
    /// Validates that encoding is semantically correct.
    public static ValidationResult ValidateRoundTrip(RenTriParm originalPrim, DmaVifBuilder builder)
    {
        var result = new ValidationResult();

        // Build a fresh primitive from the parsed data
        var positions = originalPrim.Vertices.Select(v => v.Position).ToArray();
        var uvs = originalPrim.UVs.Length > 0 ? originalPrim.UVs[0] : Array.Empty<Vector2>();
        var colors = originalPrim.Colors.Length > 0 ? originalPrim.Colors[0] : null;
        bool hasNormals = originalPrim.Normals.Length > 0;

        DmaBuildResult buildResult;
        try
        {
            if (originalPrim.VertexSkinning != null && originalPrim.VertexSkinning.Length > 0)
            {
                buildResult = builder.BuildSkinned(
                    positions, originalPrim.Normals, uvs, originalPrim.Indices,
                    originalPrim.VertexSkinning, originalPrim._uNumChunkSets, colors, hasNormals);
            }
            else
            {
                StrowData? strow = null;
                if (originalPrim.StrowBlocks != null && originalPrim.StrowBlocks.Count > 0)
                {
                    var s = originalPrim.StrowBlocks[0];
                    strow = new StrowData
                    {
                        X = BitConverter.ToInt32(s, 0),
                        Y = BitConverter.ToInt32(s, 4),
                        Z = BitConverter.ToInt32(s, 8),
                        W = BitConverter.ToInt32(s, 12),
                    };
                }
                buildResult = builder.Build(
                    positions, originalPrim.Normals, uvs, originalPrim.Indices,
                    originalPrim._uNumChunkSets, colors, hasNormals, strow);
            }
        }
        catch (Exception ex)
        {
            result.AddError($"Build failed: {ex.Message}");
            return result;
        }

        // Validate the raw DMA data
        var dmaValidation = Validate(
            buildResult.DmaData, buildResult.NumDmaChunks,
            originalPrim._uNumInstances, originalPrim._uNumChunkSets,
            buildResult.NumTransforms, buildResult.NumStrips,
            buildResult.NumVertices, originalPrim.m_uID, originalPrim._Flags);

        result.Errors.AddRange(dmaValidation.Errors);
        result.Warnings.AddRange(dmaValidation.Warnings);
        result.ChunksValidated = dmaValidation.ChunksValidated;
        result.MetaBlocksValidated = dmaValidation.MetaBlocksValidated;

        // Parse back the DMA data
        var testPrim = new RenTriParm
        {
            m_uID = originalPrim.m_uID,
            _uNumDMAChunks = buildResult.NumDmaChunks,
            _uMaterialID = originalPrim._uMaterialID,
            _uNumTransforms = buildResult.NumTransforms,
            _uNumInstances = originalPrim._uNumInstances,
            _Flags = originalPrim._Flags,
            _FlagsMask = originalPrim._FlagsMask,
            _uNumChunkSets = originalPrim._uNumChunkSets,
            _uChunksPerVU1Buff = originalPrim._uChunksPerVU1Buff,
            _uNextFreeVuBufferId = (ushort)(buildResult.NumVuChunks % 3),
            _uNumStrips = buildResult.NumStrips,
            _uNumVertices = buildResult.NumVertices,
        };

        try
        {
            var parseBuf = new BufStack(buildResult.DmaData, "roundtrip");
            DmaVifParser.ParsePackets(parseBuf, testPrim);
        }
        catch (Exception ex)
        {
            result.AddError($"Parse-back failed: {ex.Message}");
            return result;
        }

        // Validate parsed-back primitive
        var primValidation = ValidatePrimitive(testPrim);
        result.Errors.AddRange(primValidation.Errors);
        result.Warnings.AddRange(primValidation.Warnings);

        // Compare original vs parsed-back
        int origTriCount = originalPrim.Indices.Length / 3;
        int newTriCount = testPrim.Indices.Length / 3;
        if (newTriCount < origTriCount)
            result.AddError($"Triangle count decreased: {origTriCount} → {newTriCount} (lost {origTriCount - newTriCount} triangles)");

        // Validate positions round-trip (within quantization tolerance)
        // Position quantization: 1/16 = 0.0625
        var origPositionSet = new HashSet<(int, int, int)>();
        foreach (var v in originalPrim.Vertices)
        {
            if (!v.Skip)
            {
                origPositionSet.Add((
                    (int)MathF.Round(v.Position.X * 16),
                    (int)MathF.Round(v.Position.Y * 16),
                    (int)MathF.Round(v.Position.Z * 16)));
            }
        }

        var newPositionSet = new HashSet<(int, int, int)>();
        foreach (var v in testPrim.Vertices)
        {
            if (!v.Skip)
            {
                newPositionSet.Add((
                    (int)MathF.Round(v.Position.X * 16),
                    (int)MathF.Round(v.Position.Y * 16),
                    (int)MathF.Round(v.Position.Z * 16)));
            }
        }

        int missingPositions = 0;
        foreach (var p in origPositionSet)
        {
            if (!newPositionSet.Contains(p))
                missingPositions++;
        }
        if (missingPositions > 0)
            result.AddWarning($"Position round-trip: {missingPositions}/{origPositionSet.Count} unique positions missing after re-encode");

        result.TotalVerticesFound = testPrim.Vertices.Length;
        result.TotalStripsFound = testPrim._uNumStrips;

        return result;
    }

    /// Detailed per-material comparison: triangle counts, vertex positions, UVs, normals, colors.
    public static List<string> ComparePerMaterialTriangles(Mesh original, Mesh gltfRt)
    {
        var diffs = new List<string>();
        if (original.Parts.Length != gltfRt.Parts.Length)
        {
            diffs.Add($"Part count: orig={original.Parts.Length} gltf={gltfRt.Parts.Length}");
            return diffs;
        }

        for (int p = 0; p < original.Parts.Length; p++)
        {
            var origPart = original.Parts[p];
            var gltfPart = gltfRt.Parts[p];
            if (origPart.Groups.Length != gltfPart.Groups.Length)
            {
                diffs.Add($"P[{p}] group count: orig={origPart.Groups.Length} gltf={gltfPart.Groups.Length}");
                continue;
            }

            for (int g = 0; g < origPart.Groups.Length; g++)
            {
                // Sum triangles per materialID
                var origTrisByMat = new Dictionary<ushort, int>();
                foreach (var prim in origPart.Groups[g].Primitives)
                {
                    if (!origTrisByMat.ContainsKey(prim._uMaterialID))
                        origTrisByMat[prim._uMaterialID] = 0;
                    origTrisByMat[prim._uMaterialID] += prim.Indices.Length / 3;
                }

                var gltfTrisByMat = new Dictionary<ushort, int>();
                foreach (var prim in gltfPart.Groups[g].Primitives)
                {
                    if (!gltfTrisByMat.ContainsKey(prim._uMaterialID))
                        gltfTrisByMat[prim._uMaterialID] = 0;
                    gltfTrisByMat[prim._uMaterialID] += prim.Indices.Length / 3;
                }

                var allMats = origTrisByMat.Keys.Union(gltfTrisByMat.Keys).OrderBy(m => m);
                foreach (var mat in allMats)
                {
                    int origTris = origTrisByMat.GetValueOrDefault(mat, 0);
                    int gltfTris = gltfTrisByMat.GetValueOrDefault(mat, 0);
                    if (origTris != gltfTris)
                        diffs.Add($"P[{p}]G[{g}] mat={mat}: orig={origTris} gltf={gltfTris} tris (delta={gltfTris - origTris})");
                }

                // Also report prim count per material
                foreach (var mat in allMats)
                {
                    int origPrimCount = origPart.Groups[g].Primitives.Count(p2 => p2._uMaterialID == mat);
                    int gltfPrimCount = gltfPart.Groups[g].Primitives.Count(p2 => p2._uMaterialID == mat);
                    if (origPrimCount != gltfPrimCount)
                        diffs.Add($"P[{p}]G[{g}] mat={mat}: orig={origPrimCount} gltf={gltfPrimCount} prims");
                }

                // Compare unique vertex positions per material (quantized to 1/16)
                foreach (var mat in allMats)
                {
                    var origPositions = new HashSet<(int, int, int)>();
                    var gltfPositions = new HashSet<(int, int, int)>();
                    foreach (var prim in origPart.Groups[g].Primitives.Where(p2 => p2._uMaterialID == mat))
                        foreach (var v in prim.Vertices.Where(v => !v.Skip))
                            origPositions.Add(((int)MathF.Round(v.Position.X * 16), (int)MathF.Round(v.Position.Y * 16), (int)MathF.Round(v.Position.Z * 16)));
                    foreach (var prim in gltfPart.Groups[g].Primitives.Where(p2 => p2._uMaterialID == mat))
                        foreach (var v in prim.Vertices.Where(v => !v.Skip))
                            gltfPositions.Add(((int)MathF.Round(v.Position.X * 16), (int)MathF.Round(v.Position.Y * 16), (int)MathF.Round(v.Position.Z * 16)));

                    int missingInGltf = origPositions.Count(p3 => !gltfPositions.Contains(p3));
                    int extraInGltf = gltfPositions.Count(p3 => !origPositions.Contains(p3));
                    if (missingInGltf > 0 || extraInGltf > 0)
                        diffs.Add($"P[{p}]G[{g}] mat={mat}: positions unique orig={origPositions.Count} gltf={gltfPositions.Count} missing={missingInGltf} extra={extraInGltf}");
                }

                // Check UV range differences per material
                foreach (var mat in allMats)
                {
                    float origUvMinU = float.MaxValue, origUvMaxU = float.MinValue;
                    float gltfUvMinU = float.MaxValue, gltfUvMaxU = float.MinValue;
                    foreach (var prim in origPart.Groups[g].Primitives.Where(p2 => p2._uMaterialID == mat))
                    {
                        if (prim.UVs.Length > 0)
                            foreach (var uv in prim.UVs[0])
                            { origUvMinU = MathF.Min(origUvMinU, uv.X); origUvMaxU = MathF.Max(origUvMaxU, uv.X); }
                    }
                    foreach (var prim in gltfPart.Groups[g].Primitives.Where(p2 => p2._uMaterialID == mat))
                    {
                        if (prim.UVs.Length > 0)
                            foreach (var uv in prim.UVs[0])
                            { gltfUvMinU = MathF.Min(gltfUvMinU, uv.X); gltfUvMaxU = MathF.Max(gltfUvMaxU, uv.X); }
                    }
                    if (origUvMinU < float.MaxValue && gltfUvMinU < float.MaxValue)
                    {
                        if (MathF.Abs(origUvMinU - gltfUvMinU) > 0.01f || MathF.Abs(origUvMaxU - gltfUvMaxU) > 0.01f)
                            diffs.Add($"P[{p}]G[{g}] mat={mat}: UV U range orig=[{origUvMinU:F3},{origUvMaxU:F3}] gltf=[{gltfUvMinU:F3},{gltfUvMaxU:F3}]");
                    }
                }

                // Check color presence/absence per material
                foreach (var mat in allMats)
                {
                    bool origHasCol = origPart.Groups[g].Primitives
                        .Where(p2 => p2._uMaterialID == mat)
                        .Any(p2 => p2.Colors.Length > 0 && p2.Colors[0].Length > 0);
                    bool gltfHasCol = gltfPart.Groups[g].Primitives
                        .Where(p2 => p2._uMaterialID == mat)
                        .Any(p2 => p2.Colors.Length > 0 && p2.Colors[0].Length > 0);
                    if (origHasCol != gltfHasCol)
                        diffs.Add($"P[{p}]G[{g}] mat={mat}: hasColors orig={origHasCol} gltf={gltfHasCol}");
                }

                // Per-material: check vertex skinning via weighted joint comparison.
                // Each position can have multiple vertex instances (UV seams, different strips).
                // Compare the set of weighted joints per position — only count mismatches for
                // joints that actually contribute to vertex position (weight > epsilon).
                foreach (var mat in allMats)
                {
                    var origSkinMap = new Dictionary<(int,int,int), List<(uint gj1, uint gj2, float w)>>();
                    var gltfSkinMap = new Dictionary<(int,int,int), List<(uint gj1, uint gj2, float w)>>();

                    foreach (var prim in origPart.Groups[g].Primitives.Where(p2 => p2._uMaterialID == mat))
                        foreach (var kvp in BuildVertexSkinMapAll(prim))
                        {
                            if (!origSkinMap.TryGetValue(kvp.Key, out var list))
                            {
                                list = new List<(uint gj1, uint gj2, float w)>();
                                origSkinMap[kvp.Key] = list;
                            }
                            list.AddRange(kvp.Value);
                        }
                    foreach (var prim in gltfPart.Groups[g].Primitives.Where(p2 => p2._uMaterialID == mat))
                        foreach (var kvp in BuildVertexSkinMapAll(prim))
                        {
                            if (!gltfSkinMap.TryGetValue(kvp.Key, out var list))
                            {
                                list = new List<(uint gj1, uint gj2, float w)>();
                                gltfSkinMap[kvp.Key] = list;
                            }
                            list.AddRange(kvp.Value);
                        }

                    int sharedCount = 0, jointMismatchCount = 0, weightMismatchCount = 0;
                    var sampleMismatches = new List<string>();
                    foreach (var kvp in origSkinMap)
                    {
                        if (!gltfSkinMap.TryGetValue(kvp.Key, out var gltfList)) continue;
                        sharedCount++;

                        // Check: for each original vertex with significant 2-joint blend (both weights > threshold),
                        // does at least one GLTF vertex at the same position have the same 2-joint pair?
                        const float SIGNIFICANT_WEIGHT = 0.01f;
                        bool hasJointMismatch = false;
                        foreach (var origEntry in kvp.Value)
                        {
                            float origW1 = origEntry.w;
                            float origW2 = 1.0f - origEntry.w;

                            // Skip single-joint vertices (one weight ~0) — these are trivially preserved
                            if (origW1 < SIGNIFICANT_WEIGHT || origW2 < SIGNIFICANT_WEIGHT)
                                continue;

                            // Two-joint vertex: both joints have significant weight
                            uint oa = Math.Min(origEntry.gj1, origEntry.gj2);
                            uint ob = Math.Max(origEntry.gj1, origEntry.gj2);

                            bool found = false;
                            foreach (var gltfEntry in gltfList)
                            {
                                uint ga = Math.Min(gltfEntry.gj1, gltfEntry.gj2);
                                uint gb = Math.Max(gltfEntry.gj1, gltfEntry.gj2);
                                if (oa == ga && ob == gb)
                                {
                                    found = true;
                                    // Check weight similarity
                                    float origNorm = oa == origEntry.gj1 ? origEntry.w : 1.0f - origEntry.w;
                                    float gltfNorm = ga == gltfEntry.gj1 ? gltfEntry.w : 1.0f - gltfEntry.w;
                                    if (MathF.Abs(origNorm - gltfNorm) > 0.05f)
                                        weightMismatchCount++;
                                    break;
                                }
                            }

                            if (!found)
                            {
                                hasJointMismatch = true;
                                if (sampleMismatches.Count < 3)
                                {
                                    var gltfPairsStr = string.Join(",", gltfList.Select(e =>
                                    {
                                        uint a = Math.Min(e.gj1, e.gj2), b = Math.Max(e.gj1, e.gj2);
                                        return $"({a},{b} w={e.w:F3})";
                                    }).Distinct());
                                    sampleMismatches.Add($"pos=({kvp.Key.Item1},{kvp.Key.Item2},{kvp.Key.Item3}) orig=({oa},{ob} w={origEntry.w:F3}) gltf=[{gltfPairsStr}]");
                                }
                            }
                        }
                        if (hasJointMismatch)
                            jointMismatchCount++;
                    }
                    if (jointMismatchCount > 0)
                        diffs.Add($"P[{p}]G[{g}] mat={mat}: JOINT MISMATCH {jointMismatchCount}/{sharedCount} shared positions have different bones. Samples: {string.Join("; ", sampleMismatches)}");
                    if (weightMismatchCount > 0)
                        diffs.Add($"P[{p}]G[{g}] mat={mat}: WEIGHT MISMATCH {weightMismatchCount}/{sharedCount} shared positions have different blend weights (>0.05 delta)");
                }
            }
        }

        return diffs;
    }

    /// Build a map of quantized position → (globalJoint1, globalJoint2, weight) for skinning comparison.
    private static Dictionary<(int,int,int), List<(uint gj1, uint gj2, float w)>> BuildVertexSkinMapAll(RenTriParm prim)
    {
        var map = new Dictionary<(int,int,int), List<(uint gj1, uint gj2, float w)>>();
        var jointMap = prim.JointMaps.Length > 0 ? prim.JointMaps[0] : null;

        foreach (var v in prim.Vertices)
        {
            if (v.Skip) continue;
            var posKey = ((int)MathF.Round(v.Position.X * 16),
                          (int)MathF.Round(v.Position.Y * 16),
                          (int)MathF.Round(v.Position.Z * 16));

            uint gj1 = v.JointIndex1;
            uint gj2 = v.JointIndex2;
            if (jointMap != null)
            {
                if (v.JointIndex1 < jointMap.Length) gj1 = jointMap[v.JointIndex1];
                if (v.JointIndex2 < jointMap.Length) gj2 = jointMap[v.JointIndex2];
            }
            if (!map.TryGetValue(posKey, out var list))
            {
                list = new List<(uint gj1, uint gj2, float w)>();
                map[posKey] = list;
            }
            list.Add((gj1, gj2, v.Weight));
        }
        return map;
    }

    /// Deep per-prim comparison between original and GLTF-RT meshes.
    /// Compares header fields, metadata blocks, GIF tags, vertex data, etc.
    public static List<string> CompareMeshes(Mesh original, Mesh gltfRt)
    {
        var diffs = new List<string>();

        if (original.Parts.Length != gltfRt.Parts.Length)
        {
            diffs.Add($"Part count: orig={original.Parts.Length} gltf={gltfRt.Parts.Length}");
            return diffs;
        }

        for (int p = 0; p < original.Parts.Length; p++)
        {
            var origPart = original.Parts[p];
            var gltfPart = gltfRt.Parts[p];

            if (origPart.Groups.Length != gltfPart.Groups.Length)
            {
                diffs.Add($"P[{p}] group count: orig={origPart.Groups.Length} gltf={gltfPart.Groups.Length}");
                continue;
            }

            for (int g = 0; g < origPart.Groups.Length; g++)
            {
                var origGroup = origPart.Groups[g];
                var gltfGroup = gltfPart.Groups[g];

                if (origGroup.Primitives.Length != gltfGroup.Primitives.Length)
                {
                    diffs.Add($"P[{p}]G[{g}] prim count: orig={origGroup.Primitives.Length} gltf={gltfGroup.Primitives.Length}");
                    continue;
                }

                for (int i = 0; i < origGroup.Primitives.Length; i++)
                {
                    string loc = $"P[{p}]G[{g}]Prim[{i}]";
                    ComparePrimitives(origGroup.Primitives[i], gltfGroup.Primitives[i], loc, diffs);
                }
            }
        }

        return diffs;
    }

    private static void ComparePrimitives(RenTriParm orig, RenTriParm gltf, string loc, List<string> diffs)
    {
        // Header fields
        if (orig.m_uID != gltf.m_uID)
            diffs.Add($"{loc}: m_uID: orig=0x{orig.m_uID:X4} gltf=0x{gltf.m_uID:X4}");
        if (orig._uMaterialID != gltf._uMaterialID)
            diffs.Add($"{loc}: materialID: orig={orig._uMaterialID} gltf={gltf._uMaterialID}");
        if (orig._Flags != gltf._Flags)
            diffs.Add($"{loc}: _Flags: orig=0x{orig._Flags:X8} gltf=0x{gltf._Flags:X8}");
        if (orig._FlagsMask != gltf._FlagsMask)
            diffs.Add($"{loc}: _FlagsMask: orig=0x{orig._FlagsMask:X8} gltf=0x{gltf._FlagsMask:X8}");
        if (orig._uNumInstances != gltf._uNumInstances)
            diffs.Add($"{loc}: numInstances: orig={orig._uNumInstances} gltf={gltf._uNumInstances}");
        if (orig._uNumChunkSets != gltf._uNumChunkSets)
            diffs.Add($"{loc}: numChunkSets: orig={orig._uNumChunkSets} gltf={gltf._uNumChunkSets}");

        // Triangle count (critical for rendering correctness)
        int origTris = orig.Indices.Length / 3;
        int gltfTris = gltf.Indices.Length / 3;
        if (origTris != gltfTris)
            diffs.Add($"{loc}: triangles: orig={origTris} gltf={gltfTris} (delta={gltfTris - origTris})");

        // Vertex and strip counts
        if (orig._uNumVertices != gltf._uNumVertices)
            diffs.Add($"{loc}: numVertices: orig={orig._uNumVertices} gltf={gltf._uNumVertices}");
        if (orig._uNumStrips != gltf._uNumStrips)
            diffs.Add($"{loc}: numStrips: orig={orig._uNumStrips} gltf={gltf._uNumStrips}");
        if (orig._uNumDMAChunks != gltf._uNumDMAChunks)
            diffs.Add($"{loc}: numDmaChunks: orig={orig._uNumDMAChunks} gltf={gltf._uNumDMAChunks}");
        if (orig._uNumTransforms != gltf._uNumTransforms)
            diffs.Add($"{loc}: numTransforms: orig={orig._uNumTransforms} gltf={gltf._uNumTransforms}");

        // GIF tag consistency: compare first metadata block's GIF fields
        if (orig.VifMetadataBlocks != null && gltf.VifMetadataBlocks != null &&
            orig.VifMetadataBlocks.Count > 0 && gltf.VifMetadataBlocks.Count > 0)
        {
            byte origGifNreg = (byte)(orig.VifMetadataBlocks[0][4] & 0x0F);
            byte gltfGifNreg = (byte)(gltf.VifMetadataBlocks[0][4] & 0x0F);
            byte origGifPrim = orig.VifMetadataBlocks[0][6];
            byte gltfGifPrim = gltf.VifMetadataBlocks[0][6];
            uint origRegs = BitConverter.ToUInt32(orig.VifMetadataBlocks[0], 8);
            uint gltfRegs = BitConverter.ToUInt32(gltf.VifMetadataBlocks[0], 8);

            if (origGifNreg != gltfGifNreg)
                diffs.Add($"{loc}: gifNreg: orig={origGifNreg} gltf={gltfGifNreg}");
            if (origGifPrim != gltfGifPrim)
                diffs.Add($"{loc}: gifPrim: orig=0x{origGifPrim:X2} gltf=0x{gltfGifPrim:X2}");
            if (origRegs != gltfRegs)
                diffs.Add($"{loc}: gifREGS: orig=0x{origRegs:X8} gltf=0x{gltfRegs:X8}");

            // Compare metadata block count
            if (orig.VifMetadataBlocks.Count != gltf.VifMetadataBlocks.Count)
                diffs.Add($"{loc}: metaBlocks: orig={orig.VifMetadataBlocks.Count} gltf={gltf.VifMetadataBlocks.Count}");
        }
        else if ((orig.VifMetadataBlocks?.Count ?? 0) != (gltf.VifMetadataBlocks?.Count ?? 0))
        {
            diffs.Add($"{loc}: metaBlocks: orig={orig.VifMetadataBlocks?.Count ?? 0} gltf={gltf.VifMetadataBlocks?.Count ?? 0}");
        }

        // STROW comparison (static meshes)
        int origStrowCount = orig.StrowBlocks?.Count ?? 0;
        int gltfStrowCount = gltf.StrowBlocks?.Count ?? 0;
        if (origStrowCount != gltfStrowCount)
            diffs.Add($"{loc}: strowBlocks: orig={origStrowCount} gltf={gltfStrowCount}");
        else if (origStrowCount > 0)
        {
            for (int s = 0; s < origStrowCount; s++)
            {
                if (!orig.StrowBlocks![s].SequenceEqual(gltf.StrowBlocks![s]))
                {
                    var os = orig.StrowBlocks[s];
                    var gs = gltf.StrowBlocks[s];
                    diffs.Add($"{loc}: strow[{s}]: orig=({BitConverter.ToInt32(os,0)},{BitConverter.ToInt32(os,4)},{BitConverter.ToInt32(os,8)},{BitConverter.ToInt32(os,12)}) gltf=({BitConverter.ToInt32(gs,0)},{BitConverter.ToInt32(gs,4)},{BitConverter.ToInt32(gs,8)},{BitConverter.ToInt32(gs,12)})");
                }
            }
        }

        // JointMap comparison
        if (orig.JointMaps.Length > 0 && gltf.JointMaps.Length > 0)
        {
            if (orig.JointMaps[0].Length != gltf.JointMaps[0].Length)
                diffs.Add($"{loc}: jointMap size: orig={orig.JointMaps[0].Length} gltf={gltf.JointMaps[0].Length}");
            else
            {
                for (int j = 0; j < orig.JointMaps[0].Length; j++)
                {
                    if (orig.JointMaps[0][j] != gltf.JointMaps[0][j])
                    {
                        diffs.Add($"{loc}: jointMap[{j}]: orig={orig.JointMaps[0][j]} gltf={gltf.JointMaps[0][j]}");
                        break;
                    }
                }
            }
        }

        // UV presence/absence
        bool origHasUV = orig.UVs.Length > 0 && orig.UVs[0].Length > 0;
        bool gltfHasUV = gltf.UVs.Length > 0 && gltf.UVs[0].Length > 0;
        if (origHasUV != gltfHasUV)
            diffs.Add($"{loc}: hasUV: orig={origHasUV} gltf={gltfHasUV}");

        // Normal presence/absence
        bool origHasNorm = orig.Normals.Length > 0;
        bool gltfHasNorm = gltf.Normals.Length > 0;
        if (origHasNorm != gltfHasNorm)
            diffs.Add($"{loc}: hasNormals: orig={origHasNorm} gltf={gltfHasNorm}");

        // Color presence/absence
        bool origHasCol = orig.Colors.Length > 0 && orig.Colors[0].Length > 0;
        bool gltfHasCol = gltf.Colors.Length > 0 && gltf.Colors[0].Length > 0;
        if (origHasCol != gltfHasCol)
            diffs.Add($"{loc}: hasColors: orig={origHasCol} gltf={gltfHasCol}");

        // DMA data size comparison
        if (orig.OriginalDmaSize > 0 && gltf.OriginalDmaSize > 0)
        {
            int sizeDelta = gltf.OriginalDmaSize - orig.OriginalDmaSize;
            if (Math.Abs(sizeDelta) > 0)
                diffs.Add($"{loc}: dmaSize: orig={orig.OriginalDmaSize} gltf={gltf.OriginalDmaSize} (delta={sizeDelta:+#;-#;0})");
        }

        // _uChunksPerVU1Buff
        if (orig._uChunksPerVU1Buff != gltf._uChunksPerVU1Buff)
            diffs.Add($"{loc}: chunksPerVu1Buf: orig={orig._uChunksPerVU1Buff} gltf={gltf._uChunksPerVU1Buff}");

        // _uNextFreeVuBufferId
        if (orig._uNextFreeVuBufferId != gltf._uNextFreeVuBufferId)
            diffs.Add($"{loc}: nextFreeVuBuf: orig={orig._uNextFreeVuBufferId} gltf={gltf._uNextFreeVuBufferId}");
    }
}
