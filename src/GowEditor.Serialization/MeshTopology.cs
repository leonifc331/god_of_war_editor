using System.Numerics;

namespace GowEditor.Serialization;

public class MeshTopology
{
    private readonly int _triCount;
    private readonly int[] _triVerts;
    private readonly int[] _canonId;

    private readonly (int V1, int V2)[] _edges;
    private readonly int[] _edgeTrisFlat;
    private readonly int[] _edgeTrisOffset;
    private readonly int[] _triEdges; // 3 edge IDs per triangle
    private readonly int[] _vertEdgesFlat;
    private readonly int[] _vertEdgesOffset;
    private readonly int[][] _neighbors;

    public int TriangleCount => _triCount;
    public int VertexCount { get; }

    public MeshTopology(int[] triVerts, int triCount, int[] canonicalPositionIds)
    {
        _triCount = triCount;
        _triVerts = triVerts;
        _canonId = canonicalPositionIds;

        var edgeMap = new Dictionary<(int, int), int>();
        var edgeList = new List<(int V1, int V2)>();
        var edgeTrisBuilder = new List<List<int>>();
        _triEdges = new int[triCount * 3];

        int maxCanonId = 0;
        for (int i = 0; i < triCount; i++)
        {
            int ca = canonicalPositionIds[triVerts[i * 3]];
            int cb = canonicalPositionIds[triVerts[i * 3 + 1]];
            int cc = canonicalPositionIds[triVerts[i * 3 + 2]];
            if (ca > maxCanonId) maxCanonId = ca;
            if (cb > maxCanonId) maxCanonId = cb;
            if (cc > maxCanonId) maxCanonId = cc;

            _triEdges[i * 3] = GetOrAddEdge(edgeMap, edgeList, edgeTrisBuilder, ca, cb, i);
            _triEdges[i * 3 + 1] = GetOrAddEdge(edgeMap, edgeList, edgeTrisBuilder, cb, cc, i);
            _triEdges[i * 3 + 2] = GetOrAddEdge(edgeMap, edgeList, edgeTrisBuilder, cc, ca, i);
        }

        VertexCount = maxCanonId + 1;
        _edges = edgeList.ToArray();

        // Flatten edge -> triangles
        _edgeTrisOffset = new int[_edges.Length + 1];
        int totalEdgeTris = 0;
        for (int i = 0; i < _edges.Length; i++)
        {
            _edgeTrisOffset[i] = totalEdgeTris;
            totalEdgeTris += edgeTrisBuilder[i].Count;
        }
        _edgeTrisOffset[_edges.Length] = totalEdgeTris;

        _edgeTrisFlat = new int[totalEdgeTris];
        for (int i = 0; i < _edges.Length; i++)
        {
            var tris = edgeTrisBuilder[i];
            int off = _edgeTrisOffset[i];
            for (int j = 0; j < tris.Count; j++)
                _edgeTrisFlat[off + j] = tris[j];
        }

        // Build vertex -> edges
        var vertEdgesBuilder = new List<int>[VertexCount];
        for (int i = 0; i < VertexCount; i++)
            vertEdgesBuilder[i] = new List<int>();
        for (int i = 0; i < _edges.Length; i++)
        {
            vertEdgesBuilder[_edges[i].V1].Add(i);
            if (_edges[i].V2 != _edges[i].V1)
                vertEdgesBuilder[_edges[i].V2].Add(i);
        }

        _vertEdgesOffset = new int[VertexCount + 1];
        int totalVertEdges = 0;
        for (int i = 0; i < VertexCount; i++)
        {
            _vertEdgesOffset[i] = totalVertEdges;
            totalVertEdges += vertEdgesBuilder[i].Count;
        }
        _vertEdgesOffset[VertexCount] = totalVertEdges;

        _vertEdgesFlat = new int[totalVertEdges];
        for (int i = 0; i < VertexCount; i++)
        {
            var edges = vertEdgesBuilder[i];
            int off = _vertEdgesOffset[i];
            for (int j = 0; j < edges.Count; j++)
                _vertEdgesFlat[off + j] = edges[j];
        }

        // Build neighbor array from shared edges
        var neighborSets = new HashSet<int>[triCount];
        for (int i = 0; i < triCount; i++)
            neighborSets[i] = new HashSet<int>();

        for (int e = 0; e < _edges.Length; e++)
        {
            int start = _edgeTrisOffset[e];
            int end = _edgeTrisOffset[e + 1];
            for (int i = start; i < end; i++)
            {
                for (int j = i + 1; j < end; j++)
                {
                    int t1 = _edgeTrisFlat[i], t2 = _edgeTrisFlat[j];
                    neighborSets[t1].Add(t2);
                    neighborSets[t2].Add(t1);
                }
            }
        }

        _neighbors = new int[triCount][];
        for (int i = 0; i < triCount; i++)
            _neighbors[i] = neighborSets[i].ToArray();
    }

    private static int GetOrAddEdge(Dictionary<(int, int), int> edgeMap, List<(int, int)> edgeList,
        List<List<int>> edgeTrisBuilder, int v1, int v2, int triIdx)
    {
        var key = v1 <= v2 ? (v1, v2) : (v2, v1);
        if (!edgeMap.TryGetValue(key, out int edgeId))
        {
            edgeId = edgeList.Count;
            edgeMap[key] = edgeId;
            edgeList.Add(key);
            edgeTrisBuilder.Add(new List<int>());
        }
        edgeTrisBuilder[edgeId].Add(triIdx);
        return edgeId;
    }

    public ReadOnlySpan<int> TrianglesOfEdge(int edgeId)
    {
        int start = _edgeTrisOffset[edgeId];
        int end = _edgeTrisOffset[edgeId + 1];
        return new ReadOnlySpan<int>(_edgeTrisFlat, start, end - start);
    }

    public bool IsEdgeBoundary(int edgeId) =>
        _edgeTrisOffset[edgeId + 1] - _edgeTrisOffset[edgeId] == 1;

    public int[][] BuildNeighborArray() => _neighbors;

    public HashSet<int> FindBoundaryTriangles()
    {
        var result = new HashSet<int>();
        for (int e = 0; e < _edges.Length; e++)
        {
            if (!IsEdgeBoundary(e)) continue;
            var tris = TrianglesOfEdge(e);
            foreach (int t in tris)
                result.Add(t);
        }
        return result;
    }

    public HashSet<int> FindJointGroupBoundaryTriangles(SkinningReducer.JointPair[] triJointPairs)
    {
        var result = new HashSet<int>();
        for (int e = 0; e < _edges.Length; e++)
        {
            var tris = TrianglesOfEdge(e);
            if (tris.Length < 2) continue;

            var pair0 = triJointPairs[tris[0]];
            for (int i = 1; i < tris.Length; i++)
            {
                if (!triJointPairs[tris[i]].Equals(pair0))
                {
                    foreach (int t in tris)
                        result.Add(t);
                    break;
                }
            }
        }
        return result;
    }

    public static int[] BuildCanonicalPositionIds(Vector3[] positions)
    {
        var posKeyMap = new Dictionary<(int, int, int), int>();
        var canonId = new int[positions.Length];
        int nextPosId = 0;
        for (int i = 0; i < positions.Length; i++)
        {
            var key = (
                (int)MathF.Round(positions[i].X * 10000f),
                (int)MathF.Round(positions[i].Y * 10000f),
                (int)MathF.Round(positions[i].Z * 10000f));
            if (!posKeyMap.TryGetValue(key, out int id))
            {
                id = nextPosId++;
                posKeyMap[key] = id;
            }
            canonId[i] = id;
        }
        return canonId;
    }
}
