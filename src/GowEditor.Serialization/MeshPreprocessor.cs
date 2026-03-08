using System.Numerics;

namespace GowEditor.Serialization;

public static class MeshPreprocessor
{
    public struct UvIslandInfo
    {
        public int[] VertexIndices;
        public Vector2 UvShift;
        public float MaxTexelU, MaxTexelV;
        public bool ExceedsLimit;
    }

    /// <summary>
    /// Detect UV islands via union-find on shared vertex indices.
    /// Shift each island's UVs by integer amounts to center near (0,0).
    /// With REPEAT wrap mode, integer UV shifts don't change visual appearance.
    /// </summary>
    public static (Vector2[] shiftedUvs, List<UvIslandInfo> islands) UvShiftIslands(
        Vector2[] uvs, int[] indices, int texWidth, int texHeight)
    {
        if (uvs.Length == 0 || indices.Length < 3)
            return (uvs, new List<UvIslandInfo>());

        int triCount = indices.Length / 3;

        // Union-find over vertex indices: vertices in the same triangle are in the same island
        var parent = new int[uvs.Length];
        var rank = new int[uvs.Length];
        for (int i = 0; i < parent.Length; i++)
            parent[i] = i;

        for (int t = 0; t < triCount; t++)
        {
            int i0 = indices[t * 3];
            int i1 = indices[t * 3 + 1];
            int i2 = indices[t * 3 + 2];
            Union(parent, rank, i0, i1);
            Union(parent, rank, i0, i2);
        }

        // Collect islands: group vertex indices by their root
        var islandVertices = new Dictionary<int, List<int>>();
        // Only include vertices that are actually referenced by triangles
        var referencedVertices = new HashSet<int>();
        for (int i = 0; i < indices.Length; i++)
            referencedVertices.Add(indices[i]);

        foreach (int v in referencedVertices)
        {
            int root = Find(parent, v);
            if (!islandVertices.TryGetValue(root, out var list))
            {
                list = new List<int>();
                islandVertices[root] = list;
            }
            list.Add(v);
        }

        // Clone UVs for modification
        var shiftedUvs = new Vector2[uvs.Length];
        Array.Copy(uvs, shiftedUvs, uvs.Length);

        var islandInfos = new List<UvIslandInfo>();
        const float texelLimit = 2047.0f;

        foreach (var (_, vertexList) in islandVertices)
        {
            // Compute UV bounding box center for this island
            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;

            foreach (int v in vertexList)
            {
                var uv = uvs[v];
                minU = MathF.Min(minU, uv.X);
                maxU = MathF.Max(maxU, uv.X);
                minV = MathF.Min(minV, uv.Y);
                maxV = MathF.Max(maxV, uv.Y);
            }

            float centerU = (minU + maxU) * 0.5f;
            float centerV = (minV + maxV) * 0.5f;

            // Integer shift to move center near (0,0)
            float shiftU = -MathF.Floor(centerU);
            float shiftV = -MathF.Floor(centerV);
            var shift = new Vector2(shiftU, shiftV);

            // Apply shift
            foreach (int v in vertexList)
                shiftedUvs[v] = uvs[v] + shift;

            // Validate post-shift texel range
            float postMaxTexelU = 0, postMaxTexelV = 0;
            foreach (int v in vertexList)
            {
                postMaxTexelU = MathF.Max(postMaxTexelU, MathF.Abs(shiftedUvs[v].X * texWidth));
                postMaxTexelV = MathF.Max(postMaxTexelV, MathF.Abs(shiftedUvs[v].Y * texHeight));
            }

            bool exceeds = postMaxTexelU > texelLimit || postMaxTexelV > texelLimit;

            islandInfos.Add(new UvIslandInfo
            {
                VertexIndices = vertexList.ToArray(),
                UvShift = shift,
                MaxTexelU = postMaxTexelU,
                MaxTexelV = postMaxTexelV,
                ExceedsLimit = exceeds,
            });
        }

        return (shiftedUvs, islandInfos);
    }

    public struct SpatialGridInfo
    {
        public int CellCountX, CellCountY, CellCountZ;
        public float CellSizeX, CellSizeY, CellSizeZ;
        public Vector3 GridMin;
    }

    /// <summary>
    /// Assign each triangle to a grid cell based on triangle centroid position.
    /// Returns per-triangle cell IDs and grid info.
    /// Triangles straddling cell boundaries go to the cell containing their centroid.
    /// The BVH built from per-primitive bounding spheres handles the overlap.
    /// </summary>
    public static (int[] triCellIds, SpatialGridInfo grid) SpatialPartition(
        Vector3[] positions, int[] indices, int levels)
    {
        if (indices.Length < 3)
            return (Array.Empty<int>(), default);

        int triCount = indices.Length / 3;
        int divisions = levels; // number of divisions per axis

        // Compute AABB
        var min = positions[0];
        var max = positions[0];
        for (int i = 1; i < positions.Length; i++)
        {
            min = Vector3.Min(min, positions[i]);
            max = Vector3.Max(max, positions[i]);
        }

        var extent = max - min;
        // Add small padding to avoid edge vertices landing exactly on max boundary
        var padding = new Vector3(0.001f);
        min -= padding;
        extent += padding * 2;

        // Compute cell sizes — only subdivide axes with meaningful extent
        float cellSizeX = extent.X > 0.01f ? extent.X / divisions : extent.X + 1;
        float cellSizeY = extent.Y > 0.01f ? extent.Y / divisions : extent.Y + 1;
        float cellSizeZ = extent.Z > 0.01f ? extent.Z / divisions : extent.Z + 1;

        int countX = extent.X > 0.01f ? divisions : 1;
        int countY = extent.Y > 0.01f ? divisions : 1;
        int countZ = extent.Z > 0.01f ? divisions : 1;

        var triCellIds = new int[triCount];

        for (int t = 0; t < triCount; t++)
        {
            var p0 = positions[indices[t * 3]];
            var p1 = positions[indices[t * 3 + 1]];
            var p2 = positions[indices[t * 3 + 2]];

            // Centroid
            var centroid = (p0 + p1 + p2) / 3.0f;

            int cx = Math.Clamp((int)((centroid.X - min.X) / cellSizeX), 0, countX - 1);
            int cy = Math.Clamp((int)((centroid.Y - min.Y) / cellSizeY), 0, countY - 1);
            int cz = Math.Clamp((int)((centroid.Z - min.Z) / cellSizeZ), 0, countZ - 1);

            triCellIds[t] = cx + cy * countX + cz * countX * countY;
        }

        var grid = new SpatialGridInfo
        {
            CellCountX = countX,
            CellCountY = countY,
            CellCountZ = countZ,
            CellSizeX = cellSizeX,
            CellSizeY = cellSizeY,
            CellSizeZ = cellSizeZ,
            GridMin = min,
        };

        return (triCellIds, grid);
    }

    /// <summary>
    /// Group triangle indices by cell ID from SpatialPartition output.
    /// Returns a dictionary of cellId → list of triangle flat indices (i0,i1,i2 from original indices array).
    /// </summary>
    public static Dictionary<int, List<int>> GroupTrianglesByCellId(int[] triCellIds, int[] indices)
    {
        var groups = new Dictionary<int, List<int>>();
        for (int t = 0; t < triCellIds.Length; t++)
        {
            int cellId = triCellIds[t];
            if (!groups.TryGetValue(cellId, out var list))
            {
                list = new List<int>();
                groups[cellId] = list;
            }
            // Add the 3 vertex indices for this triangle
            list.Add(indices[t * 3]);
            list.Add(indices[t * 3 + 1]);
            list.Add(indices[t * 3 + 2]);
        }
        return groups;
    }

    /// <summary>
    /// Build a BVH sphere tree for N parts, matching the game's CullSphere tree format.
    /// The tree is stored as a flat binary array: left(i)=2i+1, right(i)=2i+2.
    /// Leaf nodes have PartIndex=partIdx, internal nodes have PartIndex=-1,
    /// unused leaf slots have PartIndex=-42 (sentinel matching game binary).
    /// Total nodes = 2*nextPow2(numParts) - 1.
    /// </summary>
    public static MeshVector[] BuildSphereTree(BoundingBox[] partSpheres)
    {
        int n = partSpheres.Length;
        if (n == 0)
            return Array.Empty<MeshVector>();

        if (n == 1)
        {
            return new[]
            {
                new MeshVector
                {
                    PartIndex = 0,
                    InstanceIndex = 0,
                    Radius = partSpheres[0].Size,
                    X = partSpheres[0].Pos.X,
                    Y = partSpheres[0].Pos.Y,
                    Z = partSpheres[0].Pos.Z,
                }
            };
        }

        int leafCount = NextPow2(n);
        int totalNodes = 2 * leafCount - 1;
        int firstLeaf = leafCount - 1;

        var tree = new MeshVector[totalNodes];

        // Fill leaf nodes
        for (int i = 0; i < leafCount; i++)
        {
            if (i < n)
            {
                tree[firstLeaf + i] = new MeshVector
                {
                    PartIndex = (short)i,
                    InstanceIndex = 0,
                    Radius = partSpheres[i].Size,
                    X = partSpheres[i].Pos.X,
                    Y = partSpheres[i].Pos.Y,
                    Z = partSpheres[i].Pos.Z,
                };
            }
            else
            {
                // Unused leaf slot
                tree[firstLeaf + i] = new MeshVector
                {
                    PartIndex = -42,
                    InstanceIndex = 0,
                    Radius = 0,
                    X = 0,
                    Y = 0,
                    Z = 0,
                };
            }
        }

        // Build internal nodes bottom-up
        for (int i = firstLeaf - 1; i >= 0; i--)
        {
            int left = 2 * i + 1;
            int right = 2 * i + 2;

            var lv = tree[left];
            var rv = tree[right];

            // Skip unused children
            bool leftValid = lv.PartIndex != -42;
            bool rightValid = rv.PartIndex != -42;

            if (leftValid && rightValid)
            {
                var merged = GroupSpheres(
                    lv.X, lv.Y, lv.Z, lv.Radius,
                    rv.X, rv.Y, rv.Z, rv.Radius);
                tree[i] = new MeshVector
                {
                    PartIndex = -1,
                    InstanceIndex = 0,
                    Radius = merged.Size,
                    X = merged.Pos.X,
                    Y = merged.Pos.Y,
                    Z = merged.Pos.Z,
                };
            }
            else if (leftValid)
            {
                tree[i] = new MeshVector
                {
                    PartIndex = -1,
                    InstanceIndex = 0,
                    Radius = lv.Radius,
                    X = lv.X,
                    Y = lv.Y,
                    Z = lv.Z,
                };
            }
            else if (rightValid)
            {
                tree[i] = new MeshVector
                {
                    PartIndex = -1,
                    InstanceIndex = 0,
                    Radius = rv.Radius,
                    X = rv.X,
                    Y = rv.Y,
                    Z = rv.Z,
                };
            }
            else
            {
                tree[i] = new MeshVector
                {
                    PartIndex = -42,
                    InstanceIndex = 0,
                };
            }
        }

        return tree;
    }

    /// <summary>
    /// Merge two bounding spheres into one containing both.
    /// Matches the game's GroupSpheres function.
    /// </summary>
    private static BoundingBox GroupSpheres(
        float x1, float y1, float z1, float r1,
        float x2, float y2, float z2, float r2)
    {
        float dx = x2 - x1, dy = y2 - y1, dz = z2 - z1;
        float dr = r2 - r1;
        float dist2 = dx * dx + dy * dy + dz * dz;

        // One sphere contains the other
        if (dist2 <= dr * dr)
        {
            if (dr >= 0)
                return new BoundingBox { Pos = new Vector3(x2, y2, z2), Size = r2 };
            else
                return new BoundingBox { Pos = new Vector3(x1, y1, z1), Size = r1 };
        }

        float dist = MathF.Sqrt(dist2);
        float newRadius = (dist + r1 + r2) * 0.5f;

        if (dist > 1e-6f)
        {
            float t = ((dist + dr) * 0.5f) / dist;
            return new BoundingBox
            {
                Pos = new Vector3(x1 + t * dx, y1 + t * dy, z1 + t * dz),
                Size = newRadius,
            };
        }

        return new BoundingBox { Pos = new Vector3(x1, y1, z1), Size = newRadius };
    }

    private static int NextPow2(int n)
    {
        int v = 1;
        while (v < n) v <<= 1;
        return v;
    }

    private static int Find(int[] parent, int x)
    {
        while (parent[x] != x)
        {
            parent[x] = parent[parent[x]]; // path compression
            x = parent[x];
        }
        return x;
    }

    private static void Union(int[] parent, int[] rank, int a, int b)
    {
        int ra = Find(parent, a), rb = Find(parent, b);
        if (ra == rb) return;
        if (rank[ra] < rank[rb]) (ra, rb) = (rb, ra);
        parent[rb] = ra;
        if (rank[ra] == rank[rb]) rank[ra]++;
    }
}
