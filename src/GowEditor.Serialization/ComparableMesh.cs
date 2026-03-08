namespace GowEditor.Serialization;

/// Vertex in PS2 native fixed-point types for exact comparison.
/// Position: int32 (int16 position * 16 + int32 STROW, kept as int32 to avoid overflow).
/// UV: int16 (fixed-point /4096). Normal: sbyte (/127). Color: byte (/128). Weight: ushort (/4096).
public readonly struct ComparableVertex : IComparable<ComparableVertex>, IEquatable<ComparableVertex>
{
    // Position as int32: short_pos * 16 + strow_int32 (raw VIF int16 scaled up, then STROW added)
    // We store the round-tripped int16 value (VifEncoder.FloatToPositionFixed) to match what the PS2 sees
    public readonly short PX, PY, PZ;
    // STROW offset as raw int32 (only for static meshes, 0 otherwise)
    public readonly int SX, SY, SZ;
    public readonly short U, V;
    public readonly sbyte NX, NY, NZ;
    public readonly byte R, G, B, A;
    public readonly uint GlobalJoint1, GlobalJoint2;
    public readonly ushort Weight;

    public ComparableVertex(short px, short py, short pz, int sx, int sy, int sz,
        short u, short v, sbyte nx, sbyte ny, sbyte nz,
        byte r, byte g, byte b, byte a,
        uint globalJoint1, uint globalJoint2, ushort weight)
    {
        PX = px; PY = py; PZ = pz;
        SX = sx; SY = sy; SZ = sz;
        U = u; V = v;
        NX = nx; NY = ny; NZ = nz;
        R = r; G = g; B = b; A = a;
        GlobalJoint1 = globalJoint1;
        GlobalJoint2 = globalJoint2;
        Weight = weight;
    }

    public int CompareTo(ComparableVertex other)
    {
        int c;
        if ((c = PX.CompareTo(other.PX)) != 0) return c;
        if ((c = PY.CompareTo(other.PY)) != 0) return c;
        if ((c = PZ.CompareTo(other.PZ)) != 0) return c;
        if ((c = SX.CompareTo(other.SX)) != 0) return c;
        if ((c = SY.CompareTo(other.SY)) != 0) return c;
        if ((c = SZ.CompareTo(other.SZ)) != 0) return c;
        if ((c = U.CompareTo(other.U)) != 0) return c;
        if ((c = V.CompareTo(other.V)) != 0) return c;
        if ((c = NX.CompareTo(other.NX)) != 0) return c;
        if ((c = NY.CompareTo(other.NY)) != 0) return c;
        if ((c = NZ.CompareTo(other.NZ)) != 0) return c;
        if ((c = R.CompareTo(other.R)) != 0) return c;
        if ((c = G.CompareTo(other.G)) != 0) return c;
        if ((c = B.CompareTo(other.B)) != 0) return c;
        if ((c = A.CompareTo(other.A)) != 0) return c;
        if ((c = GlobalJoint1.CompareTo(other.GlobalJoint1)) != 0) return c;
        if ((c = GlobalJoint2.CompareTo(other.GlobalJoint2)) != 0) return c;
        return Weight.CompareTo(other.Weight);
    }

    public bool Equals(ComparableVertex other) =>
        PX == other.PX && PY == other.PY && PZ == other.PZ &&
        SX == other.SX && SY == other.SY && SZ == other.SZ &&
        U == other.U && V == other.V &&
        NX == other.NX && NY == other.NY && NZ == other.NZ &&
        R == other.R && G == other.G && B == other.B && A == other.A &&
        GlobalJoint1 == other.GlobalJoint1 && GlobalJoint2 == other.GlobalJoint2 &&
        Weight == other.Weight;

    public override bool Equals(object? obj) => obj is ComparableVertex v && Equals(v);

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(PX); h.Add(PY); h.Add(PZ);
        h.Add(SX); h.Add(SY); h.Add(SZ);
        h.Add(U); h.Add(V);
        h.Add(GlobalJoint1); h.Add(GlobalJoint2);
        h.Add(Weight);
        return h.ToHashCode();
    }

    public override string ToString() =>
        $"pos=({PX},{PY},{PZ})+strow=({SX},{SY},{SZ}) uv=({U},{V}) n=({NX},{NY},{NZ}) " +
        $"col=({R},{G},{B},{A}) j=({GlobalJoint1},{GlobalJoint2}) w={Weight}";
}

public readonly struct ComparableTriangle : IComparable<ComparableTriangle>, IEquatable<ComparableTriangle>
{
    public readonly int V0, V1, V2;

    private ComparableTriangle(int v0, int v1, int v2)
    {
        V0 = v0; V1 = v1; V2 = v2;
    }

    public static ComparableTriangle Canonicalize(int v0, int v1, int v2)
    {
        // Rotate min vertex to V0
        int a = v0, b = v1, c = v2;
        if (b <= a && b <= c) { a = v1; b = v2; c = v0; }
        else if (c <= a && c <= b) { a = v2; b = v0; c = v1; }
        // Normalize winding: ensure V1 < V2 (winding-invariant)
        if (b > c) (b, c) = (c, b);
        return new ComparableTriangle(a, b, c);
    }

    public int CompareTo(ComparableTriangle other)
    {
        int c;
        if ((c = V0.CompareTo(other.V0)) != 0) return c;
        if ((c = V1.CompareTo(other.V1)) != 0) return c;
        return V2.CompareTo(other.V2);
    }

    public bool Equals(ComparableTriangle other) => V0 == other.V0 && V1 == other.V1 && V2 == other.V2;
    public override bool Equals(object? obj) => obj is ComparableTriangle t && Equals(t);
    public override int GetHashCode() => HashCode.Combine(V0, V1, V2);
    public override string ToString() => $"({V0},{V1},{V2})";
}

public class ComparablePrimGroup
{
    public ushort TypeId;
    public ushort MaterialId;
    public uint Flags;
    public uint FlagsMask;
    public ComparableVertex[] Vertices = Array.Empty<ComparableVertex>();
    public ComparableTriangle[] Triangles = Array.Empty<ComparableTriangle>();

    public (ushort, ushort, uint, uint) Key => (TypeId, MaterialId, Flags, FlagsMask);

    public override string ToString() =>
        $"id=0x{TypeId:X2} mat={MaterialId} flags=0x{Flags:X2}/0x{FlagsMask:X8} " +
        $"verts={Vertices.Length} tris={Triangles.Length}";
}

public class ComparableMesh
{
    public ComparablePrimGroup[][][] Groups = Array.Empty<ComparablePrimGroup[][]>();

    public static ComparableMesh FromMesh(Mesh mesh)
    {
        var result = new ComparableMesh();
        result.Groups = new ComparablePrimGroup[mesh.Parts.Length][][];

        for (int p = 0; p < mesh.Parts.Length; p++)
        {
            var part = mesh.Parts[p];
            result.Groups[p] = new ComparablePrimGroup[part.Groups.Length][];

            for (int g = 0; g < part.Groups.Length; g++)
            {
                var group = part.Groups[g];
                result.Groups[p][g] = BuildPrimGroups(mesh, group.Primitives);
            }
        }

        return result;
    }

    private static uint ResolveBlendJoint(uint jointIdx, Mesh mesh)
    {
        if (jointIdx < mesh.SkeletonJointsCount)
            return jointIdx;
        int blendIdx = (int)(jointIdx - mesh.SkeletonJointsCount);
        if (blendIdx >= 0 && blendIdx < mesh.BlendJoints.Length)
        {
            var blendJoint = mesh.BlendJoints[blendIdx];
            if (blendJoint.JointIds.Length > 0)
                return blendJoint.JointIds[0];
        }
        return 0;
    }

    private static ComparablePrimGroup[] BuildPrimGroups(Mesh mesh, RenTriParm[] prims)
    {
        var grouped = new Dictionary<(ushort, ushort, uint, uint), List<RenTriParm>>();
        foreach (var prim in prims)
        {
            var key = (prim.m_uID, prim._uMaterialID, prim._Flags, prim._FlagsMask);
            if (!grouped.ContainsKey(key))
                grouped[key] = new List<RenTriParm>();
            grouped[key].Add(prim);
        }

        var result = new List<ComparablePrimGroup>();
        foreach (var (key, primList) in grouped.OrderBy(kv => kv.Key))
        {
            result.Add(BuildOnePrimGroup(mesh, key, primList));
        }
        return result.ToArray();
    }

    private static ComparablePrimGroup BuildOnePrimGroup(Mesh mesh,
        (ushort typeId, ushort matId, uint flags, uint flagsMask) key,
        List<RenTriParm> prims)
    {
        var vertexMap = new Dictionary<ComparableVertex, int>();
        var uniqueVerts = new List<ComparableVertex>();
        var allTriangles = new List<(int, int, int)>();
        var primRemap = new List<int>();

        foreach (var prim in prims)
        {
            primRemap.Clear();

            // STROW as raw int32
            int strowX = 0, strowY = 0, strowZ = 0;
            if (prim.StrowBlocks != null && prim.StrowBlocks.Count > 0)
            {
                var s = prim.StrowBlocks[0];
                strowX = BitConverter.ToInt32(s, 0);
                strowY = BitConverter.ToInt32(s, 4);
                strowZ = BitConverter.ToInt32(s, 8);
            }

            uint[]? jointMap = prim.JointMaps.Length > 0 ? prim.JointMaps[0] : null;

            for (int vi = 0; vi < prim.Vertices.Length; vi++)
            {
                var v = prim.Vertices[vi];

                // Convert float position back to int16 (what VifEncoder would write)
                short px = VifEncoder.FloatToPositionFixed(v.Position.X);
                short py = VifEncoder.FloatToPositionFixed(v.Position.Y);
                short pz = VifEncoder.FloatToPositionFixed(v.Position.Z);

                // UV: float → int16
                short u = 0, uv = 0;
                if (prim.UVs.Length > 0 && prim.UVs[0].Length > vi)
                {
                    u = VifEncoder.FloatToUVFixed(prim.UVs[0][vi].X);
                    uv = VifEncoder.FloatToUVFixed(prim.UVs[0][vi].Y);
                }

                // Normal: float → sbyte
                sbyte nx = 0, ny = 0, nz = 0;
                if (prim.Normals.Length > vi)
                {
                    nx = VifEncoder.FloatToNormalFixed(prim.Normals[vi].X);
                    ny = VifEncoder.FloatToNormalFixed(prim.Normals[vi].Y);
                    nz = VifEncoder.FloatToNormalFixed(prim.Normals[vi].Z);
                }

                // Color: float → byte
                byte r = 128, g = 128, b = 128, a = 128;
                if (prim.Colors.Length > 0 && prim.Colors[0].Length > vi)
                {
                    r = VifEncoder.FloatToColorFixed(prim.Colors[0][vi].X);
                    g = VifEncoder.FloatToColorFixed(prim.Colors[0][vi].Y);
                    b = VifEncoder.FloatToColorFixed(prim.Colors[0][vi].Z);
                    a = VifEncoder.FloatToColorFixed(prim.Colors[0][vi].W);
                }

                // Joint mapping: local → global → resolve blend joints
                uint gj1 = (uint)v.JointIndex1;
                uint gj2 = (uint)v.JointIndex2;
                if (jointMap != null)
                {
                    if (v.JointIndex1 < jointMap.Length) gj1 = jointMap[v.JointIndex1];
                    if (v.JointIndex2 < jointMap.Length) gj2 = jointMap[v.JointIndex2];
                }
                gj1 = ResolveBlendJoint(gj1, mesh);
                gj2 = ResolveBlendJoint(gj2, mesh);

                // Weight: float → ushort
                ushort weight = VifEncoder.FloatToWeightFixed(v.Weight);
                if (gj1 > gj2)
                {
                    (gj1, gj2) = (gj2, gj1);
                    weight = VifEncoder.FloatToWeightFixed(1.0f - v.Weight);
                }
                // Single-bone normalization: when effectively 100% on one bone, normalize to gj1==gj2==activeBone.
                // GLTF exporter uses 0.001 threshold (~4 in fixed-point) for single-bone classification.
                // Use same threshold so comparison matches what survives GLTF round-trip.
                const ushort singleBoneThreshold = 5; // ~0.001 * 4096
                if (weight >= 4096 - singleBoneThreshold)
                {
                    gj2 = gj1;
                    weight = 0;
                }
                else if (weight <= singleBoneThreshold)
                {
                    gj1 = gj2;
                    weight = 0;
                }
                if (gj1 == gj2)
                    weight = 0;

                var cv = new ComparableVertex(px, py, pz, strowX, strowY, strowZ,
                    u, uv, nx, ny, nz, r, g, b, a, gj1, gj2, weight);
                if (!vertexMap.TryGetValue(cv, out int idx))
                {
                    idx = uniqueVerts.Count;
                    uniqueVerts.Add(cv);
                    vertexMap[cv] = idx;
                }
                primRemap.Add(idx);
            }

            for (int i = 0; i < prim.Indices.Length; i += 3)
            {
                int iv0 = primRemap[prim.Indices[i]];
                int iv1 = primRemap[prim.Indices[i + 1]];
                int iv2 = primRemap[prim.Indices[i + 2]];
                allTriangles.Add((iv0, iv1, iv2));
            }
        }

        // Sort unique vertices, build sort remap
        var sortedIndices = Enumerable.Range(0, uniqueVerts.Count)
            .OrderBy(i => uniqueVerts[i])
            .ToArray();
        var sortRemap = new int[uniqueVerts.Count];
        var sortedVerts = new ComparableVertex[uniqueVerts.Count];
        for (int i = 0; i < sortedIndices.Length; i++)
        {
            sortRemap[sortedIndices[i]] = i;
            sortedVerts[i] = uniqueVerts[sortedIndices[i]];
        }

        // Remap, canonicalize, filter degenerate, sort, dedup triangles
        // Filter both index-degenerate (same vertex) AND position-degenerate (same position,
        // different attributes). Position-degenerate triangles have zero geometric area and are
        // dropped by SharpGLTF during GLTF export, so they can't survive a round-trip.
        var canonTris = new List<ComparableTriangle>();
        foreach (var (iv0, iv1, iv2) in allTriangles)
        {
            int r0 = sortRemap[iv0], r1 = sortRemap[iv1], r2 = sortRemap[iv2];
            if (r0 == r1 || r1 == r2 || r0 == r2) continue;
            // Check position-degenerate: two vertices share same position (zero-area triangle)
            var sv0 = sortedVerts[r0]; var sv1 = sortedVerts[r1]; var sv2 = sortedVerts[r2];
            if (PositionEqual(sv0, sv1) || PositionEqual(sv1, sv2) || PositionEqual(sv0, sv2)) continue;
            canonTris.Add(ComparableTriangle.Canonicalize(r0, r1, r2));
        }

        canonTris.Sort();
        var uniqueTris = new List<ComparableTriangle>();
        for (int i = 0; i < canonTris.Count; i++)
        {
            if (i == 0 || !canonTris[i].Equals(canonTris[i - 1]))
                uniqueTris.Add(canonTris[i]);
        }

        // Filter vertices to only those referenced by surviving triangles.
        // Vertices only used by position-degenerate triangles (dropped by SharpGLTF)
        // become orphans and can't survive GLTF round-trip.
        var usedVerts = new HashSet<int>();
        foreach (var t in uniqueTris)
        {
            usedVerts.Add(t.V0);
            usedVerts.Add(t.V1);
            usedVerts.Add(t.V2);
        }
        if (usedVerts.Count < sortedVerts.Length)
        {
            var filteredVerts = new ComparableVertex[usedVerts.Count];
            var oldToNew = new int[sortedVerts.Length];
            int newIdx = 0;
            for (int i = 0; i < sortedVerts.Length; i++)
            {
                if (usedVerts.Contains(i))
                {
                    oldToNew[i] = newIdx;
                    filteredVerts[newIdx] = sortedVerts[i];
                    newIdx++;
                }
                else
                {
                    oldToNew[i] = -1;
                }
            }
            sortedVerts = filteredVerts;
            // Remap triangle vertex indices
            for (int i = 0; i < uniqueTris.Count; i++)
            {
                var t = uniqueTris[i];
                uniqueTris[i] = ComparableTriangle.Canonicalize(oldToNew[t.V0], oldToNew[t.V1], oldToNew[t.V2]);
            }
            uniqueTris.Sort();
        }

        return new ComparablePrimGroup
        {
            TypeId = key.typeId,
            MaterialId = key.matId,
            Flags = key.flags,
            FlagsMask = key.flagsMask,
            Vertices = sortedVerts,
            Triangles = uniqueTris.ToArray(),
        };
    }

    static bool PositionEqual(ComparableVertex a, ComparableVertex b) =>
        a.PX == b.PX && a.PY == b.PY && a.PZ == b.PZ &&
        a.SX == b.SX && a.SY == b.SY && a.SZ == b.SZ;

    public static List<string> Compare(ComparableMesh a, ComparableMesh b)
    {
        var diffs = new List<string>();

        if (a.Groups.Length != b.Groups.Length)
        {
            diffs.Add($"Part count: {a.Groups.Length} vs {b.Groups.Length}");
            return diffs;
        }

        for (int p = 0; p < a.Groups.Length; p++)
        {
            if (a.Groups[p].Length != b.Groups[p].Length)
            {
                diffs.Add($"P[{p}] group count: {a.Groups[p].Length} vs {b.Groups[p].Length}");
                continue;
            }

            for (int g = 0; g < a.Groups[p].Length; g++)
            {
                ComparePrimGroupArrays(diffs, $"P[{p}]G[{g}]", a.Groups[p][g], b.Groups[p][g]);
            }
        }

        return diffs;
    }

    private static void ComparePrimGroupArrays(List<string> diffs, string prefix,
        ComparablePrimGroup[] aGroups, ComparablePrimGroup[] bGroups)
    {
        var aByKey = aGroups.ToDictionary(g => g.Key);
        var bByKey = bGroups.ToDictionary(g => g.Key);

        var allKeys = aByKey.Keys.Union(bByKey.Keys).OrderBy(k => k).ToList();

        foreach (var key in allKeys)
        {
            var keyStr = $"id=0x{key.Item1:X2},mat={key.Item2},fl=0x{key.Item3:X2}/0x{key.Item4:X8}";
            var tag = $"{prefix}[{keyStr}]";

            if (!aByKey.ContainsKey(key))
            {
                diffs.Add($"{tag}: MISSING in original (b has {bByKey[key].Vertices.Length} verts, {bByKey[key].Triangles.Length} tris)");
                continue;
            }
            if (!bByKey.ContainsKey(key))
            {
                diffs.Add($"{tag}: MISSING in gltf-rt (a has {aByKey[key].Vertices.Length} verts, {aByKey[key].Triangles.Length} tris)");
                continue;
            }

            var ag = aByKey[key];
            var bg = bByKey[key];

            if (ag.Vertices.Length == bg.Vertices.Length && ag.Triangles.Length == bg.Triangles.Length)
            {
                // Exact match: compare element-by-element (both arrays are sorted)
                int vertMismatches = 0;
                for (int i = 0; i < ag.Vertices.Length && vertMismatches < 5; i++)
                {
                    if (!ag.Vertices[i].Equals(bg.Vertices[i]))
                    {
                        if (vertMismatches == 0)
                            diffs.Add($"{tag}: first vertex mismatch at [{i}]: {ag.Vertices[i]} vs {bg.Vertices[i]}");
                        vertMismatches++;
                    }
                }
                if (vertMismatches > 1)
                    diffs.Add($"{tag}: {vertMismatches} vertex mismatches (of {ag.Vertices.Length} compared)");

                int triMismatches = 0;
                for (int i = 0; i < ag.Triangles.Length && triMismatches < 5; i++)
                {
                    if (!ag.Triangles[i].Equals(bg.Triangles[i]))
                    {
                        if (triMismatches == 0)
                            diffs.Add($"{tag}: first triangle mismatch at [{i}]: {ag.Triangles[i]} vs {bg.Triangles[i]}");
                        triMismatches++;
                    }
                }
                if (triMismatches > 1)
                    diffs.Add($"{tag}: {triMismatches} triangle mismatches (of {ag.Triangles.Length} compared)");
            }
            else
            {
                // Subset check: GLTF round-trip may have extra vertices from UV seam splitting.
                // Verify all original vertices/triangles exist in GLTF-RT (a ⊆ b).
                var bVertSet = new HashSet<ComparableVertex>(bg.Vertices);
                int missingVerts = 0;
                ComparableVertex? firstMissing = null;
                foreach (var v in ag.Vertices)
                {
                    if (!bVertSet.Contains(v))
                    {
                        missingVerts++;
                        firstMissing ??= v;
                    }
                }
                if (missingVerts > 0)
                {
                    diffs.Add($"{tag}: {missingVerts} original vertices missing in gltf-rt (of {ag.Vertices.Length}→{bg.Vertices.Length}), first: {firstMissing}");
                    // Diagnostic: for first few missing vertices, find closest match and show what differs
                    int diagCount = 0;
                    foreach (var v in ag.Vertices)
                    {
                        if (bVertSet.Contains(v)) continue;
                        if (diagCount >= 3) break;
                        // Find closest by position
                        ComparableVertex? closest = null;
                        int bestScore = int.MaxValue;
                        foreach (var bv in bg.Vertices)
                        {
                            int posDist = Math.Abs(v.PX - bv.PX) + Math.Abs(v.PY - bv.PY) + Math.Abs(v.PZ - bv.PZ);
                            if (posDist < bestScore) { bestScore = posDist; closest = bv; }
                        }
                        if (closest != null)
                        {
                            var c = closest.Value;
                            var parts = new List<string>();
                            if (v.PX != c.PX || v.PY != c.PY || v.PZ != c.PZ) parts.Add($"pos({v.PX},{v.PY},{v.PZ})→({c.PX},{c.PY},{c.PZ})");
                            if (v.U != c.U || v.V != c.V) parts.Add($"uv({v.U},{v.V})→({c.U},{c.V})");
                            if (v.NX != c.NX || v.NY != c.NY || v.NZ != c.NZ) parts.Add($"n({v.NX},{v.NY},{v.NZ})→({c.NX},{c.NY},{c.NZ})");
                            if (v.R != c.R || v.G != c.G || v.B != c.B || v.A != c.A) parts.Add($"col({v.R},{v.G},{v.B},{v.A})→({c.R},{c.G},{c.B},{c.A})");
                            if (v.GlobalJoint1 != c.GlobalJoint1 || v.GlobalJoint2 != c.GlobalJoint2) parts.Add($"j({v.GlobalJoint1},{v.GlobalJoint2})→({c.GlobalJoint1},{c.GlobalJoint2})");
                            if (v.Weight != c.Weight) parts.Add($"w({v.Weight})→({c.Weight})");
                            diffs.Add($"  DIAG[{diagCount}] missing={v} closest_diff=[{string.Join(", ", parts)}]");
                        }
                        diagCount++;
                    }
                }

                var bTriSet = new HashSet<ComparableTriangle>(bg.Triangles);
                // Remap original triangles to GLTF-RT vertex indices for subset check.
                // Both sides use sorted vertex arrays; need to map a's vertex indices to b's.
                // Build index map: for each vertex in a, find its index in b's sorted array.
                var aVertToBVert = new int[ag.Vertices.Length];
                int bIdx = 0;
                for (int aIdx = 0; aIdx < ag.Vertices.Length; aIdx++)
                {
                    while (bIdx < bg.Vertices.Length && bg.Vertices[bIdx].CompareTo(ag.Vertices[aIdx]) < 0)
                        bIdx++;
                    aVertToBVert[aIdx] = (bIdx < bg.Vertices.Length && bg.Vertices[bIdx].Equals(ag.Vertices[aIdx]))
                        ? bIdx : -1;
                }

                int missingTris = 0;
                ComparableTriangle? firstMissingTri = null;
                foreach (var t in ag.Triangles)
                {
                    int bv0 = t.V0 < aVertToBVert.Length ? aVertToBVert[t.V0] : -1;
                    int bv1 = t.V1 < aVertToBVert.Length ? aVertToBVert[t.V1] : -1;
                    int bv2 = t.V2 < aVertToBVert.Length ? aVertToBVert[t.V2] : -1;
                    if (bv0 < 0 || bv1 < 0 || bv2 < 0 || !bTriSet.Contains(ComparableTriangle.Canonicalize(bv0, bv1, bv2)))
                    {
                        missingTris++;
                        firstMissingTri ??= t;
                    }
                }
                if (missingTris > 0)
                    diffs.Add($"{tag}: {missingTris} original triangles missing in gltf-rt (of {ag.Triangles.Length}→{bg.Triangles.Length}), first: {firstMissingTri}");
            }
        }
    }

    public string Summary()
    {
        int totalPrimGroups = 0, totalVerts = 0, totalTris = 0;
        foreach (var part in Groups)
            foreach (var group in part)
                foreach (var pg in group)
                {
                    totalPrimGroups++;
                    totalVerts += pg.Vertices.Length;
                    totalTris += pg.Triangles.Length;
                }
        return $"{Groups.Length} parts, {totalPrimGroups} prim groups, {totalVerts} vertices, {totalTris} triangles";
    }
}
