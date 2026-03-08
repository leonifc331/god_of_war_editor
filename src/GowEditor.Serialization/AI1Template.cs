namespace GowEditor.Serialization;

/// AI1 template — root configuration for an AI creature.
/// Parsed from TWK_AI1_XXX resources. Fields matched to Ghidra tAI1Tweaks (160 bytes)
/// and Go initTweakTemplateAI1().
public class AI1Template
{
    public string InstanceName { get; set; } = "";

    // Cross-references to other TWK templates (by template index)
    public int SoldierTemplateIndex { get; set; }
    public int DecisionTreeTemplateIndex { get; set; }
    public short BlockModifierTweaksIndex { get; set; }

    // Stats
    public int HitPoints { get; set; }
    public int MaxHitPoints { get; set; }
    public float DamageMultiplier { get; set; }

    // AI behavior
    public short AIMode { get; set; }
    public short FightRadius { get; set; }
    public short SecondFightRadius { get; set; }

    // Bool flags (stored as individual TWK bool fields, packed into m_uBoolFlags1 at runtime)
    public bool GoodGuy { get; set; }
    public bool SwitchView { get; set; }
    public bool DontReaquire { get; set; }
    public bool IgnoreAIBlock { get; set; }
    public bool ShowHealthMeter { get; set; }
    public bool HealthMeterIdx { get; set; }
    public bool HasSecondRadius { get; set; }
    public bool GetStuck { get; set; }
    public bool IgnoreHits { get; set; }
    public bool HasGrid { get; set; }
    public bool InitialUnderwater { get; set; }
    public bool Omnipotent { get; set; }
    public bool NoTurnDampCancel { get; set; }

    // Scale
    public float ScaleCenter { get; set; }
    public float ScaleRange { get; set; }

    // Special move indices (MoveIndex values, -1 = none)
    public short FirstContactMove { get; set; }
    public short SearchMove { get; set; }
    public short WorldIdleMove { get; set; }
    public short TimedRetaliateMove { get; set; }

    // Combat
    public float Block { get; set; }
    public float ProjectileBlock { get; set; }

    // Radii
    public float CullRadius { get; set; }
    public float AlertRadius { get; set; }
    public float VisualRadius { get; set; }
    public float VisualDegree { get; set; }
    public float ProxRadius { get; set; }
    public float SafeZoneRadius { get; set; }

    // Movement
    public float WanderSpeed { get; set; }
    public float ChaseSpeed { get; set; }
    public byte TowardMult { get; set; }
    public byte AwayMult { get; set; }
    public float FlightHeight { get; set; }

    // Timing
    public short PauseTime { get; set; }
    public short AnticipateJumpTime { get; set; }
    public byte FramesTillLost { get; set; }
    public float FamilyDistractTime { get; set; }
    public int AutoSmashTime { get; set; }
    public short InsideSquareTime { get; set; }
    public short ForceActionTime { get; set; }
    public short PassFrcActTime { get; set; }

    // Movement capabilities (packed into m_uMoveFlags at runtime)
    public bool Climb { get; set; }
    public bool Balance { get; set; }
    public bool Fly { get; set; }
    public bool Swim { get; set; }
    public bool Dive { get; set; }
    public bool DiveDash { get; set; }
    public bool Jump { get; set; }
    public bool DblJmp { get; set; }
    public bool Rope { get; set; }
    public bool Pole { get; set; }
    public bool Zipline { get; set; }
    public bool BiPinnedRope { get; set; }
    public bool LadderSlide { get; set; }
    public bool RopeSlide { get; set; }
    public bool InteractiveObjects { get; set; }
    public bool WallPullup { get; set; }
    public bool DiveIntoWater { get; set; }
    public bool LeanTurns { get; set; }

    // Identity
    public short ID { get; set; }
    public short Level { get; set; }

    // Circle prompt
    public short[] CircleHealthThresholds { get; set; } = new short[6];
    public float CircleScale { get; set; }
    public float CircleXOffset { get; set; }
    public float CircleYOffset { get; set; }
    public float CircleZOffset { get; set; }

    public static AI1Template? ParseFromTwkNode(TwkNode node)
    {
        var instanceNameNode = node.FindChild("Instance Name");
        if (instanceNameNode == null) return null;
        // Distinguish AI1 from other template types that also have "Instance Name"
        if (node.FindChild("SoldierTemplate") == null && node.FindChild("DecisionTreeTemplate") == null)
            return null;

        var t = new AI1Template
        {
            InstanceName = instanceNameNode.GetString(),
            SoldierTemplateIndex = ReadInt32(node, "SoldierTemplate"),
            DecisionTreeTemplateIndex = ReadInt32(node, "DecisionTreeTemplate"),
            BlockModifierTweaksIndex = ReadInt16(node, "Block Modifier Tweaks"),
            HitPoints = ReadInt32(node, "HitPoints"),
            MaxHitPoints = ReadInt32(node, "MaxHitPoints"),
            DamageMultiplier = ReadFloat(node, "Damage Multiplier"),
            AIMode = ReadInt16(node, "AI Mode"),
            FightRadius = ReadInt16(node, "Fight Radius"),
            SecondFightRadius = ReadInt16(node, "Second Fight Radius"),
            GoodGuy = ReadBool(node, "GoodGuy"),
            SwitchView = ReadBool(node, "SwitchView"),
            DontReaquire = ReadBool(node, "Don't Reaquire"),
            IgnoreAIBlock = ReadBool(node, "Ignore AI Block"),
            ShowHealthMeter = ReadBool(node, "Show Health Meter"),
            HealthMeterIdx = ReadBool(node, "Health Meter Idx"),
            HasSecondRadius = ReadBool(node, "Has Second Radius"),
            GetStuck = ReadBool(node, "Get Stuck"),
            IgnoreHits = ReadBool(node, "Ignore Hits"),
            HasGrid = ReadBool(node, "Has Grid"),
            InitialUnderwater = ReadBool(node, "Initial Underwater"),
            Omnipotent = ReadBool(node, "Omnipotent"),
            NoTurnDampCancel = ReadBool(node, "No Turn Damp Cancel"),
            ScaleCenter = ReadFloat(node, "ScaleCenter"),
            ScaleRange = ReadFloat(node, "ScaleRange"),
            FirstContactMove = ReadInt16(node, "First Contact Move"),
            SearchMove = ReadInt16(node, "Search Move"),
            WorldIdleMove = ReadInt16(node, "World Idle Move"),
            TimedRetaliateMove = ReadInt16(node, "Timed Retaliate Move"),
            Block = ReadFloat(node, "Block"),
            ProjectileBlock = ReadFloat(node, "Projectile Block"),
            CullRadius = ReadFloat(node, "CullRadius"),
            AlertRadius = ReadFloat(node, "AlertRadius"),
            VisualRadius = ReadFloat(node, "VisualRadius"),
            VisualDegree = ReadFloat(node, "VisualDegree"),
            ProxRadius = ReadFloat(node, "Prox Radius"),
            SafeZoneRadius = ReadFloat(node, "Safe Zone Radius"),
            WanderSpeed = ReadFloat(node, "WanderSpeed"),
            ChaseSpeed = ReadFloat(node, "ChaseSpeed"),
            TowardMult = ReadByte(node, "Toward Mult"),
            AwayMult = ReadByte(node, "Away Mult"),
            FlightHeight = ReadFloat(node, "Flight Height"),
            PauseTime = ReadInt16(node, "PauseTime"),
            AnticipateJumpTime = ReadInt16(node, "Anticipate Jump Time"),
            FramesTillLost = ReadByte(node, "Frames Till Lost"),
            FamilyDistractTime = ReadFloat(node, "Family Distract Time"),
            AutoSmashTime = ReadInt32(node, "Auto Smash Time"),
            InsideSquareTime = ReadInt16(node, "Inside Square Time"),
            ForceActionTime = ReadInt16(node, "Force Action Time"),
            PassFrcActTime = ReadInt16(node, "Pass Frc Act Time"),
            Climb = ReadBool(node, "Climb"),
            Balance = ReadBool(node, "Balance"),
            Fly = ReadBool(node, "Fly"),
            Swim = ReadBool(node, "Swim"),
            Dive = ReadBool(node, "Dive"),
            DiveDash = ReadBool(node, "DiveDash"),
            Jump = ReadBool(node, "Jump"),
            DblJmp = ReadBool(node, "DblJmp"),
            Rope = ReadBool(node, "Rope"),
            Pole = ReadBool(node, "Pole"),
            Zipline = ReadBool(node, "Zipline"),
            BiPinnedRope = ReadBool(node, "BiPinnedRope"),
            LadderSlide = ReadBool(node, "LadderSlide"),
            RopeSlide = ReadBool(node, "RopeSlide"),
            InteractiveObjects = ReadBool(node, "InteractiveObjects"),
            WallPullup = ReadBool(node, "WallPullup"),
            DiveIntoWater = ReadBool(node, "DiveIntoWater"),
            LeanTurns = ReadBool(node, "Lean Turns"),
            ID = ReadInt16(node, "ID"),
            Level = ReadInt16(node, "Level"),
            CircleScale = ReadFloat(node, "Circle Scale"),
            CircleXOffset = ReadFloat(node, "Circle X Offset"),
            CircleYOffset = ReadFloat(node, "Circle Y Offset"),
            CircleZOffset = ReadFloat(node, "Circle Z Offset"),
        };

        t.CircleHealthThresholds[0] = ReadInt16(node, "Circle Health Threshold");
        for (int i = 1; i < 6; i++)
            t.CircleHealthThresholds[i] = ReadInt16(node, $"Circle Health Threshold {i}");

        return t;
    }

    private static int ReadInt32(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        return child?.GetInt32() ?? 0;
    }

    private static short ReadInt16(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        if (child?.Value == null || child.Value.Length < 2) return 0;
        return BitConverter.ToInt16(child.Value, 0);
    }

    private static float ReadFloat(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        return child?.GetFloat() ?? 0f;
    }

    private static bool ReadBool(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        return child?.GetBool() ?? false;
    }

    private static byte ReadByte(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        if (child?.Value == null || child.Value.Length < 1) return 0;
        return child.Value[0];
    }
}

/// CombatFileSet template — links an entity to up to 8 combat files.
/// Parsed from TWK_CombatFileSet_XXX resources.
/// Matched to Ghidra tCombatFileSetTweaks (68 bytes).
public class CombatFileSetTemplate
{
    public string InstanceName { get; set; } = "";
    public short ID { get; set; }
    public short CircleHealthThreshold { get; set; }
    public float CircleScale { get; set; }
    public float CircleXOffset { get; set; }
    public float CircleYOffset { get; set; }
    public float CircleZOffset { get; set; }
    public float ReticleScale { get; set; }
    public float ReticleYOffset { get; set; }
    public float TargetWeight { get; set; }
    public float ImpulseAwayScale { get; set; }
    public float ImpulseUpScale { get; set; }
    public float ImpulseRightScale { get; set; }
    public bool NoAiming { get; set; }
    public bool Invulnerable { get; set; }
    public bool TrailLeft { get; set; }
    public bool TrailRight { get; set; }
    public bool FriendlyFire { get; set; }
    public short Physics { get; set; }
    public short[] FileIndices { get; set; } = new short[8];

    public static CombatFileSetTemplate? ParseFromTwkNode(TwkNode node)
    {
        var instanceNameNode = node.FindChild("Instance Name");
        if (instanceNameNode == null) return null;
        // Distinguish CombatFileSet from other template types
        if (node.FindChild("File 0") == null) return null;

        var t = new CombatFileSetTemplate
        {
            InstanceName = instanceNameNode.GetString(),
            ID = ReadInt16(node, "ID"),
            CircleHealthThreshold = ReadInt16(node, "Circle Health Threshold"),
            CircleScale = ReadFloat(node, "Circle Scale"),
            CircleXOffset = ReadFloat(node, "Circle X Offset"),
            CircleYOffset = ReadFloat(node, "Circle Y Offset"),
            CircleZOffset = ReadFloat(node, "Circle Z Offset"),
            ReticleScale = ReadFloat(node, "Reticle Scale"),
            ReticleYOffset = ReadFloat(node, "Reticle Y Offset"),
            TargetWeight = ReadFloat(node, "Target Weight"),
            ImpulseAwayScale = ReadFloat(node, "Impulse Away Scale"),
            ImpulseUpScale = ReadFloat(node, "Impulse Up Scale"),
            ImpulseRightScale = ReadFloat(node, "Impulse Right Scale"),
            NoAiming = ReadBool(node, "No Aiming"),
            Invulnerable = ReadBool(node, "Invulnerable"),
            TrailLeft = ReadBool(node, "Trail Left"),
            TrailRight = ReadBool(node, "Trail Right"),
            FriendlyFire = ReadBool(node, "Friendly Fire"),
            Physics = ReadInt16(node, "Physics"),
        };

        for (int i = 0; i < 8; i++)
            t.FileIndices[i] = ReadInt16(node, $"File {i}");

        return t;
    }

    private static short ReadInt16(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        if (child?.Value == null || child.Value.Length < 2) return 0;
        return BitConverter.ToInt16(child.Value, 0);
    }

    private static float ReadFloat(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        return child?.GetFloat() ?? 0f;
    }

    private static bool ReadBool(TwkNode parent, string name)
    {
        var child = parent.FindChild(name);
        return child?.GetBool() ?? false;
    }
}
