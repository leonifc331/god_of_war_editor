using System.Numerics;

namespace GowEditor.Serialization;

/// OBJ file - skeleton with joints/bones and transformation data (goPrototype in GOW2 debug symbols)
/// Magic: 0x00040001 (GOW1) or 0x00010001 (GOW2)
///
/// Ghidra: This file format populates the goSkeleton runtime structure.
/// The goPrototype name comes from GOW2 beta debug symbols.
public class GoPrototype
{
    public const uint MAGIC = 0x00040001;
    public const uint GOW2_MAGIC = 0x00010001;

    public uint Magic { get; set; }
    public uint JointsCount { get; set; }
    public uint Flags { get; set; }        // _uParmFlags: bit 0 = allocate _pJointVisBuffer (per joint visibility for animations or scripts)
    public string Name { get; set; } = "";  // _cName from goPrototype

    public AnmJoint[] Joints { get; set; } = Array.Empty<AnmJoint>();
    public Matrix4x4[] ParentToJointMatrices { get; set; } = Array.Empty<Matrix4x4>();  // Matrixes1
    public Matrix4x4[] ExternalMatrices { get; set; } = Array.Empty<Matrix4x4>();       // Matrixes2
    public Matrix4x4[] InvBindPoseMatrices { get; set; } = Array.Empty<Matrix4x4>();    // Matrixes3
    public Vector4[] IdlePositions { get; set; } = Array.Empty<Vector4>();            // Vectors4
    public Vector4Int[] IdleRotations { get; set; } = Array.Empty<Vector4Int>();         // Vectors5 (Q.14)
    public Vector4[] IdleScales { get; set; } = Array.Empty<Vector4>();               // Vectors6
    public Vector4[] NonBakeablePivots { get; set; } = Array.Empty<Vector4>();        // Non-bakeable pivot transforms
    public int GameObjectAnimJoint { get; set; }  // _sGameObjectAnimJoint from anmJointMatrixBuffers

    public static GoPrototype Parse(BufStack buf)
    {
        var magic = buf.ReadU32();

        if (magic == MAGIC)
        {
            return ParseGow1(buf, magic);
        }
        else if (magic == GOW2_MAGIC)
        {
            return ParseGow2(buf, magic);
        }
        else
        {
            throw new InvalidDataException($"Invalid OBJ magic: 0x{magic:X8}");
        }
    }

    private static GoPrototype ParseGow1(BufStack buf, uint magic)
    {
        // OBJ header is 0x2C bytes (confirmed via Ghidra goServerContext::LoadClient @ 0x133ed0)
        // File layout: [magic:4][runtimePtrs:24][jointsCount:4][pJointHashes:4][flags:4][dataOffset:4]
        buf.SubBuf("OBJ_Header", 0, 0x2C);

        // NOTE: Parse() already consumed the magic (4 bytes), so current position is at 0x04
        // 0x04-0x1B: runtime pointer area (24 bytes) - contains PS2 RAM pointers, not a useful name
        var name = buf.ReadFixedString(0x18);       // file 0x04-0x1B: runtime pointers (read as string for compat)
        var jointsCount = buf.ReadU32();            // file 0x1C: _joints array count
        var pJointHashes = buf.ReadU32();           // file 0x20: _pJointHashes offset
        var flags = buf.ReadU32();                  // file 0x24: _uParmFlags
        var dataOffset = buf.ReadU32();             // file 0x28: Offset to anmJointMatrixBuffers data

        // Verbose logging removed - use ParseLog system with --parse-logs flag

        var obj = new GoPrototype
        {
            Magic = magic,
            JointsCount = jointsCount,
            Flags = flags,
            Name = name.TrimEnd('\0'),  // GOW1 stores the name in the file
            Joints = new AnmJoint[jointsCount]
        };

        // Parse joints - matches GOW2's anmJoint structure (16 bytes)
        // Joints start at 0x2C (immediately after header)
        buf.SubBuf($"Joints[{jointsCount}]", 0x2C, (int)jointsCount * 0x10);
        for (int i = 0; i < jointsCount; i++)
        {
            obj.Joints[i] = new AnmJoint
            {
                _uFlags = buf.ReadU32(),        // 0x0: _uFlags
                _sChildIdx = buf.ReadI16(),     // 0x4: _sChildIdx (first child)
                _sSiblingIdx = buf.ReadI16(),   // 0x6: _sSiblingIdx (next sibling)
                _sParentIdx = buf.ReadI16(),    // 0x8: _sParentIdx
                _sJOIndex = buf.ReadI16(),      // 0xA: _sJOIndex (external joint index)
                _fMaxZ = buf.ReadF32()          // 0xC: _fMaxZ (coefficient/max Z value)
            };
        }

        // Parse joint names
        int jointNamesOffset = 0x2C + (int)jointsCount * 0x10;
        buf.SubBuf($"JointNames[{jointsCount}]", jointNamesOffset, (int)jointsCount * 0x18);
        for (int i = 0; i < jointsCount; i++)
        {
            obj.Joints[i].Name = buf.ReadFixedString(0x18);
        }

        // Alignment padding between joint names and data section (dataOffset is 0x10-aligned)
        int jointNamesEnd = jointNamesOffset + (int)jointsCount * 0x18;
        int dOffInt = (int)dataOffset;
        if (dOffInt > jointNamesEnd)
            buf.SubBuf("AlignmentPadding", jointNamesEnd, dOffInt - jointNamesEnd);

        // Calculate InvId for each joint (index into InvBindPoseMatrices array)
        // InvId only increments for skinned joints
        short invId = 0;
        for (int i = 0; i < jointsCount; i++)
        {
            if (obj.Joints[i].IsSkinned)
            {
                obj.Joints[i].InvId = invId;
                invId++;
            }
        }

        // Parse transformation data at dataOffset
        // This matches GOW2's anmJointMatrixBuffers structure (0x30 bytes header)
        int dOff = (int)dataOffset; // shorthand for SubBuf offsets (relative to buf start)
        buf.SubBuf("anmJointMatrixBuffers_Header", dOff, 0x30);
        buf.Seek(dOff);
        var numJoints = buf.ReadU32();                           // 0x00: _uNumJoints
        var localOrientMatrixOffset = buf.ReadU32();             // 0x04: _uLocalOrientMatrixBufferByteOffset
        var numJointOrientMatrices = buf.ReadU32();              // 0x08: _uNumJointOrientMatrices
        var bindMatrixOffset = buf.ReadU32();                    // 0x0C: _uBindMatrixBufferByteOffset
        var numBindMatrices = buf.ReadU32();                     // 0x10: _uNumBindMatrices
        var numNonBakeablePivotTrans = buf.ReadU32();            // 0x14: _uNumNonBakeablePivotTrans
        var gameObjectAnimJoint = buf.ReadU32();                 // 0x18: _sGameObjectAnimJoint
        buf.Skip(4);                                             // 0x1C: _uPAD[1]
        var localOrgBufferOffset = buf.ReadU32();                // 0x20: _uLocalOrgBufferByteOffset (positions)
        var localRotBufferOffset = buf.ReadU32();                // 0x24: _uLocalRotBufferByteOffset (rotations)
        var localScaleBufferOffset = buf.ReadU32();              // 0x28: _uLocalScaleBufferByteOffset (scales)
        var nonBakeablePivotBufferOffset = buf.ReadU32();        // 0x2C: _uNonBakeablePivotBufferByteOffset

        // NOTE: All offsets below are relative to dataOffset
        // Matrix 1 starts immediately after the header (current position is dataOffset + 0x30)

        // Matrix 1: ParentToJoint (LocalOrient) - transformations from parent to joint space
        buf.SubBuf($"ParentToJoint[{numJoints}]", dOff + 0x30, (int)numJoints * 0x40);
        obj.ParentToJointMatrices = ReadMatrices(buf, (int)numJoints);

        // Matrix 2: External matrices (if present)
        if (numJointOrientMatrices > 0)
        {
            buf.SubBuf($"ExternalMatrices[{numJointOrientMatrices}]", dOff + (int)localOrientMatrixOffset, (int)numJointOrientMatrices * 0x40);
            buf.Seek(dOff + (int)localOrientMatrixOffset);
            obj.ExternalMatrices = ReadMatrices(buf, (int)numJointOrientMatrices);
        }

        // BindMatrixBitfield (0x20 bytes) is ALWAYS present, even when numBindMatrices == 0
        // Ghidra confirms: offset computation unconditionally adds +0x20 in goServerContext::LoadClient
        int bitfieldOff = dOff + 0x30 + (int)numJoints * 0x40 + (int)numJointOrientMatrices * 0x40;
        buf.SubBuf("BindMatrixBitfield", bitfieldOff, 0x20);

        // Matrix 3: Inverse bind pose matrices (for skinning)
        if (numBindMatrices > 0)
        {
            int bmOff = bitfieldOff + 0x20;
            buf.SubBuf($"InvBindPoseMatrices[{numBindMatrices}]", bmOff, (int)numBindMatrices * 0x40);
            buf.Seek(bmOff);
            obj.InvBindPoseMatrices = ReadMatrices(buf, (int)numBindMatrices);
        }

        // Vector 4: Idle/bind pose positions
        buf.SubBuf($"IdlePositions[{jointsCount}]", dOff + (int)localOrgBufferOffset, (int)jointsCount * 16);
        buf.Seek(dOff + (int)localOrgBufferOffset);
        obj.IdlePositions = ReadVector4s(buf, (int)jointsCount);

        // Vector 5: Idle/bind pose rotations (quaternions in Q.14 fixed-point)
        buf.SubBuf($"IdleRotations[{jointsCount}]", dOff + (int)localRotBufferOffset, (int)jointsCount * 16);
        buf.Seek(dOff + (int)localRotBufferOffset);
        obj.IdleRotations = ReadVector4Ints(buf, (int)jointsCount);

        // Vector 6: Idle/bind pose scales
        buf.SubBuf($"IdleScales[{jointsCount}]", dOff + (int)localScaleBufferOffset, (int)jointsCount * 16);
        buf.Seek(dOff + (int)localScaleBufferOffset);
        obj.IdleScales = ReadVector4s(buf, (int)jointsCount);

        // Store GameObjectAnimJoint
        obj.GameObjectAnimJoint = (int)gameObjectAnimJoint;

        // NonBakeablePivotBitfield (0x20 bytes) - always present, mirrors BindMatrixBitfield pattern
        int pivotBitfieldOff = dOff + (int)localScaleBufferOffset + (int)jointsCount * 16;
        buf.SubBuf("NonBakeablePivotBitfield", pivotBitfieldOff, 0x20);

        // NonBakeablePivotTrans buffer - always allocated (numJoints * 0x10 bytes)
        int pivotRegionOff = pivotBitfieldOff + 0x20;
        int pivotRegionSize = (int)numJoints * 16;
        buf.SubBuf($"NonBakeablePivotTrans[{numJoints}]", pivotRegionOff, pivotRegionSize);
        if (numNonBakeablePivotTrans > 0)
        {
            buf.Seek(pivotRegionOff);
            obj.NonBakeablePivots = ReadVector4s(buf, (int)numNonBakeablePivotTrans);
        }

        return obj;
    }

    private static GoPrototype ParseGow2(BufStack buf, uint magic)
    {
        // GOW2 format is simpler - basic implementation
        var obj = new GoPrototype { Magic = magic };
        // TODO: Implement GOW2 parsing if needed
        return obj;
    }

    private static Matrix4x4[] ReadMatrices(BufStack buf, int count)
    {
        var matrices = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
        {
            // Read 16 floats for a 4x4 matrix.
            var m = new float[16];
            for (int j = 0; j < 16; j++)
            {
                m[j] = buf.ReadF32();
            }

            // Create matrix directly from the read floats.
            // System.Numerics.Matrix4x4 is row-major, and it appears the file format is as well.
            // The previous manual transposition was incorrect and caused rendering errors.
            matrices[i] = new Matrix4x4(
                m[0], m[1], m[2], m[3],
                m[4], m[5], m[6], m[7],
                m[8], m[9], m[10], m[11],
                m[12], m[13], m[14], m[15]
            );
        }
        return matrices;
    }

    private static Vector4[] ReadVector4s(BufStack buf, int count)
    {
        var vectors = new Vector4[count];
        for (int i = 0; i < count; i++)
        {
            vectors[i] = new Vector4(
                buf.ReadF32(),
                buf.ReadF32(),
                buf.ReadF32(),
                buf.ReadF32()
            );
        }
        return vectors;
    }

    private static Vector4Int[] ReadVector4Ints(BufStack buf, int count)
    {
        var vectors = new Vector4Int[count];
        for (int i = 0; i < count; i++)
        {
            vectors[i] = new Vector4Int(
                buf.ReadI32(),
                buf.ReadI32(),
                buf.ReadI32(),
                buf.ReadI32()
            );
        }
        return vectors;
    }

    private static void WriteFixedString(BinaryWriter writer, string str, int length)
    {
        var bytes = new byte[length];
        if (!string.IsNullOrEmpty(str))
        {
            var strBytes = System.Text.Encoding.ASCII.GetBytes(str);
            Array.Copy(strBytes, bytes, Math.Min(strBytes.Length, length - 1));
        }
        writer.Write(bytes);
    }

    private static void WriteMatrix(BinaryWriter writer, Matrix4x4 m)
    {
        writer.Write(SanitizeFloat(m.M11)); writer.Write(SanitizeFloat(m.M12)); writer.Write(SanitizeFloat(m.M13)); writer.Write(SanitizeFloat(m.M14));
        writer.Write(SanitizeFloat(m.M21)); writer.Write(SanitizeFloat(m.M22)); writer.Write(SanitizeFloat(m.M23)); writer.Write(SanitizeFloat(m.M24));
        writer.Write(SanitizeFloat(m.M31)); writer.Write(SanitizeFloat(m.M32)); writer.Write(SanitizeFloat(m.M33)); writer.Write(SanitizeFloat(m.M34));
        writer.Write(SanitizeFloat(m.M41)); writer.Write(SanitizeFloat(m.M42)); writer.Write(SanitizeFloat(m.M43)); writer.Write(SanitizeFloat(m.M44));
    }

    private static float SanitizeFloat(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : v;

    private static void WriteVector4(BinaryWriter writer, Vector4 v)
    {
        writer.Write(SanitizeFloat(v.X));
        writer.Write(SanitizeFloat(v.Y));
        writer.Write(SanitizeFloat(v.Z));
        writer.Write(SanitizeFloat(v.W));
    }

    private static void WriteVector4Int(BinaryWriter writer, Vector4Int v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
        writer.Write(v.W);
    }

    public byte[] Marshal()
    {
        if (Magic != MAGIC)
            throw new InvalidOperationException($"Only GOW1 OBJ marshaling is supported (magic=0x{Magic:X8})");

        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        // Header layout (0x2C bytes total):
        // 0x00: magic (4)
        // 0x04: name (24)
        // 0x1C: jointsCount (4)
        // 0x20: pJointHashes (4)
        // 0x24: flags (4)
        // 0x28: dataOffset (4)
        // Note: The commented-out pClientParmList in Parse suggests name starts at 0x04

        // Calculate dataOffset: header(0x2C) + joints(16*n) + jointNames(24*n), aligned to 0x10
        uint rawDataOffset = (uint)(0x2C + JointsCount * 16 + JointsCount * 24);
        uint dataOffset = (rawDataOffset + 0xF) & ~0xFu; // 0x10-align

        // Write header (0x2C bytes)
        writer.Write(Magic);                       // 0x00: magic
        WriteFixedString(writer, Name, 0x18);      // 0x04-0x1B: name (24 bytes)
        writer.Write(JointsCount);                 // 0x1C: joints count
        writer.Write((uint)0);                     // 0x20: pJointHashes (runtime pointer)
        writer.Write(Flags);                       // 0x24: flags
        writer.Write(dataOffset);                  // 0x28: data offset

        // Write joints array (16 bytes each)
        foreach (var joint in Joints)
        {
            writer.Write(joint._uFlags);           // +0x00
            writer.Write(joint._sChildIdx);        // +0x04
            writer.Write(joint._sSiblingIdx);      // +0x06
            writer.Write(joint._sParentIdx);       // +0x08
            writer.Write(joint._sJOIndex);         // +0x0A
            writer.Write(joint._fMaxZ);            // +0x0C
        }

        // Write joint names (24 bytes each)
        foreach (var joint in Joints)
        {
            WriteFixedString(writer, joint.Name, 0x18);
        }

        // Write alignment padding to reach dataOffset
        int alignPadSize = (int)(dataOffset - rawDataOffset);
        for (int i = 0; i < alignPadSize; i++)
            writer.Write((byte)0);

        // Calculate offsets for anmJointMatrixBuffers data section
        // All offsets are relative to dataOffset
        const uint headerSize = 0x30;
        uint parentToJointSize = (uint)(ParentToJointMatrices.Length * 64);
        uint externalSize = (uint)(ExternalMatrices.Length * 64);
        // BindMatrixBitfield (0x20) is ALWAYS present, even when numBindMatrices == 0
        const uint invBindBitfieldSize = 0x20u;
        uint invBindPoseSize = (uint)(InvBindPoseMatrices.Length * 64) + invBindBitfieldSize;
        uint idlePosSize = JointsCount * 16;
        uint idleRotSize = JointsCount * 16;
        uint idleScaleSize = JointsCount * 16;

        // ParentToJoint matrices always at +0x30 (immediately after header)
        // External matrices follow if present
        uint localOrientMatrixOffset = (ExternalMatrices.Length > 0)
            ? headerSize + parentToJointSize
            : 0;

        // Bind matrices follow external if present
        // bindMatrixOffset points to the matrices themselves; the 0x20-byte bitfield sits just before
        // bindMatrixOffset is always valid (bitfield always present)
        uint bindMatrixOffset = headerSize + parentToJointSize + externalSize + invBindBitfieldSize;

        // Idle vectors follow all matrices
        uint localOrgBufferOffset = headerSize + parentToJointSize + externalSize + invBindPoseSize;
        uint localRotBufferOffset = localOrgBufferOffset + idlePosSize;
        uint localScaleBufferOffset = localRotBufferOffset + idleRotSize;

        // NonBakeablePivotTrans buffer always allocated (numJoints * 0x10 bytes)
        uint nonBakeablePivotBufferOffset = localScaleBufferOffset + idleScaleSize;

        // Write anmJointMatrixBuffers header (0x30 bytes)
        writer.Write((uint)ParentToJointMatrices.Length);    // 0x00: numJoints
        writer.Write(localOrientMatrixOffset);               // 0x04: localOrientMatrixOffset
        writer.Write((uint)ExternalMatrices.Length);         // 0x08: numJointOrientMatrices
        writer.Write(bindMatrixOffset);                      // 0x0C: bindMatrixOffset
        writer.Write((uint)InvBindPoseMatrices.Length);      // 0x10: numBindMatrices
        writer.Write((uint)NonBakeablePivots.Length);        // 0x14: numNonBakeablePivotTrans
        writer.Write((uint)GameObjectAnimJoint);             // 0x18: gameObjectAnimJoint
        writer.Write((uint)0);                               // 0x1C: padding
        writer.Write(localOrgBufferOffset);                  // 0x20: localOrgBufferOffset
        writer.Write(localRotBufferOffset);                  // 0x24: localRotBufferOffset
        writer.Write(localScaleBufferOffset);                // 0x28: localScaleBufferOffset
        writer.Write(nonBakeablePivotBufferOffset);          // 0x2C: nonBakeablePivotBufferOffset

        // Write ParentToJointMatrices (immediately after header at +0x30)
        foreach (var m in ParentToJointMatrices)
            WriteMatrix(writer, m);

        // Write ExternalMatrices if present
        foreach (var m in ExternalMatrices)
            WriteMatrix(writer, m);

        // Write 0x20-byte BindMatrixBitfield (always present)
        var bitfield = new uint[8];
        if (InvBindPoseMatrices.Length > 0)
        {
            for (int i = 0; i < Joints.Length; i++)
            {
                if (Joints[i].IsSkinned)
                    bitfield[i >> 5] |= 1u << (i & 0x1F);
            }
        }
        foreach (var word in bitfield)
            writer.Write(word);

        foreach (var m in InvBindPoseMatrices)
            WriteMatrix(writer, m);

        // Write IdlePositions
        foreach (var v in IdlePositions)
            WriteVector4(writer, v);

        // Write IdleRotations
        foreach (var v in IdleRotations)
            WriteVector4Int(writer, v);

        // Write IdleScales
        foreach (var v in IdleScales)
            WriteVector4(writer, v);

        // Write NonBakeablePivotBitfield (0x20 bytes, always present)
        // Mirrors BindMatrixBitfield pattern - bitfield before pivot data
        for (int i = 0; i < 8; i++)
            writer.Write((uint)0);

        // Write NonBakeablePivotTrans region (numJoints * 0x10, always allocated)
        foreach (var v in NonBakeablePivots)
            WriteVector4(writer, v);
        // Pad remaining slots with zeros
        int pivotPadEntries = (int)(ParentToJointMatrices.Length - NonBakeablePivots.Length);
        for (int i = 0; i < pivotPadEntries; i++)
            WriteVector4(writer, Vector4.Zero);

        return ms.ToArray();
    }

    public override string ToString()
    {
        return $"OBJ: joints={JointsCount}, flags=0x{Flags:X}";
    }

    /// Collect all joint names and the object name for hash registration.
    /// These names may be used by combat files and other systems.
    public IEnumerable<string> CollectNamesForHashing()
    {
        if (!string.IsNullOrEmpty(Name))
            yield return Name.TrimEnd('\0');

        foreach (var joint in Joints)
        {
            if (!string.IsNullOrEmpty(joint.Name))
                yield return joint.Name.TrimEnd('\0');
        }
    }

}

/// Joint/Bone definition - matches GOW2's anmJoint structure (16 bytes)
public class AnmJoint
{
    public uint _uFlags { get; set; }        // 0x00: Joint behavior flags
    public short _sChildIdx { get; set; }    // 0x04: First child index
    public short _sSiblingIdx { get; set; }  // 0x06: Next sibling index
    public short _sParentIdx { get; set; }   // 0x08: Parent joint index
    public short _sJOIndex { get; set; }     // 0x0A: External joint object index
    public float _fMaxZ { get; set; }        // 0x0C: Max Z value / coefficient
    public string Name { get; set; } = "";   // Joint name (stored separately in file)

    // Index into InvBindPoseMatrices array (only valid if IsSkinned is true)
    public short InvId { get; set; } = -1;

    // Parsed flags
    public bool IsExternal => (_uFlags & 0x08) != 0;
    public bool IsJoint => (_uFlags & 0x20) != 0;
    public bool IgnoreParentScale => (_uFlags & 0x40) != 0;
    public bool IsSkinned => (_uFlags & 0x80) != 0;
    public bool RotationAnimated => (_uFlags & 0x200) != 0;
    public bool PositionAnimated => (_uFlags & 0x400) != 0;
    public bool ScaleAnimated => (_uFlags & 0x800) != 0;
    public bool IsParticleEmitter => (_uFlags & 0x1000) != 0;
    public bool FaceCamera => (_uFlags & 0x2000) != 0;
    public bool IsHalo => (_uFlags & 0x4000) != 0;
    public bool IsQuaternion => (_uFlags & 0x8000) != 0;

    public override string ToString()
    {
        return $"Joint: {Name} (parent={_sParentIdx})";
    }
}

/// Integer Vector4 for Q.14 fixed-point data
public struct Vector4Int
{
    public int X, Y, Z, W;

    public Vector4Int(int x, int y, int z, int w)
    {
        X = x; Y = y; Z = z; W = w;
    }
}
