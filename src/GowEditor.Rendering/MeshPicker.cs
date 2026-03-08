using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using OpenTK.Mathematics;

namespace GowEditor.Rendering;

public struct TriangleHitInfo
{
    public float Distance;
    public Vector3 HitPoint;
    public int PartIndex;
    public int GroupIndex;
    public int PrimitiveIndex;
    public int TriangleIndex;       // Triangle index within the primitive's Indices array (i/3)
    public int VertexIndex0;        // Raw vertex indices in the prim's Vertices array
    public int VertexIndex1;
    public int VertexIndex2;
    public int StripVertexOffset0;  // Position in the strip-order vertex array (for VIF mapping)
    public int StripVertexOffset1;
    public int StripVertexOffset2;
}

public static class MeshPicker
{
    public static float? RayAABBIntersection(Vector3 rayOrigin, Vector3 rayDir, Vector3 boxMin, Vector3 boxMax)
    {
        float tMin = float.NegativeInfinity;
        float tMax = float.PositiveInfinity;

        for (int i = 0; i < 3; i++)
        {
            float origin = i switch { 0 => rayOrigin.X, 1 => rayOrigin.Y, _ => rayOrigin.Z };
            float dir = i switch { 0 => rayDir.X, 1 => rayDir.Y, _ => rayDir.Z };
            float min = i switch { 0 => boxMin.X, 1 => boxMin.Y, _ => boxMin.Z };
            float max = i switch { 0 => boxMax.X, 1 => boxMax.Y, _ => boxMax.Z };

            if (Math.Abs(dir) < 1e-8f)
            {
                if (origin < min || origin > max)
                    return null;
            }
            else
            {
                float t1 = (min - origin) / dir;
                float t2 = (max - origin) / dir;

                if (t1 > t2)
                    (t1, t2) = (t2, t1);

                tMin = Math.Max(tMin, t1);
                tMax = Math.Min(tMax, t2);

                if (tMin > tMax)
                    return null;
            }
        }

        if (tMax < 0)
            return null;

        return tMin >= 0 ? tMin : tMax;
    }

    public static float? RayTriangleIntersection(Vector3 rayOrigin, Vector3 rayDir, Vector3 v0, Vector3 v1, Vector3 v2)
    {
        const float EPSILON = 1e-6f;

        var edge1 = v1 - v0;
        var edge2 = v2 - v0;
        var h = Vector3.Cross(rayDir, edge2);
        var det = Vector3.Dot(edge1, h);

        if (det > -EPSILON && det < EPSILON)
            return null;

        var invDet = 1.0f / det;
        var s = rayOrigin - v0;
        var u = invDet * Vector3.Dot(s, h);

        if (u < 0.0f || u > 1.0f)
            return null;

        var q = Vector3.Cross(s, edge1);
        var v = invDet * Vector3.Dot(rayDir, q);

        if (v < 0.0f || u + v > 1.0f)
            return null;

        var t = invDet * Vector3.Dot(edge2, q);

        if (t > EPSILON)
            return t;

        return null;
    }

    public static float? RayModelIntersection(
        Vector3 rayOrigin, Vector3 rayDir,
        GowModel model, Matrix4 transform,
        Skeleton? skeleton)
    {
        float? closestHit = null;
        bool hasSkinning = skeleton?.CurrentWorldMat != null;

        foreach (var mesh in model.Meshes)
        {
            if (mesh?.MeshData == null) continue;
            var meshData = mesh.MeshData;
            uint skeletonJointsCount = meshData.SkeletonJointsCount;
            var blendJoints = meshData.BlendJoints ?? Array.Empty<BlendJoint>();

            foreach (var part in meshData.Parts)
            {
                foreach (var group in part.Groups)
                {
                    foreach (var primitive in group.Primitives)
                    {
                        var vertices = primitive.Vertices;
                        var indices = primitive.Indices;
                        var jointMap = primitive.JointMaps.Length > 0 ? primitive.JointMaps[0] : null;
                        bool useInvertedMatrix = primitive.UseInvertedMatrix;

                        for (int i = 0; i + 2 < indices.Length; i += 3)
                        {
                            int i0 = indices[i];
                            int i1 = indices[i + 1];
                            int i2 = indices[i + 2];

                            if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length)
                                continue;

                            var v0 = TransformVertexForPicking(vertices[i0], jointMap, transform, skeleton, hasSkinning, useInvertedMatrix, skeletonJointsCount, blendJoints);
                            var v1 = TransformVertexForPicking(vertices[i1], jointMap, transform, skeleton, hasSkinning, useInvertedMatrix, skeletonJointsCount, blendJoints);
                            var v2 = TransformVertexForPicking(vertices[i2], jointMap, transform, skeleton, hasSkinning, useInvertedMatrix, skeletonJointsCount, blendJoints);

                            var hit = RayTriangleIntersection(rayOrigin, rayDir, v0, v1, v2);
                            if (hit.HasValue)
                            {
                                if (!closestHit.HasValue || hit.Value < closestHit.Value)
                                    closestHit = hit.Value;
                            }
                        }
                    }
                }
            }
        }

        return closestHit;
    }

    public static TriangleHitInfo? RayModelTriangleIntersection(
        Vector3 rayOrigin, Vector3 rayDir,
        GowModel model, Matrix4 transform,
        Skeleton? skeleton)
    {
        TriangleHitInfo? best = null;
        bool hasSkinning = skeleton?.CurrentWorldMat != null;

        foreach (var mesh in model.Meshes)
        {
            if (mesh?.MeshData == null) continue;
            var meshData = mesh.MeshData;
            uint skeletonJointsCount = meshData.SkeletonJointsCount;
            var blendJoints = meshData.BlendJoints ?? Array.Empty<BlendJoint>();

            for (int pi = 0; pi < meshData.Parts.Length; pi++)
            {
                var part = meshData.Parts[pi];
                for (int gi = 0; gi < part.Groups.Length; gi++)
                {
                    var group = part.Groups[gi];
                    for (int pri = 0; pri < group.Primitives.Length; pri++)
                    {
                        var primitive = group.Primitives[pri];
                        var vertices = primitive.Vertices;
                        var indices = primitive.Indices;
                        var jointMap = primitive.JointMaps.Length > 0 ? primitive.JointMaps[0] : null;
                        bool useInvertedMatrix = primitive.UseInvertedMatrix;

                        for (int i = 0; i + 2 < indices.Length; i += 3)
                        {
                            int i0 = indices[i];
                            int i1 = indices[i + 1];
                            int i2 = indices[i + 2];

                            if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length)
                                continue;

                            var v0 = TransformVertexForPicking(vertices[i0], jointMap, transform, skeleton, hasSkinning, useInvertedMatrix, skeletonJointsCount, blendJoints);
                            var v1 = TransformVertexForPicking(vertices[i1], jointMap, transform, skeleton, hasSkinning, useInvertedMatrix, skeletonJointsCount, blendJoints);
                            var v2 = TransformVertexForPicking(vertices[i2], jointMap, transform, skeleton, hasSkinning, useInvertedMatrix, skeletonJointsCount, blendJoints);

                            var hit = RayTriangleIntersection(rayOrigin, rayDir, v0, v1, v2);
                            if (hit.HasValue && (!best.HasValue || hit.Value < best.Value.Distance))
                            {
                                best = new TriangleHitInfo
                                {
                                    Distance = hit.Value,
                                    HitPoint = rayOrigin + rayDir * hit.Value,
                                    PartIndex = pi,
                                    GroupIndex = gi,
                                    PrimitiveIndex = pri,
                                    TriangleIndex = i / 3,
                                    VertexIndex0 = i0,
                                    VertexIndex1 = i1,
                                    VertexIndex2 = i2,
                                    StripVertexOffset0 = i0,
                                    StripVertexOffset1 = i1,
                                    StripVertexOffset2 = i2,
                                };
                            }
                        }
                    }
                }
            }
        }

        return best;
    }

    public static Vector3 TransformVertexForPicking(
        Vertex vertex,
        uint[]? jointMap,
        Matrix4 objectTransform,
        Skeleton? skeleton,
        bool hasSkinning,
        bool useInvertedMatrix,
        uint skeletonJointsCount,
        BlendJoint[] blendJoints)
    {
        var pos = new Vector3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z);

        if (hasSkinning && skeleton?.CurrentWorldMat != null && jointMap != null)
        {
            int boneIndex0 = vertex.JointIndex1;
            int boneIndex1 = vertex.JointIndex2;
            // Match shader convention: aBoneWeight (raw) goes to JointIndex1
            float weight0 = vertex.Weight;           // Raw weight for JointIndex1
            float weight1 = 1.0f - vertex.Weight;    // Complement for JointIndex2

            if (boneIndex0 < jointMap.Length)
            {
                uint mappedJoint0 = jointMap[boneIndex0];
                var mat0 = ComputeBoneMatrixForPicking(skeleton, mappedJoint0, useInvertedMatrix, skeletonJointsCount, blendJoints);
                var skinned0 = (new Vector4(pos, 1.0f) * mat0).Xyz;

                if (weight1 > 0.001f && boneIndex1 < jointMap.Length)
                {
                    uint mappedJoint1 = jointMap[boneIndex1];
                    var mat1 = ComputeBoneMatrixForPicking(skeleton, mappedJoint1, useInvertedMatrix, skeletonJointsCount, blendJoints);
                    var skinned1 = (new Vector4(pos, 1.0f) * mat1).Xyz;
                    pos = skinned0 * weight0 + skinned1 * weight1;
                }
                else
                {
                    pos = skinned0;
                }
            }
        }

        return (new Vector4(pos, 1.0f) * objectTransform).Xyz;
    }

    public static Matrix4 ComputeBoneMatrixForPicking(
        Skeleton skeleton,
        uint mappedJoint,
        bool useInvertedMatrix,
        uint skeletonJointsCount,
        BlendJoint[] blendJoints)
    {
        if (mappedJoint < skeletonJointsCount)
        {
            int jointId = (int)mappedJoint;
            if (jointId < 0 || jointId >= skeleton.CurrentWorldMat.Length)
                return Matrix4.Identity;

            var worldMat = skeleton.CurrentWorldMat[jointId];

            if (useInvertedMatrix && skeleton.InverseBindPose != null && jointId < skeleton.InverseBindPose.Length)
            {
                var invBindPose = skeleton.InverseBindPose[jointId];
                var combined = invBindPose * worldMat;
                return ConvertToOpenTK(combined);
            }
            else
            {
                return ConvertToOpenTK(worldMat);
            }
        }
        else
        {
            int blendIndex = (int)(mappedJoint - skeletonJointsCount);
            if (blendIndex >= 0 && blendIndex < blendJoints.Length)
            {
                var blendJoint = blendJoints[blendIndex];
                var blendedMat = new System.Numerics.Matrix4x4();

                for (int j = 0; j < blendJoint.JointIds.Length; j++)
                {
                    int jointId = (int)blendJoint.JointIds[j];
                    float weight = blendJoint.Weights[j];

                    System.Numerics.Matrix4x4 jointMat;
                    if (jointId >= 0 && jointId < skeleton.CurrentWorldMat.Length)
                    {
                        var worldMat = skeleton.CurrentWorldMat[jointId];
                        if (useInvertedMatrix && skeleton.InverseBindPose != null && jointId < skeleton.InverseBindPose.Length)
                        {
                            jointMat = skeleton.InverseBindPose[jointId] * worldMat;
                        }
                        else
                        {
                            jointMat = worldMat;
                        }
                    }
                    else
                    {
                        jointMat = System.Numerics.Matrix4x4.Identity;
                    }

                    blendedMat.M11 += jointMat.M11 * weight;
                    blendedMat.M12 += jointMat.M12 * weight;
                    blendedMat.M13 += jointMat.M13 * weight;
                    blendedMat.M14 += jointMat.M14 * weight;
                    blendedMat.M21 += jointMat.M21 * weight;
                    blendedMat.M22 += jointMat.M22 * weight;
                    blendedMat.M23 += jointMat.M23 * weight;
                    blendedMat.M24 += jointMat.M24 * weight;
                    blendedMat.M31 += jointMat.M31 * weight;
                    blendedMat.M32 += jointMat.M32 * weight;
                    blendedMat.M33 += jointMat.M33 * weight;
                    blendedMat.M34 += jointMat.M34 * weight;
                    blendedMat.M41 += jointMat.M41 * weight;
                    blendedMat.M42 += jointMat.M42 * weight;
                    blendedMat.M43 += jointMat.M43 * weight;
                    blendedMat.M44 += jointMat.M44 * weight;
                }

                return ConvertToOpenTK(blendedMat);
            }
            return Matrix4.Identity;
        }
    }

    public static float? RayLineIntersection(
        Vector3 rayOrigin, Vector3 rayDir,
        Vector3 lineStart, Vector3 lineEnd, float threshold)
    {
        var lineDir = lineEnd - lineStart;
        var lineLen = lineDir.Length;
        if (lineLen < 0.001f) return null;
        lineDir /= lineLen;

        var w0 = rayOrigin - lineStart;

        float a = Vector3.Dot(rayDir, rayDir);
        float b = Vector3.Dot(rayDir, lineDir);
        float c = Vector3.Dot(lineDir, lineDir);
        float d = Vector3.Dot(rayDir, w0);
        float e = Vector3.Dot(lineDir, w0);

        float denom = a * c - b * b;
        if (Math.Abs(denom) < 0.0001f)
            return null;

        float tRay = (b * e - c * d) / denom;
        float tLine = (a * e - b * d) / denom;

        if (tLine < 0) tLine = 0;
        else if (tLine > lineLen) tLine = lineLen;

        if (tRay < 0) return null;

        var closestOnRay = rayOrigin + rayDir * tRay;
        var closestOnLine = lineStart + lineDir * tLine;

        float dist = (closestOnRay - closestOnLine).Length;

        if (dist <= threshold)
            return tRay;

        return null;
    }

    public static float? RayMeshIntersection(
        Vector3 rayOrigin, Vector3 rayDir,
        GowMesh mesh, Matrix4 transform)
    {
        if (mesh.MeshData == null) return null;

        float? closestHit = null;
        var meshData = mesh.MeshData;

        foreach (var part in meshData.Parts)
        {
            foreach (var group in part.Groups)
            {
                foreach (var primitive in group.Primitives)
                {
                    var vertices = primitive.Vertices;
                    var indices = primitive.Indices;

                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        int i0 = indices[i];
                        int i1 = indices[i + 1];
                        int i2 = indices[i + 2];

                        if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length)
                            continue;

                        var v0 = (new Vector4(vertices[i0].Position.X, vertices[i0].Position.Y, vertices[i0].Position.Z, 1.0f) * transform).Xyz;
                        var v1 = (new Vector4(vertices[i1].Position.X, vertices[i1].Position.Y, vertices[i1].Position.Z, 1.0f) * transform).Xyz;
                        var v2 = (new Vector4(vertices[i2].Position.X, vertices[i2].Position.Y, vertices[i2].Position.Z, 1.0f) * transform).Xyz;

                        var hit = RayTriangleIntersection(rayOrigin, rayDir, v0, v1, v2);
                        if (hit.HasValue)
                        {
                            if (!closestHit.HasValue || hit.Value < closestHit.Value)
                                closestHit = hit.Value;
                        }
                    }
                }
            }
        }

        return closestHit;
    }

    public static float? RaySphereIntersection(Vector3 rayOrigin, Vector3 rayDir, Vector3 center, float radius)
    {
        var oc = rayOrigin - center;
        float a = Vector3.Dot(rayDir, rayDir);
        float b = 2.0f * Vector3.Dot(oc, rayDir);
        float c = Vector3.Dot(oc, oc) - radius * radius;
        float discriminant = b * b - 4 * a * c;

        if (discriminant < 0)
            return null;

        float sqrtDisc = MathF.Sqrt(discriminant);
        float t0 = (-b - sqrtDisc) / (2 * a);
        float t1 = (-b + sqrtDisc) / (2 * a);

        if (t0 > 0) return t0;
        if (t1 > 0) return t1;
        return null;
    }

    public struct CollisionHitInfo
    {
        public float Distance;
        public int ElementIndex;
        public bool IsBall; // true=ball, false=mesh/triangle/quad
    }

    public static CollisionHitInfo? RayBallHullIntersection(
        Vector3 rayOrigin, Vector3 rayDir,
        CollisionBallHull ballHull, Matrix4 objectTransform,
        Skeleton? skeleton)
    {
        CollisionHitInfo? best = null;

        bool hasValidSkeleton = skeleton?.CurrentWorldMat != null &&
                                skeleton.Bones.Count > 0;

        for (int bi = 0; bi < ballHull.Balls.Length; bi++)
        {
            var ball = ballHull.Balls[bi];
            Matrix4 jointTransform = Matrix4.Identity;

            if (hasValidSkeleton && ball.Joint >= 0 && ball.Joint < skeleton!.CurrentWorldMat!.Length)
            {
                var mat = skeleton.CurrentWorldMat[ball.Joint];
                if (mat.M11 != 0 || mat.M22 != 0 || mat.M33 != 0 || mat.M44 != 0)
                    jointTransform = ConvertToOpenTK(mat);
            }

            var position = new Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z);
            var radius = ball.Coord.W;
            position = (new Vector4(position, 1.0f) * jointTransform * objectTransform).Xyz;

            var hit = RaySphereIntersection(rayOrigin, rayDir, position, radius);
            if (hit.HasValue && (!best.HasValue || hit.Value < best.Value.Distance))
            {
                best = new CollisionHitInfo { Distance = hit.Value, ElementIndex = bi, IsBall = true };
            }
        }

        for (int mi = 0; mi < ballHull.Meshes.Length; mi++)
        {
            var mesh = ballHull.Meshes[mi];
            Matrix4 jointTransform = Matrix4.Identity;

            if (hasValidSkeleton && mesh.Joint >= 0 && mesh.Joint < skeleton!.CurrentWorldMat!.Length)
            {
                var mat = skeleton.CurrentWorldMat[mesh.Joint];
                if (mat.M11 != 0 || mat.M22 != 0 || mat.M33 != 0 || mat.M44 != 0)
                    jointTransform = ConvertToOpenTK(mat);
            }

            var hull = ConvexHullBuilder.Build(mesh.Planes);
            if (hull.Vertices == null || hull.TriangleIndices == null) continue;

            var combinedTransform = jointTransform * objectTransform;
            for (int ti = 0; ti + 2 < hull.TriangleIndices.Length; ti += 3)
            {
                var v0 = ConvertVector3(hull.Vertices[hull.TriangleIndices[ti]]);
                var v1 = ConvertVector3(hull.Vertices[hull.TriangleIndices[ti + 1]]);
                var v2 = ConvertVector3(hull.Vertices[hull.TriangleIndices[ti + 2]]);

                v0 = (new Vector4(v0, 1.0f) * combinedTransform).Xyz;
                v1 = (new Vector4(v1, 1.0f) * combinedTransform).Xyz;
                v2 = (new Vector4(v2, 1.0f) * combinedTransform).Xyz;

                var hit = RayTriangleIntersection(rayOrigin, rayDir, v0, v1, v2);
                if (hit.HasValue && (!best.HasValue || hit.Value < best.Value.Distance))
                {
                    best = new CollisionHitInfo { Distance = hit.Value, ElementIndex = mi, IsBall = false };
                }
            }
        }

        return best;
    }

    public struct RibSheetHitInfo
    {
        public float Distance;
        public int ElementIndex;
        public bool IsQuad; // false=triangle, true=quad
    }

    public static RibSheetHitInfo? RayRibSheetIntersection(
        Vector3 rayOrigin, Vector3 rayDir,
        CollisionRibSheet ribSheet, Matrix4 objectTransform)
    {
        RibSheetHitInfo? best = null;

        for (int ti = 0; ti < ribSheet.Triangles.Length; ti++)
        {
            var tri = ribSheet.Triangles[ti];
            if (tri.Indexes[0] >= ribSheet.Vertices.Length ||
                tri.Indexes[1] >= ribSheet.Vertices.Length ||
                tri.Indexes[2] >= ribSheet.Vertices.Length)
                continue;

            var v0 = ConvertVector3(ribSheet.Vertices[tri.Indexes[0]]);
            var v1 = ConvertVector3(ribSheet.Vertices[tri.Indexes[1]]);
            var v2 = ConvertVector3(ribSheet.Vertices[tri.Indexes[2]]);

            v0 = (new Vector4(v0, 1.0f) * objectTransform).Xyz;
            v1 = (new Vector4(v1, 1.0f) * objectTransform).Xyz;
            v2 = (new Vector4(v2, 1.0f) * objectTransform).Xyz;

            var hit = RayTriangleIntersection(rayOrigin, rayDir, v0, v1, v2);
            if (hit.HasValue && (!best.HasValue || hit.Value < best.Value.Distance))
            {
                best = new RibSheetHitInfo { Distance = hit.Value, ElementIndex = ti, IsQuad = false };
            }
        }

        for (int qi = 0; qi < ribSheet.Quads.Length; qi++)
        {
            var quad = ribSheet.Quads[qi];
            if (quad.Indexes[0] >= ribSheet.Vertices.Length ||
                quad.Indexes[1] >= ribSheet.Vertices.Length ||
                quad.Indexes[2] >= ribSheet.Vertices.Length ||
                quad.Indexes[3] >= ribSheet.Vertices.Length)
                continue;

            var v0 = ConvertVector3(ribSheet.Vertices[quad.Indexes[0]]);
            var v1 = ConvertVector3(ribSheet.Vertices[quad.Indexes[1]]);
            var v2 = ConvertVector3(ribSheet.Vertices[quad.Indexes[2]]);
            var v3 = ConvertVector3(ribSheet.Vertices[quad.Indexes[3]]);

            v0 = (new Vector4(v0, 1.0f) * objectTransform).Xyz;
            v1 = (new Vector4(v1, 1.0f) * objectTransform).Xyz;
            v2 = (new Vector4(v2, 1.0f) * objectTransform).Xyz;
            v3 = (new Vector4(v3, 1.0f) * objectTransform).Xyz;

            // Split quad into 2 triangles
            var hit1 = RayTriangleIntersection(rayOrigin, rayDir, v0, v1, v2);
            var hit2 = RayTriangleIntersection(rayOrigin, rayDir, v0, v2, v3);
            float? hit = null;
            if (hit1.HasValue && hit2.HasValue) hit = Math.Min(hit1.Value, hit2.Value);
            else hit = hit1 ?? hit2;

            if (hit.HasValue && (!best.HasValue || hit.Value < best.Value.Distance))
            {
                best = new RibSheetHitInfo { Distance = hit.Value, ElementIndex = qi, IsQuad = true };
            }
        }

        return best;
    }

    private static Vector3 ConvertVector3(System.Numerics.Vector3 v)
    {
        return new Vector3(v.X, v.Y, v.Z);
    }

    private static Matrix4 ConvertToOpenTK(System.Numerics.Matrix4x4 m)
    {
        return new Matrix4(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44
        );
    }
}
