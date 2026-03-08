using System.Numerics;

namespace GowEditor.Serialization;

/// Maps material stage index (0-3) to UV layer index.
/// Inline array - no heap allocation, fixed 4-byte size.
[System.Runtime.CompilerServices.InlineArray(4)]
public struct StageToUVMapping
{
    private byte _element0;
}

/// CullSphere structure (0x14 = 20 bytes per vector).
/// Dual purpose depending on mesh flags bit 0x10:
///
/// Bit 0x10 SET (static meshes): BVH sphere tree for per-part frustum culling.
///   Flat binary tree array (left=2i+1, right=2i+2).
///   Total nodes = 2*nextPow2(numParts) - 1.
///   Internal nodes: PartIndex=-1. Leaf nodes: PartIndex=part index (can appear at any depth).
///   Unused slots: PartIndex=-42. Spheres are in mesh-local (raw vertex) space.
///   For single-part meshes: 1 vector with PartIndex=-1.
///
/// Bit 0x10 CLEAR (dynamic meshes): per-animation bounding spheres.
///   All have PartIndex=-1. Count varies by animation set (not tied to part count).
public struct MeshVector
{
    public short PartIndex { get; set; }      // 0x00: CullSphere.id (-1=internal node, >=0=leaf/part index, -42=unused)
    public short InstanceIndex { get; set; }  // 0x02: CullSphere.instance (always 0)
    public float Radius { get; set; }          // 0x04: Bounding sphere radius
    public float X { get; set; }              // 0x08: Sphere center X
    public float Y { get; set; }              // 0x0C: Sphere center Y
    public float Z { get; set; }              // 0x10: Sphere center Z
}

/// MESH file - contains 3D geometry with vertices, normals, UVs, and skinning data
/// Magic: 0x0001000f (MESH) - God of War 1/2 format
/// This represents the FILE FORMAT (serialized binary), not the runtime renModel class
/// GOW1 header: 0x50 bytes, GOW2 header: 0x18 bytes
public class Mesh
{
    public const uint MESH_MAGIC = 0x0001000f;

    // Common header fields (both GOW1 and GOW2)
    public uint Magic { get; set; }              // 0x00: Magic number (0x0001000f)
    public uint CommentOffset { get; set; }      // 0x04: _uFileSize = Total data size (game uses for alloc+memcpy). Also offset to comment section when comments exist.
    public uint PartsCount { get; set; }         // 0x08: _uNumParts = Number of parts (GOW1: u32, GOW2: u16)

    // GOW1-specific header fields (0x50 byte header)
    // Triangle strip topology summary across all primitives in the mesh:
    //   TotalTriangles = TotalVertices - 2 * TotalStrips
    //   i.e. TotalVertices = TotalTriangles + TotalStrips * 2
    public uint TotalTriangles { get; set; }     // 0x0C: _uNumTriangles = sum of (prim._uNumVertices - 2*prim._uNumStrips) for all prims. Does NOT subtract degenerate/skip triangles.
    public uint TotalVertices { get; set; }      // 0x10: _uNumSourceVertices = sum of prim._uNumVertices for all prims. Always == TotalTriangles + TotalStrips*2.
    public uint TotalStrips { get; set; }        // 0x14: _uNumSourceFaces = sum of prim._uNumStrips for all prims (number of triangle strips)
    public uint VectorsCount { get; set; }       // 0x18: _uNumCullSpheres = Number of Vector (Cull spheres) structures
    public uint Pad1c { get; set; }              // 0x1C: Maya export garbage (contains path fragments like "\ath", "\pan", "Inte")
    public uint Flags { get; set; }              // 0x20: _uGroupFlags = ModelGroup flags (0x00=GUI, 0x10=static, 0x24=dynamic)
    public uint Pad24 { get; set; }              // 0x24: Maya export garbage (contains path fragments like "athe", "\oly")
    public uint SkeletonJointsCount { get; set; } // 0x28: _uFirstSkinJoint = Number of skeleton joints used by this mesh
    public uint BlendJointsCount { get; set; }   // 0x2C: _uNumSkinJoints = Number of blend joint structures
    public uint Unk30 { get; set; }              // 0x30: Animation head config (0 for most, 10-60 for talking heads)
    public uint BaseBoneIndex { get; set; }      // 0x34: _uCullRootJoint = Base bone index, invalid for hud
    public string RootJointName { get; set; } = ""; // 0x38: Root joint name (24 bytes, null-terminated), always "main" for static objects

    public RenModelPart[] Parts { get; set; } = Array.Empty<RenModelPart>();

    // Vectors - purpose unclear, possibly bounding/visibility related
    // Contains part/instance indices and 4 float values per entry
    public MeshVector[] Vectors { get; set; } = Array.Empty<MeshVector>();

    // Blend joints - virtual joints that blend multiple skeleton joints
    // JointMap indices >= SkeletonJointsCount refer to BlendJoints[index - SkeletonJointsCount]
    public BlendJoint[] BlendJoints { get; set; } = Array.Empty<BlendJoint>();

    // Custom Maya attributes (embedded in mesh data after comment offset)
    // Contains strings like "OnlyVisReflect", "BS_SCR_Mirror__Enable", etc.
    public List<string> CustomAttributes { get; set; } = new();

    /// Returns true if mesh has "OnlyVisReflect" attribute (reflection-only content)
    public bool IsReflectionOnly => CustomAttributes.Any(a => a.Contains("OnlyVisReflect"));

    public static Mesh Parse(BufStack buf)
    {
        var magic = buf.ReadU32();

        if (magic != MESH_MAGIC)
            throw new InvalidDataException($"Invalid MESH magic: 0x{magic:X8} (expected 0x{MESH_MAGIC:X8})");

        return ParseGow1(buf, magic);
    }

    private static Mesh ParseGow1(BufStack buf, uint magic)
    {
        var mesh = new Mesh { Magic = magic };

        // Create sub-buffer for header (starts at 0, includes magic)
        var headerBuf = buf.SubBuf("MESH_Header", 0).SetSize(0x50);
        headerBuf.Skip(4); // Skip magic (already read)
        mesh.CommentOffset = headerBuf.ReadU32();        // 0x04
        mesh.PartsCount = headerBuf.ReadU32();           // 0x08
        mesh.TotalTriangles = headerBuf.ReadU32();         // 0x0C: _uNumTriangles
        mesh.TotalVertices = headerBuf.ReadU32();          // 0x10: _uNumSourceVertices
        mesh.TotalStrips = headerBuf.ReadU32();            // 0x14: _uNumSourceFaces
        mesh.VectorsCount = headerBuf.ReadU32();         // 0x18
        mesh.Pad1c = headerBuf.ReadU32();                // 0x1C (NOT padding - contains data in some meshes)
        mesh.Flags = headerBuf.ReadU32();                // 0x20
                                                         // Validate mesh flags: known values: 0x00=GUI, 0x08=?, 0x10=static, 0x12=?, 0x14=?, 0x18=?, 0x24=dynamic, 0x25=?, 0x26=?
        var knownFlags = new uint[] { 0x00, 0x08, 0x10, 0x12, 0x14, 0x18, 0x24, 0x25, 0x26 };
        if (!knownFlags.Contains(mesh.Flags))
        {
            throw new InvalidDataException($"Unknown MESH Flags: 0x{mesh.Flags:X8}");
        }
        mesh.Pad24 = headerBuf.ReadU32();                // 0x24 (usually 0, but sometimes 0xA0)
        mesh.SkeletonJointsCount = headerBuf.ReadU32();  // 0x28
        mesh.BlendJointsCount = headerBuf.ReadU32();     // 0x2C
        mesh.Unk30 = headerBuf.ReadU32();                // 0x30
        mesh.BaseBoneIndex = headerBuf.ReadU32();        // 0x34
        mesh.RootJointName = headerBuf.ReadFixedString(0x18); // 0x38-0x4F

        // Validate strip topology formula: TotalVertices = TotalTriangles + TotalStrips*2
        var expectedTotalVertices = mesh.TotalTriangles + mesh.TotalStrips * 2;
        if (mesh.TotalVertices != expectedTotalVertices)
        {
            throw new InvalidDataException($"MESH strip topology mismatch: TotalVertices=0x{mesh.TotalVertices:X} != TotalTriangles+TotalStrips*2=0x{expectedTotalVertices:X}");
        }

        // Create sub-buffer for part offsets array
        var partOffsetsSize = (int)(mesh.PartsCount * 4);
        var partOffsetsBuf = buf.SubBuf("PartOffsets", 0x50).SetSize(partOffsetsSize);
        var partOffsets = new uint[mesh.PartsCount];
        DebugFlags.Write("MESH", DebugFlags.MeshParsing, $"Reading {mesh.PartsCount} part offsets:");
        for (int i = 0; i < mesh.PartsCount; i++)
        {
            partOffsets[i] = partOffsetsBuf.ReadU32();
            DebugFlags.Write("MESH", DebugFlags.MeshParsing, $"  partOffsets[{i}] = 0x{partOffsets[i]:X}");
        }

        // Parse vectors (0x14 = 20 bytes each)
        var vectorsOffset = 0x50 + partOffsetsSize;
        var vectorsSize = (int)(mesh.VectorsCount * 0x14);
        if (mesh.VectorsCount > 0)
        {
            var vectorsBuf = buf.SubBuf("Vectors", vectorsOffset).SetSize(vectorsSize);
            mesh.Vectors = new MeshVector[mesh.VectorsCount];
            for (int i = 0; i < mesh.VectorsCount; i++)
            {
                mesh.Vectors[i] = new MeshVector
                {
                    PartIndex = vectorsBuf.ReadI16(),      // 0x00
                    InstanceIndex = vectorsBuf.ReadI16(), // 0x02
                    Radius = vectorsBuf.ReadF32(),        // 0x04
                    X = vectorsBuf.ReadF32(),             // 0x08
                    Y = vectorsBuf.ReadF32(),             // 0x0C
                    Z = vectorsBuf.ReadF32()              // 0x10
                };
            }
            DebugFlags.Write("MESH", DebugFlags.MeshParsing, $"Parsed {mesh.VectorsCount} vectors");
        }

        // Parse BlendJoints after vectors
        // BlendJoints are virtual joints that blend multiple skeleton joints together
        if (mesh.BlendJointsCount > 0)
        {
            var blendJointsOffset = vectorsOffset + vectorsSize;
            // Calculate size: from blendJointsOffset to first part offset (or comment offset if no parts)
            var blendJointsEndOffset = mesh.PartsCount > 0
                ? (int)partOffsets[0]
                : (mesh.CommentOffset > 0 ? (int)mesh.CommentOffset : buf.Size);
            var blendJointsSize = blendJointsEndOffset - blendJointsOffset;
            var blendJointsBuf = buf.SubBuf("BlendJoints", blendJointsOffset).SetSize(blendJointsSize);
            mesh.BlendJoints = new BlendJoint[mesh.BlendJointsCount];

            for (int i = 0; i < mesh.BlendJointsCount; i++)
            {
                var count = blendJointsBuf.ReadU32();
                var jointIds = new uint[count];
                var weights = new float[count];

                for (int j = 0; j < count; j++)
                {
                    jointIds[j] = blendJointsBuf.ReadU32();
                    weights[j] = blendJointsBuf.ReadF32();
                }

                mesh.BlendJoints[i] = new BlendJoint { JointIds = jointIds, Weights = weights };
                DebugFlags.Write("MESH", DebugFlags.MeshParsing, $"  BlendJoint[{i}]: count={count}, joints={string.Join(",", jointIds)}");
            }
        }

        // Parse each part by creating sub-buffers at their offsets
        mesh.Parts = new RenModelPart[mesh.PartsCount];
        for (int i = 0; i < mesh.PartsCount; i++)
        {
            var partOffset = (int)partOffsets[i];

            // Calculate part size: distance to next part (or comment section for last part)
            int partSize;
            if (i < mesh.PartsCount - 1)
            {
                partSize = (int)partOffsets[i + 1] - partOffset;
            }
            else
            {
                // Last part extends to comment offset or end of buffer
                partSize = (mesh.CommentOffset > 0 ? (int)mesh.CommentOffset : buf.Size) - partOffset;
            }

            var partBuf = buf.SubBuf($"Part[{i}]", partOffset).SetSize(partSize);
            mesh.Parts[i] = RenModelPart.Parse(partBuf, $"Part[{i}]");
        }

        // Parse custom attributes section (Maya blind data / comments)
        // This section contains strings like "OnlyVisReflect", "BS_SCR_Mirror__*", etc.
        if (mesh.CommentOffset > 0 && mesh.CommentOffset < buf.Size)
        {
            ParseCustomAttributes(buf, mesh, (int)mesh.CommentOffset);
        }

        return mesh;
    }

    /// Parse custom attributes section (Maya blind data).
    /// Extracts readable strings like "OnlyVisReflect", "BS_SCR_Mirror__*", etc.
    private static void ParseCustomAttributes(BufStack buf, Mesh mesh, int offset)
    {
        var size = buf.Size - offset;
        if (size <= 0) return;

        var data = buf.ReadBytes(offset, size);

        // Scan for readable ASCII strings (at least 4 chars)
        int i = 0;
        while (i < data.Length)
        {
            // Find start of potential string (printable ASCII)
            while (i < data.Length && (data[i] < 0x20 || data[i] > 0x7E))
                i++;

            if (i >= data.Length) break;

            // Read string until null or non-printable
            int start = i;
            while (i < data.Length && data[i] >= 0x20 && data[i] <= 0x7E)
                i++;

            int len = i - start;
            if (len >= 4)  // Only keep strings with 4+ chars
            {
                var str = System.Text.Encoding.ASCII.GetString(data, start, len);
                mesh.CustomAttributes.Add(str);
            }
        }
    }

    public byte[] Marshal(DmaVifBuilder dmaBuilder, bool allowExtendedPrecision = false)
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        // Build vectors data
        byte[] vectorsData;
        using (var vms = new MemoryStream())
        {
            var vw = new BinaryWriter(vms);
            foreach (var vec in Vectors)
            {
                vw.Write(vec.PartIndex);
                vw.Write(vec.InstanceIndex);
                vw.Write(vec.Radius);
                vw.Write(vec.X);
                vw.Write(vec.Y);
                vw.Write(vec.Z);
            }
            vectorsData = vms.ToArray();
        }

        // Build blend joints data
        byte[] blendJointsData;
        using (var bjms = new MemoryStream())
        {
            var bjw = new BinaryWriter(bjms);
            foreach (var bj in BlendJoints)
            {
                bjw.Write((uint)bj.JointIds.Length);
                for (int i = 0; i < bj.JointIds.Length; i++)
                {
                    bjw.Write(bj.JointIds[i]);
                    bjw.Write(bj.Weights[i]);
                }
            }
            blendJointsData = bjms.ToArray();
        }

        // Calculate layout offsets
        int headerSize = 0x50;
        int partOffsetsSize = (int)(PartsCount * 4);
        int vectorsOffset = headerSize + partOffsetsSize;
        int blendJointsOffset = vectorsOffset + vectorsData.Length;
        int partsDataStart = blendJointsOffset + blendJointsData.Length;

        // Build parts sequentially — each part needs its absolute MESH offset
        // so that primitive DMA data can be padded to 16-byte alignment
        var partDataChunks = new List<byte[]>();
        var partOffsets = new uint[PartsCount];
        int currentPartOffset = partsDataStart;
        for (int i = 0; i < PartsCount; i++)
        {
            partOffsets[i] = (uint)currentPartOffset;
            partDataChunks.Add(MarshalPart(Parts[i], currentPartOffset, dmaBuilder, allowExtendedPrecision));
            currentPartOffset += partDataChunks[i].Length;
        }

        // Comment section at the end
        int commentOffset = currentPartOffset;
        byte[] commentData = MarshalCustomAttributes();

        // Write header (0x50 bytes)
        writer.Write(Magic);                          // 0x00
        // _uFileSize: Game uses this as allocation size + memcpy length during loading.
        // Must always be set to the total binary data size (excluding comments).
        // When comments exist, they're appended after this offset.
        // Writing 0 here causes the game to allocate 0 bytes → uninitialized buffer → crash.
        writer.Write((uint)commentOffset);            // 0x04: _uFileSize (always = total data up to comments)
        writer.Write(PartsCount);                     // 0x08
        // Recalculate strip topology summary from actual primitive data
        uint totalStrips = 0;
        uint totalVertices = 0;
        foreach (var part in Parts)
            foreach (var group in part.Groups)
                foreach (var prim in group.Primitives)
                {
                    totalStrips += prim._uNumStrips;
                    totalVertices += prim._uNumVertices;
                }
        uint totalTriangles = totalVertices - 2 * totalStrips;
        writer.Write(totalTriangles);                  // 0x0C: _uNumTriangles
        writer.Write(totalVertices);                   // 0x10: _uNumSourceVertices
        writer.Write(totalStrips);                     // 0x14: _uNumSourceFaces
        writer.Write(VectorsCount);                   // 0x18
        writer.Write(Pad1c);                          // 0x1C
        writer.Write(Flags);                          // 0x20
        writer.Write(Pad24);                          // 0x24
        writer.Write(SkeletonJointsCount);            // 0x28
        writer.Write(BlendJointsCount);               // 0x2C
        writer.Write(Unk30);                          // 0x30
        writer.Write(BaseBoneIndex);                  // 0x34
        WriteFixedString(writer, RootJointName, 0x18); // 0x38-0x4F

        // Write part offsets
        foreach (var offset in partOffsets)
        {
            writer.Write(offset);
        }

        // Write vectors
        writer.Write(vectorsData);

        // Write blend joints
        writer.Write(blendJointsData);

        // Write parts
        foreach (var partData in partDataChunks)
        {
            writer.Write(partData);
        }

        // Write custom attributes
        if (commentData.Length > 0)
        {
            writer.Write(commentData);
        }

        return ms.ToArray();
    }

    private static byte[] MarshalPart(RenModelPart part, int partAbsoluteOffset, DmaVifBuilder dmaBuilder, bool allowExtendedPrecision)
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        int groupCount = part.Groups.Length;

        // Layout: header(4) + groupOffsets(groupCount*4) + parentJointIds(numParents*4) + padding to group starts
        int headerSize = 4; // _uNumParents(2) + groupCount(2)
        int groupOffsetsSize = groupCount * 4;
        int parentJointIdsSize = part._uNumParents * 4;
        int metadataSize = headerSize + groupOffsetsSize + parentJointIdsSize;

        // Pad metadata to align group data
        int paddedMetadataSize = (metadataSize + 3) & ~3; // 4-byte align

        // Build group data with absolute offsets for DMA alignment
        // Groups need to know their absolute MESH offset so primitives can be 16-byte aligned
        var groupDataChunks = new List<byte[]>();
        var groupOffsets = new uint[groupCount];
        int currentOffset = paddedMetadataSize;
        for (int i = 0; i < groupCount; i++)
        {
            int groupAbsoluteOffset = partAbsoluteOffset + currentOffset;
            groupOffsets[i] = (uint)currentOffset;
            groupDataChunks.Add(MarshalGroup(part.Groups[i], groupAbsoluteOffset, dmaBuilder, allowExtendedPrecision));
            currentOffset += groupDataChunks[i].Length;
        }

        // Write part header
        writer.Write(part._uNumParents);
        writer.Write((ushort)groupCount);

        // Write group offsets
        foreach (var off in groupOffsets)
        {
            writer.Write(off);
        }

        // Write all parent joint IDs as u32[]
        foreach (var jointId in part.ParentJointIds)
        {
            writer.Write(jointId);
        }

        // Pad to aligned offset
        while (ms.Position < paddedMetadataSize)
            writer.Write((byte)0);

        // Write groups
        foreach (var groupData in groupDataChunks)
        {
            writer.Write(groupData);
        }

        return ms.ToArray();
    }

    private static byte[] MarshalGroup(RenPartDetailSet group, int groupAbsoluteOffset, DmaVifBuilder dmaBuilder, bool allowExtendedPrecision)
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        int numPrims = group.Primitives.Length;

        // Build primitive data first
        var primDataChunks = new List<byte[]>();
        foreach (var prim in group.Primitives)
        {
            primDataChunks.Add(MarshalPrimitive(prim, dmaBuilder, allowExtendedPrecision));
        }

        // Layout:
        // Header: _fMaxZ(4) + _uNumPrims(4) + hasBbox(4) = 12 bytes
        // Primitive offsets: numPrims * 4
        // StageToUV mappings: numPrims * 4
        // Bounding boxes: numPrims * 16 (if hasBbox)
        // Alignment padding (to 16-byte boundary for DMA)
        // Primitive data

        int headerSize = 12;
        int primOffsetsSize = numPrims * 4;
        int stageToUVSize = numPrims * 4;
        int bboxSize = group.HasBbox ? numPrims * 16 : 0;
        int metadataSize = headerSize + primOffsetsSize + stageToUVSize + bboxSize;

        // Pad to 16-byte alignment for DMA — primitive data contains DMA tags
        // whose ADDR fields become absolute pointers via PatchModel, and the
        // PS2 DMA controller requires qword (16-byte) aligned addresses.
        int primAbsoluteStart = groupAbsoluteOffset + metadataSize;
        int alignedPrimStart = (primAbsoluteStart + 15) & ~15;
        int alignmentPadding = alignedPrimStart - primAbsoluteStart;
        int paddedMetadataSize = metadataSize + alignmentPadding;

        // Calculate primitive offsets (relative to group start)
        var primOffsets = new uint[numPrims];
        int currentOffset = paddedMetadataSize;
        for (int i = 0; i < numPrims; i++)
        {
            primOffsets[i] = (uint)currentOffset;
            currentOffset += primDataChunks[i].Length;
        }

        // Write header
        writer.Write(group._fMaxZ);         // 0x00
        writer.Write(group._uNumPrims);     // 0x04
        writer.Write(group.HasBbox ? 1u : 0u); // 0x08

        // Write primitive offsets
        foreach (var off in primOffsets)
        {
            writer.Write(off);
        }

        // Write stage-to-UV mappings
        foreach (var prim in group.Primitives)
        {
            var mapping = prim.StageToUVLayerMapping;
            writer.Write(mapping[0]);
            writer.Write(mapping[1]);
            writer.Write(mapping[2]);
            writer.Write(mapping[3]);
        }

        // Write bounding boxes if present
        if (group.HasBbox)
        {
            foreach (var bbox in group.BoundingBoxes)
            {
                writer.Write(bbox.Pos.X);
                writer.Write(bbox.Pos.Y);
                writer.Write(bbox.Pos.Z);
                writer.Write(bbox.Size);
            }
        }

        // Write alignment padding for DMA 16-byte alignment
        for (int i = 0; i < alignmentPadding; i++)
            writer.Write((byte)0);

        // Write primitives
        foreach (var primData in primDataChunks)
        {
            writer.Write(primData);
        }

        return ms.ToArray();
    }

    private static byte[] MarshalPrimitive(RenTriParm prim, DmaVifBuilder dmaBuilder, bool allowExtendedPrecision)
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        var positions = prim.Vertices.Select(v => v.Position).ToArray();
        var uvs = prim.UVs.Length > 0 ? prim.UVs[0] : Array.Empty<Vector2>();
        var colors = prim.Colors.Length > 0 ? prim.Colors[0] : null;
        bool hasNormals = prim.Normals.Length > 0;

        // Detect original UV mode from VIF metadata blocks: gifPrim=0x26 means untextured
        // Some prims have UV data parsed from binary but render without UVs (e.g. shadow/collision geometry)
        if (uvs.Length > 0 && prim.VifMetadataBlocks != null && prim.VifMetadataBlocks.Count > 0)
        {
            byte gifPrim = prim.VifMetadataBlocks[0][6];
            if (gifPrim == 0x26)
                uvs = Array.Empty<Vector2>();
        }

        uint numDmaChunks;
        ushort numStrips, numVertices, numTransforms;
        byte[] dmaData;

        int numVuChunks;

        // Reconstruct VertexSkinning from parsed vertex data if missing but mesh is skinned
        if ((prim.VertexSkinning == null || prim.VertexSkinning.Length == 0)
            && prim.JointMaps.Length > 0 && prim.JointMaps[0].Length > 1)
        {
            var jointMap = prim.JointMaps[0];
            prim.VertexSkinning = new SkinningReducer.VertexSkinning[prim.Vertices.Length];
            for (int i = 0; i < prim.Vertices.Length; i++)
            {
                var v = prim.Vertices[i];
                prim.VertexSkinning[i] = new SkinningReducer.VertexSkinning
                {
                    SkeletonJoint1 = (int)jointMap[v.JointIndex1],
                    SkeletonJoint2 = (int)jointMap[v.JointIndex2],
                    Weight = v.Weight,
                };
            }
        }

        // Compute STROW for static meshes that had STROW data originally
        StrowData? strow = null;
        if (prim.StrowBlocks != null && prim.StrowBlocks.Count > 0)
        {
            var strowBytes = prim.StrowBlocks[0];
            strow = new StrowData
            {
                X = BitConverter.ToInt32(strowBytes, 0),
                Y = BitConverter.ToInt32(strowBytes, 4),
                Z = BitConverter.ToInt32(strowBytes, 8),
                W = BitConverter.ToInt32(strowBytes, 12),
            };
        }

        int instanceCount = (int)prim._uNumInstances;
        uint[][]? perInstanceJointMaps = prim.JointMaps.Length > 1 ? prim.JointMaps : null;

        if (prim.VertexSkinning != null && prim.VertexSkinning.Length > 0)
        {
            // Skinned mesh: use BuildSkinned which embeds JointMap in DMA data
            bool useInverseBindMatrices = (prim._Flags & RenTriParm.FLAG_SKIN) != 0;
            var result = dmaBuilder.BuildSkinned(
                positions, prim.Normals, uvs, prim.Indices,
                prim.VertexSkinning, prim._uNumChunkSets, colors, hasNormals, useInverseBindMatrices,
                allowExtendedPrecision, instanceCount, perInstanceJointMaps);

            numDmaChunks = result.NumDmaChunks;
            numStrips = result.NumStrips;
            numVertices = result.NumVertices;
            numTransforms = result.NumTransforms;
            dmaData = result.DmaData;
            numVuChunks = result.NumVuChunks;
        }
        else
        {
            // Static/rigid mesh — pass JointMap if available (single-joint prims need correct joint, not hardcoded 0)
            int[]? rigidJointMap = null;
            if (prim.JointMaps.Length > 0 && prim.JointMaps[0].Length > 0)
                rigidJointMap = prim.JointMaps[0].Select(j => (int)j).ToArray();

            var result = dmaBuilder.Build(
                positions, prim.Normals, uvs, prim.Indices,
                prim._uNumChunkSets, colors, hasNormals, strow, rigidJointMap, allowExtendedPrecision,
                instanceCount, perInstanceJointMaps);

            numDmaChunks = result.NumDmaChunks;
            numStrips = result.NumStrips;
            numVertices = result.NumVertices;
            numTransforms = result.NumTransforms;
            dmaData = result.DmaData;
            numVuChunks = result.NumVuChunks;
        }

        // Write header (0x20 bytes)
        writer.Write(prim.m_uID);               // 0x00
        writer.Write((ushort)0);                 // 0x02
        writer.Write(numDmaChunks);              // 0x04
        writer.Write(prim._uMaterialID);         // 0x08
        writer.Write(numTransforms);             // 0x0A
        writer.Write(prim._uNumInstances);       // 0x0C
        writer.Write(prim._Flags);               // 0x10
        writer.Write(prim._FlagsMask);           // 0x14
        writer.Write(prim._uNumChunkSets);       // 0x18
        writer.Write(prim._uChunksPerVU1Buff);   // 0x19
        writer.Write((ushort)(numVuChunks % 3));  // 0x1A: NextFreeVuBufferId
        writer.Write(numStrips);                 // 0x1C
        writer.Write(numVertices);               // 0x1E

        // Write DMA data (includes embedded JointMap for skinned meshes)
        writer.Write(dmaData);

        return ms.ToArray();
    }

    private byte[] MarshalCustomAttributes()
    {
        if (CustomAttributes.Count == 0)
            return Array.Empty<byte>();

        var ms = new MemoryStream();
        foreach (var attr in CustomAttributes)
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(attr);
            ms.Write(bytes, 0, bytes.Length);
            ms.WriteByte(0); // null terminator
        }
        return ms.ToArray();
    }

    private static void WriteFixedString(BinaryWriter writer, string str, int length)
    {
        var bytes = new byte[length];
        if (!string.IsNullOrEmpty(str))
        {
            var strBytes = System.Text.Encoding.ASCII.GetBytes(str);
            Array.Copy(strBytes, bytes, Math.Min(strBytes.Length, length - 1));
        }
        writer.Write(bytes);
    }

    public override string ToString()
    {
        return $"MESH: parts={Parts.Length}, root={RootJointName}";
    }
}

/// Part of a mesh, typically associated with a specific joint.
/// GOW2: renModelPart (8 bytes base header)
public class RenModelPart
{
    // Number of parent nodes referencing this part (instancing). Usually 1, can be higher for instanced geometry (e.g. up to 26 in PAND01A.WAD)
    public ushort _uNumParents { get; set; }   // 0x00
    public ushort JointId { get; set; }        // After group offsets: First parent joint ID (backwards compat)
    public uint[] ParentJointIds { get; set; } = Array.Empty<uint>(); // All parent joint IDs (numParents entries as u32)
    public RenPartDetailSet[] Groups { get; set; } = Array.Empty<RenPartDetailSet>(); // LOD levels for this part

    public static RenModelPart Parse(BufStack buf, string name)
    {
        // Create sub-buffer for part header (4 bytes: _uNumParents + groupCount)
        var headerBuf = buf.SubBuf($"{name}_Header", 0).SetSize(4);
        var numParents = headerBuf.ReadU16();
        var groupCount = headerBuf.ReadU16();

        // Create sub-buffer for group offsets array
        var groupOffsetsSize = groupCount * 4;
        var groupOffsetsBuf = buf.SubBuf($"{name}_GroupOffsets", 4).SetSize(groupOffsetsSize);
        var groupOffsets = new uint[groupCount];
        for (int i = 0; i < groupCount; i++)
        {
            groupOffsets[i] = groupOffsetsBuf.ReadU32();
        }

        // Parse all parent joint IDs as u32[] after group offsets
        // Structure: [numParents:u16, groupCount:u16, groupOffsets[groupCount]:u32[], parentJointIds[numParents]:u32[]]
        var parentJointIdsOffset = 4 + groupOffsetsSize;
        var parentJointIdsSize = numParents * 4;
        var parentJointIdsBuf = buf.SubBuf($"{name}_ParentJointIds", parentJointIdsOffset).SetSize(parentJointIdsSize);
        var parentJointIds = new uint[numParents];
        for (int i = 0; i < numParents; i++)
        {
            parentJointIds[i] = parentJointIdsBuf.ReadU32();
        }

        var part = new RenModelPart
        {
            _uNumParents = numParents,
            JointId = (ushort)(parentJointIds.Length > 0 ? parentJointIds[0] : 0),
            ParentJointIds = parentJointIds,
            Groups = new RenPartDetailSet[groupCount]
        };

        // Parse groups by creating sub-buffers at their offsets (relative to this part)
        for (int i = 0; i < groupCount; i++)
        {
            var groupOffset = (int)groupOffsets[i];

            // Calculate group size: distance to next group (or end of part for last group)
            int groupSize;
            if (i < groupCount - 1)
            {
                groupSize = (int)groupOffsets[i + 1] - groupOffset;
            }
            else
            {
                // Last group extends to end of part
                groupSize = buf.Size - groupOffset;
            }

            var groupBuf = buf.SubBuf($"{name}_Group[{i}]", groupOffset).SetSize(groupSize);
            part.Groups[i] = RenPartDetailSet.Parse(groupBuf, $"Group[{i}]");
        }

        return part;
    }
}

/// LOD group containing multiple renderable primitives.
/// GOW2: renPartDetailSet (12 bytes header)
public class RenPartDetailSet
{
    public float _fMaxZ { get; set; }            // 0x00: Maximum Z distance for this LOD
    public uint _uNumPrims { get; set; }         // 0x04: Number of primitives (GOW1: u32, GOW2: u16)
    public ushort _uFlags { get; set; }          // 0x08: Flags (bit 0 = has bboxes)
    public BoundingBox[] BoundingBoxes { get; set; } = Array.Empty<BoundingBox>();
    public RenTriParm[] Primitives { get; set; } = Array.Empty<RenTriParm>(); // Primitive objects (renTriParm)

    public bool HasBbox => (_uFlags & 0x01) != 0;

    public static RenPartDetailSet Parse(BufStack buf, string name)
    {
        // Create sub-buffer for group header (12 bytes)
        var headerBuf = buf.SubBuf($"{name}_Header", 0).SetSize(0xC);
        var fMaxZ = headerBuf.ReadF32();
        var numPrims = headerBuf.ReadU32();
        var flags = headerBuf.ReadU32();

        var group = new RenPartDetailSet
        {
            _fMaxZ = fMaxZ,
            _uNumPrims = numPrims,
            _uFlags = (ushort)(flags != 0 ? 0x01 : 0x00),  // Convert GOW1 u32 hasBbox to flags
            Primitives = new RenTriParm[numPrims]
        };

        // Create sub-buffer for primitive offsets array (starts at 0xC)
        // Only create if there are primitives to avoid zero-size sub-buffers
        var primitiveOffsetsSize = (int)(group._uNumPrims * 4);
        var primitiveOffsets = new uint[group._uNumPrims];
        if (group._uNumPrims > 0)
        {
            var primitiveOffsetsBuf = buf.SubBuf($"{name}_PrimitiveOffsets", 0xC).SetSize(primitiveOffsetsSize);
            for (int i = 0; i < group._uNumPrims; i++)
            {
                primitiveOffsets[i] = primitiveOffsetsBuf.ReadU32();
            }
        }

        // Parse stage-to-UV layer mappings (4 bytes per primitive, after primitive offsets)
        // Each byte maps material stage index (0-3) to UV layer index
        var layerMappingsOffset = 0xC + primitiveOffsetsSize;
        var layerMappingsSize = (int)(group._uNumPrims * 4);
        var stageToUVMappings = new StageToUVMapping[group._uNumPrims];
        if (group._uNumPrims > 0)
        {
            var layerMappingsBuf = buf.SubBuf($"{name}_LayerMappings", layerMappingsOffset).SetSize(layerMappingsSize);
            for (int i = 0; i < group._uNumPrims; i++)
            {
                stageToUVMappings[i][0] = layerMappingsBuf.ReadU8();
                stageToUVMappings[i][1] = layerMappingsBuf.ReadU8();
                stageToUVMappings[i][2] = layerMappingsBuf.ReadU8();
                stageToUVMappings[i][3] = layerMappingsBuf.ReadU8();

                // Validate UV layer indices (max 2 UV layers supported: 0 and 1)
                for (int s = 0; s < 4; s++)
                {
                    if (stageToUVMappings[i][s] > 1)
                    {
                        throw new InvalidDataException($"StageToUVMapping[{i}][{s}] = {stageToUVMappings[i][s]} exceeds max UV layer 1");
                    }
                }
            }
        }

        // Create sub-buffers for bounding boxes if present (after layer mappings)
        var afterLayerMappingsOffset = layerMappingsOffset + layerMappingsSize;
        if (group.HasBbox)
        {
            group.BoundingBoxes = new BoundingBox[group._uNumPrims];
            for (int i = 0; i < group._uNumPrims; i++)
            {
                var bboxBuf = buf.SubBuf($"{name}_BBox[{i}]", afterLayerMappingsOffset + i * 0x10).SetSize(0x10);
                group.BoundingBoxes[i] = new BoundingBox
                {
                    Pos = new Vector3(bboxBuf.ReadF32(), bboxBuf.ReadF32(), bboxBuf.ReadF32()),
                    Size  = bboxBuf.ReadF32(),
                };
            }
        }

        // Parse primitives by creating sub-buffers at their offsets (relative to this group)
        for (int i = 0; i < group._uNumPrims; i++)
        {
            var primitiveOffset = (int)primitiveOffsets[i];

            // Calculate primitive size: distance to next primitive (or end of group for last primitive)
            int primitiveSize;
            if (i < group._uNumPrims - 1)
            {
                primitiveSize = (int)primitiveOffsets[i + 1] - primitiveOffset;
            }
            else
            {
                // Last primitive extends to end of group
                primitiveSize = buf.Size - primitiveOffset;
            }

            var primitiveBuf = buf.SubBuf($"{name}_Primitive[{i}]", primitiveOffset).SetSize(primitiveSize);
            group.Primitives[i] = RenTriParm.Parse(primitiveBuf, $"Primitive[{i}]");

            // Assign stage-to-UV layer mapping to the primitive
            group.Primitives[i].StageToUVLayerMapping = stageToUVMappings[i];
        }

        return group;
    }
}

/// Renderable mesh primitive with geometry data.
/// GOW2: renTriParm (48 bytes), inherits from renPrimParm
/// Type: 0x1D=static (uses Tri renderer), 0x0E=dynamic/transparent (uses STri renderer)
public class RenTriParm
{
    // VU1 variant flag bits (see VU1_VARIANT_FLAGS.md for full documentation)
    public const uint FLAG_NRMUV    = 0x02; // Normal-based UV generation (env/sphere map)
    public const uint FLAG_SKIN     = 0x40; // Dual-bone skinning

    // Header fields (0x20 bytes) - matches renTriParm/renPrimParm in GOW2
    public ushort m_uID { get; set; }                   // 0x00: svrClientType ID (0x1D=static, 0x0E=dynamic)
    public uint _uNumDMAChunks { get; set; }            // 0x04: Number of DMA chunks
    public ushort _uMaterialID { get; set; }            // 0x08: Material index
    public ushort _uNumTransforms { get; set; }         // 0x0A: Number of transforms (joint mapper size)
    public uint _uNumInstances { get; set; }            // 0x0C: Number of instances
    public uint _Flags { get; set; }                    // 0x10: VU1 variant flags. Bits: 0=FOG, 1=NRMUV, 2=CULL, 3=LIT, 4=PASSTHRU, 5=CLIP(aliased), 6=SKIN. See VU1_VARIANT_FLAGS.md
    public uint _FlagsMask { get; set; }                // 0x14: Mask ANDed with material flags before ORing with _Flags
    public byte _uNumChunkSets { get; set; }            // 0x18: Number of chunk sets (texture layers)
    public byte _uChunksPerVU1Buff { get; set; }        // 0x19: Chunks per VU1 buffer
    public ushort _uNextFreeVuBufferId { get; set; }     // 0x1A: VU1 triple-buffer advance = numVuChunks % 3. Renderer uses: DAT_0029c2d0 = 0x39e4 >> ((state + this) * 2) & 3
    public ushort _uNumStrips { get; set; }             // 0x1C: Number of strips (source faces count)
    public ushort _uNumVertices { get; set; }           // 0x1E: Number of vertices

    // Processed geometry data (extracted from DMA/VIF packets)
    public Vertex[] Vertices { get; set; } = Array.Empty<Vertex>();
    public Vector3[] Normals { get; set; } = Array.Empty<Vector3>();
    public Vector2[][] UVs { get; set; } = Array.Empty<Vector2[]>();  // Per-layer
    public Vector4[][] Colors { get; set; } = Array.Empty<Vector4[]>();  // Per-layer (instance 0)
    public Vector4[][][] InstanceColors { get; set; } = Array.Empty<Vector4[][]>();  // [instance][layer][] — all instances' colors
    public int[] Indices { get; set; } = Array.Empty<int>();
    public uint[][] JointMaps { get; set; } = Array.Empty<uint[]>();  // Per-instance

    // Per-vertex skinning data for import (not serialized, used during Marshal to build skinned DMA)
    public SkinningReducer.VertexSkinning[]? VertexSkinning { get; set; }

    // Stage-to-UV layer mapping (set from Group's objectLayerMappings table)
    // Index is material stage (0-3), value is UV layer index to use
    public StageToUVMapping StageToUVLayerMapping { get; set; }

    // VIF packet data for logging/debugging
    // V4-32 blocks at addr 0x000/0x155/0x2ab - vertex metadata (joint info, stitching flags)
    public List<byte[]>? VifMetadataBlocks { get; set; }
    // V4-32 blocks at other addrs - boundary/bbox data
    public List<byte[]>? VifBoundaryBlocks { get; set; }
    // VIF STROW register values (16 bytes each: 4x int32 ROW values)
    public List<byte[]>? StrowBlocks { get; set; }

    // Original DMA data size from WAD (for size comparison during re-marshal)
    public int OriginalDmaSize { get; set; }

    // Properties
    public bool UseInvertedMatrix => (_Flags & 0x40) != 0; // SKIN bit: dual-bone skinning

    /// Maps a vertex index (in the Vertices array / strip order) to its VIF chunk and position.
    /// Returns (chunkIndex, vertexOffsetInChunk, metaBlockIndex, vertexOffsetInBlock).
    /// Uses VifMetadataBlocks to determine chunk boundaries.
    public (int chunkIndex, int offsetInChunk, int metaBlockIndex, int offsetInBlock)?
        MapVertexToVifChunk(int vertexIndex)
    {
        if (VifMetadataBlocks == null || VifMetadataBlocks.Count == 0)
            return null;

        int globalOffset = 0;
        int chunkIndex = 0;
        int blockIndex = 0;

        while (blockIndex < VifMetadataBlocks.Count)
        {
            var block = VifMetadataBlocks[blockIndex];
            int blockVerts = block[0] & 0x7F; // NLOOP (low 7 bits of byte 0)
            bool isLast = (block[1] & 0x80) != 0; // EOP flag

            if (vertexIndex < globalOffset + blockVerts)
            {
                int offsetInBlock = vertexIndex - globalOffset;
                return (chunkIndex, vertexIndex - GetChunkStart(chunkIndex), blockIndex, offsetInBlock);
            }

            globalOffset += blockVerts;
            blockIndex++;

            if (isLast)
                chunkIndex++;
        }

        return null;
    }

    private int GetChunkStart(int chunkIndex)
    {
        if (VifMetadataBlocks == null) return 0;
        int offset = 0;
        int chunk = 0;
        for (int i = 0; i < VifMetadataBlocks.Count && chunk < chunkIndex; i++)
        {
            offset += VifMetadataBlocks[i][0] & 0x7F;
            if ((VifMetadataBlocks[i][1] & 0x80) != 0)
                chunk++;
        }
        return offset;
    }

    public static RenTriParm Parse(BufStack buf, string name)
    {
        // Create sub-buffer for primitive header (0x20 bytes - renTriParm header)
        var headerBuf = buf.SubBuf($"{name}_Header", 0).SetSize(0x20);

        var uID = headerBuf.ReadU16();                      // 0x00: m_uID (primitive type)
        // Validate m_uID: known values: 0x1D=static, 0x0E=dynamic/transparent
        if (uID != 0x1D && uID != 0x0E)
            throw new InvalidDataException($"Unknown RenTriParm m_uID: 0x{uID:X4}");
        var unk02 = headerBuf.ReadU16();                    // 0x02: Always 0
        // Validate unk02 is always 0
        if (unk02 != 0)
            throw new InvalidDataException($"Unknown RenTriParm unk02: 0x{unk02:X4}");
        var numDMAChunks = headerBuf.ReadU32();             // 0x04: _uNumDMAChunks
        var materialID = headerBuf.ReadU16();               // 0x08: _uMaterialID
        var numTransforms = headerBuf.ReadU16();            // 0x0A: _uNumTransforms
        var numInstances = headerBuf.ReadU32();             // 0x0C: _uNumInstances
        var flags = headerBuf.ReadU32();                    // 0x10: VU1 variant flags (bits: 0=FOG,1=NRMUV,2=CULL,3=LIT,4=PASSTHRU,5=CLIP,6=SKIN)
        // Validate: only bits 0-6 should be set, bit 5 is aliased away
        if ((flags & ~0x7Fu) != 0)
            throw new InvalidDataException($"Unknown RenTriParm _Flags high bits: 0x{flags:X8}");
        var flagsMask = headerBuf.ReadU32();                // 0x14: Mask ANDed with material flags before ORing with _Flags
        var numChunkSets = headerBuf.ReadU8();              // 0x18: _uNumChunkSets
        // Validate UV layers count (max 2 supported, matching shader's TexCoord0/TexCoord1)
        if (numChunkSets > 2)
            throw new InvalidDataException($"RenTriParm has {numChunkSets} UV layers (> 2 not supported)");
        var chunksPerVU1Buff = headerBuf.ReadU8();          // 0x19: _uChunksPerVU1Buff
        var nextFreeVuBufferId = headerBuf.ReadU16();         // 0x1A: _uNextFreeVuBufferId (numVuChunks % 3)
        var numStrips = headerBuf.ReadU16();                // 0x1C: _uNumStrips
        var numVertices = headerBuf.ReadU16();              // 0x1E: _uNumVertices

        if (nextFreeVuBufferId > 2)
            throw new InvalidDataException($"Unknown _uNextFreeVuBufferId value: {nextFreeVuBufferId} (expected 0, 1, or 2)");

        var obj = new RenTriParm
        {
            m_uID = uID,
            _uNumDMAChunks = numDMAChunks,
            _uMaterialID = materialID,
            _uNumTransforms = numTransforms,
            _uNumInstances = numInstances,
            _Flags = flags,
            _FlagsMask = flagsMask,
            _uNumChunkSets = numChunkSets,
            _uChunksPerVU1Buff = chunksPerVU1Buff,
            _uNextFreeVuBufferId = nextFreeVuBufferId,
            _uNumStrips = numStrips,
            _uNumVertices = numVertices
        };

        // Create sub-buffer for DMA data (starts after header at 0x20)
        var dmaSize = buf.Size - 0x20;
        obj.OriginalDmaSize = dmaSize;
        var dmaBuf = buf.SubBuf($"{name}_DMA", 0x20).SetSize(dmaSize);
        // Parse DMA/VIF packets and extract geometry
        DmaVifParser.ParsePackets(dmaBuf, obj);

        return obj;
    }

    public override string ToString()
    {
        return $"RenTriParm: verts={Vertices.Length}, tris={Indices.Length / 3}, mat={_uMaterialID}";
    }
}

/// Vertex with position and skinning data
/// GOW uses up to 2 bone influences per vertex (joint1 + joint2 with blend weight)
public struct Vertex
{
    public Vector3 Position;
    public float Weight;  // Raw blend weight applied to JointIndex1 (0.0-1.0), JointIndex2 weight = 1.0 - Weight
    public ushort JointIndex1;  // Primary bone index
    public ushort JointIndex2;  // Secondary bone index (for blending)
    public bool Skip;  // Skip flag for degenerate triangles (triangle strip)
    public bool IsStitch;  // True if this vertex uses joint indices from a different block (cross-block stitch)
    public ushort ChunkId;  // VU1 chunk index (mscal call number within this primitive)

    public Vertex(Vector3 position, float weight, ushort joint1, ushort joint2, bool skip = false, bool isStitch = false, ushort chunkId = 0)
    {
        Position = position;
        Weight = weight;
        JointIndex1 = joint1;
        JointIndex2 = joint2;
        Skip = skip;
        IsStitch = isStitch;
        ChunkId = chunkId;
    }

}

/// Axis-aligned bounding box
public struct BoundingBox
{
    public Vector3 Pos;
    public float Size;
}

/// Blend joint - a virtual joint that blends multiple skeleton joints together
/// Used when vertices are influenced by more than 2 joints
/// JointMap indices >= SkeletonJointsCount refer to BlendJoints
public struct BlendJoint
{
    public uint[] JointIds;  // Skeleton joint indices to blend
    public float[] Weights;  // Weight for each joint (should sum to ~1.0)
}
