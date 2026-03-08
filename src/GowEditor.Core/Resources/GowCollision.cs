using System.Numerics;
using System.Text;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowCollision : Resource
{
    public const uint COLLISION_MAGIC = 0x00000011;

    public string ShapeName { get; set; } = "";
    public ICollisionShape? Shape { get; set; }

    public static GowCollision CreateFromWad(WadImportContext ctx)
    {
        var bs = new BufStack(ctx.Data, "collision");
        var collision = Parse(bs);

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(bs);
            LogCollisionData(collision);
        }

        collision.Metadata.Type = "GowCollision";
        return collision;
    }

    public static GowCollision Parse(BufStack bs)
    {
        var collision = new GowCollision();

        var header = bs.ReadBytes(0, 16);
        var shapeSignatures = new[]
        {
            (Offset: 8, Name: "BallHull"),
            (Offset: 4, Name: "SheetHdr"),
            (Offset: 4, Name: "mCDbgHdr")
        };

        foreach (var (offset, name) in shapeSignatures)
        {
            var sig = System.Text.Encoding.ASCII.GetString(header, offset, Math.Min(8, header.Length - offset));
            if (sig.StartsWith(name))
            {
                collision.ShapeName = name;
                break;
            }
        }

        bs.SetName(collision.ShapeName);

        collision.Shape = collision.ShapeName switch
        {
            "SheetHdr" => CollisionRibSheet.Parse(bs),
            "BallHull" => CollisionBallHull.Parse(bs),
            "mCDbgHdr" => CollisionDbgHdr.Parse(bs),
            _ => throw new Exception($"Unknown collision shape type: {collision.ShapeName}")
        };

        return collision;
    }

    public byte[] Marshal()
    {
        return Shape switch
        {
            CollisionBallHull bh => bh.Marshal(),
            CollisionRibSheet rs => rs.Marshal(),
            CollisionDbgHdr dh => dh.Marshal(),
            _ => throw new NotSupportedException($"Marshal not implemented for collision shape type: {ShapeName}")
        };
    }

    private static void LogCollisionData(GowCollision collision)
    {
        var data = new Dictionary<string, object>
        {
            ["shapeType"] = collision.ShapeName
        };

        if (collision.Shape is CollisionRibSheet ribSheet)
        {
            data["ribSheet"] = new
            {
                atrVersion = $"0x{ribSheet.AtrVersion:X8}",
                sheetVersion = $"0x{ribSheet.SheetVersion:X8}",
                height = ribSheet.Height,
                firstLeafDepth = ribSheet.FirstLeafDepth,
                numLeaves = ribSheet.NumLeaves,
                numTotalLeafPrims = ribSheet.NumTotalLeafPrims,
                maxLeafPrims = ribSheet.MaxLeafPrims,
                sizeofPropMat = ribSheet.SizeofPropMat,
                sizeofPropMatEntry = ribSheet.SizeofPropMatEntry,
                numTotalOccluders = ribSheet.NumTotalOccluders,
                levelBBox = new[]
                {
                    new[] { ribSheet.LevelBBox[0].X, ribSheet.LevelBBox[0].Y, ribSheet.LevelBBox[0].Z, ribSheet.LevelBBox[0].W },
                    new[] { ribSheet.LevelBBox[1].X, ribSheet.LevelBBox[1].Y, ribSheet.LevelBBox[1].Z, ribSheet.LevelBBox[1].W }
                },
                counts = new
                {
                    kdTreeNodes = ribSheet.KdTreeNodes.Length,
                    contextNames = ribSheet.ContextNames.Length,
                    materials = ribSheet.Materials.Length,
                    materialFields = ribSheet.MaterialFields.Length,
                    polygons = ribSheet.Polygons.Length,
                    triangles = ribSheet.Triangles.Length,
                    quads = ribSheet.Quads.Length,
                    vertices = ribSheet.Vertices.Length,
                    zones = ribSheet.Zones.Length
                },
                contextNames = ribSheet.ContextNames,
                materials = ribSheet.Materials.Select(m => new
                {
                    name = m.Name,
                    values = m.Values
                }).ToArray(),
                materialFields = ribSheet.MaterialFields.Select(f => new
                {
                    name = f.Name,
                    type = f.Type,
                    maxValue = f.MaxValue,
                    defaultValue = f.DefaultValue,
                    offsetBytes = f.OffsetBytes,
                    offsetBits = f.OffsetBits
                }).ToArray(),
                kdTreeSample = ribSheet.KdTreeNodes.Take(10).Select(n => new
                {
                    isPolygon = n.IsPolygon,
                    planeAxis = n.IsPolygon ? (byte?)null : n.PlaneAxis,
                    planeCoordinate = n.IsPolygon ? (float?)null : n.PlaneCoordinate,
                    planeSubNodeHigher = n.IsPolygon ? (ushort?)null : n.PlaneSubNodeHigher,
                    polygonIndex = n.IsPolygon ? n.PolygonIndex : (uint?)null,
                    polygonsCount = n.IsPolygon ? n.PolygonsCount : (ushort?)null
                }).ToArray(),
                triangleSample = ribSheet.Triangles.Take(5).Select(t => new
                {
                    flags = $"0x{t.Flags:X4}",
                    materialIndex = t.MaterialIndex,
                    indexes = t.Indexes
                }).ToArray(),
                quadSample = ribSheet.Quads.Take(5).Select(q => new
                {
                    flags = $"0x{q.Flags:X4}",
                    materialIndex = q.MaterialIndex,
                    indexes = q.Indexes
                }).ToArray(),
                vertexSample = ribSheet.Vertices.Take(5).Select(v => new[] { v.X, v.Y, v.Z }).ToArray(),
                zones = ribSheet.Zones.Select(z => new
                {
                    min = new[] { z.Min.X, z.Min.Y, z.Min.Z },
                    max = new[] { z.Max.X, z.Max.Y, z.Max.Z },
                    contextZoneRef = z.ContextZoneRef,
                    contextNames = z.ResolvedContextNames
                }).ToArray()
            };
        }
        else if (collision.Shape is CollisionBallHull ballHull)
        {
            data["ballHull"] = new
            {
                type = ballHull.Type.ToString(),
                typeValue = (uint)ballHull.Type,
                bSphere = new[] { ballHull.BSphere.X, ballHull.BSphere.Y, ballHull.BSphere.Z, ballHull.BSphere.W },
                bSphereJoint = ballHull.BSphereJoint,
                materialsCount = ballHull.MaterialsCount,
                materialSize = ballHull.MaterialSize,
                counts = new
                {
                    balls = ballHull.BallsCount,
                    meshes = ballHull.MeshesCount
                },
                offsets = ballHull.Offsets.Select(o => $"0x{o:X}").ToArray(),
                balls = ballHull.Balls.Select(b => new
                {
                    coord = new[] { b.Coord.X, b.Coord.Y, b.Coord.Z, b.Coord.W },
                    joint = b.Joint,
                    scriptMark = b.ScriptMark,
                    material = b.Material
                }).ToArray(),
                meshes = ballHull.Meshes.Select(m => new
                {
                    bBox = new[] { m.BBox.X, m.BBox.Y, m.BBox.Z, m.BBox.W },
                    joint = m.Joint,
                    scriptMark = m.ScriptMark,
                    planesCount = m.Planes.Length,
                    planes = m.Planes.Select(p => new[] { p.X, p.Y, p.Z, p.W }).ToArray(),
                    materials = m.Materials
                }).ToArray()
            };
        }
        else if (collision.Shape is CollisionDbgHdr dbgHdr)
        {
            data["dbgHdr"] = new
            {
                meshCount = dbgHdr.Meshes.Length,
                meshes = dbgHdr.Meshes.Select((m, i) => new
                {
                    index = i,
                    vertexCount = m.Vertices.Length,
                    indexCount = m.Indices.Length,
                    triangleCount = m.Indices.Length / 3,
                    vertexSample = m.Vertices.Take(3).Select(v => new[] { v.X, v.Y, v.Z, v.W }).ToArray()
                }).ToArray()
            };
        }

        ParseLog.WriteYaml("data.yaml", data);
    }
}

public interface ICollisionShape
{
    string ShapeType { get; }
}

public enum BallHullType : uint
{
    Object = 0,
    Camera = 1,
    Sensor = 2,
    SoundEmitter = 3
}

public class CollisionRibSheet : ICollisionShape
{
    public const int HEADER_SIZE = 0x90;

    public string ShapeType => "RibSheet";

    public uint AtrVersion { get; set; }
    public uint SheetVersion { get; set; }
    public Vector4[] LevelBBox { get; set; } = new Vector4[2];
    public ushort Height { get; set; }
    public ushort FirstLeafDepth { get; set; }
    public ushort NumLeaves { get; set; }
    public uint NumTotalLeafPrims { get; set; }
    public ushort MaxLeafPrims { get; set; }
    public ushort SizeofPropMat { get; set; }
    public ushort SizeofPropMatEntry { get; set; }
    public ushort NumTotalOccluders { get; set; }
    public ushort ContextZoneLookupCount { get; set; }
    public ushort Unused0x58 { get; set; }
    public byte[] Unk0x5E { get; set; } = new byte[6];

    public RibKDTreeNode[] KdTreeNodes { get; set; } = Array.Empty<RibKDTreeNode>();
    public ushort[] ContextZoneLookup { get; set; } = Array.Empty<ushort>();
    public string[] ContextNames { get; set; } = Array.Empty<string>();
    public RibMaterial[] Materials { get; set; } = Array.Empty<RibMaterial>();
    public RibMaterialField[] MaterialFields { get; set; } = Array.Empty<RibMaterialField>();
    public RibPolygon[] Polygons { get; set; } = Array.Empty<RibPolygon>();
    public RibTriangle[] Triangles { get; set; } = Array.Empty<RibTriangle>();
    public RibQuad[] Quads { get; set; } = Array.Empty<RibQuad>();
    public Vector3[] Vertices { get; set; } = Array.Empty<Vector3>();
    public byte[] OccludersData { get; set; } = Array.Empty<byte>();
    public RibZone[] Zones { get; set; } = Array.Empty<RibZone>();

    public static CollisionRibSheet Parse(BufStack bs)
    {
        var header = bs.SubBuf("header", 0, HEADER_SIZE);

        var numTotalNodes = header.ReadU16(0x3c);
        var numTotalLeafPrims = header.ReadU32(0x40);
        var numTotalTris = header.ReadU16(0x46);
        var numTotalQuads = header.ReadU16(0x48);
        var numTotalVerts = header.ReadU16(0x4a);
        var numTotalPropMats = header.ReadU16(0x50);
        var numTotalAtrEntries = header.ReadU16(0x52);
        var contextZoneLookupSize = header.ReadU16(0x56);
        var numContextNames = header.ReadU16(0x5a);
        var numZones = header.ReadU16(0x5c);

        var fileSize = header.ReadU32(0xc);

        var rib = new CollisionRibSheet
        {
            AtrVersion = header.ReadU32(0x10),
            SheetVersion = header.ReadU32(0x14),
            Height = header.ReadU16(0x38),
            FirstLeafDepth = header.ReadU16(0x3a),
            NumLeaves = header.ReadU16(0x3e),
            NumTotalLeafPrims = numTotalLeafPrims,
            MaxLeafPrims = header.ReadU16(0x44),
            SizeofPropMat = header.ReadU16(0x4c),
            SizeofPropMatEntry = header.ReadU16(0x4e),
            NumTotalOccluders = header.ReadU16(0x54),
            ContextZoneLookupCount = contextZoneLookupSize,
            Unused0x58 = header.ReadU16(0x58),
            Unk0x5E = header.ReadBytes(0x5e, 6)
        };

        rib.LevelBBox[0] = header.ReadVec4(0x18);
        rib.LevelBBox[1] = header.ReadVec4(0x28);

        if (rib.AtrVersion != 0x1f)
            throw new InvalidDataException($"Unexpected AtrVersion: 0x{rib.AtrVersion:X}");
        if (rib.SheetVersion != 0x02140201)
            throw new InvalidDataException($"Unexpected SheetVersion: 0x{rib.SheetVersion:X}");
        if (rib.Unused0x58 != 0)
            throw new InvalidDataException($"Unexpected Unused0x58: 0x{rib.Unused0x58:X}");

        var offsetKDTree = header.ReadU32(0x64);
        var offsetContextZoneLookup = header.ReadU32(0x68);
        var offsetContextNames = header.ReadU32(0x6c);
        var offsetPropMatArray = header.ReadU32(0x70);
        var offsetAtrEntryArray = header.ReadU32(0x74);
        var offsetLeafPrimArray = header.ReadU32(0x78);
        var offsetTriangleArray = header.ReadU32(0x7c);
        var offsetQuadArray = header.ReadU32(0x80);
        var offsetVertexArray = header.ReadU32(0x84);
        var offsetOccluders = header.ReadU32(0x88);
        var offsetZones = header.ReadU32(0x8c);

        rib.KdTreeNodes = ParseKDTreeNodes(bs, (int)offsetKDTree, (int)(offsetContextZoneLookup - offsetKDTree), numTotalNodes);
        rib.ContextZoneLookup = ParseContextZoneLookup(bs, (int)offsetContextZoneLookup, (int)(offsetContextNames - offsetContextZoneLookup));
        rib.ContextNames = ParseContextNames(bs, (int)offsetContextNames, (int)(offsetPropMatArray - offsetContextNames), numContextNames);
        rib.MaterialFields = ParseMaterialFields(bs, (int)offsetAtrEntryArray, (int)(offsetLeafPrimArray - offsetAtrEntryArray), numTotalAtrEntries);
        rib.Materials = ParseMaterials(bs, (int)offsetPropMatArray, (int)(offsetAtrEntryArray - offsetPropMatArray), numTotalPropMats, rib.MaterialFields);
        rib.Polygons = ParsePolygons(bs, (int)offsetLeafPrimArray, (int)(offsetTriangleArray - offsetLeafPrimArray), (int)numTotalLeafPrims);
        rib.Triangles = ParseTriangles(bs, (int)offsetTriangleArray, (int)(offsetQuadArray - offsetTriangleArray), numTotalTris);
        rib.Quads = ParseQuads(bs, (int)offsetQuadArray, (int)(offsetVertexArray - offsetQuadArray), numTotalQuads);
        rib.Vertices = ParseVertices(bs, (int)offsetVertexArray, (int)(offsetOccluders - offsetVertexArray), numTotalVerts);

        int occludersSize = (int)(offsetZones - offsetOccluders);
        if (occludersSize > 0)
            rib.OccludersData = bs.SubBuf("occluders", (int)offsetOccluders, occludersSize).ReadBytes(0, occludersSize);

        rib.Zones = ParseZones(bs, (int)offsetZones, (int)(fileSize - offsetZones), numZones);

        ResolveZoneContextNames(rib.Zones, rib.ContextZoneLookup, rib.ContextNames);

        return rib;
    }

    public byte[] Marshal()
    {
        int kdTreeSize = KdTreeNodes.Length * 8;
        int contextZoneLookupSize = ContextZoneLookup.Length * 2;
        int contextNamesSize = ContextNames.Length * 24;
        int propMatSize = Materials.Length * SizeofPropMat;
        int atrEntrySize = MaterialFields.Length * 0x4C;
        int leafPrimSize = Polygons.Length * 2;
        int triangleSize = Triangles.Length * 10;
        int quadSize = Quads.Length * 12;
        int vertexSize = Vertices.Length * 12;
        int occludersSize = OccludersData.Length;
        int zonesSize = Zones.Length * 0x1C;

        static uint Align4(uint v) => (v + 3u) & ~3u;
        uint offset = HEADER_SIZE;
        uint offKDTree = offset; offset = Align4(offset + (uint)kdTreeSize);
        uint offContextZoneLookup = offset; offset = Align4(offset + (uint)contextZoneLookupSize);
        uint offContextNames = offset; offset = Align4(offset + (uint)contextNamesSize);
        uint offPropMatArray = offset; offset = Align4(offset + (uint)propMatSize);
        uint offAtrEntryArray = offset; offset = Align4(offset + (uint)atrEntrySize);
        uint offLeafPrimArray = offset; offset = Align4(offset + (uint)leafPrimSize);
        uint offTriangleArray = offset; offset = Align4(offset + (uint)triangleSize);
        uint offQuadArray = offset; offset = Align4(offset + (uint)quadSize);
        uint offVertexArray = offset; offset = Align4(offset + (uint)vertexSize);
        uint offOccluders = offset; offset = Align4(offset + (uint)occludersSize);
        uint offZones = offset; offset = Align4(offset + (uint)zonesSize);
        uint fileSize = offset;

        var data = new byte[fileSize];
        using var ms = new MemoryStream(data);
        using var bw = new BinaryWriter(ms);

        // Header (0x90 bytes)
        bw.Write(GowCollision.COLLISION_MAGIC); // 0x00
        bw.Write(Encoding.ASCII.GetBytes("SheetHdr")); // 0x04 (8 bytes)
        bw.Write(fileSize);          // 0x0C
        bw.Write(AtrVersion);        // 0x10
        bw.Write(SheetVersion);      // 0x14
        bw.Write(LevelBBox[0].X); bw.Write(LevelBBox[0].Y); bw.Write(LevelBBox[0].Z); bw.Write(LevelBBox[0].W); // 0x18
        bw.Write(LevelBBox[1].X); bw.Write(LevelBBox[1].Y); bw.Write(LevelBBox[1].Z); bw.Write(LevelBBox[1].W); // 0x28
        bw.Write(Height);            // 0x38
        bw.Write(FirstLeafDepth);    // 0x3A
        bw.Write((ushort)KdTreeNodes.Length); // 0x3C
        bw.Write(NumLeaves);         // 0x3E
        bw.Write(NumTotalLeafPrims); // 0x40
        bw.Write(MaxLeafPrims);      // 0x44
        bw.Write((ushort)Triangles.Length);  // 0x46
        bw.Write((ushort)Quads.Length);      // 0x48
        bw.Write((ushort)Vertices.Length);   // 0x4A
        bw.Write(SizeofPropMat);     // 0x4C
        bw.Write(SizeofPropMatEntry);// 0x4E
        bw.Write((ushort)Materials.Length);       // 0x50
        bw.Write((ushort)MaterialFields.Length);  // 0x52
        bw.Write(NumTotalOccluders); // 0x54
        bw.Write(ContextZoneLookupCount); // 0x56
        bw.Write(Unused0x58);        // 0x58
        bw.Write((ushort)ContextNames.Length); // 0x5A
        bw.Write((ushort)Zones.Length);        // 0x5C
        bw.Write(Unk0x5E);          // 0x5E (6 bytes)
        bw.Write(offKDTree);         // 0x64
        bw.Write(offContextZoneLookup); // 0x68
        bw.Write(offContextNames);   // 0x6C
        bw.Write(offPropMatArray);   // 0x70
        bw.Write(offAtrEntryArray);  // 0x74
        bw.Write(offLeafPrimArray);  // 0x78
        bw.Write(offTriangleArray);  // 0x7C
        bw.Write(offQuadArray);      // 0x80
        bw.Write(offVertexArray);    // 0x84
        bw.Write(offOccluders);      // 0x88
        bw.Write(offZones);          // 0x8C

        // KdTree (8 bytes per node)
        ms.Position = offKDTree;
        foreach (var node in KdTreeNodes)
        {
            if (node.IsPolygon)
            {
                uint flag = 1u | ((node.PolygonIndex & 0xFF_FFFFu) << 1) | ((uint)node.PolygonFlag << 25);
                bw.Write(flag);
                bw.Write(node.PolygonsCount);
                bw.Write(node.PolygonUnk0x6);
            }
            else
            {
                bw.Write(node.PlaneFlagLow);
                bw.Write(node.PlaneSubNodeHigher);
                bw.Write(node.PlaneCoordinate);
            }
        }

        // ContextZoneLookup (2 bytes per entry)
        ms.Position = offContextZoneLookup;
        foreach (var val in ContextZoneLookup)
            bw.Write(val);

        // ContextNames (24 bytes per name)
        ms.Position = offContextNames;
        foreach (var name in ContextNames)
        {
            var nameBytes = new byte[24];
            var src = Encoding.ASCII.GetBytes(name);
            Array.Copy(src, nameBytes, Math.Min(src.Length, 24));
            bw.Write(nameBytes);
        }

        // PropMatArray (reconstruct from parsed fields)
        ms.Position = offPropMatArray;
        foreach (var mat in Materials)
        {
            var nameBytes = new byte[24];
            var nameSrc = Encoding.ASCII.GetBytes(mat.Name);
            Array.Copy(nameSrc, nameBytes, Math.Min(nameSrc.Length, 24));
            bw.Write(nameBytes);

            int valuesSize = SizeofPropMat - 24;
            var valBuf = new byte[valuesSize];
            foreach (var field in MaterialFields)
            {
                if (!mat.Values.TryGetValue(field.Name, out var value))
                    continue;
                int off = (int)field.OffsetBytes;
                switch (field.Type)
                {
                    case 0: // u32
                        BitConverter.TryWriteBytes(valBuf.AsSpan(off), Convert.ToUInt32(value));
                        break;
                    case 1: // f32
                        BitConverter.TryWriteBytes(valBuf.AsSpan(off), Convert.ToSingle(value));
                        break;
                    case 2: // bitfield
                    {
                        int bitShift = (int)(field.OffsetBits - 8 * field.OffsetBytes);
                        uint existing = BitConverter.ToUInt32(valBuf, off);
                        uint bit = Convert.ToUInt32(value) & 1;
                        existing = (existing & ~(1u << bitShift)) | (bit << bitShift);
                        BitConverter.TryWriteBytes(valBuf.AsSpan(off), existing);
                        break;
                    }
                }
            }
            bw.Write(valBuf);
        }

        // AtrEntryArray (0x4C bytes per field)
        ms.Position = offAtrEntryArray;
        foreach (var field in MaterialFields)
        {
            var nameBytes = new byte[32];
            var src = Encoding.ASCII.GetBytes(field.Name);
            Array.Copy(src, nameBytes, Math.Min(src.Length, 32));
            bw.Write(nameBytes);
            bw.Write(field.Type);
            bw.Write(field.Unk0x24);
            bw.Write(field.MaxValue);
            bw.Write(field.DefaultValue);
            bw.Write(field.Unk0x30);
            bw.Write(field.Unk0x34);
            bw.Write(field.Unk0x38);
            bw.Write(field.Unk0x3a);
            bw.Write(field.OffsetBytes);
            bw.Write(field.IsBitField1);
            bw.Write(field.OffsetBits);
            bw.Write(field.IsBitField2);
        }

        // LeafPrimArray (2 bytes per polygon)
        ms.Position = offLeafPrimArray;
        foreach (var poly in Polygons)
        {
            ushort val = (ushort)((poly.QuadOrTriangleIndex << 1) | (poly.IsQuad ? 1 : 0));
            bw.Write(val);
        }

        // TriangleArray (10 bytes per triangle)
        ms.Position = offTriangleArray;
        foreach (var tri in Triangles)
        {
            bw.Write(tri.Flags);
            bw.Write(tri.MaterialIndex);
            bw.Write(tri.Indexes[0]);
            bw.Write(tri.Indexes[1]);
            bw.Write(tri.Indexes[2]);
        }

        // QuadArray (12 bytes per quad)
        ms.Position = offQuadArray;
        foreach (var quad in Quads)
        {
            bw.Write(quad.Flags);
            bw.Write(quad.MaterialIndex);
            bw.Write(quad.Indexes[0]);
            bw.Write(quad.Indexes[1]);
            bw.Write(quad.Indexes[2]);
            bw.Write(quad.Indexes[3]);
        }

        // VertexArray (12 bytes per vertex)
        ms.Position = offVertexArray;
        foreach (var vert in Vertices)
        {
            bw.Write(vert.X);
            bw.Write(vert.Y);
            bw.Write(vert.Z);
        }

        // OccludersData (raw bytes)
        ms.Position = offOccluders;
        if (OccludersData.Length > 0)
            bw.Write(OccludersData);

        // Zones (0x1C bytes per zone)
        ms.Position = offZones;
        foreach (var zone in Zones)
        {
            bw.Write(zone.Min.X);
            bw.Write(zone.Min.Y);
            bw.Write(zone.Min.Z);
            bw.Write(zone.Max.X);
            bw.Write(zone.Max.Y);
            bw.Write(zone.Max.Z);
            bw.Write(zone.ContextZoneRef);
        }

        return data;
    }

    private static RibKDTreeNode[] ParseKDTreeNodes(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibKDTreeNode>();

        var nodes = new RibKDTreeNode[count];
        var nodeBuf = bs.SubBuf("kdtree", offset, size);

        for (int i = 0; i < count; i++)
        {
            int off = i * 8;
            var node = new RibKDTreeNode();
            var flag = nodeBuf.ReadU32(off);

            node.IsPolygon = (flag & 1) != 0;

            if (node.IsPolygon)
            {
                node.PolygonIndex = (flag >> 1) & 0xFF_FFFF;
                node.PolygonFlag = (byte)((flag >> 1) >> 24);
                node.PolygonsCount = nodeBuf.ReadU16(off + 4);
                node.PolygonUnk0x6 = nodeBuf.ReadU16(off + 6);
            }
            else
            {
                node.PlaneFlagLow = (ushort)(flag & 0xFFFF);
                node.PlaneAxis = (byte)((flag >> 1) & 3);
                node.PlaneSubNodeHigher = nodeBuf.ReadU16(off + 2);
                node.PlaneCoordinate = nodeBuf.ReadF32(off + 4);
            }

            nodes[i] = node;
        }

        return nodes;
    }

    private static string[] ParseContextNames(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<string>();

        var names = new string[count];
        var nameBuf = bs.SubBuf("contextNames", offset, size);

        for (int i = 0; i < count; i++)
        {
            names[i] = nameBuf.ReadString(24);
        }

        return names;
    }

    private static RibMaterialField[] ParseMaterialFields(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibMaterialField>();

        var fields = new RibMaterialField[count];
        var fieldBuf = bs.SubBuf("materialFields", offset, size);

        for (int i = 0; i < count; i++)
        {
            int off = i * 0x4c;
            var elemBuf = fieldBuf.SubBuf($"field{i}", off, 0x4c);
            fields[i] = new RibMaterialField
            {
                Name = elemBuf.ReadString(32),
                Type = elemBuf.ReadU32(),
                Unk0x24 = elemBuf.ReadU32(),
                MaxValue = elemBuf.ReadU32(),
                DefaultValue = elemBuf.ReadU32(),
                Unk0x30 = elemBuf.ReadU32(),
                Unk0x34 = elemBuf.ReadU32(),
                Unk0x38 = elemBuf.ReadU16(),
                Unk0x3a = elemBuf.ReadU16(),
                OffsetBytes = elemBuf.ReadU32(),
                IsBitField1 = elemBuf.ReadU32(),
                OffsetBits = elemBuf.ReadU32(),
                IsBitField2 = elemBuf.ReadU32()
            };
        }

        return fields;
    }

    private static RibMaterial[] ParseMaterials(BufStack bs, int offset, int size, int count, RibMaterialField[] fields)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibMaterial>();

        int elemSize = size / count;
        var materials = new RibMaterial[count];
        var matBuf = bs.SubBuf("materials", offset, size);

        for (int i = 0; i < count; i++)
        {
            int baseOff = i * elemSize;
            var elemBuf = matBuf.SubBuf($"mat{i}", baseOff, elemSize);
            var mat = new RibMaterial
            {
                Name = elemBuf.ReadString(24),
                Values = new Dictionary<string, object>()
            };

            var valuesBuf = elemBuf.SubBuf($"values", 0x18, elemSize - 0x18);
            foreach (var field in fields)
            {
                object value = field.Type switch
                {
                    0 => valuesBuf.ReadU32((int)field.OffsetBytes),
                    1 => valuesBuf.ReadF32((int)field.OffsetBytes),
                    2 => (valuesBuf.ReadU32((int)field.OffsetBytes) >> (int)(field.OffsetBits - 0x8 * field.OffsetBytes)) & 1,
                    _ => 0u
                };
                mat.Values[field.Name] = value;
            }

            materials[i] = mat;
        }

        return materials;
    }

    private static RibPolygon[] ParsePolygons(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibPolygon>();

        var polygons = new RibPolygon[count];
        var polyBuf = bs.SubBuf("polygons", offset, size);

        for (int i = 0; i < count; i++)
        {
            var data = polyBuf.ReadU16(i * 2);
            polygons[i] = new RibPolygon
            {
                IsQuad = (data & 1) != 0,
                QuadOrTriangleIndex = (ushort)(data >> 1)
            };
        }

        return polygons;
    }

    private static RibTriangle[] ParseTriangles(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibTriangle>();

        var triangles = new RibTriangle[count];
        var triBuf = bs.SubBuf("triangles", offset, size);

        for (int i = 0; i < count; i++)
        {
            int off = i * 10;
            triangles[i] = new RibTriangle
            {
                Flags = triBuf.ReadU16(off),
                MaterialIndex = triBuf.ReadU16(off + 2),
                Indexes = new[] { triBuf.ReadU16(off + 4), triBuf.ReadU16(off + 6), triBuf.ReadU16(off + 8) }
            };
        }

        return triangles;
    }

    private static RibQuad[] ParseQuads(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibQuad>();

        var quads = new RibQuad[count];
        var quadBuf = bs.SubBuf("quads", offset, size);

        for (int i = 0; i < count; i++)
        {
            int off = i * 12;
            quads[i] = new RibQuad
            {
                Flags = quadBuf.ReadU16(off),
                MaterialIndex = quadBuf.ReadU16(off + 2),
                Indexes = new[] { quadBuf.ReadU16(off + 4), quadBuf.ReadU16(off + 6), quadBuf.ReadU16(off + 8), quadBuf.ReadU16(off + 10) }
            };
        }

        return quads;
    }

    private static Vector3[] ParseVertices(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<Vector3>();

        var vertices = new Vector3[count];
        var vertBuf = bs.SubBuf("vertices", offset, size);

        for (int i = 0; i < count; i++)
        {
            int off = i * 12;
            vertices[i] = new Vector3(
                vertBuf.ReadF32(off),
                vertBuf.ReadF32(off + 4),
                vertBuf.ReadF32(off + 8)
            );
        }

        return vertices;
    }

    private static RibZone[] ParseZones(BufStack bs, int offset, int size, int count)
    {
        if (count == 0 || size == 0)
            return Array.Empty<RibZone>();

        var zones = new RibZone[count];
        var zoneBuf = bs.SubBuf("zones", offset, size);

        for (int i = 0; i < count; i++)
        {
            int off = i * 0x1c;
            zones[i] = new RibZone
            {
                Min = new Vector3(zoneBuf.ReadF32(off), zoneBuf.ReadF32(off + 4), zoneBuf.ReadF32(off + 8)),
                Max = new Vector3(zoneBuf.ReadF32(off + 12), zoneBuf.ReadF32(off + 16), zoneBuf.ReadF32(off + 20)),
                ContextZoneRef = zoneBuf.ReadU32(off + 0x18)
            };
        }

        return zones;
    }

    private static ushort[] ParseContextZoneLookup(BufStack bs, int offset, int size)
    {
        if (size == 0)
            return Array.Empty<ushort>();

        var buf = bs.SubBuf("contextZoneLookup", offset, size);
        var count = size / 2;
        var ints = new ushort[count];
        for (int i = 0; i < count; i++)
            ints[i] = buf.ReadU16(i * 2);
        return ints;
    }

    private static void ResolveZoneContextNames(RibZone[] zones, ushort[] lookup, string[] contextNames)
    {
        if (lookup.Length == 0 || contextNames.Length == 0)
            return;

        foreach (var zone in zones)
        {
            int pos = (int)zone.ContextZoneRef;
            if (pos >= lookup.Length) continue;

            var names = new List<string>();

            if (lookup[pos] != 0) continue;
            pos++;
            if (pos >= lookup.Length) continue;

            int groupCount = lookup[pos];
            pos++;

            for (int g = 0; g < groupCount && pos < lookup.Length; g++)
            {
                pos++; // skip key (slot 0-7)
                if (pos >= lookup.Length) break;
                int entryCount = lookup[pos];
                pos++;

                for (int e = 0; e < entryCount && pos < lookup.Length; e++)
                {
                    int nameIdx = lookup[pos];
                    pos++;
                    if (nameIdx < contextNames.Length)
                        names.Add(contextNames[nameIdx]);
                }
            }

            zone.ResolvedContextNames = names.ToArray();
        }
    }
}

public class RibKDTreeNode
{
    public bool IsPolygon { get; set; }

    public float PlaneCoordinate { get; set; }
    public byte PlaneAxis { get; set; }
    public ushort PlaneFlagLow { get; set; }
    public ushort PlaneSubNodeHigher { get; set; }

    public uint PolygonIndex { get; set; }
    public byte PolygonFlag { get; set; }
    public ushort PolygonsCount { get; set; }
    public ushort PolygonUnk0x6 { get; set; }
}

public class RibMaterial
{
    public string Name { get; set; } = "";
    public Dictionary<string, object> Values { get; set; } = new();
    public Vector4 EditorColor { get; set; }
    public string EditorMaterial { get; set; } = "";
}

public class RibMaterialField
{
    public string Name { get; set; } = "";
    public uint Type { get; set; }
    public uint Unk0x24 { get; set; }
    public uint MaxValue { get; set; }
    public uint DefaultValue { get; set; }
    public uint Unk0x30 { get; set; }
    public uint Unk0x34 { get; set; }
    public ushort Unk0x38 { get; set; }
    public ushort Unk0x3a { get; set; }
    public uint OffsetBytes { get; set; }
    public uint IsBitField1 { get; set; }
    public uint OffsetBits { get; set; }
    public uint IsBitField2 { get; set; }
}

public class RibPolygon
{
    public bool IsQuad { get; set; }
    public ushort QuadOrTriangleIndex { get; set; }
}

public class RibTriangle
{
    public ushort Flags { get; set; }
    public ushort MaterialIndex { get; set; }
    public ushort[] Indexes { get; set; } = new ushort[3];
}

public class RibQuad
{
    public ushort Flags { get; set; }
    public ushort MaterialIndex { get; set; }
    public ushort[] Indexes { get; set; } = new ushort[4];
}

public class RibZone
{
    public Vector3 Min { get; set; }
    public Vector3 Max { get; set; }
    public uint ContextZoneRef { get; set; }
    public string[] ResolvedContextNames { get; set; } = Array.Empty<string>();
}

public class CollisionBallHull : ICollisionShape
{
    public const int HEADER_SIZE = 0x68;

    public string ShapeType => "BallHull";

    public BallHullType Type { get; set; }
    public uint BallsCount { get; set; }
    public uint MeshesCount { get; set; }
    public Vector4 BSphere { get; set; }
    public uint BSphereJoint { get; set; }
    public uint Unk0x30 { get; set; }
    public uint MaterialsCount { get; set; }
    public uint MaterialSize { get; set; }
    public uint[] Offsets { get; set; } = new uint[11];

    public byte[] MaterialsData { get; set; } = Array.Empty<byte>();

    public BallHullBall[] Balls { get; set; } = Array.Empty<BallHullBall>();
    public BallHullMesh[] Meshes { get; set; } = Array.Empty<BallHullMesh>();
    public byte[] Marshal()
    {
        int ballsCount = Balls.Length;
        int meshesCount = Meshes.Length;
        int totalPlanes = 0;
        for (int i = 0; i < meshesCount; i++)
            totalPlanes += Meshes[i].Planes.Length;

        // Calculate section sizes
        int sec0Size = (int)(MaterialsCount * MaterialSize); // materials data
        int sec1Size = ballsCount;           // ball joint IDs
        int sec2Size = ballsCount;           // ball scriptMarks
        int sec3Size = ballsCount;           // ball material indices
        int sec4Size = ballsCount * 16;      // ball coords (Vec4)
        int sec5Size = meshesCount;          // mesh plane counts
        int sec6Size = meshesCount;          // mesh joint IDs
        int sec7Size = meshesCount;          // mesh scriptMarks
        int sec8Size = meshesCount * 16;     // mesh bboxes (Vec4)
        int sec9Size = totalPlanes;          // mesh material indices
        int sec10Size = totalPlanes * 16;    // mesh planes (Vec4)

        // Section alignment: Vec4 sections (sec4,8,10) need 16-byte, byte sections need 4-byte
        // Empty sections (0 bytes) don't advance the offset
        static uint Align4(uint v) => (v + 3u) & ~3u;
        static uint Align16(uint v) => (v + 15u) & ~15u;
        static uint Next(uint off, int size, bool vec4)
            => size > 0 ? (vec4 ? Align16(off + (uint)size) : Align4(off + (uint)size)) : off;
        var offsets = new uint[11];
        offsets[0] = HEADER_SIZE;
        offsets[1] = Next(offsets[0], sec0Size, false);    // ball joints (byte)
        offsets[2] = Next(offsets[1], sec1Size, false);    // ball scriptMarks (byte)
        offsets[3] = Next(offsets[2], sec2Size, false);    // ball materials (byte)
        offsets[4] = Next(offsets[3], sec3Size, true);     // ball coords (Vec4)
        offsets[5] = Next(offsets[4], sec4Size, false);    // mesh plane counts (byte)
        offsets[6] = Next(offsets[5], sec5Size, false);    // mesh joints (byte)
        offsets[7] = Next(offsets[6], sec6Size, false);    // mesh scriptMarks (byte)
        offsets[8] = Next(offsets[7], sec7Size, true);     // mesh bboxes (Vec4)
        offsets[9] = Next(offsets[8], sec8Size, false);    // mesh materials (byte)
        offsets[10] = Next(offsets[9], sec9Size, true);    // mesh planes (Vec4)
        uint fileSize = Next(offsets[10], sec10Size, true);

        var data = new byte[fileSize];
        using var ms = new MemoryStream(data);
        using var bw = new BinaryWriter(ms);

        // Header
        bw.Write(GowCollision.COLLISION_MAGIC); // +0x00
        bw.Write((uint)Type);                   // +0x04
        bw.Write(System.Text.Encoding.ASCII.GetBytes("BallHull")); // +0x08 (8 bytes)
        bw.Write(fileSize);                     // +0x10
        bw.Write((uint)ballsCount);             // +0x14
        bw.Write((uint)meshesCount);            // +0x18
        bw.Write(BSphere.X);                    // +0x1C
        bw.Write(BSphere.Y);
        bw.Write(BSphere.Z);
        bw.Write(BSphere.W);
        bw.Write(BSphereJoint);                 // +0x2C
        bw.Write(Unk0x30);                      // +0x30
        bw.Write(MaterialsCount);               // +0x34
        bw.Write(MaterialSize);                 // +0x38
        for (int i = 0; i < 11; i++)
            bw.Write(offsets[i]);                // +0x3C..0x67

        // Section 0: Materials data
        ms.Position = offsets[0];
        if (MaterialsData.Length > 0)
            bw.Write(MaterialsData);
        else if (sec0Size > 0)
            bw.Write(new byte[sec0Size]);

        // Section 1: Ball joint IDs
        ms.Position = offsets[1];
        for (int i = 0; i < ballsCount; i++)
            bw.Write(Balls[i].Joint);

        // Section 2: Ball scriptMarks
        ms.Position = offsets[2];
        for (int i = 0; i < ballsCount; i++)
            bw.Write(Balls[i].ScriptMark);

        // Section 3: Ball material indices
        ms.Position = offsets[3];
        for (int i = 0; i < ballsCount; i++)
            bw.Write(Balls[i].Material);

        // Section 4: Ball coords (Vec4)
        ms.Position = offsets[4];
        for (int i = 0; i < ballsCount; i++)
        {
            bw.Write(Balls[i].Coord.X);
            bw.Write(Balls[i].Coord.Y);
            bw.Write(Balls[i].Coord.Z);
            bw.Write(Balls[i].Coord.W);
        }

        // Section 5: Mesh plane counts
        ms.Position = offsets[5];
        for (int i = 0; i < meshesCount; i++)
            bw.Write((byte)Meshes[i].Planes.Length);

        // Section 6: Mesh joint IDs
        ms.Position = offsets[6];
        for (int i = 0; i < meshesCount; i++)
            bw.Write(Meshes[i].Joint);

        // Section 7: Mesh scriptMarks
        ms.Position = offsets[7];
        for (int i = 0; i < meshesCount; i++)
            bw.Write(Meshes[i].ScriptMark);

        // Section 8: Mesh bboxes (Vec4)
        ms.Position = offsets[8];
        for (int i = 0; i < meshesCount; i++)
        {
            bw.Write(Meshes[i].BBox.X);
            bw.Write(Meshes[i].BBox.Y);
            bw.Write(Meshes[i].BBox.Z);
            bw.Write(Meshes[i].BBox.W);
        }

        // Section 9: Mesh material indices (per plane, all meshes concatenated)
        ms.Position = offsets[9];
        for (int i = 0; i < meshesCount; i++)
            for (int j = 0; j < Meshes[i].Materials.Length; j++)
                bw.Write(Meshes[i].Materials[j]);

        // Section 10: Mesh planes (Vec4 per plane, all meshes concatenated)
        ms.Position = offsets[10];
        for (int i = 0; i < meshesCount; i++)
        {
            for (int j = 0; j < Meshes[i].Planes.Length; j++)
            {
                bw.Write(Meshes[i].Planes[j].X);
                bw.Write(Meshes[i].Planes[j].Y);
                bw.Write(Meshes[i].Planes[j].Z);
                bw.Write(Meshes[i].Planes[j].W);
            }
        }

        return data;
    }

    public static CollisionBallHull Parse(BufStack bs)
    {
        var header = bs.SubBuf("ballhull_header", 0, HEADER_SIZE);

        var fileSize = header.ReadU32(0x10);

        var bh = new CollisionBallHull
        {
            Type = (BallHullType)header.ReadU32(0x4),
            BallsCount = header.ReadU32(0x14),
            MeshesCount = header.ReadU32(0x18),
            BSphere = header.ReadVec4(0x1c),
            BSphereJoint = header.ReadU32(0x2c),
            Unk0x30 = header.ReadU32(0x30),
            MaterialsCount = header.ReadU32(0x34),
            MaterialSize = header.ReadU32(0x38)
        };

        for (int i = 0; i < 11; i++)
            bh.Offsets[i] = header.ReadU32(0x3c + i * 4);

        var sections = new BufStack[11];
        for (int i = 0; i < 11; i++)
        {
            int size;
            if (i < 10)
            {
                size = (int)(bh.Offsets[i + 1] - bh.Offsets[i]);
            }
            else
            {
                size = (int)(fileSize - bh.Offsets[i]);
            }
            sections[i] = bs.SubBuf($"data{i}", (int)bh.Offsets[i], size > 0 ? size : 0);
        }

        // Preserve materials data (section 0) for round-trip
        int matDataSize = (int)(bh.MaterialsCount * bh.MaterialSize);
        if (matDataSize > 0 && sections[0].Size >= matDataSize)
            bh.MaterialsData = sections[0].ReadBytes(0, matDataSize);

        if (bh.BallsCount > 0)
            bh.Balls = ParseBalls(sections, (int)bh.BallsCount);
        if (bh.MeshesCount > 0)
            bh.Meshes = ParseMeshes(sections, (int)bh.MeshesCount);

        return bh;
    }

    private static BallHullBall[] ParseBalls(BufStack[] sections, int count)
    {
        var balls = new BallHullBall[count];

        for (int i = 0; i < count; i++)
        {
            balls[i] = new BallHullBall
            {
                Coord = sections[4].ReadVec4(),
                Material = sections[3].ReadU8(),
                Joint = sections[1].ReadU8(),
                ScriptMark = sections[2].ReadU8()
            };
        }

        return balls;
    }

    private static BallHullMesh[] ParseMeshes(BufStack[] sections, int count)
    {
        var meshes = new BallHullMesh[count];

        for (int i = 0; i < count; i++)
        {
            var mesh = new BallHullMesh
            {
                BBox = sections[8].ReadVec4(),
                Joint = sections[6].ReadU8(),
                ScriptMark = sections[7].ReadU8()
            };

            var planesCount = sections[5].ReadU8();
            mesh.Planes = new Vector4[planesCount];
            mesh.Materials = new byte[planesCount];

            for (int j = 0; j < planesCount; j++)
            {
                mesh.Materials[j] = sections[9].ReadU8();
                mesh.Planes[j] = sections[10].ReadVec4();
            }

            meshes[i] = mesh;
        }

        return meshes;
    }
}

public class BallHullBall
{
    public Vector4 Coord { get; set; }
    public byte Joint { get; set; }
    public byte ScriptMark { get; set; }
    public byte Material { get; set; }
}

public class BallHullMesh
{
    public Vector4 BBox { get; set; }
    public Vector4[] Planes { get; set; } = Array.Empty<Vector4>();
    public byte[] Materials { get; set; } = Array.Empty<byte>();
    public byte Joint { get; set; }
    public byte ScriptMark { get; set; }
}

public class CollisionDbgHdr : ICollisionShape
{
    public const int HEADER_SIZE = 0x20;

    public string ShapeType => "DbgHdr";

    public DbgMesh[] Meshes { get; set; } = Array.Empty<DbgMesh>();
    public ushort[] VCountArray { get; set; } = Array.Empty<ushort>();
    public ushort[] ICountArray { get; set; } = Array.Empty<ushort>();

    public static CollisionDbgHdr Parse(BufStack bs)
    {
        var header = bs.SubBuf("dbghdr_header", 0, HEADER_SIZE);

        var totalSize = (int)header.ReadU32(0x0c);
        var vCountOffset = (int)header.ReadU32(0x10);
        var iCountOffset = (int)header.ReadU32(0x14);
        var vDataOffset = (int)header.ReadU32(0x18);
        var iDataOffset = (int)header.ReadU32(0x1c);

        var vCountBuf = bs.SubBuf("vcount", vCountOffset, iCountOffset - vCountOffset);
        var iCountBuf = bs.SubBuf("icount", iCountOffset, vDataOffset - iCountOffset);
        var vDataBuf = bs.SubBuf("vdata", vDataOffset, iDataOffset - vDataOffset);
        var iDataBuf = bs.SubBuf("idata", iDataOffset, totalSize - iDataOffset);

        int vCountEntries = vCountBuf.Size / 2;
        int iCountEntries = iCountBuf.Size / 2;
        var vCountArray = new ushort[vCountEntries];
        var iCountArray = new ushort[iCountEntries];
        for (int i = 0; i < vCountEntries; i++)
            vCountArray[i] = vCountBuf.ReadU16(i * 2);
        for (int i = 0; i < iCountEntries; i++)
            iCountArray[i] = iCountBuf.ReadU16(i * 2);

        int meshCountLimit = Math.Min(vCountEntries, iCountEntries);
        var meshes = new DbgMesh[meshCountLimit];
        int vDataPos = 0;
        int iDataPos = 0;

        for (int i = 0; i < meshCountLimit; i++)
        {
            var vCount = vCountArray[i];
            var iCount = i < iCountEntries ? iCountArray[i] : (ushort)0;

            var mesh = new DbgMesh
            {
                Vertices = new Vector4[vCount],
                Indices = new ushort[iCount]
            };

            for (int v = 0; v < vCount; v++)
            {
                mesh.Vertices[v] = vDataBuf.ReadVec4(vDataPos);
                vDataPos += 16;
            }

            for (int idx = 0; idx < iCount; idx++)
            {
                mesh.Indices[idx] = iDataBuf.ReadU16(iDataPos);
                iDataPos += 2;
            }

            meshes[i] = mesh;
        }

        return new CollisionDbgHdr
        {
            Meshes = meshes,
            VCountArray = vCountArray,
            ICountArray = iCountArray
        };
    }

    public byte[] Marshal()
    {
        int vCountSize = VCountArray.Length * 2;
        int iCountSize = ICountArray.Length * 2;

        int totalVerts = 0, totalIndices = 0;
        foreach (var mesh in Meshes)
        {
            totalVerts += mesh.Vertices.Length;
            totalIndices += mesh.Indices.Length;
        }

        int vDataSize = totalVerts * 16;
        int iDataSize = totalIndices * 2;

        static uint Align4(uint v) => (v + 3u) & ~3u;
        uint vCountOffset = HEADER_SIZE;
        uint iCountOffset = Align4(vCountOffset + (uint)vCountSize);
        uint vDataOffset = Align4(iCountOffset + (uint)iCountSize);
        uint iDataOffset = Align4(vDataOffset + (uint)vDataSize);
        uint totalSize = Align4(iDataOffset + (uint)iDataSize);

        var data = new byte[totalSize];
        using var ms = new MemoryStream(data);
        using var bw = new BinaryWriter(ms);

        // Header
        bw.Write(GowCollision.COLLISION_MAGIC); // 0x00
        bw.Write(Encoding.ASCII.GetBytes("mCDbgHdr")); // 0x04 (8 bytes)
        bw.Write(totalSize);      // 0x0C
        bw.Write(vCountOffset);   // 0x10
        bw.Write(iCountOffset);   // 0x14
        bw.Write(vDataOffset);    // 0x18
        bw.Write(iDataOffset);    // 0x1C

        // VCount array
        ms.Position = vCountOffset;
        foreach (var v in VCountArray)
            bw.Write(v);

        // ICount array
        ms.Position = iCountOffset;
        foreach (var ic in ICountArray)
            bw.Write(ic);

        // Vertex data (Vec4 per vertex)
        ms.Position = vDataOffset;
        foreach (var mesh in Meshes)
            foreach (var vert in mesh.Vertices)
            {
                bw.Write(vert.X);
                bw.Write(vert.Y);
                bw.Write(vert.Z);
                bw.Write(vert.W);
            }

        // Index data (u16 per index)
        ms.Position = iDataOffset;
        foreach (var mesh in Meshes)
            foreach (var idx in mesh.Indices)
                bw.Write(idx);

        return data;
    }
}

public class DbgMesh
{
    public Vector4[] Vertices { get; set; } = Array.Empty<Vector4>();
    public ushort[] Indices { get; set; } = Array.Empty<ushort>();
}
