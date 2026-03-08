using System.Numerics;

namespace GowEditor.Core;

/// Computes convex hull geometry from a set of half-space planes using 3-plane intersections.
/// Plane equation: dot(normal, point) + D = 0, inside: dot(normal, point) + D <= 0
public static class ConvexHullBuilder
{
    public struct ConvexHullResult
    {
        public Vector3[] Vertices;
        public int[] EdgeIndices;
        public int[] TriangleIndices;
        public int[] FacePlaneIndices;
    }

    public static ConvexHullResult Build(Vector4[] planes)
    {
        if (planes.Length < 4)
            return default;

        var vertices = new List<Vector3>();
        // Track which 3 planes formed each vertex
        var vertexPlanes = new List<(int p0, int p1, int p2)>();

        int n = planes.Length;

        // Enumerate all C(N,3) plane triples
        for (int i = 0; i < n - 2; i++)
        {
            for (int j = i + 1; j < n - 1; j++)
            {
                for (int k = j + 1; k < n; k++)
                {
                    if (!Intersect3Planes(planes[i], planes[j], planes[k], out var point))
                        continue;

                    // Check that the point is inside (or on) all other planes
                    bool inside = true;
                    for (int p = 0; p < n; p++)
                    {
                        if (p == i || p == j || p == k) continue;
                        var pl = planes[p];
                        float dist = pl.X * point.X + pl.Y * point.Y + pl.Z * point.Z + pl.W;
                        if (dist > 0.01f)
                        {
                            inside = false;
                            break;
                        }
                    }

                    if (!inside) continue;

                    vertices.Add(point);
                    vertexPlanes.Add((i, j, k));
                }
            }
        }

        if (vertices.Count < 4)
            return default;

        // Deduplicate vertices that are very close (can happen with near-degenerate plane configs)
        var uniqueVerts = new List<Vector3>();
        var vertexRemap = new int[vertices.Count];
        // Also remap plane ownership
        var uniquePlaneOwnership = new List<HashSet<int>>();

        for (int i = 0; i < vertices.Count; i++)
        {
            int found = -1;
            for (int j = 0; j < uniqueVerts.Count; j++)
            {
                if (Vector3.DistanceSquared(vertices[i], uniqueVerts[j]) < 0.001f)
                {
                    found = j;
                    break;
                }
            }

            if (found >= 0)
            {
                vertexRemap[i] = found;
                var (p0, p1, p2) = vertexPlanes[i];
                uniquePlaneOwnership[found].Add(p0);
                uniquePlaneOwnership[found].Add(p1);
                uniquePlaneOwnership[found].Add(p2);
            }
            else
            {
                vertexRemap[i] = uniqueVerts.Count;
                var (p0, p1, p2) = vertexPlanes[i];
                uniquePlaneOwnership.Add(new HashSet<int> { p0, p1, p2 });
                uniqueVerts.Add(vertices[i]);
            }
        }

        if (uniqueVerts.Count < 4)
            return default;

        // Build per-plane vertex lists
        var planeVertices = new List<int>[n];
        for (int p = 0; p < n; p++)
            planeVertices[p] = new List<int>();

        for (int vi = 0; vi < uniqueVerts.Count; vi++)
        {
            foreach (int p in uniquePlaneOwnership[vi])
                planeVertices[p].Add(vi);
        }

        // For each plane with >= 3 vertices, sort by angle and emit edges + triangles
        var edgeIndices = new List<int>();
        var triIndices = new List<int>();
        var facePlaneIndices = new List<int>();
        var emittedEdges = new HashSet<long>();

        for (int p = 0; p < n; p++)
        {
            var faceVerts = planeVertices[p];
            if (faceVerts.Count < 3) continue;

            var normal = new Vector3(planes[p].X, planes[p].Y, planes[p].Z);

            // Compute face center
            var center = Vector3.Zero;
            foreach (int vi in faceVerts)
                center += uniqueVerts[vi];
            center /= faceVerts.Count;

            // Build local coordinate frame on the plane
            var up = MathF.Abs(Vector3.Dot(normal, Vector3.UnitY)) < 0.99f
                ? Vector3.UnitY : Vector3.UnitX;
            var tangent = Vector3.Normalize(Vector3.Cross(normal, up));
            var bitangent = Vector3.Cross(normal, tangent);

            // Sort vertices by angle around face center
            faceVerts.Sort((a, b) =>
            {
                var da = uniqueVerts[a] - center;
                var db = uniqueVerts[b] - center;
                float angleA = MathF.Atan2(Vector3.Dot(da, bitangent), Vector3.Dot(da, tangent));
                float angleB = MathF.Atan2(Vector3.Dot(db, bitangent), Vector3.Dot(db, tangent));
                return angleA.CompareTo(angleB);
            });

            // Emit edges (deduplicated)
            for (int i = 0; i < faceVerts.Count; i++)
            {
                int a = faceVerts[i];
                int b = faceVerts[(i + 1) % faceVerts.Count];
                long edgeKey = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (emittedEdges.Add(edgeKey))
                {
                    edgeIndices.Add(a);
                    edgeIndices.Add(b);
                }
            }

            // Fan triangulation
            for (int i = 1; i < faceVerts.Count - 1; i++)
            {
                triIndices.Add(faceVerts[0]);
                triIndices.Add(faceVerts[i]);
                triIndices.Add(faceVerts[i + 1]);
                facePlaneIndices.Add(p);
            }
        }

        return new ConvexHullResult
        {
            Vertices = uniqueVerts.ToArray(),
            EdgeIndices = edgeIndices.ToArray(),
            TriangleIndices = triIndices.ToArray(),
            FacePlaneIndices = facePlaneIndices.ToArray(),
        };
    }

    private static bool Intersect3Planes(Vector4 p1, Vector4 p2, Vector4 p3, out Vector3 point)
    {
        var n1 = new Vector3(p1.X, p1.Y, p1.Z);
        var n2 = new Vector3(p2.X, p2.Y, p2.Z);
        var n3 = new Vector3(p3.X, p3.Y, p3.Z);

        var cross23 = Vector3.Cross(n2, n3);
        float det = Vector3.Dot(n1, cross23);

        if (MathF.Abs(det) < 1e-6f)
        {
            point = default;
            return false;
        }

        // Plane equation: dot(N, P) + D = 0 => dot(N, P) = -D
        // Cramer's rule: P = (-d1 * cross(n2,n3) + -d2 * cross(n3,n1) + -d3 * cross(n1,n2)) / det
        var cross31 = Vector3.Cross(n3, n1);
        var cross12 = Vector3.Cross(n1, n2);

        point = (-p1.W * cross23 + -p2.W * cross31 + -p3.W * cross12) / det;
        return true;
    }
}
