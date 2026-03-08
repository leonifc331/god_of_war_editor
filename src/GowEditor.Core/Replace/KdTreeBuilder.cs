using System.Numerics;
using GowEditor.Core.Resources;

namespace GowEditor.Core.Replace;

public static class KdTreeBuilder
{
    public struct KdTreeBuildResult
    {
        public RibKDTreeNode[] Nodes;
        public RibPolygon[] SortedPolygons;
        public ushort Height;
        public ushort FirstLeafDepth;
        public ushort NumLeaves;
        public uint NumTotalLeafPrims;
        public ushort MaxLeafPrims;
    }

    public static KdTreeBuildResult Build(
        RibTriangle[] triangles, RibQuad[] quads, Vector3[] vertices,
        ushort targetMaxLeafPrims)
    {
        int totalPolygons = triangles.Length + quads.Length;
        if (totalPolygons == 0)
        {
            return new KdTreeBuildResult
            {
                Nodes = Array.Empty<RibKDTreeNode>(),
                SortedPolygons = Array.Empty<RibPolygon>(),
            };
        }

        // Build polygon entries with AABB (not just centroid)
        var polygons = new List<PolygonRef>(totalPolygons);
        for (int i = 0; i < triangles.Length; i++)
        {
            var tri = triangles[i];
            var v0 = vertices[tri.Indexes[0]];
            var v1 = vertices[tri.Indexes[1]];
            var v2 = vertices[tri.Indexes[2]];
            var min = Vector3.Min(v0, Vector3.Min(v1, v2));
            var max = Vector3.Max(v0, Vector3.Max(v1, v2));
            var centroid = (v0 + v1 + v2) / 3f;
            polygons.Add(new PolygonRef { IsQuad = false, Index = (ushort)i, Min = min, Max = max, Centroid = centroid });
        }
        for (int i = 0; i < quads.Length; i++)
        {
            var quad = quads[i];
            var v0 = vertices[quad.Indexes[0]];
            var v1 = vertices[quad.Indexes[1]];
            var v2 = vertices[quad.Indexes[2]];
            var v3 = vertices[quad.Indexes[3]];
            var min = Vector3.Min(v0, Vector3.Min(v1, Vector3.Min(v2, v3)));
            var max = Vector3.Max(v0, Vector3.Max(v1, Vector3.Max(v2, v3)));
            var centroid = (v0 + v1 + v2 + v3) / 4f;
            polygons.Add(new PolygonRef { IsQuad = true, Index = (ushort)i, Min = min, Max = max, Centroid = centroid });
        }

        var nodes = new List<RibKDTreeNode>();
        var sortedPolygons = new List<RibPolygon>();
        ushort maxDepth = 0;
        ushort minLeafDepth = ushort.MaxValue;
        ushort numLeaves = 0;
        uint numTotalLeafPrims = 0;
        ushort actualMaxLeafPrims = 0;

        BuildRecursive(polygons, 0, targetMaxLeafPrims,
            nodes, sortedPolygons,
            ref maxDepth, ref minLeafDepth, ref numLeaves, ref numTotalLeafPrims, ref actualMaxLeafPrims);

        return new KdTreeBuildResult
        {
            Nodes = nodes.ToArray(),
            SortedPolygons = sortedPolygons.ToArray(),
            Height = (ushort)(maxDepth + 1),
            FirstLeafDepth = (ushort)(minLeafDepth + 1),
            NumLeaves = numLeaves,
            NumTotalLeafPrims = numTotalLeafPrims,
            MaxLeafPrims = actualMaxLeafPrims,
        };
    }

    private struct PolygonRef
    {
        public bool IsQuad;
        public ushort Index;
        public Vector3 Min;
        public Vector3 Max;
        public Vector3 Centroid;
    }

    private static void BuildRecursive(
        List<PolygonRef> polygons, ushort depth, ushort targetMaxLeafPrims,
        List<RibKDTreeNode> nodes, List<RibPolygon> sortedPolygons,
        ref ushort maxDepth, ref ushort minLeafDepth, ref ushort numLeaves,
        ref uint numTotalLeafPrims, ref ushort maxLeafPrims)
    {
        if (depth > maxDepth) maxDepth = depth;
        int count = polygons.Count;

        // Create leaf if few enough polygons or if we can't split further
        if (count <= targetMaxLeafPrims || count <= 1 || depth >= 30)
        {
            uint polyStart = (uint)sortedPolygons.Count;
            foreach (var p in polygons)
            {
                sortedPolygons.Add(new RibPolygon
                {
                    IsQuad = p.IsQuad,
                    QuadOrTriangleIndex = p.Index,
                });
            }

            nodes.Add(new RibKDTreeNode
            {
                IsPolygon = true,
                PolygonIndex = polyStart,
                PolygonsCount = (ushort)count,
                PolygonFlag = 0,
                PolygonUnk0x6 = 0,
            });

            if (depth < minLeafDepth) minLeafDepth = depth;
            numLeaves++;
            numTotalLeafPrims += (uint)count;
            if (count > maxLeafPrims) maxLeafPrims = (ushort)count;
            return;
        }

        // Find axis with largest centroid extent
        var cMin = new Vector3(float.MaxValue);
        var cMax = new Vector3(float.MinValue);
        foreach (var p in polygons)
        {
            cMin = Vector3.Min(cMin, p.Centroid);
            cMax = Vector3.Max(cMax, p.Centroid);
        }

        var extent = cMax - cMin;
        byte axis;
        if (extent.X >= extent.Y && extent.X >= extent.Z) axis = 0;
        else if (extent.Y >= extent.Z) axis = 1;
        else axis = 2;

        // Sort by centroid and find median split
        polygons.Sort((a, b) =>
        {
            float va = axis switch { 0 => a.Centroid.X, 1 => a.Centroid.Y, _ => a.Centroid.Z };
            float vb = axis switch { 0 => b.Centroid.X, 1 => b.Centroid.Y, _ => b.Centroid.Z };
            return va.CompareTo(vb);
        });

        int mid = count / 2;
        float splitCoord = axis switch
        {
            0 => polygons[mid].Centroid.X,
            1 => polygons[mid].Centroid.Y,
            _ => polygons[mid].Centroid.Z,
        };

        // Partition polygons: each polygon goes to low, high, or BOTH sides
        // based on its AABB vs the split plane
        var lowPolygons = new List<PolygonRef>();
        var highPolygons = new List<PolygonRef>();
        foreach (var p in polygons)
        {
            float pMin = axis switch { 0 => p.Min.X, 1 => p.Min.Y, _ => p.Min.Z };
            float pMax = axis switch { 0 => p.Max.X, 1 => p.Max.Y, _ => p.Max.Z };

            if (pMin <= splitCoord) lowPolygons.Add(p);
            if (pMax >= splitCoord) highPolygons.Add(p);
        }

        // Safety: if splitting didn't reduce either side, force centroid-based split
        if (lowPolygons.Count == count || highPolygons.Count == count)
        {
            lowPolygons.Clear();
            highPolygons.Clear();
            for (int i = 0; i < mid; i++) lowPolygons.Add(polygons[i]);
            for (int i = mid; i < count; i++) highPolygons.Add(polygons[i]);
        }

        // Reserve slot for this plane node
        int thisNodeIdx = nodes.Count;
        nodes.Add(new RibKDTreeNode()); // placeholder

        // Build low child (next sequential node)
        BuildRecursive(lowPolygons, (ushort)(depth + 1), targetMaxLeafPrims,
            nodes, sortedPolygons,
            ref maxDepth, ref minLeafDepth, ref numLeaves, ref numTotalLeafPrims, ref maxLeafPrims);

        // Record high child index
        ushort highChildIdx = (ushort)nodes.Count;

        // Build high child
        BuildRecursive(highPolygons, (ushort)(depth + 1), targetMaxLeafPrims,
            nodes, sortedPolygons,
            ref maxDepth, ref minLeafDepth, ref numLeaves, ref numTotalLeafPrims, ref maxLeafPrims);

        // Fill in the plane node
        nodes[thisNodeIdx] = new RibKDTreeNode
        {
            IsPolygon = false,
            PlaneAxis = axis,
            PlaneFlagLow = (ushort)(axis << 1),
            PlaneCoordinate = splitCoord,
            PlaneSubNodeHigher = highChildIdx,
        };
    }
}
