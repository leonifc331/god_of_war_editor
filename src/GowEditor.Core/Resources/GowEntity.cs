using System.Numerics;
using System.Text;
using GowEditor.Serialization;

namespace GowEditor.Core.Resources;

public class GowEntity : Resource
{
    public const uint SCRIPT_MAGIC = 0x00010004;
    public const string TARGET_NAME = "SCR_Entities";
    public const int HEADER_SIZE = 0x24;

    public string TargetName { get; set; } = "";
    public ushort Unk0x1C { get; set; }
    public ushort Unk0x1E { get; set; }
    public ushort Unk0x20 { get; set; }
    public ushort Unk0x22 { get; set; }

    public List<GowEntityData> Entities { get; set; } = [];

    public static GowEntity CreateFromWad(WadImportContext ctx)
    {
        var entity = new GowEntity();
        var bs = new BufStack(ctx.Data, "entities");
        entity.ParseScript(bs);

        if (ParseLog.IsEnabled)
        {
            ParseLog.WriteBufStackTree(bs);
        }

        entity.Metadata.Type = "GowEntity";
        return entity;
    }

    private void ParseScript(BufStack bs)
    {
        // Parse script header
        var magic = bs.ReadU32(0x00);
        if (magic != SCRIPT_MAGIC)
            throw new InvalidDataException($"Invalid script magic: 0x{magic:X8}, expected 0x{SCRIPT_MAGIC:X8}");

        // Target name at 0x04-0x14 (16 bytes, null-terminated)
        TargetName = ReadNullTerminatedString(bs, 0x04, 16);
        Unk0x1C = bs.ReadU16(0x1C);
        Unk0x1E = bs.ReadU16(0x1E);
        Unk0x20 = bs.ReadU16(0x20);
        Unk0x22 = bs.ReadU16(0x22);

        // Parse entity data after header
        if (TargetName == TARGET_NAME)
        {
            ParseEntities(bs, HEADER_SIZE);
        }
    }

    private void ParseEntities(BufStack bs, int startOffset)
    {
        int offset = startOffset;
        while (offset + 0x46 <= bs.Size)
        {
            // Read entity size from header at offset+0x44
            var entitySize = bs.ReadU16(offset + 0x44);
            if (entitySize == 0 || offset + entitySize > bs.Size)
                break;

            var entityBuf = bs.SubBuf($"entity_{Entities.Count}", offset, entitySize);
            var entity = GowEntityData.Parse(entityBuf);
            Entities.Add(entity);

            // Align to 4-byte boundary
            offset += entitySize;
            if (offset % 4 != 0)
                offset += 4 - (offset % 4);
        }
    }

    private static string ReadNullTerminatedString(BufStack bs, int offset, int maxLen)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < maxLen; i++)
        {
            var b = bs.ReadU8(offset + i);
            if (b == 0)
                break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }

    /// Register all entities with the given context.
    public void RegisterWithContext(EntityContext context)
    {
        foreach (var entity in Entities)
        {
            context.RegisterEntity(entity);
        }
    }

    /// Serialize the entity resource back to binary WAD format.
    public byte[] Marshal()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Write script header (0x24 bytes)
        writer.Write(SCRIPT_MAGIC);                    // 0x00
        WriteFixedString(writer, TargetName, 16);      // 0x04-0x13
        writer.Write((uint)0);                         // 0x14-0x17 (unknown, not used)
        writer.Write((ushort)0);                       // 0x18-0x19
        writer.Write((ushort)0);                       // 0x1A-0x1B
        writer.Write(Unk0x1C);                         // 0x1C
        writer.Write(Unk0x1E);                         // 0x1E
        writer.Write(Unk0x20);                         // 0x20
        writer.Write(Unk0x22);                         // 0x22

        // Write entities
        foreach (var entity in Entities)
        {
            var entityBytes = entity.Marshal();
            writer.Write(entityBytes);
            // Align to 4 bytes
            var padding = (4 - (entityBytes.Length % 4)) % 4;
            for (int i = 0; i < padding; i++)
                writer.Write((byte)0);
        }

        return ms.ToArray();
    }

    private static void WriteFixedString(BinaryWriter writer, string value, int length)
    {
        var bytes = Encoding.ASCII.GetBytes(value ?? "");
        var padded = new byte[length];
        Array.Copy(bytes, padded, Math.Min(bytes.Length, length - 1));
        writer.Write(padded);
    }

    /// Create a new entity in this resource.
    public GowEntityData CreateEntity(EntityType type, string name, Vector3 position, EntityContext context)
    {
        var entity = new GowEntityData
        {
            Type = type,
            Name = name,
            UniqueId = context.AllocateUniqueId(),
            Matrix = Matrix4x4.CreateTranslation(position),
            Policy = GetDefaultPolicy(type),
            JointID = 0,
            Padding0x42 = 0,
            VolumeID = 0,
            Handlers = Array.Empty<EntityHandler>(),
            TargetEntityIds = Array.Empty<ushort>(),
            Variables = Array.Empty<ScriptVariable>()
        };

        Entities.Add(entity);
        context.RegisterEntity(entity);
        Metadata.IsDirty = true;

        return entity;
    }

    /// Remove an entity from this resource.
    public void RemoveEntity(GowEntityData entity, EntityContext context)
    {
        if (Entities.Remove(entity))
        {
            context.UnregisterEntity(entity);
            Metadata.IsDirty = true;
        }
    }

    private static ushort GetDefaultPolicy(EntityType type)
    {
        return type switch
        {
            EntityType.CreationSensor => 3,      // Any GO creation
            EntityType.DestructionSensor => 3,   // Any GO destruction
            EntityType.EventSensor => 1,         // MarkerID match
            _ => 0
        };
    }
}

/// Individual entity data parsed from SCR_Entities.
public class GowEntityData
{
    ///4x4 transformation matrix defining entity position/rotation in world space.
    public Matrix4x4 Matrix { get; set; }

    /// Skeleton bone index for entity attachment (WAD 0x40).
    /// Only meaningful for VIS_CONTROLLER (visibility toggle) and SOUND_CONTROLLER (3D sound attachment).
    public ushort JointID { get; set; }

    ///Unused padding field at 0x42 - never read by game.
    public ushort Padding0x42 { get; set; }

    ///Total size of this entity record in bytes.
    public ushort TotalSize { get; set; }

    ///Entity type (0-15).
    public EntityType Type { get; set; }

    ///Unique entity ID within this WAD.
    public ushort UniqueId { get; set; }

    /// Physics volume index for collision matching (WAD 0x4a). SIGNED int16.
    /// When policy checks "volume match", this is compared against collision volume ID.
    /// -1 means "no specific volume".
    /// For DATA entities, this is the base variable index.
    public short VolumeID { get; set; }

    /// Behavior policy for StateNotify (WAD 0x4c). Interpretation varies by type:
    /// - CREATION_SENSOR: 1-5 (creation trigger conditions)
    /// - DESTRUCTION_SENSOR: 1-4 (destruction trigger conditions)
    /// - EVENT_SENSOR: 1-3 (event matching modes)
    /// - ANIMATOR: 1 = pause on PRE_CREATION
    /// - GLOBAL_DATA/LEVEL_DATA: variable count
    public ushort Policy { get; set; }

    ///Target entity IDs that this entity can trigger.
    public ushort[] TargetEntityIds { get; set; } = Array.Empty<ushort>();

    ///Entity name string.
    public string Name { get; set; } = "";

    ///Script handlers (event handlers with bytecode).
    public EntityHandler[] Handlers { get; set; } = Array.Empty<EntityHandler>();

    /// Padding/unknown field between target IDs and opcode stream (2 bytes).
    public ushort PreOpcodePadding { get; set; }

    ///Variables for GLOBAL_DATA/LEVEL_DATA entities.
    public ScriptVariable[] Variables { get; set; } = Array.Empty<ScriptVariable>();

    ///Position from matrix (translation column).
    public Vector3 Position => new(Matrix.M41, Matrix.M42, Matrix.M43);

    public static GowEntityData Parse(BufStack bs)
    {
        var entity = new GowEntityData();

        // Parse 4x4 matrix (64 bytes)
        entity.Matrix = new Matrix4x4(
            bs.ReadF32(0x00), bs.ReadF32(0x04), bs.ReadF32(0x08), bs.ReadF32(0x0C),
            bs.ReadF32(0x10), bs.ReadF32(0x14), bs.ReadF32(0x18), bs.ReadF32(0x1C),
            bs.ReadF32(0x20), bs.ReadF32(0x24), bs.ReadF32(0x28), bs.ReadF32(0x2C),
            bs.ReadF32(0x30), bs.ReadF32(0x34), bs.ReadF32(0x38), bs.ReadF32(0x3C)
        );

        entity.JointID = bs.ReadU16(0x40);
        entity.Padding0x42 = bs.ReadU16(0x42);
        entity.TotalSize = bs.ReadU16(0x44);
        entity.Type = (EntityType)bs.ReadU16(0x46);
        entity.UniqueId = bs.ReadU16(0x48);
        entity.VolumeID = bs.ReadI16(0x4A);
        entity.Policy = bs.ReadU16(0x4C);

        var handlerCount = bs.ReadU16(0x4E);
        var targetCount = bs.ReadU16(0x50);
        var opcodeSize = bs.ReadU16(0x52);

        const int handlersDescrStart = 0x54;
        var targetStart = handlersDescrStart + handlerCount * 4;
        var opcodeStart = targetStart + targetCount * 2 + 2; // +2 for padding
        var textStart = handlersDescrStart + handlerCount * 4 + targetCount * 2 + opcodeSize;

        // Parse target entity IDs
        entity.TargetEntityIds = new ushort[targetCount];
        for (int i = 0; i < targetCount; i++)
        {
            entity.TargetEntityIds[i] = bs.ReadU16(targetStart + i * 2);
        }

        // Read padding between targets and opcodes
        entity.PreOpcodePadding = bs.ReadU16(targetStart + targetCount * 2);

        // Read entity name
        int textPos = textStart;
        entity.Name = ReadNullTerminatedString(bs, ref textPos);

        // Parse variables for DATA types (Policy field contains variable count)
        if (entity.Type == EntityType.LevelData || entity.Type == EntityType.GlobalData)
        {
            var varCount = entity.Policy;
            entity.Variables = new ScriptVariable[varCount];
            for (int i = 0; i < varCount; i++)
            {
                var varType = (ScriptVariableType)bs.ReadU8(textPos);
                textPos++;
                var varName = ReadNullTerminatedString(bs, ref textPos);
                entity.Variables[i] = new ScriptVariable { Type = varType, Name = varName };
            }
        }

        // Parse handlers
        entity.Handlers = new EntityHandler[handlerCount];
        for (int i = 0; i < handlerCount; i++)
        {
            var handlerId = bs.ReadU16(handlersDescrStart + i * 4);
            var codeOffset = bs.ReadU16(handlersDescrStart + i * 4 + 2);

            var handler = new EntityHandler
            {
                Id = handlerId,
                CodeOffset = codeOffset
            };

            // Parse opcodes starting at opcodeStart + codeOffset
            handler.ParseOpcodes(bs, opcodeStart, codeOffset);
            entity.Handlers[i] = handler;
        }

        return entity;
    }

    private static string ReadNullTerminatedString(BufStack bs, ref int pos)
    {
        var sb = new StringBuilder();
        while (pos < bs.Size)
        {
            var b = bs.ReadU8(pos);
            pos++;
            if (b == 0)
                break;
            sb.Append((char)b);
        }
        return sb.ToString();
    }

    /// Get handler by its ID, or null if not defined.
    public EntityHandler? GetHandler(int handlerId)
    {
        return Handlers.FirstOrDefault(h => h.Id == handlerId);
    }

    /// Serialize the entity to binary WAD format.
    public byte[] Marshal()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Write matrix (64 bytes at 0x00-0x3F)
        writer.Write(Matrix.M11); writer.Write(Matrix.M12); writer.Write(Matrix.M13); writer.Write(Matrix.M14);
        writer.Write(Matrix.M21); writer.Write(Matrix.M22); writer.Write(Matrix.M23); writer.Write(Matrix.M24);
        writer.Write(Matrix.M31); writer.Write(Matrix.M32); writer.Write(Matrix.M33); writer.Write(Matrix.M34);
        writer.Write(Matrix.M41); writer.Write(Matrix.M42); writer.Write(Matrix.M43); writer.Write(Matrix.M44);

        // Write fixed header (0x40-0x53)
        writer.Write(JointID);        // 0x40
        writer.Write(Padding0x42);    // 0x42
        // TotalSize at 0x44 will be patched later
        var totalSizePos = ms.Position;
        writer.Write((ushort)0);      // 0x44 placeholder
        writer.Write((ushort)Type);   // 0x46
        writer.Write(UniqueId);       // 0x48
        writer.Write(VolumeID);       // 0x4A
        writer.Write(Policy);         // 0x4C
        writer.Write((ushort)Handlers.Length);    // 0x4E handlerCount
        writer.Write((ushort)TargetEntityIds.Length); // 0x50 targetCount

        // Build handler descriptors and bytecode stream
        var bytecodeStream = new MemoryStream();
        var handlerDescriptors = new List<(ushort id, ushort offset)>();

        foreach (var handler in Handlers)
        {
            var offset = (ushort)bytecodeStream.Position;
            handlerDescriptors.Add((handler.Id, offset));
            var handlerBytes = handler.Marshal();
            bytecodeStream.Write(handlerBytes, 0, handlerBytes.Length);
        }

        // Emit string data referenced by push_string instructions
        // Strings live after all instruction bytes in the shared opcode stream.
        // Emit in order of their original offset (IntParam) to preserve layout.
        // Deduplicate by offset since multiple instructions can share a string.
        var stringEntries = new SortedDictionary<int, string>();
        foreach (var handler in Handlers)
        {
            foreach (var instr in handler.Instructions)
            {
                if (instr.Opcode == 0x0E && instr.StringParam != null)
                    stringEntries.TryAdd(instr.IntParam, instr.StringParam);
            }
        }
        foreach (var (_, str) in stringEntries)
        {
            var strBytes = Encoding.ASCII.GetBytes(str);
            bytecodeStream.Write(strBytes, 0, strBytes.Length);
            bytecodeStream.WriteByte(0);
        }

        var opcodes = bytecodeStream.ToArray();
        writer.Write((ushort)(opcodes.Length + 2)); // 0x52 opcodeSize (includes 2-byte padding before opcodes)

        // Write handler descriptors at 0x54+
        foreach (var (id, offset) in handlerDescriptors)
        {
            writer.Write(id);
            writer.Write(offset);
        }

        // Write target entity IDs
        foreach (var targetId in TargetEntityIds)
        {
            writer.Write(targetId);
        }

        // Write pre-opcode padding field
        writer.Write(PreOpcodePadding);

        // Write opcodes
        writer.Write(opcodes);

        // Write entity name (null-terminated)
        var nameBytes = Encoding.ASCII.GetBytes(Name ?? "");
        writer.Write(nameBytes);
        writer.Write((byte)0);

        // Write variables for DATA types
        if (Type == EntityType.LevelData || Type == EntityType.GlobalData)
        {
            foreach (var variable in Variables)
            {
                writer.Write((byte)variable.Type);
                var varNameBytes = Encoding.ASCII.GetBytes(variable.Name ?? "");
                writer.Write(varNameBytes);
                writer.Write((byte)0);
            }
        }

        // Pad to 4-byte alignment (game includes internal alignment in TotalSize)
        var pad = (4 - (int)(ms.Length % 4)) % 4;
        for (int i = 0; i < pad; i++)
            writer.Write((byte)0);

        // Patch total size
        var totalSize = (ushort)ms.Length;
        ms.Position = totalSizePos;
        writer.Write(totalSize);

        return ms.ToArray();
    }

    /// Add a target entity ID to the targets array.
    public void AddTarget(ushort targetId)
    {
        if (!TargetEntityIds.Contains(targetId))
        {
            var newTargets = new ushort[TargetEntityIds.Length + 1];
            Array.Copy(TargetEntityIds, newTargets, TargetEntityIds.Length);
            newTargets[TargetEntityIds.Length] = targetId;
            TargetEntityIds = newTargets;
        }
    }

    /// Remove a target entity ID from the targets array.
    public void RemoveTarget(ushort targetId)
    {
        var list = TargetEntityIds.ToList();
        if (list.Remove(targetId))
        {
            TargetEntityIds = list.ToArray();
        }
    }

    /// Get the display value for a handler, using default if not defined or not constant.
    public (object? value, bool isDefault, bool isScript, EntityHandler? handler) GetHandlerDisplayValue(HandlerDefinition def)
    {
        var handler = GetHandler(def.Id);

        if (handler == null)
        {
            // Not defined, use default
            return (def.DefaultValue, true, false, null);
        }

        if (handler.IsConstant)
        {
            // Constant value
            return (handler.ConstantValue, false, false, handler);
        }

        // Script expression - show as script
        return (null, false, true, handler);
    }
}

/// Entity handler - event handler with script bytecode.
public class EntityHandler
{
    ///Handler event ID that triggers this handler.
    public ushort Id { get; set; }

    ///Offset into bytecode stream.
    public ushort CodeOffset { get; set; }

    ///Parsed opcode instructions.
    public ScriptInstruction[] Instructions { get; set; } = Array.Empty<ScriptInstruction>();

    ///Decompiled script lines for display.
    public string[] Decompiled { get; set; } = Array.Empty<string>();

    /// If true, this handler is a constant expression (push_const, pop_result, exit pattern).
    /// The value can be read/written directly without script evaluation.
    public bool IsConstant { get; set; }

    /// For constant handlers: the resolved value type.
    public HandlerValueType ConstantType { get; set; }

    /// For constant handlers: the constant value (float, int, bool, or string).
    public object? ConstantValue { get; set; }

    public EntityHandler Clone()
    {
        return new EntityHandler
        {
            Id = Id,
            CodeOffset = CodeOffset,
            Instructions = Instructions.ToArray(),
            Decompiled = Decompiled.ToArray(),
            IsConstant = IsConstant,
            ConstantType = ConstantType,
            ConstantValue = ConstantValue
        };
    }

    /// Serialize this handler's bytecode.
    public byte[] Marshal()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        if (Instructions.Length > 0)
        {
            // Use instruction-based marshaling to preserve original bytecode exactly
            foreach (var instr in Instructions)
            {
                MarshalInstruction(writer, instr);
            }
        }
        else if (IsConstant && ConstantValue != null)
        {
            // Fallback for newly created constant handlers without parsed instructions
            MarshalConstantExpression(writer);
        }

        return ms.ToArray();
    }

    private void MarshalConstantExpression(BinaryWriter writer)
    {
        switch (ConstantType)
        {
            case HandlerValueType.Float:
                writer.Write((byte)0x00);  // push_float
                writer.Write(Convert.ToSingle(ConstantValue));
                break;

            case HandlerValueType.Int:
                writer.Write((byte)0x01);  // push_int
                writer.Write(Convert.ToInt32(ConstantValue));
                break;

            case HandlerValueType.Bool:
                writer.Write(Convert.ToBoolean(ConstantValue) ? (byte)0x11 : (byte)0x12);  // push TRUE or FALSE
                break;

            case HandlerValueType.String:
                // String requires special handling - offset into the bytecode stream
                var strVal = ConstantValue as string ?? "";
                writer.Write((byte)0x0E);  // push_string
                // String offset: after opcode(1) + offset_u16(2) + pop_result(1) + exit(1) = 5 bytes from start
                var stringOffset = (ushort)5;
                writer.Write(stringOffset);
                writer.Write((byte)0x38);  // pop_result
                writer.Write((byte)0x3A);  // exit
                // Write the string
                var strBytes = System.Text.Encoding.ASCII.GetBytes(strVal);
                writer.Write(strBytes);
                writer.Write((byte)0);  // null terminator
                return;  // Early return - we've written everything

            default:
                break;
        }

        writer.Write((byte)0x38);  // pop_result
        writer.Write((byte)0x3A);  // exit
    }

    private static void MarshalInstruction(BinaryWriter writer, ScriptInstruction instr)
    {
        writer.Write(instr.Opcode);

        switch (instr.Opcode)
        {
            case 0x00: // push_float
                writer.Write(instr.FloatParam ?? 0f);
                break;

            case 0x01: // push_int
                writer.Write(instr.IntParam);
                break;

            case 0x02: case 0x03: case 0x04: case 0x05: // get_scope_*
            case 0x06: case 0x07: case 0x08: case 0x09: // set_scope_*
            case 0x0A: case 0x0B: case 0x0C: case 0x0D: // call_function
                writer.Write((ushort)instr.IntParam);
                break;

            case 0x0E: // push_string
                writer.Write((ushort)instr.IntParam);
                break;

            case 0x0F: // pop_jmp_if_not_zero
            case 0x10: // jump
                writer.Write((short)instr.IntParam);
                break;

            // All other opcodes have no parameters
        }
    }

    public void ParseOpcodes(BufStack bs, int streamStart, int codeOffset)
    {
        int pos = streamStart + codeOffset;
        var labelOffsets = new Dictionary<int, string>();
        int labelCounter = 0;
        var instructions = new List<ScriptInstruction>();

        while (pos < bs.Size)
        {
            var opcode = bs.ReadU8(pos);
            pos++;

            if (opcode >= 0x3A) // Exit opcode
            {
                instructions.Add(new ScriptInstruction { Opcode = opcode, Comment = "exit" });
                break;
            }

            var instr = new ScriptInstruction { Opcode = opcode };

            switch (opcode)
            {
                case 0x00: // push_float
                    var fval = bs.ReadF32(pos);
                    pos += 4;
                    instr.FloatParam = fval;
                    instr.Comment = $"push_float {fval:F4}";
                    break;

                case 0x01: // push_int
                    var ival = bs.ReadI32(pos);
                    pos += 4;
                    instr.IntParam = ival;
                    instr.Comment = $"push_int {ival}";
                    break;

                case 0x02: case 0x03: case 0x04: case 0x05: // get_scope_*
                case 0x06: case 0x07: case 0x08: case 0x09: // set_scope_*
                case 0x0A: case 0x0B: case 0x0C: case 0x0D: // call_function
                    var scopeFunc = bs.ReadU16(pos);
                    pos += 2;
                    instr.IntParam = scopeFunc;
                    instr.Comment = ScriptOpcodes.FormatScopeAccess(opcode, scopeFunc);
                    break;

                case 0x0E: // push_string
                    var strOffset = bs.ReadU16(pos);
                    pos += 2;
                    instr.IntParam = strOffset;
                    var strPos = streamStart + strOffset;
                    var strSb = new StringBuilder();
                    while (strPos < bs.Size)
                    {
                        var c = bs.ReadU8(strPos);
                        strPos++;
                        if (c == 0) break;
                        strSb.Append((char)c);
                    }
                    instr.StringParam = strSb.ToString();
                    instr.Comment = $"push_string \"{instr.StringParam}\"";
                    break;

                case 0x0F: // jnz
                    var jmpOff = bs.ReadI16(pos);
                    pos += 2;
                    instr.IntParam = jmpOff;
                    var targetOff = pos + jmpOff - streamStart;
                    if (!labelOffsets.ContainsKey(targetOff))
                        labelOffsets[targetOff] = $"L{labelCounter++}";
                    instr.LabelTarget = labelOffsets[targetOff];
                    instr.Comment = $"jnz ${instr.LabelTarget}";
                    break;

                case 0x10: // jmp
                    var jmpOff2 = bs.ReadI16(pos);
                    pos += 2;
                    instr.IntParam = jmpOff2;
                    var targetOff2 = pos + jmpOff2 - streamStart;
                    if (!labelOffsets.ContainsKey(targetOff2))
                        labelOffsets[targetOff2] = $"L{labelCounter++}";
                    instr.LabelTarget = labelOffsets[targetOff2];
                    instr.Comment = $"jmp ${instr.LabelTarget}";
                    break;

                default:
                    instr.Comment = ScriptOpcodes.GetOpcodeName(opcode);
                    break;
            }

            instructions.Add(instr);
        }

        Instructions = instructions.ToArray();

        // Generate decompiled lines
        var decompiled = new string[Instructions.Length];
        for (int i = 0; i < Instructions.Length; i++)
        {
            var instr = Instructions[i];
            var line = $"{instr.Opcode:X2}:";
            if (instr.FloatParam.HasValue)
                line += $" {instr.FloatParam.Value:F4}";
            else if (instr.StringParam != null)
                line += $" \"{instr.StringParam}\"";
            else if (instr.LabelTarget != null)
                line += $" ${instr.LabelTarget}";
            else if (instr.IntParam != 0)
                line += $" {instr.IntParam}";

            if (!string.IsNullOrEmpty(instr.Comment))
                line += $" // {instr.Comment}";

            decompiled[i] = line;
        }
        Decompiled = decompiled;

        // Detect constant expressions: push_const, pop_result (0x38), exit (>=0x3A)
        // Or: push_const, exit (without pop_result)
        // Or: push_TRUE/FALSE, pop_result, exit
        DetectConstantExpression();
    }

    private void DetectConstantExpression()
    {
        if (Instructions.Length < 2) return;

        var first = Instructions[0];
        var hasPopResult = Instructions.Length >= 3 && Instructions[^2].Opcode == 0x38;
        var lastOrSecondLast = hasPopResult ? Instructions[^3] : Instructions[^2];
        var isExit = Instructions[^1].Opcode >= 0x3A;

        if (!isExit) return;

        // Check for constant patterns
        // Pattern 1: push_float (0x00), [pop_result], exit
        if (first.Opcode == 0x00 && first.FloatParam.HasValue &&
            (Instructions.Length == 2 || (Instructions.Length == 3 && hasPopResult)))
        {
            IsConstant = true;
            ConstantType = HandlerValueType.Float;
            ConstantValue = first.FloatParam.Value;
            return;
        }

        // Pattern 2: push_int (0x01), [pop_result], exit
        if (first.Opcode == 0x01 &&
            (Instructions.Length == 2 || (Instructions.Length == 3 && hasPopResult)))
        {
            IsConstant = true;
            ConstantType = HandlerValueType.Int;
            ConstantValue = first.IntParam;
            return;
        }

        // Pattern 3: push_string (0x0E), [pop_result], exit
        if (first.Opcode == 0x0E && first.StringParam != null &&
            (Instructions.Length == 2 || (Instructions.Length == 3 && hasPopResult)))
        {
            IsConstant = true;
            ConstantType = HandlerValueType.String;
            ConstantValue = first.StringParam;
            return;
        }

        // Pattern 4: push TRUE (0x11), [pop_result], exit
        if (first.Opcode == 0x11 &&
            (Instructions.Length == 2 || (Instructions.Length == 3 && hasPopResult)))
        {
            IsConstant = true;
            ConstantType = HandlerValueType.Bool;
            ConstantValue = true;
            return;
        }

        // Pattern 5: push FALSE (0x12), [pop_result], exit
        if (first.Opcode == 0x12 &&
            (Instructions.Length == 2 || (Instructions.Length == 3 && hasPopResult)))
        {
            IsConstant = true;
            ConstantType = HandlerValueType.Bool;
            ConstantValue = false;
            return;
        }

        // Not a constant expression
        IsConstant = false;
    }

    public static (ScriptInstruction[]? instructions, string? error) ParseAssemblerText(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();
        var labelPositions = new Dictionary<string, int>();
        var instructions = new List<ScriptInstruction>();
        var jumpFixups = new List<(int instrIndex, string label)>();

        // First pass: parse instructions and collect label positions
        foreach (var rawLine in lines)
        {
            var line = rawLine;
            // Strip comments
            var commentIdx = line.IndexOf("//");
            if (commentIdx >= 0) line = line[..commentIdx].Trim();
            if (string.IsNullOrEmpty(line)) continue;

            // Label definition: "L0:" or "L1:" etc
            if (line.EndsWith(':') && !line.Contains(' ') && line.Length >= 2)
            {
                var possibleLabel = line[..^1];
                if (possibleLabel.Length >= 1 && possibleLabel[0] == 'L' && possibleLabel[1..].All(char.IsDigit))
                {
                    labelPositions[possibleLabel] = instructions.Count;
                    continue;
                }
            }

            // Instruction: "XX: [params]" or "XX:"
            var colonIdx = line.IndexOf(':');
            if (colonIdx < 0 || colonIdx > 2)
                return (null, $"Invalid line format: '{rawLine}'");

            var opcodeStr = line[..colonIdx].Trim();
            if (!byte.TryParse(opcodeStr, System.Globalization.NumberStyles.HexNumber, null, out var opcode))
                return (null, $"Invalid opcode: '{opcodeStr}'");

            var paramStr = colonIdx < line.Length - 1 ? line[(colonIdx + 1)..].Trim() : "";
            var instr = new ScriptInstruction { Opcode = opcode };

            switch (opcode)
            {
                case 0x00: // push_float
                    if (!float.TryParse(paramStr, System.Globalization.CultureInfo.InvariantCulture, out var fVal))
                        return (null, $"Invalid float param for opcode 00: '{paramStr}'");
                    instr.FloatParam = fVal;
                    instr.Comment = $"push_float {fVal}";
                    break;

                case 0x01: // push_int
                    if (!TryParseInt(paramStr, out var iVal))
                        return (null, $"Invalid int param for opcode 01: '{paramStr}'");
                    instr.IntParam = iVal;
                    instr.Comment = $"push_int {iVal}";
                    break;

                case 0x02: case 0x03: case 0x04: case 0x05: // get_scope
                case 0x06: case 0x07: case 0x08: case 0x09: // set_scope
                case 0x0A: case 0x0B: case 0x0C: case 0x0D: // call_function
                    if (!TryParseInt(paramStr, out var scopeVal))
                        return (null, $"Invalid scope param for opcode {opcode:X2}: '{paramStr}'");
                    instr.IntParam = scopeVal;
                    break;

                case 0x0E: // push_string
                    if (paramStr.StartsWith('"') && paramStr.EndsWith('"') && paramStr.Length >= 2)
                    {
                        instr.StringParam = paramStr[1..^1];
                        instr.Comment = $"push_string \"{instr.StringParam}\"";
                    }
                    else
                        return (null, $"String param must be quoted: '{paramStr}'");
                    break;

                case 0x0F: // jnz
                case 0x10: // jmp
                    if (paramStr.StartsWith('$'))
                    {
                        var label = paramStr[1..];
                        jumpFixups.Add((instructions.Count, label));
                        instr.LabelTarget = label;
                        instr.Comment = opcode == 0x0F ? $"jnz ${label}" : $"jmp ${label}";
                    }
                    else if (TryParseInt(paramStr, out var jmpOff))
                    {
                        instr.IntParam = jmpOff;
                    }
                    else
                        return (null, $"Jump param must be $label or offset: '{paramStr}'");
                    break;

                default:
                    // No-param opcodes (0x11-0x3A+)
                    if (!string.IsNullOrEmpty(paramStr))
                        return (null, $"Opcode {opcode:X2} takes no params, got: '{paramStr}'");
                    break;
            }

            instructions.Add(instr);
        }

        // Second pass: resolve label references to relative byte offsets
        // Calculate byte positions for each instruction
        var bytePositions = new int[instructions.Count + 1];
        int pos = 0;
        for (int i = 0; i < instructions.Count; i++)
        {
            bytePositions[i] = pos;
            pos += InstructionByteSize(instructions[i]);
        }
        bytePositions[instructions.Count] = pos;

        foreach (var (instrIdx, label) in jumpFixups)
        {
            if (!labelPositions.TryGetValue(label, out var targetInstrIdx))
                return (null, $"Undefined label: '{label}'");

            // Jump offset is relative to the byte AFTER the jump instruction
            var jumpEnd = bytePositions[instrIdx] + InstructionByteSize(instructions[instrIdx]);
            var targetPos = bytePositions[targetInstrIdx];
            instructions[instrIdx].IntParam = targetPos - jumpEnd;
        }

        return (instructions.ToArray(), null);
    }

    private static bool TryParseInt(string s, out int result)
    {
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(s[2..], System.Globalization.NumberStyles.HexNumber, null, out result);
        return int.TryParse(s, out result);
    }

    private static int InstructionByteSize(ScriptInstruction instr)
    {
        return instr.Opcode switch
        {
            0x00 => 5, // opcode + float
            0x01 => 5, // opcode + int
            0x02 or 0x03 or 0x04 or 0x05 => 3, // opcode + u16
            0x06 or 0x07 or 0x08 or 0x09 => 3, // opcode + u16
            0x0A or 0x0B or 0x0C or 0x0D => 3, // opcode + u16
            0x0E => 3, // opcode + u16 (string offset computed at marshal)
            0x0F or 0x10 => 3, // opcode + i16
            _ => 1 // single-byte opcodes
        };
    }

    public void UpdateFromAssembler(ScriptInstruction[] newInstructions)
    {
        Instructions = newInstructions;
        IsConstant = false;
        ConstantValue = null;

        // Rebuild decompiled lines
        var decompiled = new string[Instructions.Length];
        for (int i = 0; i < Instructions.Length; i++)
        {
            var instr = Instructions[i];
            var line = $"{instr.Opcode:X2}:";
            if (instr.FloatParam.HasValue)
                line += $" {instr.FloatParam.Value:F4}";
            else if (instr.StringParam != null)
                line += $" \"{instr.StringParam}\"";
            else if (instr.LabelTarget != null)
                line += $" ${instr.LabelTarget}";
            else if (instr.IntParam != 0)
                line += $" {instr.IntParam}";

            if (!string.IsNullOrEmpty(instr.Comment))
                line += $" // {instr.Comment}";

            decompiled[i] = line;
        }
        Decompiled = decompiled;

        DetectConstantExpression();
    }
}

/// Single script instruction (opcode with parameters).
public class ScriptInstruction
{
    public byte Opcode { get; set; }
    public int IntParam { get; set; }
    public float? FloatParam { get; set; }
    public string? StringParam { get; set; }
    public string? LabelTarget { get; set; }
    public string Comment { get; set; } = "";
}
