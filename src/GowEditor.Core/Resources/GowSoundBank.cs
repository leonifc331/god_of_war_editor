using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowSoundBank : Resource
{
    public const uint SBK_SBLK_MAGIC = 0x00000018;
    public const uint SBK_VAG_MAGIC = 0x00040018;
    public const uint GOW2_SBP_MAGIC = 0x00000015;

    public const uint BANK_SBLK_MAGIC = 0x6B6C4253;
    public const uint BANK_SBV2_MAGIC = 0x32764253;

    public uint Magic { get; private set; }
    public bool IsVagFormat => Magic == SBK_VAG_MAGIC;

    public SbkNamedSound[] NamedSounds { get; private set; } = [];
    public SbkBankInfo? Bank { get; private set; }

    public static GowSoundBank CreateFromWad(WadImportContext ctx)
    {
        var buf = new BufStack(ctx.Data, "SBK");
        var sound = new GowSoundBank();
        sound.ParseData(buf);

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(buf);
        }

        sound.Metadata.Type = "GowSoundBank";
        return sound;
    }

    private void ParseData(BufStack buf)
    {

        Magic = buf.ReadU32();
        uint soundsCount = buf.ReadU32();

        // Validate magic
        if (Magic != SBK_SBLK_MAGIC && Magic != SBK_VAG_MAGIC && Magic != GOW2_SBP_MAGIC)
        {
            throw new InvalidDataException($"Unknown SBK magic: 0x{Magic:X8}");
        }

        // Parse named sounds (28 bytes each)
        NamedSounds = new SbkNamedSound[soundsCount];
        for (int i = 0; i < soundsCount; i++)
        {
            var name = buf.ReadFixedString(24);
            var streamId = buf.ReadU32();
            NamedSounds[i] = new SbkNamedSound
            {
                Name = name,
                StreamId = streamId
            };
        }

        // Parse bank data if present (not VAG format)
        if (Magic != SBK_VAG_MAGIC)
        {
            ParseBank(buf);
        }
    }

    private void ParseBank(BufStack buf)
    {
        var bankStart = buf.Position;

        // Bank info header (24 bytes)
        // The first 8 bytes may be magic/version or just unknown fields
        // Offset 0x08: HeaderBlockStart, 0x0C: HeaderBlockSize
        // Offset 0x10: StreamBlockStart, 0x14: StreamBlockSize
        uint field00 = buf.ReadU32();  // May be magic or flags
        uint field04 = buf.ReadU32();  // May be version or unknown
        uint headerBlockStart = buf.ReadU32();
        uint headerBlockSize = buf.ReadU32();
        uint streamBlockStart = buf.ReadU32();
        uint streamBlockSize = buf.ReadU32();

        // Store as magic/version for display, but don't validate strictly
        // "SBlk" (0x6B6C4253) and "SBv2" (0x32764253) are known values
        Bank = new SbkBankInfo
        {
            Magic = field00,
            Version = field04,
            HeaderBlockStart = headerBlockStart,
            HeaderBlockSize = headerBlockSize,
            StreamBlockStart = streamBlockStart,
            StreamBlockSize = streamBlockSize
        };

        // Parse header block
        var headerBuf = buf.SubBuf("bank_header", (int)(bankStart + headerBlockStart), (int)headerBlockSize);
        ParseBankHeader(headerBuf);

        // Read stream block (ADPCM data)
        if (streamBlockSize > 0)
        {
            buf.Seek((int)(bankStart + streamBlockStart));
            Bank.StreamData = buf.ReadBytes((int)streamBlockSize);
        }

        // Link named sounds to bank sounds
        foreach (var ns in NamedSounds)
        {
            if (ns.StreamId < Bank.BankSounds.Length)
            {
                Bank.BankSounds[(int)ns.StreamId].Name = ns.Name;
            }
        }
    }

    private void ParseBankHeader(BufStack buf)
    {
        if (Bank == null) return;

        // Skip magic section at 0x00-0x0C
        buf.Skip(0x0C);

        // Pseudo name (reversed string) at 0x0C-0x10
        Bank.PseudoName = ReverseString(buf.ReadFixedString(4));

        // Skip to offset 0x16
        buf.Skip(6);

        // Sounds count at 0x16
        ushort soundsCount = buf.ReadU16();

        // Skip to offset 0x20
        buf.Skip(8);

        // Commands start at 0x20
        Bank.CommandsStart = buf.ReadU32();

        // Skip to offset 0x28
        buf.Skip(4);

        // ADPCM size at 0x28
        Bank.AdpcmTotalSize = buf.ReadU32();

        // Skip to offset 0x34
        buf.Skip(8);

        // SMPD start at 0x34
        Bank.SmpdStart = buf.ReadU32();

        // Skip to offset 0x40
        buf.Skip(8);

        // Parse bank sounds (12 bytes each) starting at 0x40
        Bank.BankSounds = new SbkBankSound[soundsCount];
        for (int i = 0; i < soundsCount; i++)
        {
            Bank.BankSounds[i] = new SbkBankSound
            {
                SoundType = (SbkSoundType)buf.ReadU8(),
                Channels = buf.ReadU8(),
                Pad2 = buf.ReadU8(),
                Pad3 = buf.ReadU8(),
                CommandCount = buf.ReadU8(),
                Flags1 = buf.ReadU8(),
                Flags2 = buf.ReadU8(),
                Pad7 = buf.ReadU8(),
                CommandOffset = buf.ReadU32()
            };
        }

        // Parse commands for each sound
        foreach (var sound in Bank.BankSounds)
        {
            var cmdOffset = (int)(Bank.CommandsStart + sound.CommandOffset);
            sound.Commands = new SbkCommand[sound.CommandCount];
            for (int i = 0; i < sound.CommandCount; i++)
            {
                var cmdBuf = buf.SubBuf($"cmd_{i}", cmdOffset + i * 8, 8);
                var cmd = ParseCommand(cmdBuf, buf);
                cmd.Index = i;
                sound.Commands[i] = cmd;
            }
        }
    }

    private SbkCommand ParseCommand(BufStack cmdBuf, BufStack headerBuf)
    {
        byte b0 = cmdBuf.ReadU8();
        byte b1 = cmdBuf.ReadU8();
        byte b2 = cmdBuf.ReadU8();
        byte cmdType = cmdBuf.ReadU8();
        ushort delay = cmdBuf.ReadU16();
        ushort pad = cmdBuf.ReadU16();

        var cmd = new SbkCommand
        {
            Param0 = b0,
            Param1 = b1,
            Param2 = b2,
            Type = (SbkCommandType)cmdType,
            Delay = delay,
            Pad6 = pad
        };

        // Parse referenced data for certain command types
        uint addr = cmd.Address;
        switch (cmd.Type)
        {
            case SbkCommandType.StartTone:
            case SbkCommandType.StartToneAlias:
                if (Bank != null && Bank.SmpdStart + addr + 24 <= headerBuf.Length)
                {
                    var sampleBuf = headerBuf.SubBuf("sample", (int)(Bank.SmpdStart + addr), 24);
                    cmd.SampleRef = ParseSampleRef(sampleBuf);
                }
                break;

            case SbkCommandType.PlayChildSound:
            case SbkCommandType.StopChildSound:
            case SbkCommandType.BranchToChild:
                if (Bank != null && Bank.SmpdStart + addr + 16 <= headerBuf.Length)
                {
                    var refBuf = headerBuf.SubBuf("childref", (int)(Bank.SmpdStart + addr), 16);
                    cmd.ChildSoundParams = ParseChildSoundParams(refBuf);
                }
                break;

            case SbkCommandType.ExternalCall:
                if (Bank != null && Bank.SmpdStart + addr + 24 <= headerBuf.Length)
                {
                    var refBuf = headerBuf.SubBuf("extcall", (int)(Bank.SmpdStart + addr), 24);
                    cmd.ExternalCallRef = ParseExternalCallRef(refBuf);
                }
                break;

            case SbkCommandType.LFO:
                if (Bank != null && Bank.SmpdStart + addr + 16 <= headerBuf.Length)
                {
                    var refBuf = headerBuf.SubBuf("lfo", (int)(Bank.SmpdStart + addr), 16);
                    cmd.LfoParams = ParseLfoParams(refBuf);
                }
                break;

            case SbkCommandType.SPU2RegisterWrite:
                if (Bank != null && Bank.SmpdStart + addr + 20 <= headerBuf.Length)
                {
                    var refBuf = headerBuf.SubBuf("spu2reg", (int)(Bank.SmpdStart + addr), 20);
                    cmd.Spu2RegisterParams = ParseSpu2RegisterParams(refBuf);
                }
                break;

            case SbkCommandType.SetBankRegister:
                if (Bank != null && Bank.SmpdStart + addr + 20 <= headerBuf.Length)
                {
                    var refBuf = headerBuf.SubBuf("reverb", (int)(Bank.SmpdStart + addr), 20);
                    cmd.ReverbParams = ParseReverbParams(refBuf);
                }
                break;
        }

        return cmd;
    }

    private SbkLfoParams ParseLfoParams(BufStack buf)
    {
        return new SbkLfoParams
        {
            VoiceSlot = buf.ReadU8(),
            EnvelopeType = buf.ReadU8(),
            Param2 = buf.ReadU8(),
            Param3 = buf.ReadU8(),
            Value1 = buf.ReadU16(),
            Value2 = buf.ReadU16(),
            Param8 = buf.ReadU8(),
            Pad9 = buf.ReadU8(),
            PadA = buf.ReadU16(),
            Value3 = buf.ReadU32()
        };
    }

    private SbkSpu2RegisterParams ParseSpu2RegisterParams(BufStack buf)
    {
        return new SbkSpu2RegisterParams
        {
            Core = buf.ReadI16(),
            RegisterType = buf.ReadI16(),
            Value1 = buf.ReadU32(),
            Value2 = buf.ReadU32(),
            Value3 = buf.ReadU32(),
            Value4 = buf.ReadU32()
        };
    }

    private SbkReverbParams ParseReverbParams(BufStack buf)
    {
        return new SbkReverbParams
        {
            Core = buf.ReadI32(),
            ReverbType = buf.ReadI32(),
            Level = buf.ReadI32(),
            Feedback = buf.ReadI32(),
            Delay = buf.ReadI32()
        };
    }

    private SbkSampleRef ParseSampleRef(BufStack buf)
    {
        return new SbkSampleRef
        {
            AdsrAttackDecay = buf.ReadU8(),
            AdsrSustainLevel = buf.ReadU8(),
            AdsrSustainRate = buf.ReadU8(),
            AdsrReleaseRate = buf.ReadU8(),
            Pitch = buf.ReadU16(),
            Unk06 = buf.ReadU8(),
            Unk07 = buf.ReadU8(),
            Unk08 = buf.ReadU8(),
            Unk09 = buf.ReadU8(),
            Unk0A = buf.ReadU8(),
            Flags0B = buf.ReadU8(),
            Unk0C = buf.ReadU16(),
            Unk0E = buf.ReadU8(),
            Unk0F = buf.ReadU8(),
            AdpcmOffset = buf.ReadU32(),
            AdpcmSize = buf.ReadU32()
        };
    }

    private SbkChildSoundParams ParseChildSoundParams(BufStack buf)
    {
        return new SbkChildSoundParams
        {
            Volume = buf.ReadI32(),
            Pan = buf.ReadI32(),
            Pad08 = buf.ReadU32(),
            SoundIndex = buf.ReadI32()
        };
    }

    private SbkExternalCallRef ParseExternalCallRef(BufStack buf)
    {
        // Structure based on Go VagRef:
        // Offset 0x00: uint32 - Param0
        // Offset 0x04: uint32 - Param1
        // Offset 0x08: char[8] - Name/identifier string
        // Offset 0x10: uint8 - ExtraParam
        // Offset 0x11-0x17: padding
        return new SbkExternalCallRef
        {
            Param0 = buf.ReadU32(),
            Param1 = buf.ReadU32(),
            Name = buf.ReadFixedString(8),
            ExtraParam = buf.ReadU8(),
            Pad11 = buf.ReadU8(),
            Pad12 = buf.ReadU16(),
            Pad14 = buf.ReadU32()
        };
    }

    private static string ReverseString(string s)
    {
        var chars = s.ToCharArray();
        Array.Reverse(chars);
        return new string(chars);
    }


}

/// Named sound entry (24-byte name + 4-byte stream ID)
public class SbkNamedSound
{
    public string Name { get; set; } = "";
    public uint StreamId { get; set; }
}

/// Bank info structure
public class SbkBankInfo
{
    public uint Magic { get; set; }
    public uint Version { get; set; }
    public uint HeaderBlockStart { get; set; }
    public uint HeaderBlockSize { get; set; }
    public uint StreamBlockStart { get; set; }
    public uint StreamBlockSize { get; set; }

    public string PseudoName { get; set; } = "";
    public uint CommandsStart { get; set; }
    public uint AdpcmTotalSize { get; set; }
    public uint SmpdStart { get; set; }

    public SbkBankSound[] BankSounds { get; set; } = Array.Empty<SbkBankSound>();
    public byte[] StreamData { get; set; } = Array.Empty<byte>();

    public string MagicString => Magic == GowSoundBank.BANK_SBLK_MAGIC ? "SBlk" :
                                  Magic == GowSoundBank.BANK_SBV2_MAGIC ? "SBv2" : $"0x{Magic:X8}";
}

/// Individual sound definition (12 bytes)
public class SbkBankSound
{
    public SbkSoundType SoundType { get; set; }
    public byte Channels { get; set; }
    public byte Pad2 { get; set; }
    public byte Pad3 { get; set; }
    public byte CommandCount { get; set; }
    public byte Flags1 { get; set; }
    public byte Flags2 { get; set; }
    public byte Pad7 { get; set; }
    public uint CommandOffset { get; set; }

    public SbkCommand[] Commands { get; set; } = Array.Empty<SbkCommand>();
    public string? Name { get; set; }

}

public enum SbkSoundType : byte
{
    Multi = 110,    // 0x6E - Multi-command sequence
    Single = 120,   // 0x78 - Single command
    Stream = 125,   // 0x7D - Streamed from VPK file
}

/// Sound command (8 bytes)
public class SbkCommand
{
    public byte Param0 { get; set; }
    public byte Param1 { get; set; }
    public byte Param2 { get; set; }
    public SbkCommandType Type { get; set; }
    public ushort Delay { get; set; }
    public ushort Pad6 { get; set; }

    public int Index { get; set; }

    public uint Address => (uint)(Param0 | (Param1 << 8) | (Param2 << 16));

    public SbkSampleRef? SampleRef { get; set; }
    public SbkChildSoundParams? ChildSoundParams { get; set; }
    public SbkExternalCallRef? ExternalCallRef { get; set; }
    public SbkLfoParams? LfoParams { get; set; }
    public SbkSpu2RegisterParams? Spu2RegisterParams { get; set; }
    public SbkReverbParams? ReverbParams { get; set; }

    public string TypeName => Type switch
    {
        SbkCommandType.Null => "Null",
        SbkCommandType.StartTone => "StartTone",
        SbkCommandType.XrefId => "XrefId",
        SbkCommandType.XrefNum => "XrefNum",
        SbkCommandType.LFO => "LFO",
        SbkCommandType.PlayChildSound => "PlayChildSound",
        SbkCommandType.StopChildSound => "StopChildSound",
        SbkCommandType.ExternalCall => "ExternalCall",
        SbkCommandType.BranchToChild => "BranchToChild",
        SbkCommandType.StartToneAlias => "StartToneAlias",
        SbkCommandType.SPU2RegisterWrite => "SPU2RegWrite",
        SbkCommandType.SetBankRegister => "SetBankReg",
        SbkCommandType.StopSound => "StopSound",
        SbkCommandType.LoopStart => "LoopStart",
        SbkCommandType.LoopEnd => "LoopEnd",
        SbkCommandType.LoopContinue => "LoopContinue",
        SbkCommandType.RandomPlay => "RandomPlay",
        SbkCommandType.RandomPlayEx => "RandomPlayEx",
        SbkCommandType.RandomDelay => "RandomDelay",
        SbkCommandType.RandomPitchbend => "RandomPitch",
        SbkCommandType.SetPitchbend => "SetPitch",
        SbkCommandType.AddPitchbend => "AddPitch",
        SbkCommandType.SetRegister => "SetReg",
        SbkCommandType.SetRegisterRandom => "SetRegRand",
        SbkCommandType.IncrementRegister => "IncReg",
        SbkCommandType.DecrementRegister => "DecReg",
        SbkCommandType.TestRegister => "TestReg",
        SbkCommandType.Marker => "Marker",
        SbkCommandType.GotoMarker => "GotoMarker",
        SbkCommandType.GotoRandomMarker => "GotoRandMark",
        SbkCommandType.GotoRandomMarkerEx => "GotoRandMarkEx",
        SbkCommandType.WaitForVoices => "WaitVoices",
        SbkCommandType.PlayCycle => "PlayCycle",
        SbkCommandType.StopAllVoices => "StopAllVoices",
        SbkCommandType.ReleaseAllVoices => "ReleaseVoices",
        SbkCommandType.OnStopMarker => "OnStopMarker",
        SbkCommandType.CopyRegister => "CopyReg",
        _ => $"Cmd_0x{(byte)Type:X2}"
    };
}

public enum SbkCommandType : byte
{
    Null = 0x00,
    StartTone = 0x01,
    XrefId = 0x02,
    XrefNum = 0x03,
    LFO = 0x04,
    PlayChildSound = 0x05,
    StopChildSound = 0x06,
    ExternalCall = 0x07,
    BranchToChild = 0x08,
    StartToneAlias = 0x09,
    SPU2RegisterWrite = 0x0A,
    SetBankRegister = 0x0B,
    // 0x0C-0x13: Invalid/Error
    StopSound = 0x14,
    LoopStart = 0x15,
    LoopEnd = 0x16,
    LoopContinue = 0x17,
    RandomPlay = 0x18,
    RandomPlayEx = 0x19,
    RandomDelay = 0x1A,
    RandomPitchbend = 0x1B,
    SetPitchbend = 0x1C,
    AddPitchbend = 0x1D,
    SetRegister = 0x1E,
    SetRegisterRandom = 0x1F,
    IncrementRegister = 0x20,
    DecrementRegister = 0x21,
    TestRegister = 0x22,
    Marker = 0x23,
    GotoMarker = 0x24,
    GotoRandomMarker = 0x25,
    GotoRandomMarkerEx = 0x26,
    WaitForVoices = 0x27,
    PlayCycle = 0x28,
    StopAllVoices = 0x29,
    ReleaseAllVoices = 0x2A,
    OnStopMarker = 0x2B,
    CopyRegister = 0x2C,
}

/// Sample reference in SMPD section (24 bytes)
public class SbkSampleRef
{
    // ADSR Envelope (4 bytes)
    public byte AdsrAttackDecay { get; set; }
    public byte AdsrSustainLevel { get; set; }
    public byte AdsrSustainRate { get; set; }
    public byte AdsrReleaseRate { get; set; }

    // Playback parameters
    public ushort Pitch { get; set; }
    public byte Unk06 { get; set; }
    public byte Unk07 { get; set; }
    public byte Unk08 { get; set; }
    public byte Unk09 { get; set; }
    public byte Unk0A { get; set; }
    public byte Flags0B { get; set; }  // Common values: 0xFF, 0x80
    public ushort Unk0C { get; set; }
    public byte Unk0E { get; set; }
    public byte Unk0F { get; set; }

    // Sample data location
    public uint AdpcmOffset { get; set; }
    public uint AdpcmSize { get; set; }

    // Computed
    public int SampleCount => (int)(AdpcmSize / 16) * 28;
    public float DurationSeconds => SampleCount / 22050.0f;
}

/// Child sound parameters (referenced by PlayChildSound command)
public class SbkChildSoundParams
{
    public int Volume { get; set; }
    public int Pan { get; set; }
    public uint Pad08 { get; set; }
    public int SoundIndex { get; set; }
}

/// External call/plugin reference (24 bytes)
/// Used to trigger external game events (footsteps, particles, etc.)
public class SbkExternalCallRef
{
    public uint Param0 { get; set; }       // +0x00: First parameter
    public uint Param1 { get; set; }       // +0x04: Second parameter
    public string Name { get; set; } = ""; // +0x08: Plugin/function name (8 chars)
    public byte ExtraParam { get; set; }   // +0x10: Extra parameter byte
    public byte Pad11 { get; set; }        // +0x11: Padding
    public ushort Pad12 { get; set; }      // +0x12: Padding
    public uint Pad14 { get; set; }        // +0x14: Padding
}

/// LFO/Envelope modulation parameters (16 bytes)
/// Used to apply modulation effects to voices
public class SbkLfoParams
{
    public byte VoiceSlot { get; set; }    // +0x00: Target voice slot
    public byte EnvelopeType { get; set; } // +0x01: Envelope type (0=disable, 2=special)
    public byte Param2 { get; set; }       // +0x02: Parameter
    public byte Param3 { get; set; }       // +0x03: Type
    public ushort Value1 { get; set; }     // +0x04: Value 1
    public ushort Value2 { get; set; }     // +0x06: Value 2
    public byte Param8 { get; set; }       // +0x08: Parameter
    public byte Pad9 { get; set; }         // +0x09: Padding
    public ushort PadA { get; set; }       // +0x0A: Padding
    public uint Value3 { get; set; }       // +0x0C: Value 3
}

/// SPU2 direct register write parameters (20 bytes)
/// PS2-specific: writes directly to SPU2 hardware registers
public class SbkSpu2RegisterParams
{
    public short Core { get; set; }        // +0x00: SPU2 core (0 or 1)
    public short RegisterType { get; set; }// +0x02: Register type
    public uint Value1 { get; set; }       // +0x04: Value 1
    public uint Value2 { get; set; }       // +0x08: Value 2
    public uint Value3 { get; set; }       // +0x0C: Value 3
    public uint Value4 { get; set; }       // +0x10: Value 4
}

/// Reverb/effect parameters (20 bytes)
/// Configures hardware reverb effect
public class SbkReverbParams
{
    public int Core { get; set; }          // +0x00: Core (0=core0, 2=core1)
    public int ReverbType { get; set; }    // +0x04: Reverb type (-1=default)
    public int Level { get; set; }         // +0x08: Level (-1=default)
    public int Feedback { get; set; }      // +0x0C: Feedback (-1=default)
    public int Delay { get; set; }         // +0x10: Delay (-1=default)
}
