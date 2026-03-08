using GowEditor.Core.Resources;

namespace GowEditor.Core.Scene;

public class SceneBuilder
{
    public ContextNode BuildContextTree(GowContext context, IEnumerable<GowGameObjectInstance?> filteredInstances)
    {
        var contextNode = new ContextNode(context);

        foreach (var instance in filteredInstances)
        {
            if (instance == null) continue;
            var instanceNode = BuildInstanceNode(instance);
            contextNode.AddChild(instanceNode);
        }

        return contextNode;
    }

    public InstanceNode BuildInstanceNode(GowGameObjectInstance instance)
    {
        var node = new InstanceNode(instance);
        var obj = instance.Prototype.Value;

        if (obj?.Skeleton != null && obj.Skeleton.Bones.Count > 0)
        {
            var rootBones = obj.Skeleton.Bones.Where(b => b.ParentIndex < 0);
            foreach (var bone in rootBones)
            {
                var jointNode = BuildJointNode(bone, obj);
                node.AddChild(jointNode);
            }
        }

        foreach (var script in instance.Scripts)
        {
            node.AddChild(new ScriptNode(script!));
        }

        return node;
    }

    private JointNode BuildJointNode(Bone bone, GowGameObjectPrototype obj)
    {
        var jointNode = new JointNode(bone, bone.Index);

        foreach (var collision in obj.Collisions)
        {
            if (collision?.Shape is CollisionBallHull ballHull)
            {
                for (int i = 0; i < ballHull.Balls.Length; i++)
                {
                    if (ballHull.Balls[i].Joint == bone.Index)
                    {
                        jointNode.AddChild(new CollisionBallNode(
                            collision, i, $"{collision.Metadata.Name}_ball_{i}"));
                    }
                }

                for (int i = 0; i < ballHull.Meshes.Length; i++)
                {
                    if (ballHull.Meshes[i].Joint == bone.Index)
                    {
                        jointNode.AddChild(new CollisionMeshNode(
                            collision, i, $"{collision.Metadata.Name}_mesh_{i}"));
                    }
                }
            }
        }

        if ((bone.Flags & 0x1000) != 0)
        {
            jointNode.AddChild(new EmitterNode($"{bone.Name}_emitter"));
        }

        var childBones = obj.Skeleton!.Bones.Where(b => b.ParentIndex == bone.Index);
        foreach (var childBone in childBones)
        {
            jointNode.AddChild(BuildJointNode(childBone, obj));
        }

        return jointNode;
    }

}
