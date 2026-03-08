namespace GowEditor.Serialization;

/// Server context parameter block (svrMultiServerParm)
/// Used by all server context headers in WAD files (GFXX, TXRX, MATX, SNDX, ANMX, etc.)
/// Magic: 0x80000000 | serverIndex
///
/// Binary layout (0x30 bytes standard, 0x38 for WadServer):
///   +0x00 m_uID (magic = 0x80000000 | serverIndex)
///   +0x04 m_pClientParmList (always 0 in file, runtime pointer)
///   +0x08 m_uMaxClients - max client slots for this server
///   +0x0C m_uMaxConnections - always == m_uMaxClients
///   +0x10 m_uPriority - always 0 for server headers
///   +0x14 field14 - always 0
///   +0x18 field18 - always 0
///   +0x1C-+0x2C reserved (always 0)
///   +0x30-+0x34 WadServer extra data (only for server 0x1B, size=0x38)
public class ServerContextParm
{
    public const int STANDARD_SIZE = 0x30;
    public const uint MAGIC_MASK = 0x80000000;

    public uint Magic { get; set; }
    public uint Padding04 { get; set; }
    public uint MaxClients { get; set; }
    public uint MaxConnections { get; set; }
    public uint Priority { get; set; }
    public uint Field14 { get; set; }
    public uint Field18 { get; set; }
    public uint Reserved1C { get; set; }
    public uint Reserved20 { get; set; }
    public uint Reserved24 { get; set; }
    public uint Reserved28 { get; set; }
    public uint Reserved2C { get; set; }
    public byte[] ExtraData { get; set; } = [];

    public int DataSize { get; set; }

    public ushort ServerIndex => (ushort)(Magic & 0xFFF);

    public static bool IsServerContextMagic(uint magic)
    {
        return (magic & MAGIC_MASK) != 0 && magic != Cxt.MAGIC;
    }

    public static ServerContextParm Parse(BufStack buf)
    {
        var parm = new ServerContextParm();
        parm.DataSize = buf.Size;

        var hdr = buf.SubBuf("ServerContextParm", 0).SetSize(Math.Min(STANDARD_SIZE, buf.Size));

        parm.Magic = hdr.ReadU32();
        if ((parm.Magic & MAGIC_MASK) == 0)
            throw new InvalidDataException($"Invalid server context magic: 0x{parm.Magic:X8}");

        parm.Padding04 = hdr.ReadU32();
        parm.MaxClients = hdr.ReadU32();
        parm.MaxConnections = hdr.ReadU32();
        parm.Priority = hdr.ReadU32();
        parm.Field14 = hdr.ReadU32();
        parm.Field18 = hdr.ReadU32();
        parm.Reserved1C = hdr.ReadU32();
        parm.Reserved20 = hdr.ReadU32();
        parm.Reserved24 = hdr.ReadU32();
        parm.Reserved28 = hdr.ReadU32();
        parm.Reserved2C = hdr.ReadU32();

        if (parm.Padding04 != 0)
            throw new InvalidDataException($"ServerContextParm +0x04 expected 0, got 0x{parm.Padding04:X8}");
        if (parm.MaxClients != parm.MaxConnections)
            throw new InvalidDataException($"ServerContextParm MaxClients/MaxConnections mismatch: {parm.MaxClients} vs {parm.MaxConnections}");

        if (buf.Size > STANDARD_SIZE)
        {
            int extraSize = buf.Size - STANDARD_SIZE;
            var extraBuf = buf.SubBuf("ExtraData", STANDARD_SIZE).SetSize(extraSize);
            parm.ExtraData = extraBuf.ReadBytes(extraSize);
        }

        return parm;
    }

    public byte[] Marshal()
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);

        writer.Write(Magic);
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

        if (ExtraData.Length > 0)
            writer.Write(ExtraData);

        return ms.ToArray();
    }

    public override string ToString()
    {
        return $"ServerContextParm (Server 0x{ServerIndex:X2}, MaxClients={MaxClients})";
    }
}
