namespace GowEditor.Serialization;

/// CXT file - Context/Level chunk that contains game object instances
/// Magic: 0x80000001
/// File size: 0x34 bytes (52 bytes)
///
/// GOW2 debug symbols inheritance: svrClientType → svrMultiClientParm → svrParm → svrMultiServerParm
///   then extended with svrContextLoadParm fields (m_bAllowDups, m_cParentName)
///   and wadContextLoadParm fields (_uHeapSize, _uVRAMHeapSize)
///   and goServerContextLoadParm fields (_uUniqueID)
///
/// GOW1 binary layout (0x34 bytes):
///   +0x00 m_uID (magic)
///   +0x04 m_pClientParmList (always 0 in file, runtime pointer)
///   +0x08 m_uMaxClients - max client slots for ALL svrMultiContext servers in this context
///   +0x0C m_uMaxConnections - always == m_uMaxClients
///   +0x10 m_uPriority - 0 for root, 5000 (0x1388) for sub-contexts
///   +0x14 field14 - always 0
///   +0x18 field18 - 0 for root, 42 (0x2A) for sub-contexts
///   +0x1C-+0x2C reserved (always 0)
///   +0x30 _uUniqueID / ContextIndex - 0 for root, 1+ sequential for sub-contexts
public class Cxt
{
    public const uint MAGIC = 0x80000001;
    public const int HEADER_SIZE = 0x34;

    public uint Magic { get; set; }
    public uint Padding04 { get; set; }              // +0x04: m_pClientParmList (null in file)
    public uint MaxClients { get; set; }             // +0x08: m_uMaxClients
    public uint MaxConnections { get; set; }         // +0x0C: m_uMaxConnections (always == MaxClients)
    public uint Priority { get; set; }               // +0x10: m_uPriority (0=root, 5000=sub)
    public uint Field14 { get; set; }                // +0x14: always 0
    public uint Field18 { get; set; }                // +0x18: 0=root, 42=sub
    public uint Reserved1C { get; set; }             // +0x1C
    public uint Reserved20 { get; set; }             // +0x20
    public uint Reserved24 { get; set; }             // +0x24
    public uint Reserved28 { get; set; }             // +0x28
    public uint Reserved2C { get; set; }             // +0x2C
    public uint ContextIndex { get; set; }           // +0x30: _uUniqueID (0=root, 1+=sub sequential)

    public bool IsRoot => Priority == 0 && Field18 == 0 && ContextIndex == 0;

    public static Cxt Parse(BufStack buf)
    {
        var cxt = new Cxt();

        if (buf.Remaining < 4)
            return cxt;

        var headerSize = Math.Min(HEADER_SIZE, buf.Size);
        var cxtBuf = buf.SubBuf("CXT", 0).SetSize(headerSize);

        cxt.Magic = cxtBuf.ReadU32();
        if (cxt.Magic != MAGIC)
            throw new InvalidDataException($"Invalid CXT magic: 0x{cxt.Magic:X8}");

        cxt.Padding04 = cxtBuf.ReadU32();
        cxt.MaxClients = cxtBuf.ReadU32();
        cxt.MaxConnections = cxtBuf.ReadU32();
        cxt.Priority = cxtBuf.ReadU32();
        cxt.Field14 = cxtBuf.ReadU32();
        cxt.Field18 = cxtBuf.ReadU32();
        cxt.Reserved1C = cxtBuf.ReadU32();
        cxt.Reserved20 = cxtBuf.ReadU32();
        cxt.Reserved24 = cxtBuf.ReadU32();
        cxt.Reserved28 = cxtBuf.ReadU32();
        cxt.Reserved2C = cxtBuf.ReadU32();
        cxt.ContextIndex = cxtBuf.ReadU32();

        if (cxt.Padding04 != 0)
            throw new InvalidDataException($"CXT +0x04 expected 0, got 0x{cxt.Padding04:X8}");
        if (cxt.MaxClients != cxt.MaxConnections)
            throw new InvalidDataException($"CXT MaxClients/MaxConnections mismatch: 0x{cxt.MaxClients:X8} vs 0x{cxt.MaxConnections:X8}");
        if (cxt.Field14 != 0)
            throw new InvalidDataException($"CXT +0x14 expected 0, got 0x{cxt.Field14:X8}");
        if (cxt.Reserved1C != 0)
            throw new InvalidDataException($"CXT +0x1C expected 0, got 0x{cxt.Reserved1C:X8}");
        if (cxt.Reserved20 != 0)
            throw new InvalidDataException($"CXT +0x20 expected 0, got 0x{cxt.Reserved20:X8}");
        if (cxt.Reserved24 != 0)
            throw new InvalidDataException($"CXT +0x24 expected 0, got 0x{cxt.Reserved24:X8}");
        if (cxt.Reserved28 != 0)
            throw new InvalidDataException($"CXT +0x28 expected 0, got 0x{cxt.Reserved28:X8}");
        if (cxt.Reserved2C != 0)
            throw new InvalidDataException($"CXT +0x2C expected 0, got 0x{cxt.Reserved2C:X8}");

        return cxt;
    }

    public byte[] Marshal()
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        writer.Write(MAGIC);
        writer.Write(Padding04);
        writer.Write(MaxClients);
        writer.Write(MaxConnections);
        writer.Write(Priority);
        writer.Write(Field14);
        writer.Write(Field18);
        writer.Write(Reserved1C);
        writer.Write(Reserved20);
        writer.Write(Reserved24);
        writer.Write(Reserved28);
        writer.Write(Reserved2C);
        writer.Write(ContextIndex);

        return ms.ToArray();
    }

    public override string ToString()
    {
        return IsRoot
            ? $"CXT (Root, MaxClients={MaxClients})"
            : $"CXT (#{ContextIndex}, MaxClients={MaxClients}, Priority={Priority})";
    }
}
