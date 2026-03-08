using System.Numerics;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowGameObjectPrototype : Resource
{
    public GoPrototype PrototypeData { get; set; } = new();
    public Skeleton? Skeleton { get; set; }

    public ResourceRef<GowModel> Model { get; }
    public ResourceRefList<GowCollision> Collisions { get; }
    public ResourceRef<GowAnimation> Animation { get; }
    public ResourceRefList<GowEntity> EntityResources { get; }

    public GowGameObjectPrototype()
    {
        Model = new(this);
        Collisions = new(this);
        Animation = new(this);
        EntityResources = new(this);
    }

    public static GowGameObjectPrototype CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "OBJ");
        var protoData = GoPrototype.Parse(buf);

        var proto = new GowGameObjectPrototype
        {
            PrototypeData = protoData,
            Skeleton = new Skeleton(protoData)
        };

        // Dependencies come via SetGroupDependencies later

        TwkHasher.RegisterStringsFromGameData(protoData.CollectNamesForHashing());

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
            // Dump raw OBJ header as hex for investigation
            ParseLog.WriteHexDump("obj_header.hex", ctx.Data, 0, Math.Min(0x80, ctx.Data.Length));
            ParseLog.WriteYaml("data.yaml", new
            {
                name = protoData.Name,
                jointsCount = protoData.JointsCount,
                flags = $"0x{protoData.Flags:X8}",
                gameObjectAnimJoint = protoData.GameObjectAnimJoint,
                joints = protoData.Joints.Select((j, i) => new
                {
                    index = i,
                    name = j.Name,
                    parentIdx = j._sParentIdx,
                    childIdx = j._sChildIdx,
                    siblingIdx = j._sSiblingIdx,
                    flags = $"0x{j._uFlags:X8}",
                    isSkinned = j.IsSkinned,
                    isQuaternion = j.IsQuaternion,
                    invId = j.InvId,
                    joIndex = j._sJOIndex,
                    maxZ = j._fMaxZ,
                    idlePosition = i < protoData.IdlePositions.Length
                        ? $"{protoData.IdlePositions[i].X}, {protoData.IdlePositions[i].Y}, {protoData.IdlePositions[i].Z}, {protoData.IdlePositions[i].W}" : null,
                    idleRotation = i < protoData.IdleRotations.Length
                        ? $"{protoData.IdleRotations[i].X}, {protoData.IdleRotations[i].Y}, {protoData.IdleRotations[i].Z}, {protoData.IdleRotations[i].W}" : null,
                    idleScale = i < protoData.IdleScales.Length
                        ? $"{protoData.IdleScales[i].X}, {protoData.IdleScales[i].Y}, {protoData.IdleScales[i].Z}, {protoData.IdleScales[i].W}" : null,
                }).ToArray(),
                parentToJointMatrices = protoData.ParentToJointMatrices.Select((m, i) => new
                {
                    index = i,
                    row0 = $"{m.M11}, {m.M12}, {m.M13}, {m.M14}",
                    row1 = $"{m.M21}, {m.M22}, {m.M23}, {m.M24}",
                    row2 = $"{m.M31}, {m.M32}, {m.M33}, {m.M34}",
                    row3 = $"{m.M41}, {m.M42}, {m.M43}, {m.M44}",
                }).ToArray(),
                externalMatrices = protoData.ExternalMatrices.Select((m, i) => new
                {
                    index = i,
                    row0 = $"{m.M11}, {m.M12}, {m.M13}, {m.M14}",
                    row1 = $"{m.M21}, {m.M22}, {m.M23}, {m.M24}",
                    row2 = $"{m.M31}, {m.M32}, {m.M33}, {m.M34}",
                    row3 = $"{m.M41}, {m.M42}, {m.M43}, {m.M44}",
                }).ToArray(),
                invBindPoseMatrices = protoData.InvBindPoseMatrices.Select((m, i) => new
                {
                    index = i,
                    row0 = $"{m.M11}, {m.M12}, {m.M13}, {m.M14}",
                    row1 = $"{m.M21}, {m.M22}, {m.M23}, {m.M24}",
                    row2 = $"{m.M31}, {m.M32}, {m.M33}, {m.M34}",
                    row3 = $"{m.M41}, {m.M42}, {m.M43}, {m.M44}",
                }).ToArray(),
                nonBakeablePivots = protoData.NonBakeablePivots.Select((v, i) => new
                {
                    index = i,
                    value = $"{v.X}, {v.Y}, {v.Z}, {v.W}",
                }).ToArray(),
            });
        }

        proto.Metadata.Type = "GowGameObjectPrototype";
        return proto;
    }

    public void MarkBonesDirty()
    {
        if (Skeleton == null) return;
        Skeleton.SyncToPrototypeData(PrototypeData);
        Metadata.IsDirty = true;
    }

    /// Called by WadImporter after all resources in the prototype's group are created.
    public override void SetGroupDependencies(List<Resource> deps)
    {
        foreach (var dep in deps)
        {
            switch (dep)
            {
                case GowModel model:
                    Model.Value = model;
                    break;
                case GowCollision collision:
                    Collisions.Add(collision);
                    break;
                case GowAnimation anim:
                    Animation.Value = anim;
                    break;
                case GowEntity entity:
                    EntityResources.Add(entity);
                    break;
            }
        }
    }
}

public class Skeleton
{
    public List<Bone> Bones { get; set; } = [];
    public Matrix4x4[] CurrentWorldMat { get; set; }
    public Matrix4x4[] BindPose { get; set; }
    public Matrix4x4[] InverseBindPose { get; set; }
    public Vector4[] NonBakeablePivots { get; set; } = [];
    public int GameObjectAnimJoint { get; set; }
    public int RootJointIndex { get; set; }

    public Skeleton(GoPrototype prototypeData)
    {
        Bones = prototypeData.Joints.Select((joint, index) =>
        {
            Vector3 position;
            Quaternion rotation;
            Vector3 scale;

            if (index < prototypeData.IdlePositions.Length && index < prototypeData.IdleRotations.Length && index < prototypeData.IdleScales.Length)
            {
                position = new Vector3(prototypeData.IdlePositions[index].X, prototypeData.IdlePositions[index].Y, prototypeData.IdlePositions[index].Z);

                var idleRot = prototypeData.IdleRotations[index];
                const float Q14_DIVISOR = 16384.0f;

                if (joint.IsQuaternion)
                {
                    rotation = new Quaternion(
                        idleRot.X / Q14_DIVISOR,
                        idleRot.Y / Q14_DIVISOR,
                        idleRot.Z / Q14_DIVISOR,
                        idleRot.W / Q14_DIVISOR
                    );
                    float lenSq = rotation.X * rotation.X + rotation.Y * rotation.Y +
                                  rotation.Z * rotation.Z + rotation.W * rotation.W;
                    if (lenSq < 0.0001f)
                        rotation = Quaternion.Identity;
                    else
                        rotation = Quaternion.Normalize(rotation);
                }
                else
                {
                    float eulerX = idleRot.X / Q14_DIVISOR * 360.0f;
                    float eulerY = idleRot.Y / Q14_DIVISOR * 360.0f;
                    float eulerZ = idleRot.Z / Q14_DIVISOR * 360.0f;

                    float radX = eulerX * MathF.PI / 180.0f;
                    float radY = eulerY * MathF.PI / 180.0f;
                    float radZ = eulerZ * MathF.PI / 180.0f;

                    rotation = FixedPoint.CreateFromEulerZYX(radX, radY, radZ);
                }

                scale = new Vector3(prototypeData.IdleScales[index].X, prototypeData.IdleScales[index].Y, prototypeData.IdleScales[index].Z);
            }
            else if (index < prototypeData.ParentToJointMatrices.Length)
            {
                Matrix4x4.Decompose(prototypeData.ParentToJointMatrices[index], out scale, out rotation, out position);
            }
            else
            {
                position = Vector3.Zero;
                rotation = Quaternion.Identity;
                scale = Vector3.One;
            }

            return new Bone
            {
                Index = index,
                Name = joint.Name,
                ParentIndex = joint._sParentIdx,
                Flags = joint._uFlags,
                LocalPosition = position,
                LocalRotation = rotation,
                LocalScale = scale,
                IdlePosition = position,
                IdleRotation = rotation,
                IdleScale = scale,
                IsSkinned = joint.IsSkinned,
                IsQuaternion = joint.IsQuaternion,
                InvId = joint.InvId
            };
        }).ToList();

        CurrentWorldMat = new Matrix4x4[Bones.Count];
        BindPose = prototypeData.ParentToJointMatrices.ToArray();
        InverseBindPose = new Matrix4x4[Bones.Count];

        for (int i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            InverseBindPose[i] = bone.IsSkinned ? prototypeData.InvBindPoseMatrices[bone.InvId] : Matrix4x4.Identity;
        }

        if (BindPose.Length < Bones.Count)
        {
            var temp = new Matrix4x4[Bones.Count];
            Array.Copy(BindPose, temp, BindPose.Length);
            for (int i = BindPose.Length; i < Bones.Count; i++)
                temp[i] = Matrix4x4.Identity;
            BindPose = temp;
        }

        NonBakeablePivots = prototypeData.NonBakeablePivots;
        GameObjectAnimJoint = prototypeData.GameObjectAnimJoint;

        RootJointIndex = 0;
        for (int i = 0; i < Bones.Count; i++)
        {
            if (Bones[i].ParentIndex < 0)
            {
                RootJointIndex = i;
                break;
            }
        }

        UpdatePose();
    }

    public void UpdatePose()
    {
        for (int i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            CurrentWorldMat[i] = (bone.ParentIndex >= 0 && bone.ParentIndex < Bones.Count)
                ? BindPose[i] * CurrentWorldMat[bone.ParentIndex]
                : BindPose[i];
        }
    }

    public void ResetToIdlePose()
    {
        foreach (var bone in Bones)
            bone.ResetToIdle();
    }

    public void UpdateAnimatedPose()
    {
        for (int i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            var localTransform = Matrix4x4.CreateScale(bone.LocalScale) *
                                 Matrix4x4.CreateFromQuaternion(bone.LocalRotation) *
                                 Matrix4x4.CreateTranslation(bone.LocalPosition);

            CurrentWorldMat[i] = (bone.ParentIndex >= 0 && bone.ParentIndex < Bones.Count)
                ? localTransform * CurrentWorldMat[bone.ParentIndex]
                : localTransform;
        }
    }

    public void SyncToPrototypeData(GoPrototype prototypeData)
    {
        const float Q14_DIVISOR = 16384.0f;

        for (int i = 0; i < Bones.Count; i++)
        {
            var bone = Bones[i];
            if (!bone.IsModified) continue;

            if (i < prototypeData.IdlePositions.Length)
            {
                prototypeData.IdlePositions[i] = new Vector4(bone.LocalPosition, prototypeData.IdlePositions[i].W);
            }

            if (i < prototypeData.IdleRotations.Length)
            {
                var joint = prototypeData.Joints[i];
                if (joint.IsQuaternion)
                {
                    var rawQ = bone.LocalRotation;
                    float qLenSq = rawQ.X * rawQ.X + rawQ.Y * rawQ.Y + rawQ.Z * rawQ.Z + rawQ.W * rawQ.W;
                    var q = qLenSq < 0.0001f ? Quaternion.Identity : Quaternion.Normalize(rawQ);
                    prototypeData.IdleRotations[i] = new Vector4Int(
                        (int)MathF.Round(q.X * Q14_DIVISOR),
                        (int)MathF.Round(q.Y * Q14_DIVISOR),
                        (int)MathF.Round(q.Z * Q14_DIVISOR),
                        (int)MathF.Round(q.W * Q14_DIVISOR)
                    );
                }
                else
                {
                    var euler = QuaternionToEulerZYX(bone.LocalRotation);
                    float degX = euler.X * 180.0f / MathF.PI;
                    float degY = euler.Y * 180.0f / MathF.PI;
                    float degZ = euler.Z * 180.0f / MathF.PI;
                    prototypeData.IdleRotations[i] = new Vector4Int(
                        (int)MathF.Round(degX / 360.0f * Q14_DIVISOR),
                        (int)MathF.Round(degY / 360.0f * Q14_DIVISOR),
                        (int)MathF.Round(degZ / 360.0f * Q14_DIVISOR),
                        prototypeData.IdleRotations[i].W
                    );
                }
            }

            if (i < prototypeData.IdleScales.Length)
            {
                prototypeData.IdleScales[i] = new Vector4(bone.LocalScale, prototypeData.IdleScales[i].W);
            }

            if (i < prototypeData.ParentToJointMatrices.Length)
            {
                prototypeData.ParentToJointMatrices[i] =
                    Matrix4x4.CreateScale(bone.LocalScale) *
                    Matrix4x4.CreateFromQuaternion(bone.LocalRotation) *
                    Matrix4x4.CreateTranslation(bone.LocalPosition);
            }

            bone.CommitToIdle();
        }

        prototypeData.NonBakeablePivots = NonBakeablePivots;
    }

    private static Vector3 QuaternionToEulerZYX(Quaternion q)
    {
        q = Quaternion.Normalize(q);

        float sinr_cosp = 2.0f * (q.W * q.X + q.Y * q.Z);
        float cosr_cosp = 1.0f - 2.0f * (q.X * q.X + q.Y * q.Y);
        float roll = MathF.Atan2(sinr_cosp, cosr_cosp);

        float sinp = 2.0f * (q.W * q.Y - q.Z * q.X);
        float pitch = MathF.Abs(sinp) >= 1.0f
            ? MathF.CopySign(MathF.PI / 2.0f, sinp)
            : MathF.Asin(sinp);

        float siny_cosp = 2.0f * (q.W * q.Z + q.X * q.Y);
        float cosy_cosp = 1.0f - 2.0f * (q.Y * q.Y + q.Z * q.Z);
        float yaw = MathF.Atan2(siny_cosp, cosy_cosp);

        return new Vector3(roll, pitch, yaw);
    }
}

public class Bone
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public short ParentIndex { get; set; }
    public uint Flags { get; set; }

    public Vector3 LocalPosition { get; set; }
    public Quaternion LocalRotation { get; set; }
    public Vector3 LocalScale { get; set; }

    public Vector3 IdlePosition { get; set; }
    public Quaternion IdleRotation { get; set; }
    public Vector3 IdleScale { get; set; }

    public bool IsSkinned { get; set; }
    public bool IsQuaternion { get; set; }
    public short InvId { get; set; } = -1;

    public void ResetToIdle()
    {
        LocalPosition = IdlePosition;
        LocalRotation = IdleRotation;
        LocalScale = IdleScale;
    }

    public void CommitToIdle()
    {
        IdlePosition = LocalPosition;
        IdleRotation = LocalRotation;
        IdleScale = LocalScale;
    }

    public bool IsModified =>
        LocalPosition != IdlePosition ||
        LocalRotation != IdleRotation ||
        LocalScale != IdleScale;
}
