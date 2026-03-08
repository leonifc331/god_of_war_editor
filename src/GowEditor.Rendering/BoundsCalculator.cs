using OpenTK.Mathematics;
using GowEditor.Core.Resources;
using GowEditor.Serialization;

namespace GowEditor.Rendering;

public static class BoundsCalculator
{
    public struct BoundsResult
    {
        public Vector3 Min;
        public Vector3 Max;
        public bool HasGeometry;  // True if bounds came from actual mesh geometry
        public readonly Vector3 Center => (Min + Max) * 0.5f;
        public readonly Vector3 Size => Max - Min;
        public readonly bool IsValid => Min.X <= Max.X;

        public static BoundsResult Empty() => new()
        {
            Min = new Vector3(float.PositiveInfinity),
            Max = new Vector3(float.NegativeInfinity),
            HasGeometry = false
        };

        public void Expand(Vector3 point)
        {
            Min = Vector3.ComponentMin(Min, point);
            Max = Vector3.ComponentMax(Max, point);
        }

        public void Expand(BoundsResult other)
        {
            if (!other.IsValid) return;
            Min = Vector3.ComponentMin(Min, other.Min);
            Max = Vector3.ComponentMax(Max, other.Max);
            HasGeometry = HasGeometry || other.HasGeometry;
        }
    }

    public static BoundsResult CalculateModelBounds(
        GowModel model,
        Matrix4 objectTransform,
        Skeleton? skeleton = null)
    {
        var bounds = BoundsResult.Empty();

        foreach (var gowMesh in model.Meshes)
        {
            if (gowMesh?.MeshData == null) continue;
            var meshBounds = CalculateMeshBounds(gowMesh.MeshData, objectTransform, skeleton);
            bounds.Expand(meshBounds);
        }

        return bounds;
    }

    public static BoundsResult CalculateMeshBounds(
        Mesh mesh,
        Matrix4 objectTransform,
        Skeleton? skeleton = null)
    {
        var bounds = BoundsResult.Empty();
        bool hasSkinning = skeleton?.CurrentWorldMat != null && mesh.SkeletonJointsCount > 0;
        bool hasAnyGeometry = false;

        foreach (var part in mesh.Parts)
        {
            foreach (var group in part.Groups)
            {
                // Use pre-calculated bounding boxes if available and no skinning
                if (group.HasBbox && !hasSkinning && group.BoundingBoxes.Length > 0)
                {
                    foreach (var bbox in group.BoundingBoxes)
                    {
                        var center = new Vector3(bbox.Pos.X, bbox.Pos.Y, bbox.Pos.Z);
                        var halfSize = new Vector3(bbox.Size);

                        var min = center - halfSize;
                        var max = center + halfSize;

                        // Transform 8 corners of the bounding box
                        ExpandBoundsWithTransformedBox(ref bounds, min, max, objectTransform);
                        hasAnyGeometry = true;
                    }
                }
                else
                {
                    // Calculate from vertices
                    foreach (var primitive in group.Primitives)
                    {
                        bool useInvertedMatrix = primitive.UseInvertedMatrix;

                        // Use all instance JointMaps for bounds (each instance places geometry at a different joint)
                        int instanceCount = primitive.JointMaps.Length > 0 ? primitive.JointMaps.Length : 1;
                        for (int inst = 0; inst < instanceCount; inst++)
                        {
                            var jointMap = primitive.JointMaps.Length > inst ? primitive.JointMaps[inst] : null;

                            foreach (var vertex in primitive.Vertices)
                            {
                                if (vertex.Skip) continue;

                                var pos = TransformVertex(
                                    vertex,
                                    jointMap,
                                    objectTransform,
                                    skeleton,
                                    hasSkinning,
                                    useInvertedMatrix,
                                    mesh.SkeletonJointsCount,
                                    mesh.BlendJoints);

                                bounds.Expand(pos);
                                hasAnyGeometry = true;
                            }
                        }
                    }
                }
            }
        }

        bounds.HasGeometry = hasAnyGeometry;
        return bounds;
    }

    private static void ExpandBoundsWithTransformedBox(
        ref BoundsResult bounds,
        Vector3 min,
        Vector3 max,
        Matrix4 transform)
    {
        // Transform all 8 corners of the box
        Vector3[] corners = new Vector3[8];
        corners[0] = new Vector3(min.X, min.Y, min.Z);
        corners[1] = new Vector3(max.X, min.Y, min.Z);
        corners[2] = new Vector3(min.X, max.Y, min.Z);
        corners[3] = new Vector3(max.X, max.Y, min.Z);
        corners[4] = new Vector3(min.X, min.Y, max.Z);
        corners[5] = new Vector3(max.X, min.Y, max.Z);
        corners[6] = new Vector3(min.X, max.Y, max.Z);
        corners[7] = new Vector3(max.X, max.Y, max.Z);

        foreach (var corner in corners)
        {
            var transformed = TransformPoint(corner, transform);
            bounds.Expand(transformed);
        }
    }

    private static Vector3 TransformVertex(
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
                var mat0 = ComputeBoneMatrix(skeleton, mappedJoint0, useInvertedMatrix, skeletonJointsCount, blendJoints);
                var skinned0 = TransformPoint(pos, mat0);

                if (weight1 > 0.001f && boneIndex1 < jointMap.Length)
                {
                    uint mappedJoint1 = jointMap[boneIndex1];
                    var mat1 = ComputeBoneMatrix(skeleton, mappedJoint1, useInvertedMatrix, skeletonJointsCount, blendJoints);
                    var skinned1 = TransformPoint(pos, mat1);
                    pos = skinned0 * weight0 + skinned1 * weight1;
                }
                else
                {
                    pos = skinned0;
                }
            }
        }

        return TransformPoint(pos, objectTransform);
    }

    private static Matrix4 ComputeBoneMatrix(
        Skeleton skeleton,
        uint mappedJoint,
        bool useInvertedMatrix,
        uint skeletonJointsCount,
        BlendJoint[] blendJoints)
    {
        if (mappedJoint < skeletonJointsCount)
        {
            return ComputeSkeletonJointMatrix(skeleton, (int)mappedJoint, useInvertedMatrix);
        }
        else
        {
            int blendIndex = (int)(mappedJoint - skeletonJointsCount);
            if (blendIndex >= 0 && blendIndex < blendJoints.Length)
            {
                return ComputeBlendJointMatrix(skeleton, blendJoints[blendIndex], useInvertedMatrix);
            }
            return Matrix4.Identity;
        }
    }

    private static Matrix4 ComputeSkeletonJointMatrix(Skeleton skeleton, int jointId, bool useInvertedMatrix)
    {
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

    private static Matrix4 ComputeBlendJointMatrix(Skeleton skeleton, BlendJoint blendJoint, bool useInvertedMatrix)
    {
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

    private static Vector3 TransformPoint(Vector3 point, Matrix4 matrix)
    {
        var result = new Vector4(point, 1.0f) * matrix;
        return result.Xyz;
    }

    private static Matrix4 ConvertToOpenTK(System.Numerics.Matrix4x4 mat)
    {
        return new Matrix4(
            mat.M11, mat.M12, mat.M13, mat.M14,
            mat.M21, mat.M22, mat.M23, mat.M24,
            mat.M31, mat.M32, mat.M33, mat.M34,
            mat.M41, mat.M42, mat.M43, mat.M44
        );
    }
}
