using GowEditor.Core.Resources;

namespace GowEditor.Editors.Inspector;

public class JointTreeNode
{
    public int JointIndex { get; set; }
    public Bone Joint { get; set; } = null!;
    public List<JointTreeNode> Children { get; set; } = new();

    public List<AttachedMeshPart> MeshParts { get; set; } = new();
    public List<AttachedCollisionBall> CollisionBalls { get; set; } = new();
    public List<AttachedCollisionMesh> CollisionMeshes { get; set; } = new();
    public List<AttachedEntity> Entities { get; set; } = new();
    public bool HasEmitter { get; set; }

    public bool HasAttachments =>
        MeshParts.Count > 0 ||
        CollisionBalls.Count > 0 ||
        CollisionMeshes.Count > 0 ||
        Entities.Count > 0 ||
        HasEmitter;
}

public class AttachedMeshPart
{
    public GowModel Model { get; set; } = null!;
    public GowMesh Mesh { get; set; } = null!;
    public int PartIndex { get; set; }
    public int JointId { get; set; }

    public string Label => $"{Model.Metadata.Name}.{Mesh.Metadata.Name} Part#{PartIndex}";
}

public class AttachedCollisionBall
{
    public GowCollision Collision { get; set; } = null!;
    public int BallIndex { get; set; }
    public int JointIndex { get; set; }
    public float Radius { get; set; }
    public System.Numerics.Vector3 Position { get; set; }

    public string Label => $"{Collision.Metadata.Name} Ball#{BallIndex}";
}

public class AttachedCollisionMesh
{
    public GowCollision Collision { get; set; } = null!;
    public int MeshIndex { get; set; }
    public int JointIndex { get; set; }
    public int PlaneCount { get; set; }

    public string Label => $"{Collision.Metadata.Name} Mesh#{MeshIndex}";
}

public class AttachedEntity
{
    public GowEntityData Entity { get; set; } = null!;
    public int EntityIndex { get; set; }
}

public class AttachedScript
{
    public GowScript Script { get; set; } = null!;
    public int ScriptIndex { get; set; }

    public string Label => Script.Metadata.Name;
    public string TargetName => Script.TargetName;
    public bool IsMirror => Script.IsMirror;
    public bool IsSky => Script.IsSky;
    public bool IsFog => Script.IsFog;
}

public class JointTreeBuilder
{
    public JointTreeNode? BuildTree(GowGameObjectPrototype obj, GowModel? model,
        List<GowEntityData>? entities = null)
    {
        if (obj.Skeleton == null || obj.Skeleton.Bones.Count == 0)
            return null;

        var skeleton = obj.Skeleton;

        var nodeMap = new Dictionary<int, JointTreeNode>();
        for (int i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];
            var node = new JointTreeNode
            {
                JointIndex = i,
                Joint = bone,
                HasEmitter = (bone.Flags & 0x1000) != 0
            };
            nodeMap[i] = node;
        }

        if (model != null)
        {
            AttachMeshParts(obj, model, nodeMap);
        }

        AttachCollisionElements(obj, nodeMap);

        if (entities != null)
        {
            AttachEntities(entities, nodeMap);
        }

        JointTreeNode? root = null;
        for (int i = 0; i < skeleton.Bones.Count; i++)
        {
            var bone = skeleton.Bones[i];
            var node = nodeMap[i];

            if (bone.ParentIndex >= 0 && nodeMap.TryGetValue(bone.ParentIndex, out var parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                root = node;
            }
        }

        return root;
    }

    private void AttachMeshParts(GowGameObjectPrototype obj, GowModel model, Dictionary<int, JointTreeNode> nodeMap)
    {
        foreach (var mesh in model.Meshes)
        {
            if (mesh?.MeshData == null) continue;

            for (int partIndex = 0; partIndex < mesh.MeshData.Parts.Length; partIndex++)
            {
                var part = mesh.MeshData.Parts[partIndex];

                int jointId = part.JointId;
                if (jointId >= 0 && nodeMap.TryGetValue(jointId, out var jointNode))
                {
                    jointNode.MeshParts.Add(new AttachedMeshPart
                    {
                        Model = model,
                        Mesh = mesh,
                        PartIndex = partIndex,
                        JointId = jointId
                    });
                }
            }
        }
    }

    private void AttachEntities(List<GowEntityData> entities, Dictionary<int, JointTreeNode> nodeMap)
    {
        // Find root node (index 0) as fallback for unmapped JointIDs
        nodeMap.TryGetValue(0, out var rootNode);

        for (int i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            var targetNode = nodeMap.TryGetValue(entity.JointID, out var jointNode) ? jointNode : rootNode;
            targetNode?.Entities.Add(new AttachedEntity
            {
                Entity = entity,
                EntityIndex = i
            });
        }
    }

    private void AttachCollisionElements(GowGameObjectPrototype obj, Dictionary<int, JointTreeNode> nodeMap)
    {
        foreach (var collision in obj.Collisions)
        {
            if (collision?.Shape == null) continue;

            if (collision.Shape is CollisionBallHull ballHull)
            {
                for (int i = 0; i < ballHull.Balls.Length; i++)
                {
                    var ball = ballHull.Balls[i];
                    int jointIndex = ball.Joint;

                    if (jointIndex >= 0 && nodeMap.TryGetValue(jointIndex, out var jointNode))
                    {
                        jointNode.CollisionBalls.Add(new AttachedCollisionBall
                        {
                            Collision = collision,
                            BallIndex = i,
                            JointIndex = jointIndex,
                            Radius = ball.Coord.W,
                            Position = new System.Numerics.Vector3(ball.Coord.X, ball.Coord.Y, ball.Coord.Z)
                        });
                    }
                }

                for (int i = 0; i < ballHull.Meshes.Length; i++)
                {
                    var mesh = ballHull.Meshes[i];
                    int jointIndex = mesh.Joint;

                    if (jointIndex >= 0 && nodeMap.TryGetValue(jointIndex, out var jointNode))
                    {
                        jointNode.CollisionMeshes.Add(new AttachedCollisionMesh
                        {
                            Collision = collision,
                            MeshIndex = i,
                            JointIndex = jointIndex,
                            PlaneCount = mesh.Planes.Length
                        });
                    }
                }
            }
        }
    }

}
