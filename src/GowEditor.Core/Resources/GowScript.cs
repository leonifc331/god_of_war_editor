using System.IO;
using System.Text;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowScript : Resource
{
    public const uint SCRIPT_MAGIC = 0x00010004;

    public string TargetName { get; set; } = "";
    public ushort Unk0x1C { get; set; }
    public ushort Unk0x1E { get; set; }
    public byte[] ScriptData { get; set; } = [];

    public bool IsMirror => TargetName == "SCR_Mirror";
    public bool IsSky => TargetName == "SCR_Sky" || TargetName == "SCR_AresSky";
    /// SCR_Sky ignores object transform (renders at identity), SCR_AresSky uses object transform
    public bool IsSkyWithTransform => TargetName == "SCR_AresSky";
    public bool IsFog => TargetName == "SCR_Fog" || TargetName == "SCR_LayeredFog";

    public static GowScript CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "SCR");
        var headerBuf = buf.SubBuf("Header", 0).SetSize(0x20);

        var magic = headerBuf.ReadU32();
        if (magic != SCRIPT_MAGIC)
            throw new InvalidDataException($"Invalid script magic: 0x{magic:X8}");

        var script = new GowScript
        {
            TargetName = headerBuf.ReadFixedString(16),
            Unk0x1C = headerBuf.ReadU16(),
            Unk0x1E = headerBuf.ReadU16(),
            ScriptData = ctx.Data.Length > 0x20 ? ctx.Data[0x20..] : []
        };

        if (script.ScriptData.Length > 0)
        {
            buf.SubBuf("Data", 0x20).SetSize(script.ScriptData.Length);
        }

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
        }

        script.Metadata.Type = "GowScript";
        return script;
    }

    public MirrorScriptData? GetMirrorData()
    {
        if (!IsMirror || ScriptData.Length == 0) return null;
        return MirrorScriptData.Parse(ScriptData);
    }

    public byte[] Marshal()
    {
        var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);
        writer.Write(SCRIPT_MAGIC);
        var nameBytes = Encoding.ASCII.GetBytes(TargetName.PadRight(16, '\0'));
        writer.Write(nameBytes, 0, 16);
        writer.Write(Unk0x1C);
        writer.Write(Unk0x1E);
        if (ScriptData.Length > 0)
        {
            writer.Write(ScriptData);
        }
        return ms.ToArray();
    }
}

public class MirrorScriptData
{
    public uint TargetCount { get; set; }
    public uint SublayerIndex { get; set; }
    public List<string> TargetInstanceNames { get; set; } = [];
    public uint Flags { get; set; }
    public uint Type { get; set; }
    public bool IsInstance { get; set; }

    public bool IsMirrorSurface => IsInstance && Type == 1;
    public bool IsReflectionContent => !IsInstance && TargetInstanceNames.Count > 0;

    public static MirrorScriptData Parse(byte[] data)
    {
        var result = new MirrorScriptData();
        if (data.Length < 4) return result;

        if (data.Length <= 12)
        {
            result.IsInstance = true;
            result.Flags = BitConverter.ToUInt32(data, 0);
            if (data.Length >= 12)
                result.Type = BitConverter.ToUInt32(data, 8);
        }
        else
        {
            result.IsInstance = false;
            result.TargetCount = BitConverter.ToUInt32(data, 0);
            result.SublayerIndex = BitConverter.ToUInt32(data, 4);

            for (int i = 0; i < result.TargetCount && i < 8; i++)
            {
                int offsetPos = 8 + i * 4;
                if (offsetPos + 4 > data.Length) break;

                var stringOffset = BitConverter.ToUInt32(data, offsetPos);
                if (stringOffset > 0 && stringOffset < data.Length)
                {
                    int end = (int)stringOffset;
                    while (end < data.Length && data[end] != 0) end++;
                    var name = Encoding.ASCII.GetString(data, (int)stringOffset, end - (int)stringOffset);
                    result.TargetInstanceNames.Add(name);
                }
            }
        }

        return result;
    }
}
