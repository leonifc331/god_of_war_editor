namespace GowEditor.Serialization;

/// GOW1 Action Types - from tMoveSystem::ProcessActions decompilation @ 0x00205488
public enum CombatActionType : byte
{
    NoOp = 0,                // No operation - just marks action as processed
    SpawnOrbs = 1,           // Spawn orbs/pickups
    SpawnProjectile = 2,     // Spawn projectile
    PlayAnimation = 3,       // Play animation (uses ResourceHash as anim hash)
    QueueEvent = 4,          // Queue event 0x3FE
    TriggerEffect = 5,       // Trigger VFX (fxServer)
    SetState = 6,            // Set MoveSystem state
    SetGlobalTiming = 7,     // Set global timing params (slowdown)
    SpawnScriptObject = 8,   // Spawn script object (uses ResourceHash as script hash)
    SetMoveFlag_0x2 = 9,     // Set move flag 0x2
    ApplyDamage = 10,        // Apply damage or heal
    SetGlobalTimingParam = 11, // Set timing parameter
    SetMoveFlag_0x40 = 12,   // Set move flag 0x40
    PlayAnimMode_Neg1 = 13,  // Play animation mode -1
    SetPlaybackScale = 14,   // Set playback scale/timer
    SetMoveFlag_0x1 = 15,    // Set move flag 0x1
    ExecuteCallback = 16,    // Execute TreeNode callback
    SetMoveFlag_0x8 = 17,    // Set move flag 0x8
    SetMoveFlag_0x10 = 18,   // Set move flag 0x10
    SetPairedFlag = 19,      // Set paired creature flag
    SetTargetMoveID = 20,    // Set target move ID
    SetSoundPitch = 21,      // Set sound pitch
    SetPairedFlag_0x24 = 22, // Set paired flags 0x24
    SetupCameraShot = 23,    // Setup camera shot (uses ResourceHash as camera hash)
    SetCurrentAction = 24,   // Set current action ptr
    StopAllSounds = 25,      // Stop all sounds
    SetInvulnerable_Off = 26, // Disable invulnerability
    SetInvulnerable_On = 27, // Enable invulnerability
    SetPhysicsMode_4 = 28,   // Set physics mode 4
    PlayAnimOnTarget = 29,   // Play anim on target (uses ResourceHash as anim hash)
    SetMoveFlag_0x80 = 30,   // Set move flag 0x80
    StopSound = 31,          // Stop specific sound
    SetField_0x358 = 32,     // Set creature field 0x358
    SetMoveFlag_0x400 = 33,  // Set move flag 0x400/0x100 based on timer
    SetCreatureField_0x2d8 = 34, // Set creature flags
    SetAnimStateField_0x64 = 35, // Set anim state field
    SetAnimStateField_0x68 = 36, // Set anim state field
    SetGrounded = 37,        // Set creature grounded
    SetMoveFlag_0x200 = 38,  // Set move flag 0x200
    TriggerBranch = 39,      // Trigger branch manually
    CheckSpawnCondition = 40, // Check spawn + spawn script
    PlayAnimMode_0 = 41,     // Play animation mode 0 (uses ResourceHash as anim hash)
    PlayAnimMode_1 = 42,     // Play animation mode 1 (uses ResourceHash as anim hash)
    PlayAnimMode_2 = 43,     // Play animation mode 2 (uses ResourceHash as anim hash)
    PlayAnimMode_3 = 44,     // Play animation mode 3 (uses ResourceHash as anim hash)
    PlayContextAnim_4 = 45,  // Play context anim 4 (uses ResourceHash as anim hash)
    PlayContextAnim_5 = 46,  // Play context anim 5 (uses ResourceHash as anim hash)
    PlayContextAnim_6 = 47,  // Play context anim 6 (uses ResourceHash as anim hash)
    ApplyDamage_Alt = 48,    // Apply damage (alt)
}

/// GOW1 Action Condition Types - from tMoveSystem::ProcessActions decompilation
public enum CombatActionCondition : byte
{
    Unconditional = 0,       // Always execute
    HasTarget1 = 1,          // Check m_hTarget1 handle valid
    Target1MatchesFrame = 2, // Check m_hTarget1 matches frame counter
    HasTarget0 = 3,          // Check m_hTarget0 handle valid
    ComplexHandle = 4,       // Check indexed target vs linked list
    HasTarget2 = 5,          // Check m_hTarget2 handle valid
    HealthPositive = 6,      // Check creature health > 0
}

/// GOW1 Branch Types - from tMoveSystem::UpdateBranches decompilation
public enum CombatBranchType : byte
{
    Timer = 0x00,
    Square = 0x01,
    Triangle = 0x02,
    Circle = 0x03,
    X = 0x04,
    L1 = 0x05,
    L2 = 0x06,
    R1 = 0x07,
    R2 = 0x08,
    L3 = 0x09,
    R3 = 0x0A,
    Instant = 0x0B,
    StickNeutral = 0x0C,
    Unconditional = 0x0D,
    Death = 0x0E,
    Unconditional2 = 0x0F,
    Unconditional3 = 0x10,
    HasTarget1 = 0x11,
    PairedSync = 0x12,
    StickNeutral2 = 0x13,
    GroundCheck = 0x14,
    Unconditional4 = 0x15,
    HasTarget2 = 0x16,
}

/// GOW1 Branch Input Types - from tMoveSystem::UpdateBranches decompilation
public enum CombatBranchInputType : byte
{
    None = 0x00,
    ButtonPressed = 0x01,
    ButtonReleased = 0x02,
    ButtonHeld = 0x03,
    MultiTarget = 0x04,
    ButtonNotPressed = 0x05,
}

/// GOW1 Combat File parser based on verified format documentation.
/// Combat files contain moves, branches, and actions for character combat.
public class CombatFileData
{
    public uint Magic { get; set; }
    public string Name { get; set; } = "";
    public byte[] RawData { get; set; } = Array.Empty<byte>();

    // Header
    public CombatFileHeader Header { get; set; } = new();

    // Parsed data
    public List<CombatMove> Moves { get; } = new();
    public List<CombatBranch> Branches { get; } = new();
    public List<CombatAction> Actions { get; } = new();
    public List<CombatCollision> Collisions { get; } = new();

    // Embedded data structures (referenced by actions via TargetID)
    public List<CombatOrbEmitter> OrbEmitters { get; } = new();
    public List<CombatArrowEmitter> ArrowEmitters { get; } = new();

    // Diagnostics
    public List<ParsedRegion> ParsedRegions { get; } = new();
    public List<string> ParseWarnings { get; } = new();

    /// Calculate unique parsed bytes, accounting for overlapping regions.
    /// Uses interval merging to avoid double-counting shared data.
    public int TotalParsedBytes
    {
        get
        {
            if (ParsedRegions.Count == 0) return 0;

            // Sort by offset and merge overlapping intervals
            var sorted = ParsedRegions.OrderBy(r => r.Offset).ToList();
            int totalUnique = 0;
            int currentStart = sorted[0].Offset;
            int currentEnd = sorted[0].EndOffset;

            for (int i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].Offset <= currentEnd)
                {
                    // Overlapping or adjacent - extend current interval
                    currentEnd = Math.Max(currentEnd, sorted[i].EndOffset);
                }
                else
                {
                    // Gap - count current interval and start new one
                    totalUnique += currentEnd - currentStart;
                    currentStart = sorted[i].Offset;
                    currentEnd = sorted[i].EndOffset;
                }
            }
            // Count final interval
            totalUnique += currentEnd - currentStart;

            return totalUnique;
        }
    }

    public int UnparsedBytes => RawData.Length - TotalParsedBytes;

    // BufStack tree for hierarchical visualization
    private BufStack? _rootBuf;

    public static CombatFileData Parse(BufStack buf)
    {
        var data = new CombatFileData();

        data.Magic = buf.ReadU32();
        if (data.Magic != 1)
            throw new InvalidDataException($"CombatFile magic != 1: 0x{data.Magic:X8}");

        // Read null-terminated path string
        data.Name = buf.ReadCString(256);

        data.RawData = buf.ReadBytes(buf.Remaining);

        data.ParseHierarchy();

        // Write ParseLog if enabled
        return data;
    }

    private void ParseHierarchy()
    {
        if (RawData.Length < 8)
        {
            ParseWarnings.Add("Data too small for header");
            return;
        }

        // Create root BufStack for hierarchical tracking
        _rootBuf = new BufStack(RawData, "CombatData");

        // Parse header (8 bytes)
        var headerBuf = _rootBuf.SubBuf("Header", 0, 8);
        Header = new CombatFileHeader
        {
            MoveCount = headerBuf.ReadU16(0x00),
            BranchCount = headerBuf.ReadU16(0x02),
            BranchTableOffset = headerBuf.ReadU16(0x04),
            Reserved = headerBuf.ReadU16(0x06)
        };

        ParsedRegions.Add(new ParsedRegion
        {
            Offset = 0,
            Length = 8,
            Type = "Header",
            Description = $"Moves:{Header.MoveCount} Branches:{Header.BranchCount} BranchTable:0x{Header.BranchTableOffset:X4}"
        });

        // Create a non-SubBuf BufStack for reading operations (SubBuf is for tracking only)
        var buf = new BufStack(RawData, "ParseBuf");

        // Parse moves (24 bytes each, starting at offset 8)
        int moveArrayOffset = 8;
        int moveArraySize = Header.MoveCount * 24;
        if (moveArraySize > 0 && moveArrayOffset + moveArraySize <= RawData.Length)
        {
            _rootBuf.SubBuf($"MoveArray[{Header.MoveCount}]", moveArrayOffset, moveArraySize);
        }

        for (int i = 0; i < Header.MoveCount; i++)
        {
            int offset = moveArrayOffset + i * 24;
            if (offset + 24 > buf.Length)
            {
                ParseWarnings.Add($"Move {i}: offset 0x{offset:X} exceeds data");
                break;
            }

            var move = ParseMove(buf, offset, i);
            Moves.Add(move);
        }

        int movesEndOffset = moveArrayOffset + Header.MoveCount * 24;
        ParsedRegions.Add(new ParsedRegion
        {
            Offset = moveArrayOffset,
            Length = Header.MoveCount * 24,
            Type = "MoveArray",
            Description = $"{Header.MoveCount} moves (24 bytes each)"
        });

        // Shared set for tracking parsed branch offsets
        HashSet<int> parsedBranchOffsets = new();

        // Parse branches from branch table
        if (Header.BranchTableOffset > 0 && Header.BranchCount > 0)
        {
            ParseBranchTable(buf, parsedBranchOffsets);
        }

        // Parse collisions FIRST to collect their offsets (actions and collisions can share pointer arrays)
        HashSet<int> collisionOffsets = new();
        foreach (var move in Moves)
        {
            CollectCollisionOffsets(buf, move, collisionOffsets);
        }

        // Parse per-move branch pointer arrays (catches branches not in global table)
        foreach (var move in Moves)
        {
            ParseBranchesForMove(buf, move, parsedBranchOffsets);
        }

        // Parse collisions
        foreach (var move in Moves)
        {
            ParseCollisionsForMove(buf, move);
        }

        // Parse actions, excluding collision offsets
        foreach (var move in Moves)
        {
            ParseActionsForMove(buf, move, collisionOffsets);
        }

        // Parse trailing padding (files are typically aligned)
        ParseTrailingPadding(buf);

        DetectGaps();
    }

    private CombatMove ParseMove(BufStack buf, int offset, int index)
    {
        var animHash = buf.ReadU32(offset + 0x00);
        var move = new CombatMove
        {
            FileOffset = offset,
            Index = index,
            AnimHash = animHash,
            AnimName = TwkHasher.TryUnhash(animHash),  // Resolve hash to name if known
            MoveIndex = buf.ReadU16(offset + 0x04),
            BranchArrayOffset = buf.ReadU16(offset + 0x06),
            CollisionArrayOffset = buf.ReadU16(offset + 0x08),  // Verified from tMoveSystem::ProcessActions
            ActionArrayOffset = buf.ReadU16(offset + 0x0A),     // Game reads 0x0A for actions
            PlaybackSpeed = buf.ReadU16(offset + 0x0C),
            Flags = buf.ReadU16(offset + 0x0E),
            Unknown10 = buf.ReadU8(offset + 0x10),
            Unknown11 = buf.ReadU8(offset + 0x11),
            Unknown12 = buf.ReadU8(offset + 0x12),
            Unknown13 = buf.ReadU8(offset + 0x13),
            BranchCount = buf.ReadU8(offset + 0x14),
            CollisionCount = buf.ReadU8(offset + 0x15),
            ActionCount = buf.ReadU8(offset + 0x16),
            Unknown17 = buf.ReadU8(offset + 0x17)
        };

        return move;
    }

    private void ParseBranchTable(BufStack buf, HashSet<int> parsedBranchOffsets)
    {
        int tableOffset = Header.BranchTableOffset;
        int tableSize = Header.BranchCount * 4;

        if (tableOffset + tableSize > buf.Length)
        {
            ParseWarnings.Add($"Branch table extends beyond data");
            return;
        }

        // Track in BufStack
        _rootBuf?.SubBuf($"BranchPtrTable[{Header.BranchCount}]", tableOffset, tableSize);

        ParsedRegions.Add(new ParsedRegion
        {
            Offset = tableOffset,
            Length = tableSize,
            Type = "BranchPtrTable",
            Description = $"{Header.BranchCount} branch pointers (4 bytes each)"
        });

        for (int i = 0; i < Header.BranchCount; i++)
        {
            int entryOffset = tableOffset + i * 4;
            ushort relOffset = buf.ReadU16(entryOffset);
            ushort moveIdx = buf.ReadU16(entryOffset + 2);

            int branchOffset = entryOffset + relOffset;

            if (branchOffset + 36 > buf.Length)
            {
                ParseWarnings.Add($"Branch {i}: offset 0x{branchOffset:X} exceeds data");
                continue;
            }

            if (parsedBranchOffsets.Contains(branchOffset))
                continue;

            parsedBranchOffsets.Add(branchOffset);

            var branch = ParseBranch(buf, branchOffset, i, moveIdx);
            Branches.Add(branch);

            // Track branch in BufStack
            _rootBuf?.SubBuf($"Branch[{i}]:{branch.BranchTypeName}", branchOffset, 36);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = branchOffset,
                Length = 36,
                Type = "Branch",
                Description = $"Branch[{i}] -> MoveIdx:{moveIdx} Type:{branch.BranchTypeName}"
            });
        }

        // Check for extra branch pointer entries beyond Header.BranchCount
        // These are orphaned branches not counted in the header but still valid data
        ParseExtraBranchPointers(buf, tableOffset + tableSize, parsedBranchOffsets);
    }

    /// Parse extra branch pointer entries that exist beyond Header.BranchCount.
    /// These point to orphaned branches - valid branch data not referenced by any move.
    /// Only parse ONE extra entry - files typically have at most one orphaned branch.
    private void ParseExtraBranchPointers(BufStack buf, int startOffset, HashSet<int> parsedBranchOffsets)
    {
        // Only check for exactly ONE extra branch pointer entry
        // Files typically have at most one orphaned branch beyond the header count
        int entryOffset = startOffset;

        if (entryOffset + 4 > buf.Length)
            return;

        ushort relOffset = buf.ReadU16(entryOffset);
        ushort moveIdx = buf.ReadU16(entryOffset + 2);

        // Validate this looks like a branch pointer entry:
        // - relOffset should be non-zero and reasonable
        // - moveIdx should be a valid move index (typically < 1000)
        if (relOffset == 0 || relOffset > 0x8000)
            return;
        if (moveIdx > 1000)
            return;

        int branchOffset = entryOffset + relOffset;
        if (branchOffset + 36 > buf.Length)
            return;

        // Check if branch already parsed (duplicate pointer to same branch)
        bool branchAlreadyParsed = parsedBranchOffsets.Contains(branchOffset);

        if (!branchAlreadyParsed)
        {
            // Validate branch structure looks valid
            // Check BranchType at offset 0x1C - should be 0-0x16 (valid branch types per enum)
            byte branchType = buf.ReadU8(branchOffset + 0x1C);
            if (branchType > 0x16)
                return;

            // Check InputType at offset 0x1D - should be 0-5 (valid input types)
            byte inputType = buf.ReadU8(branchOffset + 0x1D);
            if (inputType > 5)
                return;
        }

        // Track the pointer entry (even if it's a duplicate pointing to same branch)
        _rootBuf?.SubBuf($"ExtraBranchPtr", entryOffset, 4);
        ParsedRegions.Add(new ParsedRegion
        {
            Offset = entryOffset,
            Length = 4,
            Type = "ExtraBranchPtr",
            Description = branchAlreadyParsed
                ? $"Extra branch pointer -> MoveIdx:{moveIdx} (duplicate)"
                : $"Extra branch pointer -> MoveIdx:{moveIdx} (orphaned)"
        });

        // Parse the orphaned branch only if not already parsed
        if (!branchAlreadyParsed)
        {
            parsedBranchOffsets.Add(branchOffset);

            var branch = ParseBranch(buf, branchOffset, Branches.Count, moveIdx);
            branch.IsOrphaned = true;
            Branches.Add(branch);

            _rootBuf?.SubBuf($"OrphanedBranch:{branch.BranchTypeName}", branchOffset, 36);
            ParsedRegions.Add(new ParsedRegion
            {
                Offset = branchOffset,
                Length = 36,
                Type = "OrphanedBranch",
                Description = $"Orphaned Branch -> MoveIdx:{moveIdx} Type:{branch.BranchTypeName}"
            });
        }
    }

    private CombatBranch ParseBranch(BufStack buf, int offset, int index, ushort targetMoveIdx)
    {
        return new CombatBranch
        {
            FileOffset = offset,
            Index = index,
            Flags = buf.ReadU32(offset + 0x00),
            OnTime = DecodeNormFloat16(buf.ReadU16(offset + 0x04)),
            InputIndex = buf.ReadU16(offset + 0x06),
            OffTime = DecodeNormFloat16(buf.ReadU16(offset + 0x08)),
            Unknown0A = buf.ReadU16(offset + 0x0A),
            HealthMin = buf.ReadU16(offset + 0x0C),
            HealthMax = buf.ReadU16(offset + 0x0E),
            HealthMin2 = buf.ReadU16(offset + 0x10),
            HealthMax2 = buf.ReadU16(offset + 0x12),
            TargetMoveIdx = buf.ReadU16(offset + 0x14),
            Unknown16 = buf.ReadU16(offset + 0x16),
            Unknown18 = buf.ReadU16(offset + 0x18),
            Unknown1A = buf.ReadU16(offset + 0x1A),
            BranchType = (CombatBranchType)buf.ReadU8(offset + 0x1C),
            InputType = (CombatBranchInputType)buf.ReadU8(offset + 0x1D),
            DirectionCheck = buf.ReadU8(offset + 0x1E),
            ButtonIndex = buf.ReadU8(offset + 0x1F),
            Unknown20 = buf.ReadU8(offset + 0x20),
            WeaponLevelReq = buf.ReadU8(offset + 0x21),
            Unknown22 = buf.ReadU16(offset + 0x22),
            TableTargetMoveIdx = targetMoveIdx
        };
    }

    private void ParseBranchesForMove(BufStack buf, CombatMove move, HashSet<int> parsedBranchOffsets)
    {
        if (move.BranchCount == 0 || move.BranchArrayOffset == 0)
            return;

        int ptrArrayOffset = move.FileOffset + move.BranchArrayOffset;
        int ptrArraySize = move.BranchCount * 4;

        if (ptrArrayOffset + ptrArraySize > buf.Length)
        {
            ParseWarnings.Add($"Move {move.Index}: Branch ptr array extends beyond data");
            return;
        }

        // Check if already recorded (shared pointer arrays)
        bool alreadyRecorded = ParsedRegions.Any(r => r.Offset == ptrArrayOffset && r.Type == "BranchPtrArray");
        if (!alreadyRecorded)
        {
            // Track in BufStack
            _rootBuf?.SubBuf($"Move[{move.Index}].BranchPtrArr[{move.BranchCount}]", ptrArrayOffset, ptrArraySize);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = ptrArrayOffset,
                Length = ptrArraySize,
                Type = "BranchPtrArray",
                Description = $"Move[{move.Index}] branch pointers ({move.BranchCount})"
            });
        }

        // Parse branches via per-move pointer array (catches branches not in global table)
        for (int i = 0; i < move.BranchCount; i++)
        {
            int entryOffset = ptrArrayOffset + i * 4;
            ushort relOffset = buf.ReadU16(entryOffset);
            ushort targetMoveIdx = buf.ReadU16(entryOffset + 2);

            if (relOffset == 0 || relOffset > 0x8000)
                continue;

            int branchOffset = entryOffset + relOffset;

            if (branchOffset + 36 > buf.Length)
            {
                ParseWarnings.Add($"Move {move.Index} Branch {i}: offset 0x{branchOffset:X} exceeds data");
                continue;
            }

            // Skip if already parsed (from global table or other move)
            if (parsedBranchOffsets.Contains(branchOffset))
                continue;

            parsedBranchOffsets.Add(branchOffset);

            var branch = ParseBranch(buf, branchOffset, Branches.Count, targetMoveIdx);
            Branches.Add(branch);

            // Track branch in BufStack
            _rootBuf?.SubBuf($"Branch[{Branches.Count - 1}]:{branch.BranchTypeName}", branchOffset, 36);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = branchOffset,
                Length = 36,
                Type = "Branch",
                Description = $"Branch[{Branches.Count - 1}] -> MoveIdx:{targetMoveIdx} Type:{branch.BranchTypeName}"
            });
        }
    }

    private void CollectCollisionOffsets(BufStack buf, CombatMove move, HashSet<int> collisionOffsets)
    {
        if (move.CollisionCount == 0 || move.CollisionArrayOffset == 0)
            return;

        int ptrArrayOffset = move.FileOffset + move.CollisionArrayOffset;

        for (int i = 0; i < move.CollisionCount; i++)
        {
            int entryOffset = ptrArrayOffset + i * 4;
            if (entryOffset + 4 > buf.Length)
                break;

            ushort relOffset = buf.ReadU16(entryOffset);
            if (relOffset == 0 || relOffset > 0x8000)
                break;

            int collisionOffset = entryOffset + relOffset;
            if (collisionOffset + 32 <= buf.Length)  // Collision is 32 bytes
            {
                collisionOffsets.Add(collisionOffset);
            }
        }
    }

    private void ParseActionsForMove(BufStack buf, CombatMove move, HashSet<int> collisionOffsets)
    {
        if (move.ActionCount == 0 || move.ActionArrayOffset == 0)
            return;

        int ptrArrayOffset = move.FileOffset + move.ActionArrayOffset;
        int ptrArraySize = move.ActionCount * 4;

        if (ptrArrayOffset + ptrArraySize > buf.Length)
        {
            ParseWarnings.Add($"Move {move.Index}: Action ptr array extends beyond data");
            return;
        }

        // Check if already recorded (shared pointer arrays)
        bool alreadyRecorded = ParsedRegions.Any(r => r.Offset == ptrArrayOffset && r.Type == "ActionPtrArray");
        if (!alreadyRecorded)
        {
            // Track in BufStack
            _rootBuf?.SubBuf($"Move[{move.Index}].ActionPtrArr[{move.ActionCount}]", ptrArrayOffset, ptrArraySize);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = ptrArrayOffset,
                Length = ptrArraySize,
                Type = "ActionPtrArray",
                Description = $"Move[{move.Index}] action pointers ({move.ActionCount})"
            });
        }

        for (int i = 0; i < move.ActionCount; i++)
        {
            int entryOffset = ptrArrayOffset + i * 4;
            ushort relOffset = buf.ReadU16(entryOffset);
            ushort actionIndex = buf.ReadU16(entryOffset + 2);

            if (relOffset == 0 || relOffset > 0x8000)
                continue;

            int actionOffset = entryOffset + relOffset;

            if (actionOffset + 20 > buf.Length)
            {
                ParseWarnings.Add($"Move {move.Index} Action {i}: offset 0x{actionOffset:X} exceeds data");
                continue;
            }

            // Skip if this offset is actually collision data
            if (collisionOffsets.Contains(actionOffset))
                continue;

            // Check if already parsed
            var existing = Actions.FirstOrDefault(a => a.FileOffset == actionOffset);
            if (existing != null)
            {
                move.Actions.Add(existing);
                continue;
            }

            var action = ParseAction(buf, actionOffset, Actions.Count, actionIndex);

            // Validate action type is in valid range (0-48)
            // Note: Type 0 is valid - it's a "no-op" that just marks the action as processed
            if ((byte)action.ActionType > 48)
            {
                ParseWarnings.Add($"Move {move.Index} Action {i}: Invalid action type {(byte)action.ActionType} at 0x{actionOffset:X}");
                continue;
            }

            action.OwnerMoveIndex = move.Index;
            Actions.Add(action);
            move.Actions.Add(action);

            // Track in BufStack
            _rootBuf?.SubBuf($"Action[{Actions.Count - 1}]:{action.ActionTypeName}", actionOffset, 20);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = actionOffset,
                Length = 20,
                Type = "Action",
                Description = $"Action Type:{action.ActionType} ({action.ActionTypeName})"
            });
        }
    }

    private CombatAction ParseAction(BufStack buf, int offset, int index, ushort actionIndex)
    {
        var resourceHash = buf.ReadU32(offset + 0x00);
        var actionType = (CombatActionType)buf.ReadU8(offset + 0x0F);

        // Resolve resource hash to name for hash-based action types
        string? resourceName = null;
        if (actionType is CombatActionType.PlayAnimation or CombatActionType.SpawnScriptObject
            or CombatActionType.PlayAnimMode_Neg1 or CombatActionType.PlayAnimOnTarget
            or CombatActionType.PlayAnimMode_0 or CombatActionType.PlayAnimMode_1
            or CombatActionType.PlayAnimMode_2 or CombatActionType.PlayAnimMode_3
            or CombatActionType.PlayContextAnim_4 or CombatActionType.PlayContextAnim_5
            or CombatActionType.PlayContextAnim_6 or CombatActionType.CheckSpawnCondition
            or CombatActionType.SetupCameraShot)
        {
            resourceName = TwkHasher.TryUnhash(resourceHash);
        }

        return new CombatAction
        {
            FileOffset = offset,
            Index = index,
            ActionIndex = actionIndex,
            ResourceHash = resourceHash,
            ResourceName = resourceName,
            Param1 = buf.ReadU16(offset + 0x04),
            Param2 = buf.ReadU16(offset + 0x06),
            OnTime = DecodeNormFloat16(buf.ReadU16(offset + 0x08)),
            OffTime = DecodeNormFloat16(buf.ReadU16(offset + 0x0A)),
            TargetID = (short)buf.ReadU16(offset + 0x0C),
            WeaponLevel = buf.ReadU8(offset + 0x0E),
            ActionType = actionType,
            ConditionType = (CombatActionCondition)buf.ReadU8(offset + 0x10),
            Field11 = buf.ReadU8(offset + 0x11),
            Flags = buf.ReadU8(offset + 0x12),
            Padding = buf.ReadU8(offset + 0x13)
        };
    }

    private void ParseCollisionsForMove(BufStack buf, CombatMove move)
    {
        if (move.CollisionCount == 0 || move.CollisionArrayOffset == 0)
            return;

        int ptrArrayOffset = move.FileOffset + move.CollisionArrayOffset;
        int ptrArraySize = move.CollisionCount * 4;

        if (ptrArrayOffset + ptrArraySize > buf.Length)
        {
            ParseWarnings.Add($"Move {move.Index}: Collision ptr array extends beyond data");
            return;
        }

        // Check if already recorded (shared pointer arrays)
        bool alreadyRecorded = ParsedRegions.Any(r => r.Offset == ptrArrayOffset && r.Type == "CollisionPtrArray");
        if (!alreadyRecorded)
        {
            // Track in BufStack
            _rootBuf?.SubBuf($"Move[{move.Index}].CollisionPtrArr[{move.CollisionCount}]", ptrArrayOffset, ptrArraySize);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = ptrArrayOffset,
                Length = ptrArraySize,
                Type = "CollisionPtrArray",
                Description = $"Move[{move.Index}] collision pointers ({move.CollisionCount})"
            });
        }

        for (int i = 0; i < move.CollisionCount; i++)
        {
            int entryOffset = ptrArrayOffset + i * 4;
            ushort relOffset = buf.ReadU16(entryOffset);
            ushort collisionIndex = buf.ReadU16(entryOffset + 2);

            if (relOffset == 0 || relOffset > 0x8000)
                continue;

            int collisionOffset = entryOffset + relOffset;

            if (collisionOffset + 32 > buf.Length)  // Collision is 32 bytes
            {
                ParseWarnings.Add($"Move {move.Index} Collision {i}: offset 0x{collisionOffset:X} exceeds data");
                continue;
            }

            // Check if already parsed
            var existing = Collisions.FirstOrDefault(c => c.FileOffset == collisionOffset);
            if (existing != null)
            {
                move.Collisions.Add(existing);
                continue;
            }

            var collision = ParseCollision(buf, collisionOffset, Collisions.Count, collisionIndex);
            collision.OwnerMoveIndex = move.Index;
            Collisions.Add(collision);
            move.Collisions.Add(collision);

            // Track in BufStack
            _rootBuf?.SubBuf($"Collision[{Collisions.Count - 1}]:T{collision.CollisionType}", collisionOffset, 32);

            ParsedRegions.Add(new ParsedRegion
            {
                Offset = collisionOffset,
                Length = 32,  // Collision is 32 bytes
                Type = "Collision",
                Description = $"Collision Type:{collision.CollisionType} Idx:{collision.CollisionIdx}"
            });
        }
    }

    private CombatCollision ParseCollision(BufStack buf, int offset, int index, ushort collisionIndex)
    {
        return new CombatCollision
        {
            FileOffset = offset,
            Index = index,
            CollisionIndex = collisionIndex,
            // +0x00: Ground impulse (tImpulse - 6 bytes)
            GroundImpulseAway = buf.ReadU16(offset + 0x00),
            GroundImpulseUp = buf.ReadU16(offset + 0x02),
            GroundImpulseRight = buf.ReadU16(offset + 0x04),
            // +0x06: Air impulse
            AirImpulseAway = buf.ReadU16(offset + 0x06),
            AirImpulseUp = buf.ReadU16(offset + 0x08),
            AirImpulseRight = buf.ReadU16(offset + 0x0A),
            // +0x0C: Block impulse
            BlockImpulseAway = buf.ReadU16(offset + 0x0C),
            BlockImpulseUp = buf.ReadU16(offset + 0x0E),
            BlockImpulseRight = buf.ReadU16(offset + 0x10),
            // +0x12: Timing and flags
            OnTimeRaw = buf.ReadU16(offset + 0x12),
            OffTimeRaw = buf.ReadU16(offset + 0x14),
            Flags = buf.ReadU16(offset + 0x16),
            CollisionIdx = buf.ReadU8(offset + 0x18),
            CollisionType = buf.ReadU8(offset + 0x19),
            Count = buf.ReadU16(offset + 0x1A),
            Padding = buf.ReadU32(offset + 0x1C)
        };
    }

    private static float DecodeNormFloat16(ushort value) => value / 65535.0f;

    /// Parse trailing padding at end of file. Combat files are aligned to specific boundaries.
    /// Calculate expected padding from file size alignment.
    private void ParseTrailingPadding(BufStack buf)
    {
        // Find the end of the last parsed region
        int lastParsedEnd = 0;
        foreach (var region in ParsedRegions)
        {
            lastParsedEnd = Math.Max(lastParsedEnd, region.EndOffset);
        }

        if (lastParsedEnd >= buf.Length)
            return;

        int trailingBytes = buf.Length - lastParsedEnd;
        if (trailingBytes <= 0)
            return;

        // Calculate expected alignment padding
        // Files are typically aligned to 4 or 8 bytes
        // Check if trailing bytes match expected alignment padding
        int align4Padding = (4 - (lastParsedEnd % 4)) % 4;
        int align8Padding = (8 - (lastParsedEnd % 8)) % 8;

        // If trailing bytes match alignment padding, mark as padding
        if (trailingBytes == align4Padding || trailingBytes == align8Padding ||
            trailingBytes <= 8)  // Small trailing amounts are likely alignment padding
        {
            _rootBuf?.SubBuf($"Padding[{trailingBytes}]", lastParsedEnd, trailingBytes);
            ParsedRegions.Add(new ParsedRegion
            {
                Offset = lastParsedEnd,
                Length = trailingBytes,
                Type = "Padding",
                Description = $"Alignment padding ({trailingBytes} bytes)"
            });
        }
    }

    private void DetectGaps()
    {
        if (ParsedRegions.Count == 0) return;

        var sorted = ParsedRegions.OrderBy(r => r.Offset).ToList();

        // Check overlaps
        for (int i = 0; i < sorted.Count - 1; i++)
        {
            var current = sorted[i];
            var next = sorted[i + 1];
            if (current.EndOffset > next.Offset)
            {
                int overlap = current.EndOffset - next.Offset;
                ParseWarnings.Add($"OVERLAP: {current.Type}@0x{current.Offset:X} overlaps {next.Type}@0x{next.Offset:X} by {overlap} bytes");
            }
        }

        // Check gaps
        int expectedOffset = 0;
        foreach (var region in sorted)
        {
            if (region.Offset > expectedOffset)
            {
                int gap = region.Offset - expectedOffset;
                ParseWarnings.Add($"GAP: {gap} bytes at 0x{expectedOffset:X}-0x{region.Offset:X}");
            }
            expectedOffset = Math.Max(expectedOffset, region.EndOffset);
        }

        if (expectedOffset < RawData.Length)
        {
            int trailing = RawData.Length - expectedOffset;
            ParseWarnings.Add($"TRAILING: {trailing} bytes at 0x{expectedOffset:X}-0x{RawData.Length:X}");
        }
    }

}

public class ParsedRegion
{
    public int Offset { get; set; }
    public int Length { get; set; }
    public string Type { get; set; } = "";
    public string Description { get; set; } = "";
    public int EndOffset => Offset + Length;
}

/// Combat file header (8 bytes)
public class CombatFileHeader
{
    public ushort MoveCount { get; set; }        // +0x00
    public ushort BranchCount { get; set; }      // +0x02
    public ushort BranchTableOffset { get; set; } // +0x04
    public ushort Reserved { get; set; }          // +0x06
}

/// GOW1 Move structure (24 bytes)
public class CombatMove
{
    public int FileOffset { get; set; }
    public int Index { get; set; }

    // +0x00: Animation hash
    public uint AnimHash { get; set; }
    // Unhashed animation name (resolved via TwkHasher)
    public string? AnimName { get; set; }
    // +0x04: Move index (e.g., 100, 101, 500)
    public ushort MoveIndex { get; set; }
    // +0x06: Offset to branch pointer array
    public ushort BranchArrayOffset { get; set; }
    // +0x08: Offset to collision pointer array (verified from disasm)
    public ushort CollisionArrayOffset { get; set; }
    // +0x0A: Offset to action pointer array (game reads this for actions)
    public ushort ActionArrayOffset { get; set; }
    // +0x0C: Playback speed (FLOAT16)
    public ushort PlaybackSpeed { get; set; }
    // +0x0E: Flags
    public ushort Flags { get; set; }
    // +0x10-0x13: Unknown
    public byte Unknown10 { get; set; }
    public byte Unknown11 { get; set; }
    public byte Unknown12 { get; set; }
    public byte Unknown13 { get; set; }
    // +0x14: Branch count
    public byte BranchCount { get; set; }
    // +0x15: Collision count
    public byte CollisionCount { get; set; }
    // +0x16: Action count
    public byte ActionCount { get; set; }
    // +0x17: Reserved (always 0)
    public byte Unknown17 { get; set; }

    // Parsed children
    public List<CombatAction> Actions { get; } = new();
    public List<CombatCollision> Collisions { get; } = new();

    public float PlaybackSpeedFloat => PlaybackSpeed / 65535.0f;
    public bool IsPairedMove => (Flags & 0x0020) != 0;
}

/// GOW1 Branch structure (36 bytes)
public class CombatBranch
{
    public int FileOffset { get; set; }
    public int Index { get; set; }

    // +0x00: Flags
    public uint Flags { get; set; }
    // +0x04: On time (normalized float)
    public float OnTime { get; set; }
    // +0x06: Input index
    public ushort InputIndex { get; set; }
    // +0x08: Off time (normalized float)
    public float OffTime { get; set; }
    // +0x0A: Unknown
    public ushort Unknown0A { get; set; }
    // +0x0C-0x0E: Health thresholds
    public ushort HealthMin { get; set; }
    public ushort HealthMax { get; set; }
    // +0x10-0x12: Secondary health thresholds
    public ushort HealthMin2 { get; set; }
    public ushort HealthMax2 { get; set; }
    // +0x14: Target move index
    public ushort TargetMoveIdx { get; set; }
    // +0x16-0x1A: Unknown
    public ushort Unknown16 { get; set; }
    public ushort Unknown18 { get; set; }
    public ushort Unknown1A { get; set; }
    // +0x1C: Branch type
    public CombatBranchType BranchType { get; set; }
    // +0x1D: Input type
    public CombatBranchInputType InputType { get; set; }
    // +0x1E: Direction check
    public byte DirectionCheck { get; set; }
    // +0x1F: Button index
    public byte ButtonIndex { get; set; }
    // +0x20: Unknown
    public byte Unknown20 { get; set; }
    // +0x21: Weapon level requirement
    public byte WeaponLevelReq { get; set; }
    // +0x22: Unknown
    public ushort Unknown22 { get; set; }

    // From pointer table
    public ushort TableTargetMoveIdx { get; set; }

    // True if this branch is not referenced by any move (orphaned data)
    public bool IsOrphaned { get; set; }

    public string BranchTypeName => BranchType.ToString();

    public string InputTypeName => InputType.ToString();

    public bool IsImmediate => (Flags & 0x0001) != 0;
    public bool IsPriority => (Flags & 0x1000) != 0;
}

/// GOW1 Action structure (20 bytes)
public class CombatAction
{
    public int FileOffset { get; set; }
    public int Index { get; set; }
    public ushort ActionIndex { get; set; }
    public int OwnerMoveIndex { get; set; }

    // +0x00: Resource hash / tree node ID
    public uint ResourceHash { get; set; }
    // Unhashed resource name (resolved via TwkHasher, only for hash-based action types)
    public string? ResourceName { get; set; }
    // +0x04: Param1 (raw)
    public ushort Param1 { get; set; }
    // +0x06: Param2 (raw)
    public ushort Param2 { get; set; }
    // +0x08: On time (normalized float)
    public float OnTime { get; set; }
    // +0x0A: Off time (normalized float)
    public float OffTime { get; set; }
    // +0x0C: Target ID
    public short TargetID { get; set; }
    // +0x0E: Weapon level
    public byte WeaponLevel { get; set; }
    // +0x0F: Action type
    public CombatActionType ActionType { get; set; }
    // +0x10: Condition type
    public CombatActionCondition ConditionType { get; set; }
    // +0x11: Field11
    public byte Field11 { get; set; }
    // +0x12: Flags
    public byte Flags { get; set; }
    // +0x13: Padding
    public byte Padding { get; set; }

    public float Param1Float => Param1 / 65535.0f;
    public float Param2Float => Param2 / 65535.0f;

    public string ActionTypeName => ActionType.ToString();

    public string ConditionTypeName => ConditionType.ToString();

    public bool UsesAnimationHash => ActionType is CombatActionType.PlayAnimation
        or CombatActionType.PlayAnimMode_Neg1 or CombatActionType.PlayAnimOnTarget
        or CombatActionType.PlayAnimMode_0 or CombatActionType.PlayAnimMode_1
        or CombatActionType.PlayAnimMode_2 or CombatActionType.PlayAnimMode_3
        or CombatActionType.PlayContextAnim_4 or CombatActionType.PlayContextAnim_5
        or CombatActionType.PlayContextAnim_6;

    // Indicates if this action uses embedded data via TargetID as TreeNode lookup
    public bool UsesEmbeddedData => ActionType is CombatActionType.SpawnOrbs
        or CombatActionType.SpawnProjectile;

    // Reference to parsed embedded data (set during parsing)
    public CombatOrbEmitter? OrbEmitter { get; set; }
    public CombatArrowEmitter? ArrowEmitter { get; set; }

    // Data source type for this action
    public ActionDataSource DataSource => ActionType switch
    {
        CombatActionType.SpawnOrbs => ActionDataSource.TreeNode,
        CombatActionType.SpawnProjectile => ActionDataSource.TreeNode,
        CombatActionType.PlayAnimation => ActionDataSource.Hash,
        CombatActionType.SpawnScriptObject => ActionDataSource.Hash,
        CombatActionType.PlayAnimMode_Neg1 => ActionDataSource.Hash,
        CombatActionType.PlayAnimOnTarget => ActionDataSource.Hash,
        CombatActionType.PlayAnimMode_0 => ActionDataSource.Hash,
        CombatActionType.PlayAnimMode_1 => ActionDataSource.Hash,
        CombatActionType.PlayAnimMode_2 => ActionDataSource.Hash,
        CombatActionType.PlayAnimMode_3 => ActionDataSource.Hash,
        CombatActionType.PlayContextAnim_4 => ActionDataSource.Hash,
        CombatActionType.PlayContextAnim_5 => ActionDataSource.Hash,
        CombatActionType.PlayContextAnim_6 => ActionDataSource.Hash,
        CombatActionType.CheckSpawnCondition => ActionDataSource.Hash,
        CombatActionType.SetGlobalTiming => ActionDataSource.InlineParam,
        CombatActionType.ApplyDamage => ActionDataSource.InlineParam,
        CombatActionType.SetGlobalTimingParam => ActionDataSource.InlineParam,
        CombatActionType.SetPlaybackScale => ActionDataSource.InlineParam,
        CombatActionType.SetSoundPitch => ActionDataSource.InlineParam,
        CombatActionType.StopSound => ActionDataSource.InlineParam,
        CombatActionType.SetField_0x358 => ActionDataSource.InlineParam,
        CombatActionType.SetMoveFlag_0x400 => ActionDataSource.InlineParam,
        CombatActionType.SetCreatureField_0x2d8 => ActionDataSource.InlineParam,
        CombatActionType.SetAnimStateField_0x64 => ActionDataSource.InlineParam,
        CombatActionType.SetAnimStateField_0x68 => ActionDataSource.InlineParam,
        CombatActionType.SetMoveFlag_0x2 => ActionDataSource.Flag,
        CombatActionType.SetMoveFlag_0x40 => ActionDataSource.Flag,
        CombatActionType.SetMoveFlag_0x1 => ActionDataSource.Flag,
        CombatActionType.SetMoveFlag_0x8 => ActionDataSource.Flag,
        CombatActionType.SetMoveFlag_0x10 => ActionDataSource.Flag,
        CombatActionType.SetPairedFlag => ActionDataSource.Flag,
        CombatActionType.SetPairedFlag_0x24 => ActionDataSource.Flag,
        CombatActionType.SetMoveFlag_0x80 => ActionDataSource.Flag,
        CombatActionType.SetMoveFlag_0x200 => ActionDataSource.Flag,
        _ => ActionDataSource.None
    };
}

/// Data source type for combat actions
public enum ActionDataSource
{
    None,        // No external data needed
    Hash,        // Uses ResourceHash as animation/script hash
    TreeNode,    // Uses TargetID to lookup TreeNode with embedded structure
    InlineParam, // Uses Param1/Param2 as inline FLOAT16 values
    Flag         // Only sets MoveSystem flags
}

/// GOW1 Collision structure (32 bytes)
/// Contains impulse vectors and timing data for attack collisions
public class CombatCollision
{
    public int FileOffset { get; set; }
    public int Index { get; set; }
    public ushort CollisionIndex { get; set; }
    public int OwnerMoveIndex { get; set; }

    // +0x00: Ground hit impulse (tImpulse - 6 bytes: Away, Up, Right as FLOAT16)
    public ushort GroundImpulseAway { get; set; }
    public ushort GroundImpulseUp { get; set; }
    public ushort GroundImpulseRight { get; set; }
    // +0x06: Air hit impulse
    public ushort AirImpulseAway { get; set; }
    public ushort AirImpulseUp { get; set; }
    public ushort AirImpulseRight { get; set; }
    // +0x0C: Block impulse
    public ushort BlockImpulseAway { get; set; }
    public ushort BlockImpulseUp { get; set; }
    public ushort BlockImpulseRight { get; set; }
    // +0x12: On time (FLOAT16 normalized 0.0-1.0)
    public ushort OnTimeRaw { get; set; }
    // +0x14: Off time (FLOAT16)
    public ushort OffTimeRaw { get; set; }
    // +0x16: Flags (usually 0x0208)
    public ushort Flags { get; set; }
    // +0x18: Collision index within move
    public byte CollisionIdx { get; set; }
    // +0x19: Collision type
    public byte CollisionType { get; set; }
    // +0x1A: Count or parameter
    public ushort Count { get; set; }
    // +0x1C: Padding (always 0)
    public uint Padding { get; set; }

    public float OnTime => OnTimeRaw / 65535.0f;
    public float OffTime => OffTimeRaw / 65535.0f;

    public (float Away, float Up, float Right) GroundImpulse =>
        (DecodeFloat16(GroundImpulseAway), DecodeFloat16(GroundImpulseUp), DecodeFloat16(GroundImpulseRight));
    public (float Away, float Up, float Right) AirImpulse =>
        (DecodeFloat16(AirImpulseAway), DecodeFloat16(AirImpulseUp), DecodeFloat16(AirImpulseRight));
    public (float Away, float Up, float Right) BlockImpulse =>
        (DecodeFloat16(BlockImpulseAway), DecodeFloat16(BlockImpulseUp), DecodeFloat16(BlockImpulseRight));

    private static float DecodeFloat16(ushort value)
    {
        // FLOAT16: signed fixed-point, range roughly -32768 to 32767 scaled
        bool negative = (value & 0x8000) != 0;
        float magnitude = (value & 0x7FFF) / 32768.0f;
        return negative ? -magnitude : magnitude;
    }
}

/// GOW1 Orb Emitter structure (64 bytes)
/// Used by action type SpawnOrbs (1)
/// CRITICAL: m_OrbCount is INT in GOW1, NOT float like GOW2!
/// Inline joint name at 0x30 (16 chars)
public class CombatOrbEmitter
{
    public int FileOffset { get; set; }

    // +0x00: Orb type pointers (TreeNode relative pointers)
    public uint HealthOrbPtr { get; set; }
    public uint MagicOrbPtr { get; set; }
    public uint PowerUpOrbPtr { get; set; }
    public uint GodModeOrbPtr { get; set; }
    // +0x10: Emitter joint name (relative pointer)
    public uint EmitterJointPtr { get; set; }
    // +0x14: Emitter radius
    public float EmitterRadius { get; set; }
    // +0x18: Target joint name (relative pointer)
    public uint TargetJointPtr { get; set; }
    // +0x1C: Orb count (INT, NOT float like GOW2!)
    public int OrbCount { get; set; }
    // +0x20: Target Z offset
    public float TargetZOffset { get; set; }
    // +0x24: Target radius
    public float TargetRadius { get; set; }
    // +0x28: Attract Y offset
    public float AttractYOffset { get; set; }
    // +0x2C: Attract radius
    public float AttractRadius { get; set; }
    // +0x30: Attract joint name (inline 16-char string)
    public string AttractJointName { get; set; } = "";

}

/// GOW1 Emit Config sub-structure (28 bytes)
/// Used within tArrowEmitter_GOW1, 3 configs per emitter
public class CombatEmitConfig
{
    public int FileOffset { get; set; }

    // +0x00: Unknown float
    public float Unknown00 { get; set; }
    // +0x04: Unknown
    public ushort Unknown04 { get; set; }
    // +0x06: Unknown
    public ushort Unknown06 { get; set; }
    // +0x08: Unknown float
    public float Unknown08 { get; set; }
    // +0x0C: Unknown
    public ushort Unknown0C { get; set; }
    // +0x0E: Unknown
    public ushort Unknown0E { get; set; }
    // +0x10: Unknown float
    public float Unknown10 { get; set; }
    // +0x14: Threshold (magic check in config 1)
    public ushort Threshold14 { get; set; }
    // +0x16: Unknown
    public ushort Unknown16 { get; set; }
    // +0x18: Threshold (health check in config 0)
    public int Threshold18 { get; set; }

}

/// GOW1 Arrow/Projectile Emitter structure (176 bytes)
/// Used by action type SpawnProjectile (2)
/// MUCH larger than GOW2 (32 bytes) - contains inline joint name strings
public class CombatArrowEmitter
{
    public int FileOffset { get; set; }

    // +0x00-0x17: Unknown fields (24 bytes)
    public byte[] UnknownHeader { get; set; } = new byte[24];
    // +0x18: Arrow type 0 (TreeNode pointer)
    public uint ArrowType0Ptr { get; set; }
    // +0x1C: Arrow type 1 (TreeNode pointer)
    public uint ArrowType1Ptr { get; set; }
    // +0x20: Arrow type 2 (TreeNode pointer)
    public uint ArrowType2Ptr { get; set; }
    // +0x24: Aim joint name (inline 24-char string)
    public string AimJoint { get; set; } = "";
    // +0x3C: Emit joint name (inline 24-char string)
    public string EmitJoint { get; set; } = "";
    // +0x54: Spread angle
    public float SpreadAngle { get; set; }
    // +0x58: Muzzle radius
    public float MuzzleRadius { get; set; }
    // +0x5C: Emit config 0 (28 bytes)
    public CombatEmitConfig EmitConfig0 { get; set; } = new();
    // +0x78: Emit config 1 (28 bytes)
    public CombatEmitConfig EmitConfig1 { get; set; } = new();
    // +0x94: Emit config 2 (28 bytes)
    public CombatEmitConfig EmitConfig2 { get; set; } = new();

}

/// GOW1 Impulse vector (6 bytes)
/// Knockback direction encoded as 3x FLOAT16
public struct CombatImpulse
{
    public ushort AwayRaw { get; set; }
    public ushort UpRaw { get; set; }
    public ushort RightRaw { get; set; }

    public float Away => DecodeFloat16(AwayRaw);
    public float Up => DecodeFloat16(UpRaw);
    public float Right => DecodeFloat16(RightRaw);

    private static float DecodeFloat16(ushort value)
    {
        uint sign = ((uint)value & 0x8000) << 16;
        uint mantissa = ((uint)value & 0x7fff) << 13;
        uint bits = sign | mantissa;
        return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0) / 1.92593e-34f;
    }

}

/// GOW1 Randomizer (4 bytes)
/// Random count with probability
public struct CombatRandomizer
{
    public ushort ProbabilityRaw { get; set; }
    public byte Min { get; set; }
    public byte Max { get; set; }

    public float Probability => ProbabilityRaw / 65535.0f;

}
