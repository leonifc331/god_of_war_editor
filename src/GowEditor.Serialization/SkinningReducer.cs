namespace GowEditor.Serialization;

/// Reduces GLTF 4-bone skinning to PS2 GOW 2-bone format and manages joint pair grouping.
public static class SkinningReducer
{
    public const int MAX_JOINT_MAP_SIZE = 12; // Game VU1 limit: max skeleton joints per primitive

    public struct VertexSkinning
    {
        public int SkeletonJoint1;
        public int SkeletonJoint2;
        public float Weight; // Weight for joint1 (0-1), joint2 weight = 1-Weight (matches VU1 shader convention)
    }

    public struct JointPair : IEquatable<JointPair>
    {
        public int Joint1, Joint2; // Normalized: Joint1 <= Joint2

        public JointPair(int j1, int j2)
        {
            if (j1 <= j2) { Joint1 = j1; Joint2 = j2; }
            else { Joint1 = j2; Joint2 = j1; }
        }

        public bool Equals(JointPair other) => Joint1 == other.Joint1 && Joint2 == other.Joint2;
        public override bool Equals(object? obj) => obj is JointPair other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Joint1, Joint2);
    }

    /// Reduce 4-bone skinning to 2-bone by selecting the two highest-weighted influences.
    public static VertexSkinning ReduceSkinning(int[] joints, float[] weights)
    {
        int best1 = 0, best2 = -1;
        float w1 = weights[0], w2 = 0;

        for (int i = 1; i < 4; i++)
        {
            if (weights[i] > w1)
            {
                best2 = best1; w2 = w1;
                best1 = i; w1 = weights[i];
            }
            else if (weights[i] > w2)
            {
                best2 = i; w2 = weights[i];
            }
        }

        int j1 = joints[best1];
        int j2 = best2 >= 0 ? joints[best2] : j1;

        // When the second weight is negligible, snap to single-bone but preserve joint pair
        if (w2 <= 0.0001f)
            return new VertexSkinning { SkeletonJoint1 = Math.Min(j1, j2), SkeletonJoint2 = Math.Max(j1, j2),
                Weight = j1 <= j2 ? 1.0f : 0.0f };

        float total = w1 + w2;
        float normalizedW1 = w1 / total;

        // Normalize pair ordering: j1 <= j2
        if (j1 > j2)
        {
            (j1, j2) = (j2, j1);
            normalizedW1 = 1.0f - normalizedW1;
        }

        return new VertexSkinning { SkeletonJoint1 = j1, SkeletonJoint2 = j2, Weight = normalizedW1 };
    }

    /// Group triangles by the dominant joint pair across their 3 vertices (majority vote).
    public static Dictionary<JointPair, List<int>> GroupTrianglesByJointPair(
        int[] indices, VertexSkinning[] skinning)
    {
        var groups = new Dictionary<JointPair, List<int>>();
        int triCount = indices.Length / 3;

        for (int t = 0; t < triCount; t++)
        {
            var pairs = new JointPair[3];
            for (int j = 0; j < 3; j++)
            {
                var s = skinning[indices[t * 3 + j]];
                pairs[j] = new JointPair(s.SkeletonJoint1, s.SkeletonJoint2);
            }

            JointPair chosen;
            if (pairs[0].Equals(pairs[1]) || pairs[0].Equals(pairs[2]))
                chosen = pairs[0];
            else if (pairs[1].Equals(pairs[2]))
                chosen = pairs[1];
            else
                chosen = pairs[0];

            if (!groups.TryGetValue(chosen, out var list))
            {
                list = new List<int>();
                groups[chosen] = list;
            }
            list.Add(t);
        }

        return groups;
    }

    /// Partition triangle indices into subsets where each subset references at most MAX_JOINT_MAP_SIZE unique joints.
    public static List<int[]> SplitIndicesByJointLimit(int[] indices, VertexSkinning[] skinning)
    {
        var groups = GroupTrianglesByJointPair(indices, skinning);

        var groupJoints = new Dictionary<JointPair, HashSet<int>>();
        foreach (var (pair, triIndices) in groups)
        {
            var joints = new HashSet<int> { pair.Joint1, pair.Joint2 };
            foreach (int tri in triIndices)
            {
                for (int j = 0; j < 3; j++)
                {
                    var s = skinning[indices[tri * 3 + j]];
                    joints.Add(s.SkeletonJoint1);
                    joints.Add(s.SkeletonJoint2);
                }
            }
            groupJoints[pair] = joints;
        }

        var partitions = new List<(HashSet<int> joints, List<int> triangles)>();

        // Sort groups by joint index so spatially adjacent body parts cluster together
        var sortedGroups = groups.OrderBy(g => g.Key.Joint1).ThenBy(g => g.Key.Joint2);

        foreach (var (pair, triIndices) in sortedGroups)
        {
            var groupJointSet = groupJoints[pair];

            (HashSet<int> joints, List<int> triangles)? bestPartition = null;
            int bestNewJoints = int.MaxValue;

            foreach (var partition in partitions)
            {
                var combined = new HashSet<int>(partition.joints);
                combined.UnionWith(groupJointSet);
                if (combined.Count <= MAX_JOINT_MAP_SIZE)
                {
                    int newJoints = combined.Count - partition.joints.Count;
                    if (newJoints < bestNewJoints)
                    {
                        bestNewJoints = newJoints;
                        bestPartition = partition;
                    }
                }
            }

            if (bestPartition != null)
            {
                bestPartition.Value.joints.UnionWith(groupJointSet);
                foreach (int tri in triIndices)
                {
                    bestPartition.Value.triangles.Add(indices[tri * 3]);
                    bestPartition.Value.triangles.Add(indices[tri * 3 + 1]);
                    bestPartition.Value.triangles.Add(indices[tri * 3 + 2]);
                }
            }
            else
            {
                var newTriangles = new List<int>();
                foreach (int tri in triIndices)
                {
                    newTriangles.Add(indices[tri * 3]);
                    newTriangles.Add(indices[tri * 3 + 1]);
                    newTriangles.Add(indices[tri * 3 + 2]);
                }
                partitions.Add((new HashSet<int>(groupJointSet), newTriangles));
            }
        }

        return partitions.Select(p => p.triangles.ToArray()).ToList();
    }
}
