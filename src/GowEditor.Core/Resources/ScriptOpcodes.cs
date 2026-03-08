namespace GowEditor.Core.Resources;

public enum ScriptScope : byte
{
    Entity = 0,
    Internal = 1,
    GlobalData = 2,
    LevelData = 3,
}

public record OpcodeInfo(byte Code, string Name, int ParamBytes = 0);

public record ScopeFunctionInfo(string Name, string? Signature = null);

public record ScopeVariableInfo(string Name, ScriptVariableType Type);

public static class ScriptOpcodes
{
    public static readonly string[] ValueTypeNames = ["float", "int", "bool", "string"];

    public static readonly Dictionary<byte, OpcodeInfo> Opcodes = new()
    {
        [0x00] = new(0x00, "push_float", 4),
        [0x01] = new(0x01, "push_int", 4),
        [0x02] = new(0x02, "get_scope_float", 2),
        [0x03] = new(0x03, "get_scope_int", 2),
        [0x04] = new(0x04, "get_scope_bool", 2),
        [0x05] = new(0x05, "get_scope_string", 2),
        [0x06] = new(0x06, "set_scope_float", 2),
        [0x07] = new(0x07, "set_scope_int", 2),
        [0x08] = new(0x08, "set_scope_bool", 2),
        [0x09] = new(0x09, "set_scope_string", 2),
        [0x0A] = new(0x0A, "call_float", 2),
        [0x0B] = new(0x0B, "call_int", 2),
        [0x0C] = new(0x0C, "call_bool", 2),
        [0x0D] = new(0x0D, "call_string", 2),
        [0x0E] = new(0x0E, "push_string", 2),
        [0x0F] = new(0x0F, "jnz", 2),
        [0x10] = new(0x10, "jmp", 2),
        [0x11] = new(0x11, "push_true"),
        [0x12] = new(0x12, "push_false"),
        [0x13] = new(0x13, "neg_int"),
        [0x14] = new(0x14, "neg_float"),
        [0x15] = new(0x15, "add_int"),
        [0x16] = new(0x16, "add_float"),
        [0x17] = new(0x17, "sub_int"),
        [0x18] = new(0x18, "sub_float"),
        [0x19] = new(0x19, "mul_int"),
        [0x1A] = new(0x1A, "mul_float"),
        [0x1B] = new(0x1B, "div_int"),
        [0x1C] = new(0x1C, "div_float"),
        [0x1D] = new(0x1D, "mod_int"),
        [0x1E] = new(0x1E, "bool2float"),
        [0x1F] = new(0x1F, "bool2int"),
        [0x20] = new(0x20, "float2bool"),
        [0x21] = new(0x21, "float2int"),
        [0x22] = new(0x22, "int2bool"),
        [0x23] = new(0x23, "int2float"),
        [0x24] = new(0x24, "not"),
        [0x25] = new(0x25, "and"),
        [0x26] = new(0x26, "or"),
        [0x27] = new(0x27, "xor"),
        [0x28] = new(0x28, "lt_int"),
        [0x29] = new(0x29, "lt_float"),
        [0x2A] = new(0x2A, "lt_str"),
        [0x2B] = new(0x2B, "le_int"),
        [0x2C] = new(0x2C, "le_float"),
        [0x2D] = new(0x2D, "le_str"),
        [0x2E] = new(0x2E, "gt_int"),
        [0x2F] = new(0x2F, "gt_float"),
        [0x30] = new(0x30, "gt_str"),
        [0x31] = new(0x31, "ge_int"),
        [0x32] = new(0x32, "ge_float"),
        [0x33] = new(0x33, "ge_str"),
        [0x34] = new(0x34, "eq_int"),
        [0x35] = new(0x35, "eq_float"),
        [0x36] = new(0x36, "eq_bool"),
        [0x37] = new(0x37, "eq_str"),
        [0x38] = new(0x38, "pop_result"),
        // 0x39 unused
        [0x3A] = new(0x3A, "exit"),
    };

    public static string GetOpcodeName(byte code)
    {
        if (Opcodes.TryGetValue(code, out var info))
            return info.Name;
        if (code >= 0x3A)
            return "exit";
        return $"unknown_0x{code:X2}";
    }

    public static string GetScopeName(int scope)
    {
        return scope switch
        {
            0 => "Entity",
            1 => "Internal",
            2 => "GlobalData",
            3 => "LevelData",
            _ => $"Scope{scope}"
        };
    }

    // Entity scope (0) functions
    public static readonly Dictionary<int, ScopeFunctionInfo> EntityFunctions = new()
    {
        [0x08] = new("Printf", "format, a1, a2, a3, a4"),
        [0x09] = new("GetEntityName", "index"),
        [0x0A] = new("GetEntityIndex", "index"),
        [0x0B] = new("GetEntityName2", "index"),
        [0x0C] = new("GetEntityIndex2", "index"),
        [0x0D] = new("PlayStreamedEntry", "string name"),
        [0x10] = new("PreLoadStreamedEntry", "unk, string name"),
    };

    // Internal scope (1) functions
    public static readonly Dictionary<int, ScopeFunctionInfo> InternalFunctions = new()
    {
        [0x00] = new("CheckPoint"),
        [0x01] = new("GetPlayTime"),
        [0x02] = new("Load", "s1, s2"),
        [0x03] = new("LoadWad", "s1"),
        [0x04] = new("LoadForWarp", "s1"),
        [0x05] = new("Warp"),
        [0x06] = new("LoadCheck", "s1"),
        [0x07] = new("Goto", "s1"), // or DoPlayerWarp
        [0x08] = new("SwitchCamera", "cameraName"),
        [0x09] = new("AbortCutscene", "bool"),
        [0x0A] = new("PrintText", "int messageID, float time"),
        [0x0C] = new("Idle", "bool needIdle"),
        [0x10] = new("ZoneTitleReport", "zone_index"),
        [0x13] = new("TriggerFailScreen"),
        [0x14] = new("CreateTimer", "fDuration"),
        [0x17] = new("DestroyTimer", "timerId"),
        [0x18] = new("TimerGetElapsed", "timerId"),
        [0x19] = new("StartTimer", "timerId"),
        [0x1B] = new("StartMusicGroup", "flags, soundName"),
        [0x1C] = new("StopMusicGroup", "flags"),
        [0x1D] = new("MusicGroupCtrl", "int sub_channel_mask, int volume, float fadeTime"),
        [0x1F] = new("PrintTextEx", "unkn, type, messageID"),
        [0x20] = new("UnloadLevelWad"),
        [0x2F] = new("CompleteGame"),
        [0x34] = new("StartFightMusic"),
        [0x38] = new("PlaySound", "sndname, repeat"),
    };

    // Internal scope (1) known variables
    public static readonly Dictionary<int, ScopeVariableInfo> InternalVariables = new()
    {
        [44] = new("HealthShardsCount", ScriptVariableType.Int),
        [45] = new("MagicShardsCount", ScriptVariableType.Int),
        [48] = new("DifficultyLevel", ScriptVariableType.Int),
        [50] = new("BladesLevel", ScriptVariableType.Int),
        [57] = new("SirenPiecesCount", ScriptVariableType.Int),
    };

    // Scope → function registry for extensibility
    public static readonly Dictionary<int, Dictionary<int, ScopeFunctionInfo>> ScopeFunctions = new()
    {
        [0] = EntityFunctions,
        [1] = InternalFunctions,
        // GlobalData (2) and LevelData (3) have no known static functions
    };

    public static string? GetFunctionName(int scope, int fid)
    {
        if (ScopeFunctions.TryGetValue(scope, out var funcs) && funcs.TryGetValue(fid, out var info))
            return info.Signature != null ? $"{info.Name}({info.Signature})" : $"{info.Name}()";
        return null;
    }

    public static string? GetVariableName(int scope, int fid)
    {
        if (scope == 1 && InternalVariables.TryGetValue(fid, out var info))
            return info.Name;
        return null;
    }

    public static string FormatScopeAccess(byte opcode, int scopeFunc)
    {
        int scope = scopeFunc >> 12;
        int fid = scopeFunc & 0xFFF;
        var scopeName = GetScopeName(scope);
        var opName = GetOpcodeName(opcode);

        // For get/set scope, try to resolve variable name
        if (opcode is >= 0x02 and <= 0x09)
        {
            var varName = GetVariableName(scope, fid);
            return varName != null
                ? $"{opName} {scopeName}.{varName}"
                : $"{opName} {scopeName}[{fid}]";
        }

        // For call, try to resolve function name
        if (opcode is >= 0x0A and <= 0x0D)
        {
            var funcName = GetFunctionName(scope, fid);
            return funcName != null
                ? $"{opName} {scopeName}.{funcName}"
                : $"{opName} {scopeName}[{fid}]";
        }

        return $"{opName} {scopeName}[{fid}]";
    }
}
