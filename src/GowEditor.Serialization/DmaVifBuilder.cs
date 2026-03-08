using System.Numerics;

namespace GowEditor.Serialization;

public struct DmaBuildResult
{
    public byte[] DmaData;
    public uint NumDmaChunks;
    public ushort NumStrips;
    public ushort NumVertices;
    public uint[] JointMap;
    public ushort NumTransforms;
    public int NumVuChunks;
    public int UV32ChunkCount;
    public int Position32ChunkCount;
}

public struct StrowData
{
    public int X, Y, Z, W;
}

/// Computes VU1 triple-buffer slot capacity limits for chunk sizing.
/// Each slot is 0x155 (341) QWs. Input data layout: M metadata QWs + CL*N vertex QWs.
/// Original game data shows M + CL*N ≤ 0xF4 (244) for ALL chunks regardless of
/// boundary presence or meta block count — 0xF4 is a hard VU1 microcode limit.
/// We apply a -4 safety margin: M + CL*N ≤ 0xF0 (240).
public static class Vu1ChunkLimits
{
    public const int VU1_SLOT_SIZE = 0x155; // 341 QWs per triple-buffer slot
    public const int VU1_BOUNDARY_OFFSET = 0xF4; // 244 QWs — hard limit from game data
    public const int VU1_INPUT_LIMIT = 0xE0; // 224 QWs — reduced from 0xF0 to debug teleporting

    /// Maximum vertices that fit in one VU1 chunk given metadata block count and CL.
    /// Game data: M + CL*N ≤ 0xF4 universally. We use 0xF0 for safety.
    public static int MaxVertsForChunk(int metaBlockCount, int cl)
    {
        int available = VU1_INPUT_LIMIT - metaBlockCount;
        if (available < 0) available = 0;
        return available / cl;
    }

    /// Maximum metadata blocks for a given vertex count and CL.
    /// Derived from: M + CL*N ≤ VU1_INPUT_LIMIT.
    public static int MaxMetaBlocksForChunk(int vertexCount, int cl)
    {
        return VU1_INPUT_LIMIT - cl * vertexCount;
    }

    /// Minimum vertices per VU1 chunk. Triangle strip needs ≥3 vertices to form
    /// at least one triangle. Chunks with fewer vertices cause VU1 clip subdivision
    /// to hang because the clipping linked-list traversal operates on degenerate data.
    public const int MIN_VERTS_PER_CHUNK = 4;
}

/// Builds binary DMA/VIF data from vertex arrays (inverse of DmaVifParser.ParsePackets).
/// Orchestrates stripification, chunk layout, and VIF payload assembly.
public class DmaVifBuilder
{
    public static readonly DmaVifBuilder Default = new();
    // VU1 triple-buffer: metadata base addresses and MSCAL entry points per slot
    private static readonly uint[] CHUNK_META_BASE = { 0x000, 0x155, 0x2ab };
    private static readonly uint[] CHUNK_MSCAL_IMM = { 0, 3, 6 };

    // Metadata block within a VU1 chunk — tracks vertex range and joint assignment
    public struct ChunkBlock
    {
        public int StartVertex;
        public int VertexCount;
        public int LocalJoint1;
        public int LocalJoint2;
        public bool IsLast;
        public byte StitchFlags; // 0x00=none, 0x30=PUSH, 0x20=POP
    }

    // --- Public Build Entry Points ---

    public DmaBuildResult Build(Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices,
        int numChunkSets = 1, Vector4[]? colors = null, bool hasNormals = true, StrowData? strow = null,
        int[]? jointMap = null, bool allowExtendedPrecision = false,
        int instanceCount = 1, uint[][]? perInstanceJointMaps = null)
    {
        var allTriIndices = new List<int>();
        for (int i = 0; i < indices.Length / 3; i++) allTriIndices.Add(i);

        var strips = StripifyTriangles(positions, normals, uvs, indices, allTriIndices, null);

        int cl = ComputeCL(uvs.Length > 0, hasNormals);
        var (stripData, chunkSizes) = StripifyAndEmit(positions, normals, uvs, colors, null, strips, cl);

        var allChunkData = BuildStaticChunkData(chunkSizes, localJoint1: 0, localJoint2: 0);

        var effectiveJointMap = jointMap ?? new int[] { 0 };
        return BuildDmaChain(stripData, allChunkData, numChunkSets, jointMap: effectiveJointMap,
            hasUV: uvs.Length > 0, hasNormals: hasNormals, strow: strow, isSkinned: false,
            allowExtendedPrecision: allowExtendedPrecision,
            instanceCount: instanceCount, perInstanceJointMaps: perInstanceJointMaps);
    }

    public DmaBuildResult BuildSkinned(
        Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices,
        SkinningReducer.VertexSkinning[] skinning,
        int numChunkSets = 1, Vector4[]? colors = null, bool hasNormals = true,
        bool useInverseBindMatrices = true, bool allowExtendedPrecision = false,
        int instanceCount = 1, uint[][]? perInstanceJointMaps = null)
    {
        var allTriIndices = new List<int>();
        for (int i = 0; i < indices.Length / 3; i++) allTriIndices.Add(i);

        var strips = StripifyTriangles(positions, normals, uvs, indices, allTriIndices, skinning);

        // Sort strips by dominant joint pair to minimize metadata block transitions within chunks
        SortStrips(strips, skinning);

        int cl = ComputeCL(uvs.Length > 0, hasNormals);
        var stripData = new StripData();
        var chunkSizes = new List<int>();
        EmitStrips(strips, positions, normals, uvs, colors, skinning, stripData, chunkSizes, cl);

        PostProcessStripData(stripData);

        // Build JointMap from all vertices' skinning data
        var jointSet = new SortedSet<int>();
        foreach (var vs in stripData.VertexSkinning)
        {
            var pair = GetNormalizedPair(vs);
            jointSet.Add(pair.Joint1);
            jointSet.Add(pair.Joint2);
        }
        var jointMap = jointSet.ToArray();
        if (jointMap.Length > SkinningReducer.MAX_JOINT_MAP_SIZE)
            throw new InvalidDataException(
                $"JointMap size {jointMap.Length} exceeds game VU1 limit of {SkinningReducer.MAX_JOINT_MAP_SIZE}. " +
                $"Use SkinningReducer.SplitIndicesByJointLimit() to partition the mesh before building.");
        var jointToLocal = new Dictionary<int, int>();
        for (int i = 0; i < jointMap.Length; i++)
            jointToLocal[jointMap[i]] = i;

        // Build per-vertex metadata blocks, splitting chunks that exceed the block limit
        var allChunkData = BuildPerVertexChunkBlocks(stripData, jointToLocal, chunkSizes, cl);

        return BuildDmaChain(stripData, allChunkData, numChunkSets, jointMap,
            hasUV: uvs.Length > 0, hasNormals: hasNormals, isSkinned: useInverseBindMatrices,
            allowExtendedPrecision: allowExtendedPrecision,
            instanceCount: instanceCount, perInstanceJointMaps: perInstanceJointMaps);
    }

    // --- Strip Data Post-Processing ---

    protected virtual void PostProcessStripData(StripData data)
    {
        RelaxSingleJointVertices(data);
        RelaxSingleJointVerticesBackward(data);
    }

    // --- Strip Data Container ---

    protected internal class StripData
    {
        public List<Vector3> Positions = new();
        public List<Vector3> Normals = new();
        public List<Vector2> UVs = new();
        public List<Vector4> Colors = new();
        public List<bool> SkipFlags = new();
        public List<float> Weights = new();
        public List<SkinningReducer.VertexSkinning?> VertexSkinning = new();
    }

    // --- Common Pipeline ---

    internal static int ComputeCL(bool hasUV, bool hasNormals)
    {
        if (hasUV && hasNormals) return 4;
        if (hasUV || hasNormals) return 3;
        return 2;
    }

    private (StripData data, List<int> chunkSizes) StripifyAndEmit(
        Vector3[] positions, Vector3[] normals, Vector2[] uvs,
        Vector4[]? colors, SkinningReducer.VertexSkinning[]? skinning,
        List<List<int>> strips, int cl)
    {
        var data = new StripData();
        var chunkSizes = new List<int>();
        EmitStrips(strips, positions, normals, uvs, colors, skinning, data, chunkSizes, cl);
        TrimTrailingSkipVertices(data, chunkSizes);
        return (data, chunkSizes);
    }

    // Each VIF chunk is an independent GIF packet (EOP=1). The VU1 strip processor
    // expects the last vertex in each chunk to be non-skip. Trailing skip vertices
    // at chunk boundaries are moved to the next chunk to satisfy this invariant.
    private static void TrimTrailingSkipVertices(StripData data, List<int> chunkSizes)
    {
        int offset = 0;
        for (int ci = 0; ci < chunkSizes.Count; ci++)
        {
            int chunkEnd = offset + chunkSizes[ci];

            // Count trailing skip vertices in this chunk
            int trailingSkips = 0;
            for (int i = chunkEnd - 1; i >= offset && data.SkipFlags[i]; i--)
                trailingSkips++;

            if (trailingSkips > 0 && trailingSkips < chunkSizes[ci])
            {
                // Shrink this chunk
                chunkSizes[ci] -= trailingSkips;

                if (ci + 1 < chunkSizes.Count)
                {
                    // Grow next chunk to absorb the trailing skip vertices
                    chunkSizes[ci + 1] += trailingSkips;
                }
                else
                {
                    // Last chunk: remove trailing skip vertices entirely
                    int removeStart = chunkEnd - trailingSkips;
                    data.Positions.RemoveRange(removeStart, trailingSkips);
                    data.Normals.RemoveRange(removeStart, trailingSkips);
                    data.UVs.RemoveRange(removeStart, trailingSkips);
                    data.Colors.RemoveRange(removeStart, trailingSkips);
                    data.SkipFlags.RemoveRange(removeStart, trailingSkips);
                    data.Weights.RemoveRange(removeStart, trailingSkips);
                    data.VertexSkinning.RemoveRange(removeStart, trailingSkips);
                }
            }

            offset += chunkSizes[ci];
        }

        // Remove empty chunks
        chunkSizes.RemoveAll(s => s == 0);
    }

    protected virtual List<List<int>> StripifyTriangles(
        Vector3[] positions, Vector3[] normals, Vector2[] uvs, int[] indices,
        List<int> triangleIndices, SkinningReducer.VertexSkinning[]? skinning)
    {
        return TriangleStripifier.StripifyTopology(
            positions, normals, uvs, indices, triangleIndices, skinning);
    }

    protected virtual bool UseStitching => true;

    protected virtual void SortStrips(List<List<int>> strips, SkinningReducer.VertexSkinning[] skinning)
    {
        SortStripsByJointPair(strips, skinning);
    }

    protected void SortStripsByJointPair(List<List<int>> strips, SkinningReducer.VertexSkinning[] skinning)
    {
        strips.Sort((a, b) =>
        {
            var pairA = GetStripDominantPair(a, skinning);
            var pairB = GetStripDominantPair(b, skinning);
            int cmp = pairA.Joint1.CompareTo(pairB.Joint1);
            if (cmp != 0) return cmp;
            return pairA.Joint2.CompareTo(pairB.Joint2);
        });
    }

    private SkinningReducer.JointPair GetStripDominantPair(List<int> strip, SkinningReducer.VertexSkinning[] skinning)
    {
        var counts = new Dictionary<SkinningReducer.JointPair, int>();
        foreach (int idx in strip)
        {
            if (idx >= skinning.Length) continue;
            var pair = new SkinningReducer.JointPair(skinning[idx].SkeletonJoint1, skinning[idx].SkeletonJoint2);
            counts.TryGetValue(pair, out int c);
            counts[pair] = c + 1;
        }

        var best = new SkinningReducer.JointPair(0, 0);
        int bestCount = 0;
        foreach (var (pair, count) in counts)
        {
            if (count > bestCount)
            {
                bestCount = count;
                best = pair;
            }
        }
        return best;
    }

    // --- Emit strip vertices ---

    // Emit strips into flat vertex arrays, splitting strips that would cross chunk boundaries.
    // Each VU1 chunk processes vertices independently, so strips must not span chunks.
    // chunkSizes records actual vertex count per chunk.
    // Uses conservative limit assuming 1 meta block (boundary present = most restrictive).
    private void EmitStrips(List<List<int>> strips,
        Vector3[] positions, Vector3[] normals, Vector2[] uvs, Vector4[]? colors,
        SkinningReducer.VertexSkinning[]? skinning, StripData data, List<int> chunkSizes, int cl)
    {
        // Conservative limit: assume 1 metadata block (boundary at 0xF4).
        // BuildPerVertexChunkBlocks may split further if too many meta blocks.
        int maxVertsPerChunk = Vu1ChunkLimits.MaxVertsForChunk(1, cl);
        int posInChunk = 0;

        foreach (var strip in strips)
        {
            int stripOffset = 0;

            while (stripOffset < strip.Count)
            {
                int remaining = strip.Count - stripOffset;
                int chunkSpace = maxVertsPerChunk - posInChunk;

                int overheadVerts = (stripOffset > 0) ? 2 : 0;
                int minNeeded = overheadVerts + 3;

                // When the strip will be split (remaining > chunkSpace), we need enough
                // space for an even number of real vertices to maintain correct winding
                // parity in the continuation chunk. Minimum: 2 skip + 2 real = 4 for
                // first batch, overhead + 2 skip + 2 real = 6 for continuation.
                int minForSplit = overheadVerts + 4;
                bool willSplit = remaining > chunkSpace;
                if (willSplit && chunkSpace < minForSplit && posInChunk > 0)
                {
                    chunkSizes.Add(posInChunk);
                    posInChunk = 0;
                    continue;
                }

                if (chunkSpace < minNeeded && remaining > chunkSpace)
                {
                    if (posInChunk > 0)
                    {
                        chunkSizes.Add(posInChunk);
                        posInChunk = 0;
                    }
                    continue;
                }

                if (stripOffset > 0)
                {
                    EmitSingleVertex(strip[stripOffset], true, positions, normals, uvs, colors, skinning, data);
                    EmitSingleVertex(strip[stripOffset + 1], true, positions, normals, uvs, colors, skinning, data);
                    posInChunk += 2;
                    chunkSpace -= 2;
                    stripOffset += 2;
                    remaining -= 2;
                }

                int emitCount;
                if (remaining <= chunkSpace)
                {
                    emitCount = remaining;
                }
                else
                {
                    emitCount = chunkSpace;
                    int skipInBatch = (stripOffset < 2) ? (2 - stripOffset) : 0;
                    int realInBatch = emitCount - skipInBatch;
                    if (realInBatch % 2 != 0 && emitCount > minNeeded - overheadVerts)
                    {
                        emitCount--;
                    }
                }

                for (int i = 0; i < emitCount; i++)
                {
                    int origIdx = stripOffset + i;
                    int vertexIdx = strip[origIdx];
                    bool isSkip = origIdx < 2;
                    EmitSingleVertex(vertexIdx, isSkip, positions, normals, uvs, colors, skinning, data);
                }

                posInChunk += emitCount;

                if (emitCount < remaining)
                {
                    stripOffset += emitCount - 2;
                    chunkSizes.Add(posInChunk);
                    posInChunk = 0;
                }
                else
                {
                    stripOffset += emitCount;
                }

                if (posInChunk >= maxVertsPerChunk)
                {
                    chunkSizes.Add(posInChunk);
                    posInChunk = 0;
                }
            }
        }

        if (posInChunk > 0)
        {
            chunkSizes.Add(posInChunk);
        }
    }

    private void EmitSingleVertex(int idx, bool isSkip,
        Vector3[] positions, Vector3[] normals, Vector2[] uvs, Vector4[]? colors,
        SkinningReducer.VertexSkinning[]? skinning, StripData data)
    {
        data.Positions.Add(positions[idx]);
        data.Normals.Add(idx < normals.Length ? normals[idx] : Vector3.UnitY);
        data.UVs.Add(idx < uvs.Length ? uvs[idx] : Vector2.Zero);
        data.Colors.Add(colors != null && idx < colors.Length ? colors[idx] : new Vector4(1, 1, 1, 1));
        data.SkipFlags.Add(isSkip);
        float w = skinning != null && idx < skinning.Length ? skinning[idx].Weight : 0;
        data.Weights.Add(w);
        data.VertexSkinning.Add(skinning != null && idx < skinning.Length ? skinning[idx] : null);
    }

    // --- Chunk block construction ---

    private List<(int start, int count, List<ChunkBlock> blocks)> BuildStaticChunkData(
        List<int> chunkSizes, int localJoint1, int localJoint2)
    {
        var allChunkData = new List<(int start, int count, List<ChunkBlock> blocks)>();
        int offset = 0;
        foreach (int chunkSize in chunkSizes)
        {
            var metaBlocks = new List<ChunkBlock>
            {
                new ChunkBlock
                {
                    StartVertex = offset,
                    VertexCount = chunkSize,
                    LocalJoint1 = localJoint1,
                    LocalJoint2 = localJoint2,
                    IsLast = true,
                }
            };
            allChunkData.Add((offset, chunkSize, metaBlocks));
            offset += chunkSize;
        }
        return allChunkData;
    }

    private SkinningReducer.JointPair GetNormalizedPair(SkinningReducer.VertexSkinning? vs)
    {
        if (vs == null)
            return new SkinningReducer.JointPair(0, 0);
        return new SkinningReducer.JointPair(vs.Value.SkeletonJoint1, vs.Value.SkeletonJoint2);
    }


    private List<(int start, int count, List<ChunkBlock> blocks)> BuildPerVertexChunkBlocks(
        StripData stripData, Dictionary<int, int> jointToLocal, List<int> chunkSizes, int cl)
    {
        var result = new List<(int start, int count, List<ChunkBlock> blocks)>();

        int pos = 0;
        int chunkIdx = 0;
        while (chunkIdx < chunkSizes.Count)
        {
            int chunkSize = chunkSizes[chunkIdx];
            int chunkEnd = pos + chunkSize;

            var blocks = new List<ChunkBlock>();
            int blockStart = pos;
            var currentPair = GetNormalizedPair(stripData.VertexSkinning[pos]);

            // Dynamic meta block limit: M + CL*N <= slotSize
            int maxMetaBlocks = Vu1ChunkLimits.MaxMetaBlocksForChunk(chunkSize, cl);
            if (maxMetaBlocks < 1) maxMetaBlocks = 1;

            int i = pos + 1;
            while (i < chunkEnd)
            {
                var vertexPair = GetNormalizedPair(stripData.VertexSkinning[i]);
                // A single-joint vertex (weight=1.0 or 0.0) only needs its active joint
                // present in the metadata block. It can stay in the current block if its
                // active joint matches either of the block's joints.
                if (!vertexPair.Equals(currentPair) &&
                    !IsVertexCompatibleWithBlock(stripData.VertexSkinning[i], currentPair))
                {
                    // Would create a new block — check limit
                    if (blocks.Count + 1 >= maxMetaBlocks)
                    {
                        int thisChunkSize = i - pos;
                        int remainingSize = chunkEnd - i;

                        // Don't split if either resulting chunk would be too small.
                        // Tiny chunks (< 4 verts) cause VU1 clip subdivision to hang
                        // when the camera is close. Instead, allow exceeding the soft
                        // metadata block limit — the hard VU1 limit is 0xF4 (244 QWs)
                        // and our soft limit is 0xE0 (224), so there's headroom.
                        bool splitViable = thisChunkSize >= Vu1ChunkLimits.MIN_VERTS_PER_CHUNK
                            && remainingSize >= Vu1ChunkLimits.MIN_VERTS_PER_CHUNK;

                        // Also verify the current chunk wouldn't exceed the hard VU1 limit
                        int hardMaxMeta = Vu1ChunkLimits.VU1_BOUNDARY_OFFSET - cl * thisChunkSize;
                        bool fitsHardLimit = blocks.Count + 1 <= hardMaxMeta;

                        if (splitViable && fitsHardLimit)
                        {
                            // Find nearest strip boundary (2 consecutive skip vertices)
                            // at or before i so the new chunk starts with skip vertices.
                            // Search backward from i, ensuring both halves are large enough.
                            int splitAt = -1;
                            for (int s = i; s >= pos + Vu1ChunkLimits.MIN_VERTS_PER_CHUNK; s--)
                            {
                                if (stripData.SkipFlags[s] && s + 1 < chunkEnd && stripData.SkipFlags[s + 1]
                                    && (chunkEnd - s) >= Vu1ChunkLimits.MIN_VERTS_PER_CHUNK)
                                {
                                    splitAt = s;
                                    break;
                                }
                            }

                            if (splitAt >= 0)
                            {
                                int actualThisSize = splitAt - pos;
                                int actualRemaining = chunkEnd - splitAt;

                                // Rebuild blocks for this chunk up to splitAt
                                blocks.Clear();
                                int rebuildStart = pos;
                                var rebuildPair = GetNormalizedPair(stripData.VertexSkinning[pos]);
                                for (int r = pos + 1; r < splitAt; r++)
                                {
                                    var rPair = GetNormalizedPair(stripData.VertexSkinning[r]);
                                    if (!rPair.Equals(rebuildPair) &&
                                        !IsVertexCompatibleWithBlock(stripData.VertexSkinning[r], rebuildPair))
                                    {
                                        blocks.Add(new ChunkBlock
                                        {
                                            StartVertex = rebuildStart,
                                            VertexCount = r - rebuildStart,
                                            LocalJoint1 = jointToLocal[rebuildPair.Joint1],
                                            LocalJoint2 = jointToLocal[rebuildPair.Joint2],
                                        });
                                        rebuildStart = r;
                                        rebuildPair = rPair;
                                    }
                                }
                                blocks.Add(new ChunkBlock
                                {
                                    StartVertex = rebuildStart,
                                    VertexCount = splitAt - rebuildStart,
                                    LocalJoint1 = jointToLocal[rebuildPair.Joint1],
                                    LocalJoint2 = jointToLocal[rebuildPair.Joint2],
                                    IsLast = true,
                                });

                                chunkSizes[chunkIdx] = actualThisSize;
                                chunkSizes.Insert(chunkIdx + 1, actualRemaining);

                                result.Add((pos, actualThisSize, blocks));
                                pos = splitAt;
                                chunkIdx++;
                                goto nextChunk;
                            }
                            // No strip boundary found — don't split, allow exceeding soft limit
                        }
                        // else: skip the split, allow exceeding soft metadata block limit
                    }

                    // Try stitching: find the best alternation window
                    if (UseStitching)
                    {
                        var (bestN, bestStart, bestNewPair, bestOldPair) =
                            FindBestStitch(stripData, i, chunkEnd, vertexPair, currentPair);

                        if (bestN >= 2 && blocks.Count + 3 < maxMetaBlocks)
                        {
                            // Emit normal block up to the stitch start
                            if (bestStart > blockStart)
                            {
                                blocks.Add(new ChunkBlock
                                {
                                    StartVertex = blockStart,
                                    VertexCount = bestStart - blockStart,
                                    LocalJoint1 = jointToLocal[currentPair.Joint1],
                                    LocalJoint2 = jointToLocal[currentPair.Joint2],
                                });
                            }

                            // PUSH block: N verts, base = NEW pair
                            blocks.Add(new ChunkBlock
                            {
                                StartVertex = bestStart,
                                VertexCount = bestN,
                                LocalJoint1 = jointToLocal[bestNewPair.Joint1],
                                LocalJoint2 = jointToLocal[bestNewPair.Joint2],
                                StitchFlags = 0x30,
                            });

                            // POP block: N verts, base = OLD pair
                            blocks.Add(new ChunkBlock
                            {
                                StartVertex = bestStart + bestN,
                                VertexCount = bestN,
                                LocalJoint1 = jointToLocal[bestOldPair.Joint1],
                                LocalJoint2 = jointToLocal[bestOldPair.Joint2],
                                StitchFlags = 0x20,
                            });

                            i = bestStart + 2 * bestN;
                            blockStart = i;
                            if (i >= chunkEnd)
                            {
                                // Stitch consumed remaining vertices — mark last block as final
                                var last = blocks[^1];
                                last.IsLast = true;
                                blocks[^1] = last;
                            }
                            else
                            {
                                currentPair = GetNormalizedPair(stripData.VertexSkinning[i]);
                            }
                            continue;
                        }
                    }

                    blocks.Add(new ChunkBlock
                    {
                        StartVertex = blockStart,
                        VertexCount = i - blockStart,
                        LocalJoint1 = jointToLocal[currentPair.Joint1],
                        LocalJoint2 = jointToLocal[currentPair.Joint2],
                    });
                    blockStart = i;
                    currentPair = vertexPair;
                }
                i++;
            }

            // Close final block for this chunk
            if (blockStart < chunkEnd)
            {
                blocks.Add(new ChunkBlock
                {
                    StartVertex = blockStart,
                    VertexCount = chunkEnd - blockStart,
                    LocalJoint1 = jointToLocal[currentPair.Joint1],
                    LocalJoint2 = jointToLocal[currentPair.Joint2],
                    IsLast = true,
                });
            }

            result.Add((pos, chunkSize, blocks));
            pos = chunkEnd;
            chunkIdx++;
            nextChunk:;
        }

        return result;
    }

    // Find the best stitch window around a pair transition.
    // Tries starting the alternation from different positions near the transition
    // and with swapped pair roles, picking the longest alternation.
    private (int bestN, int bestStart, SkinningReducer.JointPair newPair, SkinningReducer.JointPair oldPair) FindBestStitch(
        StripData data, int transitionIdx, int chunkEnd,
        SkinningReducer.JointPair newPair, SkinningReducer.JointPair oldPair)
    {
        int bestN = 0;
        int bestStart = transitionIdx;
        var bestNewPair = newPair;
        var bestOldPair = oldPair;

        // Option 1: Standard — start at transition, new then old
        {
            int altLen = CountAlternation(data, transitionIdx, chunkEnd, newPair, oldPair);
            int N = altLen / 2;
            if (N > bestN) { bestN = N; bestStart = transitionIdx; bestNewPair = newPair; bestOldPair = oldPair; }
        }

        // Option 2: Start 1 vertex before transition (swapped roles: PUSH=old, POP=new)
        if (transitionIdx > 0)
        {
            var prevPair = GetNormalizedPair(data.VertexSkinning[transitionIdx - 1]);
            if (prevPair.Equals(oldPair))
            {
                int altLen = CountAlternation(data, transitionIdx - 1, chunkEnd, oldPair, newPair);
                int N = altLen / 2;
                if (N > bestN) { bestN = N; bestStart = transitionIdx - 1; bestNewPair = oldPair; bestOldPair = newPair; }
            }
        }

        // Option 3: Scan forward a few positions for a longer alternation window
        for (int offset = 1; offset <= 3 && transitionIdx + offset < chunkEnd; offset++)
        {
            var pairAtOffset = GetNormalizedPair(data.VertexSkinning[transitionIdx + offset]);
            if (!pairAtOffset.Equals(newPair) && !pairAtOffset.Equals(oldPair))
                break;

            var prevAtOffset = GetNormalizedPair(data.VertexSkinning[transitionIdx + offset - 1]);
            if (pairAtOffset.Equals(prevAtOffset))
                continue;

            int altLen = CountAlternation(data, transitionIdx + offset, chunkEnd,
                pairAtOffset, prevAtOffset);
            int N = altLen / 2;
            if (N > bestN) { bestN = N; bestStart = transitionIdx + offset; bestNewPair = pairAtOffset; bestOldPair = prevAtOffset; }
        }

        return (bestN, bestStart, bestNewPair, bestOldPair);
    }
    // A single-joint vertex only uses one joint (weight=1.0 or 0.0). It can live in
    // any metadata block that includes its active joint, regardless of the other joint.
    // This avoids unnecessary block transitions for vertices that don't actually need
    // both joints in their assigned pair.
    private static bool IsVertexCompatibleWithBlock(
        SkinningReducer.VertexSkinning? vs, SkinningReducer.JointPair blockPair)
    {
        if (vs == null) return false;
        int activeJoint = GetActiveJoint(vs.Value);
        if (activeJoint < 0) return false; // uses both joints, must match exactly
        return activeJoint == blockPair.Joint1 || activeJoint == blockPair.Joint2;
    }

    private int CountAlternation(StripData data, int start, int end,
        SkinningReducer.JointPair newPair, SkinningReducer.JointPair oldPair)
    {
        int count = 0;
        var expected = newPair;
        for (int j = start; j < end; j++)
        {
            var pair = GetNormalizedPair(data.VertexSkinning[j]);
            if (pair.Equals(expected))
            {
                count++;
                expected = expected.Equals(newPair) ? oldPair : newPair;
            }
            else
                break;
        }

        // Validate: PUSH block (first N vertices) assigns newPair,
        // POP block (next N vertices) assigns oldPair. Vertices at
        // alternating positions have the "wrong" pair for their block.
        // Only single-joint vertices can safely tolerate a wrong block pair.
        // Shrink N until all vertices are safe.
        int N = count / 2;
        while (N >= 2)
        {
            bool valid = true;
            for (int i = 0; i < 2 * N && valid; i++)
            {
                var pair = GetNormalizedPair(data.VertexSkinning[start + i]);
                var blockPair = (i < N) ? newPair : oldPair;
                if (!pair.Equals(blockPair) && !IsVertexCompatibleWithBlock(data.VertexSkinning[start + i], blockPair))
                    valid = false;
            }
            if (valid) break;
            N--;
        }
        return N * 2;
    }

    private DmaBuildResult BuildDmaChain(
        StripData stripData,
        List<(int start, int count, List<ChunkBlock> blocks)> allChunkData,
        int numChunkSets, int[] jointMap, bool hasUV, bool hasNormals = true,
        StrowData? strow = null, bool isSkinned = false, bool allowExtendedPrecision = false,
        int instanceCount = 1, uint[][]? perInstanceJointMaps = null)
    {
        int totalVerts = stripData.Positions.Count;
        ushort numStrips = TriangleStripifier.CountStrips(stripData.SkipFlags);

        var combinedPayload = BuildCombinedVifPayload(stripData, allChunkData, numChunkSets,
            hasUV, hasNormals, strow, isSkinned, allowExtendedPrecision,
            out int uv32ChunkCount, out int pos32ChunkCount);

        uint numDmaTagsPerChain = 2; // 1 REF + 1 RET
        int dmaCalls = instanceCount * numChunkSets;
        uint totalDmaTags = numDmaTagsPerChain; // Header reports per-chain count
        int allDmaTagsSize = (int)(dmaCalls * numDmaTagsPerChain * 16);

        // Build all JointMaps for all instances
        int[][] allJointMaps;
        if (perInstanceJointMaps != null && perInstanceJointMaps.Length == instanceCount)
        {
            allJointMaps = new int[instanceCount][];
            for (int i = 0; i < instanceCount; i++)
                allJointMaps[i] = perInstanceJointMaps[i].Select(j => (int)j).ToArray();
        }
        else
        {
            allJointMaps = new int[instanceCount][];
            for (int i = 0; i < instanceCount; i++)
                allJointMaps[i] = jointMap;
        }

        int jointMapSizePerInstance = jointMap.Length * 4;
        int allJointMapsSize = jointMapSizePerInstance * instanceCount;
        int allJointMapsPaddedSize = (allJointMapsSize + 15) & ~15;

        var dmaData = AssembleDmaData(
            new List<byte[]> { combinedPayload }, numDmaTagsPerChain, allDmaTagsSize,
            allJointMapsPaddedSize, allChunkData.Count, allJointMaps, numChunkSets);

        return new DmaBuildResult
        {
            DmaData = dmaData,
            NumDmaChunks = totalDmaTags,
            NumStrips = numStrips,
            NumVertices = (ushort)totalVerts,
            JointMap = jointMap.Select(j => (uint)j).ToArray(),
            NumTransforms = (ushort)jointMap.Length,
            NumVuChunks = allChunkData.Count,
            UV32ChunkCount = uv32ChunkCount,
            Position32ChunkCount = pos32ChunkCount,
        };
    }

    // --- DMA binary assembly ---

    private byte[] AssembleDmaData(List<byte[]> vifPayloads, uint numDmaTagsPerChain, int allDmaTagsSize,
        int allJointMapsPaddedSize, int totalChunks, int[][] allJointMaps, int numChunkSets = 1)
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        int dataStart = allDmaTagsSize + allJointMapsPaddedSize;
        var payloadOffsets = new int[vifPayloads.Count];
        int currentOffset = dataStart;
        for (int i = 0; i < vifPayloads.Count; i++)
        {
            payloadOffsets[i] = currentOffset;
            currentOffset += vifPayloads[i].Length;
            currentOffset = (currentOffset + 15) & ~15;
        }

        // Write N DMA chains (all pointing to same VIF payloads)
        int instanceCount = allJointMaps.Length;
        int dmaCalls = instanceCount * numChunkSets;
        for (int iChain = 0; iChain < dmaCalls; iChain++)
        {
            // DMA REF tags
            for (int i = 0; i < vifPayloads.Count; i++)
            {
                int qwc = (vifPayloads[i].Length + 15) / 16;
                uint addr = (uint)(payloadOffsets[i] + 0x20); // +0x20 for object header

                ulong dmaTag = (ulong)qwc | ((ulong)3 << 28) | ((ulong)addr << 32);
                writer.Write(dmaTag);
                writer.Write(VifEncoder.VIF_NOP);
                writer.Write(VifEncoder.VIF_NOP);
            }

            // RET tag with MSCAL in VIF1 field
            int lastChunkSlot = (totalChunks - 1) % CHUNK_META_BASE.Length;
            uint retMscalImm = CHUNK_MSCAL_IMM[lastChunkSlot];
            ulong retTag = (ulong)6 << 28;
            writer.Write(retTag);
            writer.Write(VifEncoder.VIF_MSCAL | retMscalImm);
            writer.Write(VifEncoder.VIF_NOP);
        }

        // All JointMaps (N instances)
        foreach (var jointMap in allJointMaps)
        {
            if (jointMap.Length > 0)
            {
                foreach (int j in jointMap)
                    writer.Write((uint)j);
            }
        }
        while (ms.Position % 16 != 0)
            writer.Write((byte)0);

        // VIF payloads
        for (int i = 0; i < vifPayloads.Count; i++)
        {
            while (ms.Position < payloadOffsets[i])
                writer.Write((byte)0);
            writer.Write(vifPayloads[i]);
        }

        while (ms.Position % 16 != 0)
            writer.Write((byte)0);

        return ms.ToArray();
    }

    // --- Combined VIF Payload Building ---

    private byte[] BuildCombinedVifPayload(
        StripData stripData,
        List<(int start, int count, List<ChunkBlock> blocks)> chunks,
        int numChunkSets, bool hasUV, bool hasNormals, StrowData? strow, bool isSkinned,
        bool allowExtendedPrecision, out int uv32ChunkCount, out int pos32ChunkCount)
    {
        uv32ChunkCount = 0;
        pos32ChunkCount = 0;

        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);
        var encoder = new VifEncoder(writer, ms);

        // Determine CL (cycle length = number of vertex attributes per vertex)
        int cl;
        if (hasUV && hasNormals) cl = 4;       // UV + Normal + Color + Position
        else if (hasUV || hasNormals) cl = 3;   // (UV or Normal) + Color + Position
        else cl = 2;                            // Color + Position

        for (int iChunk = 0; iChunk < chunks.Count; iChunk++)
        {
            var (start, count, metaBlocks) = chunks[iChunk];
            bool isLastChunk = iChunk == chunks.Count - 1;
            uint metaBaseAddr = CHUNK_META_BASE[iChunk % CHUNK_META_BASE.Length];

            // Per-chunk precision detection: use 32-bit only when 16-bit would overflow
            bool chunkUV32 = allowExtendedPrecision && hasUV
                && VifEncoder.NeedsUV32(stripData.UVs, start, count);
            bool chunkPos32 = allowExtendedPrecision
                && VifEncoder.NeedsPosition32(stripData.Positions, start, count);

            if (chunkUV32) uv32ChunkCount++;
            if (chunkPos32) pos32ChunkCount++;

            encoder.WriteStcycl(cl, 1);

            uint vertexDataBase = metaBaseAddr + (uint)metaBlocks.Count;

            // Emit vertex attributes in the order expected by VU1 microcode.
            // Attribute slot assignment depends on which attributes are present:
            //   CL=4: UV=base+0, Normal=base+1, Color=base+2, Position=base+3
            //   CL=3 UV: UV=base+0, Color=base+1, Position=base+2
            //   CL=3 Normal: Normal=base+0, Color=base+1, Position=base+2
            //   CL=2: Color=base+0, Position=base+1
            uint slot = 0;
            if (hasUV)
                encoder.EmitUVs(stripData.UVs, start, count, vertexDataBase + slot++, chunkUV32);
            if (hasNormals)
                encoder.EmitNormals(stripData.Normals, start, count, vertexDataBase + slot++);

            uint posSlot = vertexDataBase + slot + 1; // position goes AFTER color

            // STROW bracket: STMOD(1) + STROW must wrap ONLY the position UNPACK.
            // Original game order: UV → STMOD(1) → STROW → Position → STMOD(0) → Color
            // ROW addition must NOT affect UV or Color data.
            if (strow != null)
            {
                encoder.WriteStmod(1);
                encoder.WriteStrow(strow.Value.X, strow.Value.Y, strow.Value.Z, strow.Value.W);
            }
            encoder.EmitPositions(stripData.Positions, stripData.Weights, stripData.SkipFlags, start, count, posSlot, chunkPos32);
            if (strow != null)
                encoder.WriteStmod(0);

            encoder.EmitColors(stripData.Colors, start, count, vertexDataBase + slot);

            encoder.WriteStcycl(1, 1);
            encoder.EmitMetadata(metaBlocks, metaBaseAddr, hasUV, hasNormals, isSkinned);

            if (metaBlocks.Count == 1 && !isSkinned)
                encoder.EmitBoundary(stripData.Positions, start, count, metaBaseAddr + (uint)Vu1ChunkLimits.VU1_BOUNDARY_OFFSET, strow);

            if (!isLastChunk)
            {
                uint mscalImm = CHUNK_MSCAL_IMM[iChunk % CHUNK_META_BASE.Length];
                // MSCAL must be at QW offset 0xC (last dword of a 16-byte boundary).
                // This ensures VIF completes all prior commands before starting VU1,
                // and the next chunk's data starts QW-aligned.
                encoder.PadToQwOffset(12);
                encoder.WriteMscal(mscalImm);
            }
            else
            {
                encoder.PadTo16ByteAlignment();
            }
        }

        return ms.ToArray();
    }

    // For single-joint vertices (weight=1.0 or weight=0.0 or j1==j2),
    // change the unused joint slot to match a neighbor's pair.
    // This eliminates unnecessary metadata block transitions.
    private static void RelaxSingleJointVertices(StripData data)
    {
        // Forward pass: prefer matching the previous vertex's pair
        for (int i = 0; i < data.VertexSkinning.Count; i++)
        {
            var vs = data.VertexSkinning[i];
            if (vs == null) continue;

            int activeJoint = GetActiveJoint(vs.Value);
            if (activeJoint < 0) continue; // not single-joint

            // Try to match previous vertex's pair first, then next
            SkinningReducer.VertexSkinning? bestNeighbor = null;
            if (i > 0 && data.VertexSkinning[i - 1] != null)
                bestNeighbor = data.VertexSkinning[i - 1];
            if (bestNeighbor == null && i + 1 < data.VertexSkinning.Count && data.VertexSkinning[i + 1] != null)
                bestNeighbor = data.VertexSkinning[i + 1];

            if (bestNeighbor == null) continue;

            var nb = bestNeighbor.Value;
            if (nb.SkeletonJoint1 == activeJoint || nb.SkeletonJoint2 == activeJoint)
            {
                float newWeight = (nb.SkeletonJoint1 == activeJoint) ? 1.0f : 0.0f;
                data.VertexSkinning[i] = new SkinningReducer.VertexSkinning
                {
                    SkeletonJoint1 = nb.SkeletonJoint1,
                    SkeletonJoint2 = nb.SkeletonJoint2,
                    Weight = newWeight,
                };
                data.Weights[i] = newWeight;
            }
        }
    }

    // Backward pass: at pair transitions, check if relaxing single-joint vertices
    // to match the NEXT vertex's pair (instead of previous) would extend uniform runs.
    private static void RelaxSingleJointVerticesBackward(StripData data)
    {
        for (int i = data.VertexSkinning.Count - 1; i >= 0; i--)
        {
            var vs = data.VertexSkinning[i];
            if (vs == null) continue;

            int activeJoint = GetActiveJoint(vs.Value);
            if (activeJoint < 0) continue;

            // Only relax if this vertex is at a transition with its neighbor
            if (i + 1 >= data.VertexSkinning.Count) continue;
            var nextVs = data.VertexSkinning[i + 1];
            if (nextVs == null) continue;

            var currPair = NormalizedPair(vs);
            var nextPair = NormalizedPair(nextVs);
            if (currPair.Equals(nextPair)) continue; // no transition

            // Check if matching next would create a longer uniform run
            // Count run length forward from i+1
            int fwdRun = 0;
            for (int j = i + 1; j < data.VertexSkinning.Count; j++)
            {
                if (NormalizedPair(data.VertexSkinning[j]).Equals(nextPair))
                    fwdRun++;
                else
                    break;
            }

            // Count run length backward from i (with current pair)
            int bwdRun = 0;
            for (int j = i; j >= 0; j--)
            {
                if (NormalizedPair(data.VertexSkinning[j]).Equals(currPair))
                    bwdRun++;
                else
                    break;
            }

            // Only switch to next pair if it would create a longer run and wouldn't
            // break the backward run too much (bwdRun was only 1 = just this vertex)
            if (bwdRun == 1 && fwdRun >= 2 &&
                (nextPair.Joint1 == activeJoint || nextPair.Joint2 == activeJoint))
            {
                float newWeight = (nextPair.Joint1 == activeJoint) ? 1.0f : 0.0f;
                data.VertexSkinning[i] = new SkinningReducer.VertexSkinning
                {
                    SkeletonJoint1 = nextPair.Joint1,
                    SkeletonJoint2 = nextPair.Joint2,
                    Weight = newWeight,
                };
                data.Weights[i] = newWeight;
            }
        }
    }

    private static int GetActiveJoint(SkinningReducer.VertexSkinning vs)
    {
        if (vs.SkeletonJoint1 == vs.SkeletonJoint2)
            return vs.SkeletonJoint1;
        if (vs.Weight >= 0.999f)
            return vs.SkeletonJoint1;
        if (vs.Weight <= 0.001f)
            return vs.SkeletonJoint2;
        return -1;
    }

    private static SkinningReducer.JointPair NormalizedPair(SkinningReducer.VertexSkinning? vs)
    {
        if (vs == null)
            return new SkinningReducer.JointPair(0, 0);
        return new SkinningReducer.JointPair(vs.Value.SkeletonJoint1, vs.Value.SkeletonJoint2);
    }
}
