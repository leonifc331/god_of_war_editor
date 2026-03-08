using System.Text;

namespace GowEditor.Serialization;

public enum TwkFieldType
{
    Float,
    Int32,
    Int16,
    Int8,
    Bool,
    String,
    Bytes,
}

public class TwkFieldDeclaration
{
    public TwkFieldType Type { get; }
    public int Size { get; } // for string/bytes

    public TwkFieldDeclaration(TwkFieldType type, int size = 0)
    {
        Type = type;
        Size = size;
    }

    public object? ReadValue(byte[] data)
    {
        if (data.Length == 0) return null;
        switch (Type)
        {
            case TwkFieldType.Bool:
                return data[0] != 0;
            case TwkFieldType.Int8:
                return (sbyte)data[0];
            case TwkFieldType.Int16:
                return data.Length >= 2 ? BitConverter.ToInt16(data, 0) : (short)data[0];
            case TwkFieldType.Int32:
                return data.Length >= 4 ? BitConverter.ToInt32(data, 0) : 0;
            case TwkFieldType.Float:
                return data.Length >= 4 ? BitConverter.ToSingle(data, 0) : 0f;
            case TwkFieldType.String:
                int len = Array.IndexOf(data, (byte)0);
                if (len < 0) len = data.Length;
                return Encoding.ASCII.GetString(data, 0, len);
            case TwkFieldType.Bytes:
                return data;
            default:
                return null;
        }
    }

    public byte[] WriteValue(object value)
    {
        switch (Type)
        {
            case TwkFieldType.Bool:
                return [(bool)value ? (byte)1 : (byte)0, 0, 0, 0];
            case TwkFieldType.Int8:
                var buf8 = new byte[4];
                buf8[0] = (byte)(sbyte)Convert.ToInt32(value);
                return buf8;
            case TwkFieldType.Int16:
                var buf16 = new byte[4];
                BitConverter.TryWriteBytes(buf16, (short)Convert.ToInt32(value));
                return buf16;
            case TwkFieldType.Int32:
                return BitConverter.GetBytes(Convert.ToInt32(value));
            case TwkFieldType.Float:
                return BitConverter.GetBytes(Convert.ToSingle(value));
            case TwkFieldType.String:
                var str = (string)value;
                int capacity = Size > 0 ? Size : str.Length + 1;
                var strBuf = new byte[capacity];
                Encoding.ASCII.GetBytes(str, 0, Math.Min(str.Length, capacity - 1), strBuf, 0);
                return strBuf;
            case TwkFieldType.Bytes:
                return (byte[])value;
            default:
                throw new InvalidOperationException($"Unknown field type: {Type}");
        }
    }
}

public class TwkTemplateSchema
{
    public List<(string Name, TwkFieldDeclaration Field)> Fields { get; } = new();

    public void AddField(string name, TwkFieldType type, int size = 0)
    {
        Fields.Add((name, new TwkFieldDeclaration(type, size)));
    }

    public TwkFieldDeclaration? GetField(string name)
    {
        foreach (var (n, f) in Fields)
        {
            if (n == name) return f;
        }
        return null;
    }
}

public static class TwkFieldSchemaRegistry
{
    private static readonly Dictionary<string, TwkTemplateSchema> _templates = new();

    static TwkFieldSchemaRegistry()
    {
        RegisterAll();
    }

    public static TwkTemplateSchema? GetTemplateSchema(string templateType)
    {
        return _templates.GetValueOrDefault(templateType);
    }

    private static void RegisterAll()
    {
        Register("WadInfo", InitWadInfo());
        Register("WadInfoGroup", InitWadInfoGroup());
        Register("AI1", InitAI1());
        Register("CSM", InitCSM());
        Register("Orb", InitOrb());
        Register("OrbEmitter", InitOrbEmitter());
        Register("MFX", InitMFX());
        Register("PlayFX", InitPlayFX());
        Register("ForceFeedback", InitForceFeedback());
        Register("Bonus", InitBonus());
        Register("RepeatPress", InitRepeatPress());
        Register("CameraShake", InitCameraShake());
        Register("CombatFileSet", InitCombatFileSet());
        Register("Brkb", InitBrkb());
        Register("CameraFilter", InitCameraFilter());
        Register("TimedPress", InitTimedPress());
        Register("TAndF", InitTAndF());
        Register("Translate", InitTranslate());
    }

    private static void Register(string name, TwkTemplateSchema schema)
    {
        _templates[name] = schema;
    }

    private static TwkTemplateSchema InitWadInfo()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        for (int i = 0; i < 6; i++)
        {
            s.AddField($"Extra GO {i} Name", TwkFieldType.String, 0x18);
            s.AddField($"Extra GO {i} Cap", TwkFieldType.Int8);
        }
        for (int i = 0; i < 5; i++)
        {
            s.AddField($"Group {i} Idx", TwkFieldType.Int16);
        }
        return s;
    }

    private static TwkTemplateSchema InitWadInfoGroup()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        for (int i = 0; i < 74; i++)
            s.AddField($"GO {i} Name", TwkFieldType.String, 0x18);
        return s;
    }

    private static TwkTemplateSchema InitAI1()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("SoldierTemplate", TwkFieldType.Int32);
        s.AddField("DecisionTreeTemplate", TwkFieldType.Int32);
        s.AddField("Block Modifier Tweaks", TwkFieldType.Int16);
        s.AddField("HitPoints", TwkFieldType.Int32);
        s.AddField("MaxHitPoints", TwkFieldType.Int32);
        s.AddField("Damage Multiplier", TwkFieldType.Float);
        s.AddField("AI Mode", TwkFieldType.Int16);
        s.AddField("Fight Radius", TwkFieldType.Int16);
        s.AddField("Second Fight Radius", TwkFieldType.Int16);
        s.AddField("GoodGuy", TwkFieldType.Bool);
        s.AddField("SwitchView", TwkFieldType.Bool);
        s.AddField("Don't Reaquire", TwkFieldType.Bool);
        s.AddField("Ignore AI Block", TwkFieldType.Bool);
        s.AddField("@hash(a7cf0c6b)", TwkFieldType.Bool);
        s.AddField("Show Health Meter", TwkFieldType.Bool);
        s.AddField("Health Meter Idx", TwkFieldType.Bool);
        s.AddField("Has Second Radius", TwkFieldType.Bool);
        s.AddField("Get Stuck", TwkFieldType.Bool);
        s.AddField("Ignore Hits", TwkFieldType.Bool);
        s.AddField("Has Grid", TwkFieldType.Bool);
        s.AddField("Initial Underwater", TwkFieldType.Bool);
        s.AddField("Omnipotent", TwkFieldType.Bool);
        s.AddField("No Turn Damp Cancel", TwkFieldType.Bool);
        s.AddField("ScaleCenter", TwkFieldType.Float);
        s.AddField("ScaleRange", TwkFieldType.Float);
        s.AddField("First Contact Move", TwkFieldType.Int16);
        s.AddField("Search Move", TwkFieldType.Int16);
        s.AddField("World Idle Move", TwkFieldType.Int16);
        s.AddField("Timed Retaliate Move", TwkFieldType.Int16);
        s.AddField("Block", TwkFieldType.Float);
        s.AddField("Projectile Block", TwkFieldType.Float);
        s.AddField("CullRadius", TwkFieldType.Float);
        s.AddField("AlertRadius", TwkFieldType.Float);
        s.AddField("VisualRadius", TwkFieldType.Float);
        s.AddField("VisualDegree", TwkFieldType.Float);
        s.AddField("Prox Radius", TwkFieldType.Float);
        s.AddField("Safe Zone Radius", TwkFieldType.Float);
        s.AddField("WanderSpeed", TwkFieldType.Float);
        s.AddField("ChaseSpeed", TwkFieldType.Float);
        s.AddField("Toward Mult", TwkFieldType.Int8);
        s.AddField("Away Mult", TwkFieldType.Int8);
        s.AddField("Flight Height", TwkFieldType.Float);
        s.AddField("PauseTime", TwkFieldType.Int16);
        s.AddField("Anticipate Jump Time", TwkFieldType.Int16);
        s.AddField("Frames Till Lost", TwkFieldType.Int8);
        s.AddField("Family Distract Time", TwkFieldType.Float);
        s.AddField("Auto Smash Time", TwkFieldType.Int32);
        s.AddField("Inside Square Time", TwkFieldType.Int16);
        s.AddField("Force Action Time", TwkFieldType.Int16);
        s.AddField("Pass Frc Act Time", TwkFieldType.Int16);
        s.AddField("Climb", TwkFieldType.Bool);
        s.AddField("Balance", TwkFieldType.Bool);
        s.AddField("Fly", TwkFieldType.Bool);
        s.AddField("Swim", TwkFieldType.Bool);
        s.AddField("Dive", TwkFieldType.Bool);
        s.AddField("DiveDash", TwkFieldType.Bool);
        s.AddField("Jump", TwkFieldType.Bool);
        s.AddField("DblJmp", TwkFieldType.Bool);
        s.AddField("Rope", TwkFieldType.Bool);
        s.AddField("Pole", TwkFieldType.Bool);
        s.AddField("Zipline", TwkFieldType.Bool);
        s.AddField("BiPinnedRope", TwkFieldType.Bool);
        s.AddField("LadderSlide", TwkFieldType.Bool);
        s.AddField("RopeSlide", TwkFieldType.Bool);
        s.AddField("InteractiveObjects", TwkFieldType.Bool);
        s.AddField("WallPullup", TwkFieldType.Bool);
        s.AddField("DiveIntoWater", TwkFieldType.Bool);
        s.AddField("Lean Turns", TwkFieldType.Bool);
        s.AddField("ID", TwkFieldType.Int16);
        s.AddField("Level", TwkFieldType.Int16);
        s.AddField("Circle Health Threshold", TwkFieldType.Int16);
        for (int i = 1; i < 6; i++)
            s.AddField($"Circle Health Threshold {i}", TwkFieldType.Int16);
        s.AddField("Circle Scale", TwkFieldType.Float);
        s.AddField("Circle X Offset", TwkFieldType.Float);
        s.AddField("Circle Y Offset", TwkFieldType.Float);
        s.AddField("Circle Z Offset", TwkFieldType.Float);
        return s;
    }

    private static TwkTemplateSchema InitCSM()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Pl Anim1", TwkFieldType.String, 0x18);
        s.AddField("Pl Anim2", TwkFieldType.String, 0x18);
        s.AddField("IO Anim1", TwkFieldType.String, 0x18);
        s.AddField("IO Anim2", TwkFieldType.String, 0x18);
        s.AddField("IO Idle Anim", TwkFieldType.String, 0x18);
        s.AddField("Orb Emitter Template", TwkFieldType.Int32);
        s.AddField("Orb Emitter Template 2", TwkFieldType.Int32);
        s.AddField("Orb Emitter Template 3", TwkFieldType.Int32);
        s.AddField("Pickup", TwkFieldType.Int16);
        s.AddField("Pickup Delay", TwkFieldType.Float);
        s.AddField("Chest Type", TwkFieldType.Int16);
        s.AddField("Raiden Cycle Time", TwkFieldType.Float);
        s.AddField("Handle Y Range", TwkFieldType.Float);
        s.AddField("Handle XZ Range", TwkFieldType.Float);
        s.AddField("Handle Angle", TwkFieldType.Float);
        s.AddField("Handle Behind Range", TwkFieldType.Float);
        s.AddField("Show R2", TwkFieldType.Bool);
        s.AddField("Hold Use World", TwkFieldType.Bool);
        s.AddField("Breakable", TwkFieldType.Bool);
        return s;
    }

    private static TwkTemplateSchema InitOrb()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Oscillate Freq", TwkFieldType.Float);
        s.AddField("Oscillate Ampl", TwkFieldType.Float);
        s.AddField("Oscillate Y Offset", TwkFieldType.Float);
        s.AddField("Life Span", TwkFieldType.Float);
        s.AddField("Spawn Time", TwkFieldType.Float);
        s.AddField("Attract Time", TwkFieldType.Float);
        s.AddField("Attract Radius", TwkFieldType.Float);
        s.AddField("Gravity", TwkFieldType.Float);
        s.AddField("Type", TwkFieldType.Int16);
        s.AddField("Points", TwkFieldType.Float);
        s.AddField("Pickup Sound", TwkFieldType.String, 0x18);
        s.AddField("GO Name", TwkFieldType.String, 0x18);
        return s;
    }

    private static TwkTemplateSchema InitOrbEmitter()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Health Template", TwkFieldType.Int32);
        s.AddField("Magic Template", TwkFieldType.Int32);
        s.AddField("Weapon Template", TwkFieldType.Int32);
        s.AddField("Emitter Joint", TwkFieldType.String, 0x18);
        s.AddField("Emitter Radius", TwkFieldType.Float);
        s.AddField("Target Joint", TwkFieldType.String, 0x18);
        s.AddField("Target Radius", TwkFieldType.Float);
        s.AddField("Normal Health Prob", TwkFieldType.Float);
        s.AddField("Normal Health Min", TwkFieldType.Int16);
        s.AddField("Normal Health Max", TwkFieldType.Int16);
        s.AddField("Normal Magic Prob", TwkFieldType.Float);
        s.AddField("Normal Magic Min", TwkFieldType.Int16);
        s.AddField("Normal Magic Max", TwkFieldType.Int16);
        s.AddField("Normal Weapon Prob", TwkFieldType.Float);
        s.AddField("Normal Weapon Min", TwkFieldType.Int16);
        s.AddField("Normal Weapon Max", TwkFieldType.Int16);
        s.AddField("Health Threshold", TwkFieldType.Int32);
        s.AddField("Low Health Prob", TwkFieldType.Float);
        s.AddField("Low Health Min", TwkFieldType.Int16);
        s.AddField("Low Health Max", TwkFieldType.Int16);
        s.AddField("Magic Threshold", TwkFieldType.Int32);
        s.AddField("Low Magic Prob", TwkFieldType.Float);
        s.AddField("Low Magic Min", TwkFieldType.Int16);
        s.AddField("Low Magic Max", TwkFieldType.Int16);
        return s;
    }

    private static TwkTemplateSchema InitMFX()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Underwater Alternate", TwkFieldType.Int16);
        s.AddField("Hit Particle System", TwkFieldType.String, 0x18);
        s.AddField("Deflect Arrows", TwkFieldType.Bool);
        s.AddField("Drop Blood", TwkFieldType.Bool);
        s.AddField("Ignore Invulnerable", TwkFieldType.Bool);
        s.AddField("Drop Blood Idx", TwkFieldType.Int8);
        s.AddField("Foot Sound", TwkFieldType.String, 0x18);
        s.AddField("Jump Land Effect", TwkFieldType.String, 0x18);
        s.AddField("Slice Hit Name", TwkFieldType.String, 0x18);
        s.AddField("Slice Hit Sound", TwkFieldType.String, 0x18);
        s.AddField("Run Dust Name", TwkFieldType.String, 0x18);
        s.AddField("Run Dust Attach", TwkFieldType.Bool);
        s.AddField("Run Dust Orient", TwkFieldType.Bool);
        s.AddField("Arrow Sound Index", TwkFieldType.Int8);
        s.AddField("Hit Camera Shake", TwkFieldType.Int16);
        s.AddField("Movement X", TwkFieldType.Float);
        s.AddField("Movement Z", TwkFieldType.Float);
        return s;
    }

    private static TwkTemplateSchema InitPlayFX()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Effect Name", TwkFieldType.String, 0x18);
        s.AddField("Joint Name", TwkFieldType.String, 0x18);
        s.AddField("Particle Effect", TwkFieldType.Bool);
        s.AddField("Looped", TwkFieldType.Bool);
        s.AddField("Driven Animation", TwkFieldType.Bool);
        s.AddField("Attached", TwkFieldType.Bool);
        s.AddField("Leave", TwkFieldType.Bool);
        s.AddField("Left Weapon", TwkFieldType.Bool);
        s.AddField("Right Weapon", TwkFieldType.Bool);
        s.AddField("Remove", TwkFieldType.Bool);
        s.AddField("Blood Drop", TwkFieldType.Bool);
        s.AddField("Scale X", TwkFieldType.Float);
        s.AddField("Scale Y", TwkFieldType.Float);
        s.AddField("Scale Z", TwkFieldType.Float);
        s.AddField("Scale Num Part", TwkFieldType.Float);
        s.AddField("Offset X", TwkFieldType.Float);
        s.AddField("Offset Y", TwkFieldType.Float);
        s.AddField("Offset Z", TwkFieldType.Float);
        s.AddField("Rot X", TwkFieldType.Float);
        s.AddField("Rot Y", TwkFieldType.Float);
        s.AddField("Rot Z", TwkFieldType.Float);
        return s;
    }

    private static TwkTemplateSchema InitForceFeedback()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Duration", TwkFieldType.Float);
        s.AddField("SM frequency", TwkFieldType.Float);
        s.AddField("SM amplitude", TwkFieldType.Float);
        s.AddField("SM phase", TwkFieldType.Float);
        s.AddField("SM bias", TwkFieldType.Float);
        s.AddField("SM Waveform", TwkFieldType.Int16);
        s.AddField("LM frequency", TwkFieldType.Float);
        s.AddField("LM amplitude", TwkFieldType.Float);
        s.AddField("LM phase", TwkFieldType.Float);
        s.AddField("LM bias", TwkFieldType.Float);
        s.AddField("LM Waveform", TwkFieldType.Int16);
        s.AddField("Attack", TwkFieldType.Float);
        s.AddField("Decay", TwkFieldType.Float);
        s.AddField("Sustain", TwkFieldType.Float);
        s.AddField("Release", TwkFieldType.Float);
        for (int i = 0; i < 4; i++)
        {
            s.AddField($"Input {i} Bias", TwkFieldType.Float);
            s.AddField($"Input {i} Scale", TwkFieldType.Float);
            s.AddField($"Input {i} Operator", TwkFieldType.Int16);
        }
        return s;
    }

    private static TwkTemplateSchema InitBonus()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Exp Points", TwkFieldType.Float);
        s.AddField("Message Index", TwkFieldType.Int32);
        return s;
    }

    private static TwkTemplateSchema InitRepeatPress()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Total Time", TwkFieldType.Float);
        s.AddField("Forward Amount", TwkFieldType.Float);
        s.AddField("Push Back Amount", TwkFieldType.Float);
        s.AddField("Slip Tolerance", TwkFieldType.Float);
        s.AddField("Visual Damping", TwkFieldType.Float);
        s.AddField("Pressure Factor", TwkFieldType.Float);
        s.AddField("Quick Penalty Time", TwkFieldType.Float);
        s.AddField("Fail Move", TwkFieldType.Int16);
        s.AddField("Pass Move", TwkFieldType.Int16);
        s.AddField("Button", TwkFieldType.Int16);
        s.AddField("Master Replace", TwkFieldType.String, 0x18);
        return s;
    }

    private static TwkTemplateSchema InitCameraShake()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Duration", TwkFieldType.Float);
        s.AddField("Angle Amplitude", TwkFieldType.Float);
        s.AddField("Pos Amplitude", TwkFieldType.Float);
        s.AddField("Frequency", TwkFieldType.Float);
        return s;
    }

    private static TwkTemplateSchema InitCombatFileSet()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("ID", TwkFieldType.Int16);
        s.AddField("Circle Health Threshold", TwkFieldType.Int16);
        s.AddField("Circle Scale", TwkFieldType.Float);
        s.AddField("Circle X Offset", TwkFieldType.Float);
        s.AddField("Circle Y Offset", TwkFieldType.Float);
        s.AddField("Circle Z Offset", TwkFieldType.Float);
        s.AddField("Reticle Scale", TwkFieldType.Float);
        s.AddField("Reticle Y Offset", TwkFieldType.Float);
        s.AddField("Target Weight", TwkFieldType.Float);
        s.AddField("Impulse Away Scale", TwkFieldType.Float);
        s.AddField("Impulse Up Scale", TwkFieldType.Float);
        s.AddField("Impulse Right Scale", TwkFieldType.Float);
        s.AddField("No Aiming", TwkFieldType.Bool);
        s.AddField("Invulnerable", TwkFieldType.Bool);
        s.AddField("Trail Left", TwkFieldType.Bool);
        s.AddField("Trail Right", TwkFieldType.Bool);
        s.AddField("Friendly Fire", TwkFieldType.Bool);
        s.AddField("@hash(f184266d)", TwkFieldType.Int16);
        s.AddField("Physics", TwkFieldType.Int16);
        for (int i = 0; i < 8; i++)
            s.AddField($"File {i}", TwkFieldType.Int16);
        return s;
    }

    private static TwkTemplateSchema InitBrkb()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Type", TwkFieldType.Int16);
        s.AddField("Pickup", TwkFieldType.Int16);
        s.AddField("Hit Points", TwkFieldType.Float);
        s.AddField("Opaque Time", TwkFieldType.Float);
        s.AddField("Fade Time", TwkFieldType.Float);
        s.AddField("Orb Emitter Template", TwkFieldType.Int16);
        s.AddField("Air Orb Emitter Template", TwkFieldType.Int16);
        s.AddField("Break Bonus Template", TwkFieldType.Int16);
        s.AddField("Air Break Bonus Template", TwkFieldType.Int16);
        s.AddField("Shard Physics", TwkFieldType.Bool);
        s.AddField("Force Feedback", TwkFieldType.Bool);
        return s;
    }

    private static TwkTemplateSchema InitCameraFilter()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Top:R", TwkFieldType.Float);
        s.AddField("Top:G", TwkFieldType.Float);
        s.AddField("Top:B", TwkFieldType.Float);
        s.AddField("Top:A", TwkFieldType.Float);
        s.AddField("Middle:R", TwkFieldType.Float);
        s.AddField("Middle:G", TwkFieldType.Float);
        s.AddField("Middle:B", TwkFieldType.Float);
        s.AddField("Middle:A", TwkFieldType.Float);
        s.AddField("Bottom:R", TwkFieldType.Float);
        s.AddField("Bottom:G", TwkFieldType.Float);
        s.AddField("Bottom:B", TwkFieldType.Float);
        s.AddField("Bottom:A", TwkFieldType.Float);
        s.AddField("Toppoint", TwkFieldType.Float);
        s.AddField("Midpoint", TwkFieldType.Float);
        s.AddField("BottomPoint", TwkFieldType.Float);
        s.AddField("Blend Mode", TwkFieldType.Int16);
        return s;
    }

    private static TwkTemplateSchema InitTimedPress()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Button", TwkFieldType.Int16);
        s.AddField("On Sound Name", TwkFieldType.String, 0x18);
        s.AddField("Press Sound Name", TwkFieldType.String, 0x18);
        s.AddField("Max Wrong Zones", TwkFieldType.Int8);
        return s;
    }

    private static TwkTemplateSchema InitTAndF()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        s.AddField("Acc", TwkFieldType.Float);
        s.AddField("Dec", TwkFieldType.Float);
        s.AddField("TF Time", TwkFieldType.Float);
        s.AddField("Max Windup Speed", TwkFieldType.Float);
        s.AddField("Max Unwind Speed", TwkFieldType.Float);
        s.AddField("Pl Grab Anim", TwkFieldType.String, 0x18);
        s.AddField("Pl TandF Anim", TwkFieldType.String, 0x18);
        s.AddField("Pl Flourish Anim", TwkFieldType.String, 0x18);
        s.AddField("IO TandF Anim", TwkFieldType.String, 0x18);
        s.AddField("IO Flourish Anim", TwkFieldType.String, 0x18);
        s.AddField("IO Idle Anim", TwkFieldType.String, 0x18);
        s.AddField("Grab Sound", TwkFieldType.String, 0x18);
        s.AddField("Reset Sound", TwkFieldType.String, 0x18);
        s.AddField("Flourish Sound", TwkFieldType.String, 0x18);
        s.AddField("TandF Loop", TwkFieldType.String, 0x18);
        s.AddField("Full Volume Y Vel", TwkFieldType.Float);
        s.AddField("Max Volume Change", TwkFieldType.Int16);
        s.AddField("Use Sync Joint", TwkFieldType.Bool);
        s.AddField("Final Sync Joint Y", TwkFieldType.Float);
        s.AddField("Handle Y Range", TwkFieldType.Float);
        s.AddField("Handle XZ Range", TwkFieldType.Float);
        s.AddField("Handle Angle", TwkFieldType.Float);
        s.AddField("Handle Behind Range", TwkFieldType.Float);
        s.AddField("Show R2", TwkFieldType.Bool);
        s.AddField("Ratch Click FCount", TwkFieldType.Int32);
        s.AddField("Ratch Forward Sound", TwkFieldType.String, 0x18);
        s.AddField("Ratch Click BCount", TwkFieldType.Int32);
        s.AddField("Ratch Backward Sound", TwkFieldType.String, 0x18);
        return s;
    }

    private static TwkTemplateSchema InitTranslate()
    {
        var s = new TwkTemplateSchema();
        s.AddField("Instance Name", TwkFieldType.String, 0x18);
        for (int i = 0; i < 10; i++)
            s.AddField($"Template {i}", TwkFieldType.Int16);
        return s;
    }
}
