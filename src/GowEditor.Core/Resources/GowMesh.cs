using System.Numerics;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowMesh : Resource
{
    public Mesh MeshData { get; set; } = new();
    public bool GeometryDirty { get; set; } = true;
    public DmaVifBuilder? DmaBuilder { get; set; }

    public static GowMesh CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "MESH");
        var mesh = new GowMesh
        {
            MeshData = Mesh.Parse(buf)
        };

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            // Dump raw MESH header as hex for investigation (0x50 bytes GOW1 header)
            ParseLog.WriteHexDump("mesh_header.hex", ctx.Data, 0, Math.Min(0x50, ctx.Data.Length));
            LogMeshData(mesh.MeshData);
            ParseLog.WriteLog("dma_dump.txt", DmaVifDumper.DumpMesh(mesh.MeshData, ctx.Tag.Name));
            ParseLog.WriteLog("dma_raw.txt", DmaVifDumper.DumpMeshDmaRawFromBytes(ctx.Data, mesh.MeshData, ctx.Tag.Name));

            // Compare original VIF data vs rebuilt VIF data per primitive
            try
            {
                byte[] rebuiltBytes = mesh.MeshData.Marshal(DmaVifBuilder.Default);
                var rebuiltMesh = Mesh.Parse(new BufStack(rebuiltBytes, "rebuilt"));
                ParseLog.WriteLog("dma_rebuilt_raw.txt",
                    DmaVifDumper.DumpMeshDmaRawFromBytes(rebuiltBytes, rebuiltMesh, ctx.Tag.Name + " (REBUILT)"));
            }
            catch (Exception ex)
            {
                ParseLog.WriteLog("dma_rebuilt_raw.txt", $"ERROR during Marshal: {ex.Message}\n{ex.StackTrace}");
            }
        }

        mesh.Metadata.Type = "GowMesh";
        return mesh;
    }

    public int GetTotalVertexCount()
    {
        return MeshData.Parts
            .SelectMany(p => p.Groups)
            .SelectMany(g => g.Primitives)
            .Sum(o => o.Vertices.Length);
    }

    public int GetTotalTriangleCount()
    {
        return MeshData.Parts
            .SelectMany(p => p.Groups)
            .SelectMany(g => g.Primitives)
            .Sum(o => o.Indices.Length / 3);
    }

    public bool HasStaticPrims()
    {
        return MeshData.Parts
            .SelectMany(p => p.Groups)
            .SelectMany(g => g.Primitives)
            .Any(p => p.m_uID == 0x1D);
    }

    public bool HasStaticStrow()
    {
        return MeshData.Parts
            .SelectMany(p => p.Groups)
            .SelectMany(g => g.Primitives)
            .Any(p => p.m_uID == 0x1D && p.StrowBlocks != null && p.StrowBlocks.Count > 0);
    }

    public StrowData? GetCurrentStrow()
    {
        var prim = MeshData.Parts
            .SelectMany(p => p.Groups)
            .SelectMany(g => g.Primitives)
            .FirstOrDefault(p => p.m_uID == 0x1D && p.StrowBlocks != null && p.StrowBlocks.Count > 0);
        if (prim == null) return null;
        var s = prim.StrowBlocks![0];
        return new StrowData
        {
            X = BitConverter.ToInt32(s, 0),
            Y = BitConverter.ToInt32(s, 4),
            Z = BitConverter.ToInt32(s, 8),
            W = BitConverter.ToInt32(s, 12),
        };
    }

    /// Update STROW values and shift all bounding data by the STROW delta.
    /// combinedMatrix = jointWorldMat * instanceTransform (needed for group BBox space).
    public void UpdateStrow(StrowData newStrow, Matrix4x4 combinedMatrix)
    {
        var oldStrow = GetCurrentStrow() ?? new StrowData();

        // Delta in model-local units (STROW int / 16)
        var delta = new Vector3(
            (newStrow.X - oldStrow.X) / FixedPoint.GS_FIXED_POINT_8,
            (newStrow.Y - oldStrow.Y) / FixedPoint.GS_FIXED_POINT_8,
            (newStrow.Z - oldStrow.Z) / FixedPoint.GS_FIXED_POINT_8);

        // Group BBoxes are in combined-transform space: (vertex + STROW/16) * combined_upper3x3
        // A STROW delta shifts them by: delta * combined_upper3x3 (translation-free transform)
        var combined3x3 = new Matrix4x4(
            combinedMatrix.M11, combinedMatrix.M12, combinedMatrix.M13, 0,
            combinedMatrix.M21, combinedMatrix.M22, combinedMatrix.M23, 0,
            combinedMatrix.M31, combinedMatrix.M32, combinedMatrix.M33, 0,
            0, 0, 0, 1);
        var bboxDelta = Vector3.Transform(delta, combined3x3);

        var bytes = new byte[16];
        BitConverter.TryWriteBytes(bytes.AsSpan(0), newStrow.X);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), newStrow.Y);
        BitConverter.TryWriteBytes(bytes.AsSpan(8), newStrow.Z);
        BitConverter.TryWriteBytes(bytes.AsSpan(12), newStrow.W);

        foreach (var part in MeshData.Parts)
        {
            foreach (var group in part.Groups)
            {
                for (int primIdx = 0; primIdx < group.Primitives.Length; primIdx++)
                {
                    var prim = group.Primitives[primIdx];
                    if (prim.m_uID != 0x1D) continue;

                    // Update or create STROW blocks
                    if (prim.StrowBlocks != null && prim.StrowBlocks.Count > 0)
                    {
                        for (int i = 0; i < prim.StrowBlocks.Count; i++)
                            prim.StrowBlocks[i] = (byte[])bytes.Clone();
                    }
                    else
                    {
                        // Create STROW block for static prims that don't have one yet.
                        // Marshal reads StrowBlocks[0] for the STROW values; one entry suffices.
                        prim.StrowBlocks = new List<byte[]> { (byte[])bytes.Clone() };
                    }

                    // Shift VIF boundary blocks (per-chunk cull spheres)
                    // VIF boundary space = vertex + STROW/16, so shift by model-local delta
                    if (prim.VifBoundaryBlocks != null)
                    {
                        foreach (var block in prim.VifBoundaryBlocks)
                        {
                            float cx = BitConverter.ToSingle(block, 0) + delta.X;
                            float cy = BitConverter.ToSingle(block, 4) + delta.Y;
                            float cz = BitConverter.ToSingle(block, 8) + delta.Z;
                            BitConverter.TryWriteBytes(block.AsSpan(0), cx);
                            BitConverter.TryWriteBytes(block.AsSpan(4), cy);
                            BitConverter.TryWriteBytes(block.AsSpan(8), cz);
                        }
                    }

                    // Shift group-level bounding box
                    // BBox space = (vertex + STROW/16) * combined_upper3x3
                    if (group.HasBbox && primIdx < group.BoundingBoxes.Length)
                    {
                        ref var bbox = ref group.BoundingBoxes[primIdx];
                        bbox.Pos += bboxDelta;
                    }
                }
            }
        }
        GeometryDirty = true;
    }

    private static void LogMeshData(Mesh meshData)
    {
        var flagsDescription = meshData.Flags switch
        {
            0x00 => "GUI",
            0x08 => "unknown_0x08",
            0x10 => "static",
            0x12 => "unknown_0x12",
            0x14 => "unknown_0x14",
            0x18 => "unknown_0x18",
            0x24 => "dynamic",
            0x25 => "dynamic_0x25",
            0x26 => "dynamic_0x26",
            _ => "unknown"
        };

        // Header
        var header = new
        {
            magic = $"0x{meshData.Magic:X8}",
            commentOffset = $"0x{meshData.CommentOffset:X}",
            partsCount = meshData.PartsCount,
            flags = $"0x{meshData.Flags:X2}",
            flagsDescription,
            skeletonJointsCount = meshData.SkeletonJointsCount,
            blendJointsCount = meshData.BlendJointsCount,
            baseBoneIndex = meshData.BaseBoneIndex,
            rootJointName = meshData.RootJointName,
            vectorsCount = meshData.VectorsCount,
            totalTriangles = meshData.TotalTriangles,
            totalVertices = meshData.TotalVertices,
            totalStrips = meshData.TotalStrips,
            pad1c = $"0x{meshData.Pad1c:X8}",
            pad24 = $"0x{meshData.Pad24:X8}",
            unk30 = $"0x{meshData.Unk30:X8}"
        };

        // CullSphere vectors: BVH tree (bit 0x10) or per-animation spheres
        var vectors = meshData.Vectors.Select((v, i) => new
        {
            index = i,
            partIndex = v.PartIndex,
            instanceIndex = v.InstanceIndex,
            values = new[] { Math.Round(v.Radius, 4), Math.Round(v.X, 4), Math.Round(v.Y, 4), Math.Round(v.Z, 4) }
        }).ToArray();

        // Blend joints
        var blendJoints = meshData.BlendJoints.Select((bj, i) => new
        {
            index = i,
            jointCount = bj.JointIds.Length,
            jointIds = bj.JointIds,
            weights = bj.Weights.Select(w => Math.Round(w, 4)).ToArray()
        }).ToArray();

        // Parts with full detail
        var parts = meshData.Parts.Select((part, partIdx) => new
        {
            index = partIdx,
            jointId = part.JointId,
            numParents = part._uNumParents,
            groupsCount = part.Groups.Length,
            groups = part.Groups.Select((group, groupIdx) => new
            {
                index = groupIdx,
                maxZ = Math.Round(group._fMaxZ, 4),
                primitiveCount = group._uNumPrims,
                flags = $"0x{group._uFlags:X4}",
                hasBbox = group.HasBbox,
                bboxes = group.HasBbox ? group.BoundingBoxes.Select(bb => new
                {
                    pos = new[] { Math.Round(bb.Pos.X, 4), Math.Round(bb.Pos.Y, 4), Math.Round(bb.Pos.Z, 4) },
                    size = Math.Round(bb.Size, 4)
                }).ToArray() : null,
                primitives = group.Primitives.Select((prim, primIdx) => new
                {
                    index = primIdx,
                    type = $"0x{prim.m_uID:X4}",
                    typeDescription = prim.m_uID == 0x1D ? "static" : (prim.m_uID == 0x0E ? "dynamic" : "unknown"),
                    materialId = prim._uMaterialID,
                    vertexCount = prim._uNumVertices,
                    stripCount = prim._uNumStrips,
                    indexCount = prim.Indices.Length,
                    transformCount = prim._uNumTransforms,
                    instanceCount = prim._uNumInstances,
                    flags = $"0x{prim._Flags:X8}",
                    flagsMask = $"0x{prim._FlagsMask:X8}",
                    useInvertedMatrix = prim.UseInvertedMatrix,
                    chunkSets = prim._uNumChunkSets,
                    chunksPerVU1Buff = prim._uChunksPerVU1Buff,
                    nextFreeVuBufferId = prim._uNextFreeVuBufferId,
                    dmaChunks = prim._uNumDMAChunks,
                    jointMaps = prim.JointMaps.Select((jm, instIdx) => new
                    {
                        instance = instIdx,
                        joints = jm
                    }).ToArray(),
                    stageToUVMapping = new[]
                    {
                        prim.StageToUVLayerMapping[0],
                        prim.StageToUVLayerMapping[1],
                        prim.StageToUVLayerMapping[2],
                        prim.StageToUVLayerMapping[3]
                    },
                    parsedVertices = prim.Vertices.Length,
                    parsedNormals = prim.Normals.Length,
                    uvLayers = prim.UVs.Length,
                    colorLayers = prim.Colors.Length,
                    vifData = new
                    {
                        metadataBlockCount = prim.VifMetadataBlocks?.Count ?? 0,
                        metadataBlocks = prim.VifMetadataBlocks?.Select(b =>
                            $"0x{BitConverter.ToUInt32(b, 0):X8} 0x{BitConverter.ToUInt32(b, 4):X8} 0x{BitConverter.ToUInt32(b, 8):X8} 0x{BitConverter.ToUInt32(b, 12):X8}"
                        ).ToArray(),
                        boundaryBlockCount = prim.VifBoundaryBlocks?.Count ?? 0,
                        boundaryBlocks = prim.VifBoundaryBlocks?.Select(b => new
                        {
                            hex = $"0x{BitConverter.ToUInt32(b, 0):X8} 0x{BitConverter.ToUInt32(b, 4):X8} 0x{BitConverter.ToUInt32(b, 8):X8} 0x{BitConverter.ToUInt32(b, 12):X8}",
                            floats = new[]
                            {
                                Math.Round(BitConverter.ToSingle(b, 0), 4),
                                Math.Round(BitConverter.ToSingle(b, 4), 4),
                                Math.Round(BitConverter.ToSingle(b, 8), 4),
                                Math.Round(BitConverter.ToSingle(b, 12), 4)
                            }
                        }).ToArray()
                    },
                    strowData = new
                    {
                        blockCount = prim.StrowBlocks?.Count ?? 0,
                        blocks = prim.StrowBlocks?.Select(b => new
                        {
                            hex = $"0x{BitConverter.ToUInt32(b, 0):X8} 0x{BitConverter.ToUInt32(b, 4):X8} 0x{BitConverter.ToUInt32(b, 8):X8} 0x{BitConverter.ToUInt32(b, 12):X8}",
                            int32s = new[]
                            {
                                BitConverter.ToInt32(b, 0),
                                BitConverter.ToInt32(b, 4),
                                BitConverter.ToInt32(b, 8),
                                BitConverter.ToInt32(b, 12)
                            }
                        }).ToArray(),
                        allSame = prim.StrowBlocks != null && prim.StrowBlocks.Count > 1
                            && prim.StrowBlocks.All(b => b.SequenceEqual(prim.StrowBlocks[0]))
                    }
                }).ToArray(),
                strowSummary = new
                {
                    allPrimsHaveStrow = group.Primitives.All(p => p.StrowBlocks != null && p.StrowBlocks.Count > 0),
                    noPrimsHaveStrow = group.Primitives.All(p => p.StrowBlocks == null || p.StrowBlocks.Count == 0),
                    mixedStrow = group.Primitives.Any(p => p.StrowBlocks != null && p.StrowBlocks.Count > 0)
                        && group.Primitives.Any(p => p.StrowBlocks == null || p.StrowBlocks.Count == 0),
                    primTypes = group.Primitives.Select(p => $"0x{p.m_uID:X4}").Distinct().ToArray()
                }
            }).ToArray(),
            strowSummary = new
            {
                allPrimsHaveStrow = part.Groups.SelectMany(g => g.Primitives).All(p => p.StrowBlocks != null && p.StrowBlocks.Count > 0),
                noPrimsHaveStrow = part.Groups.SelectMany(g => g.Primitives).All(p => p.StrowBlocks == null || p.StrowBlocks.Count == 0),
                mixedStrow = part.Groups.SelectMany(g => g.Primitives).Any(p => p.StrowBlocks != null && p.StrowBlocks.Count > 0)
                    && part.Groups.SelectMany(g => g.Primitives).Any(p => p.StrowBlocks == null || p.StrowBlocks.Count == 0)
            }
        }).ToArray();

        // Statistics
        var totalVertices = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).Sum(pr => pr.Vertices.Length);
        var totalIndices = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).Sum(pr => pr.Indices.Length);
        var totalPrimitives = meshData.Parts.SelectMany(p => p.Groups).Sum(g => g.Primitives.Length);
        var totalInstances = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).Sum(pr => (int)pr._uNumInstances);
        var uvLayerCounts = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).Select(pr => pr.UVs.Length).Distinct().ToArray();
        var colorLayerCounts = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).Select(pr => pr.Colors.Length).Distinct().ToArray();
        var hasStitching = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).Any(pr => pr.Vertices.Any(v => v.IsStitch));

        var allPrims = meshData.Parts.SelectMany(p => p.Groups).SelectMany(g => g.Primitives).ToArray();
        var primsWithStrow = allPrims.Where(pr => pr.StrowBlocks != null && pr.StrowBlocks.Count > 0).ToArray();
        var primsWithoutStrow = allPrims.Where(pr => pr.StrowBlocks == null || pr.StrowBlocks.Count == 0).ToArray();
        var allStrowValues = primsWithStrow
            .SelectMany(pr => pr.StrowBlocks!)
            .Select(b => $"0x{BitConverter.ToUInt32(b, 0):X8} 0x{BitConverter.ToUInt32(b, 4):X8} 0x{BitConverter.ToUInt32(b, 8):X8} 0x{BitConverter.ToUInt32(b, 12):X8}")
            .ToArray();

        var statistics = new
        {
            totalVertices,
            totalTriangles = totalIndices / 3,
            totalPrimitives,
            totalInstances,
            uvLayerCounts,
            colorLayerCounts,
            hasStitching,
            strowAnalysis = new
            {
                totalPrimsWithStrow = primsWithStrow.Length,
                totalPrimsWithoutStrow = primsWithoutStrow.Length,
                staticPrimsWithStrow = primsWithStrow.Count(p => p.m_uID == 0x1D),
                staticPrimsWithoutStrow = primsWithoutStrow.Count(p => p.m_uID == 0x1D),
                dynamicPrimsWithStrow = primsWithStrow.Count(p => p.m_uID == 0x0E),
                dynamicPrimsWithoutStrow = primsWithoutStrow.Count(p => p.m_uID == 0x0E),
                allStrowValuesIdentical = allStrowValues.Length > 0 && allStrowValues.Distinct().Count() == 1,
                uniqueStrowValues = allStrowValues.Distinct().ToArray()
            }
        };

        ParseLog.WriteYaml("data.yaml", new
        {
            header,
            vectors,
            blendJoints,
            parts,
            customAttributes = meshData.CustomAttributes,
            isReflectionOnly = meshData.IsReflectionOnly,
            statistics
        });
    }
}
