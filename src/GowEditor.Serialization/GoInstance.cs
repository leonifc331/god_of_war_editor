using System.Numerics;

namespace GowEditor.Serialization;

/// INST file - GameObject instance with transform and object reference (goInstance in GOW2 debug symbols)
/// Magic: 0x00020001
///
/// Ghidra: This file format populates goClient and goGameObject runtime structures.
/// The goInstance/goInstData names come from GOW2 beta debug symbols.
/// Fields map to goInstData structure at runtime.
///
/// GOW2 goInstData runtime structure (76 bytes):
///   0x00: _uParmID (UINT16) - parameter ID
///   0x02: _uFlags (UINT16) - instance flags
///   0x04: _mat (float[4][3]) - 3x4 transform matrix (48 bytes)
///   0x34: _vLookAt (Vector3) - look-at direction or center point
///   0x40: _fAnimStartTime (float) - animation start time
///   0x44: _uAnimStartFile (UINT16) - starting animation file index
///   0x46: _uInstNum (UINT16) - instance number
///   0x48: _parentGOID (INT16) - parent game object ID (-1 if none)
///   0x4a: _parentJointID (UINT16) - parent joint ID for attachment
public class GoInstance
{
    public const uint MAGIC = 0x00020001;

    public uint Magic { get; set; }
    public string ObjectName { get; set; } = "";  // Reference to OBJ file (goPrototype name)
    public ushort Id { get; set; }  // _uParmID - parameter/instance ID
    public ushort Flags { get; set; }  // _uFlags - instance flags (see GoInstanceFlags)
    public Vector4 LocalPosition { get; set; }  // Local position relative to parent
    public Vector4 Rotation { get; set; }  // xyz=euler angles (radians), w=uniform scale
    public Vector4 WorldPosition { get; set; }  // World position (absolute)
    public float fAnimStartTimeMaybe { get; set; } // usually 0, but for *go*rock4* in PAND03C.WAD/
    public UInt16 uAnimStartFileMaybe { get; set; } // 0 or 1 - prob uAnimStartFile
    public UInt16 uInstNum { get; set; } // mesh instance index (selects which DMA color chain to use)
    public Int16 parentGOID { get; set; } // parent game object id to attach to (or -1)
    public Int16 parentJointID { get; set; } // parent game object joint id to attach to (or -1)

    public static GoInstance Parse(BufStack buf)
    {
        var instBuf = buf.SubBuf("INST", 0).SetSize(0x5C);

        var inst = new GoInstance
        {
            Magic = instBuf.ReadU32()
        };

        if (inst.Magic != MAGIC)
        {
            throw new InvalidDataException($"Invalid INST magic: 0x{inst.Magic:X8}");
        }

        inst.ObjectName = instBuf.ReadFixedString(0x18);  // 0x04-0x1B
        inst.Id = instBuf.ReadU16();           // 0x1C - _uParmID
        inst.Flags = instBuf.ReadU16();        // 0x1E - _uFlags
        inst.LocalPosition = new Vector4(  // 0x20
            instBuf.ReadF32(),
            instBuf.ReadF32(),
            instBuf.ReadF32(),
            instBuf.ReadF32()
        );
        inst.Rotation = new Vector4(       // 0x30
            instBuf.ReadF32(),  // X rotation
            instBuf.ReadF32(),  // Y rotation
            instBuf.ReadF32(),  // Z rotation
            instBuf.ReadF32()   // Scale
        );
        inst.WorldPosition = new Vector4(  // 0x40
            instBuf.ReadF32(),
            instBuf.ReadF32(),
            instBuf.ReadF32(),
            instBuf.ReadF32()
        );
        inst.fAnimStartTimeMaybe = instBuf.ReadF32(); // + 0x50
        inst.uAnimStartFileMaybe = instBuf.ReadU16();
        inst.uInstNum = instBuf.ReadU16();
        inst.parentGOID = instBuf.ReadI16();
        inst.parentJointID = instBuf.ReadI16();

        return inst;
    }

    public byte[] Marshal()
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        writer.Write(MAGIC);

        // Write object name (fixed 0x18 bytes)
        var nameBytes = new byte[0x18];
        var strBytes = System.Text.Encoding.ASCII.GetBytes(ObjectName);
        Array.Copy(strBytes, nameBytes, Math.Min(strBytes.Length, 0x17));
        writer.Write(nameBytes);

        writer.Write(Id);
        writer.Write(Flags);

        writer.Write(LocalPosition.X);
        writer.Write(LocalPosition.Y);
        writer.Write(LocalPosition.Z);
        writer.Write(LocalPosition.W);

        writer.Write(Rotation.X);
        writer.Write(Rotation.Y);
        writer.Write(Rotation.Z);
        writer.Write(Rotation.W);

        writer.Write(WorldPosition.X);
        writer.Write(WorldPosition.Y);
        writer.Write(WorldPosition.Z);
        writer.Write(WorldPosition.W);

        writer.Write(fAnimStartTimeMaybe);
        writer.Write(uAnimStartFileMaybe);
        writer.Write(uInstNum);
        writer.Write(parentGOID);
        writer.Write(parentJointID);

        return ms.ToArray();
    }

    public Matrix4x4 CalculateTransform()
    {
        // Use LocalPosition (Position1) for the translation
        var position = new Vector3(LocalPosition.X, LocalPosition.Y, LocalPosition.Z);

        // Rotation values are in RADIANS
        // Use the same Euler-to-quaternion formula as Go's utils.EulerToQuat
        // which matches mgl32.AnglesToQuat with XYZ order
        var quat = FixedPoint.CreateFromEulerAngles(Rotation.X, Rotation.Y, Rotation.Z);

        // Get scale (default to 1 if 0)
        var scale = Rotation.W;
        if (scale == 0) scale = 1.0f;

        // Build transform: Scale * Rotate * Translate
        // This is row-major order (v*M), so operations apply left-to-right:
        // First scale, then rotate, then translate
        // Matches Go code: transform.Mul4(Translate).Mul4(Rotate).Mul4(Scale) in column-major
        var transform = Matrix4x4.CreateScale(scale) *
                        Matrix4x4.CreateFromQuaternion(quat) *
                        Matrix4x4.CreateTranslation(position);

        return transform;
    }

    public override string ToString()
    {
        return $"INST: {ObjectName} (id={Id}, pos={WorldPosition.X:F1},{WorldPosition.Y:F1},{WorldPosition.Z:F1})";
    }
}
