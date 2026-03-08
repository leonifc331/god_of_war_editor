using System.Text;

namespace GowEditor.Serialization;

public enum DecisionDataType : ushort
{
    Float = 0,
    Bool = 1,
    Enum = 2,
    Int = 3
}

public enum DecisionOperator : byte
{
    Equal = 0,
    NotEqual = 1,
    LessThan = 2,
    LessEqual = 3,
    GreaterThan = 4,
    GreaterEqual = 5
}

/// DTre (Decision Tree) parser for God of War 1.
/// Decision trees control AI behavior by defining conditions and actions.
/// The DTre TWK type stores the tree as a binary blob in the "DecisionTree" field.
public class DecisionTree
{
    public static readonly (string Name, DecisionDataType DataType)[] EvalFunctions = new[]
    {
        ("ElevationToTarget", DecisionDataType.Float),       // 0
        ("AzmuthToTarget", DecisionDataType.Float),          // 1
        ("DistanceToTarget", DecisionDataType.Float),        // 2
        ("AttackMode", DecisionDataType.Bool),               // 3
        ("NavMode", DecisionDataType.Enum),                  // 4
        ("TargetNavMode", DecisionDataType.Enum),            // 5
        ("TargetObscured", DecisionDataType.Bool),           // 6
        ("TargetInFront", DecisionDataType.Bool),            // 7
        ("TargetToLeft", DecisionDataType.Bool),             // 8
        ("HealthPercent", DecisionDataType.Float),           // 9
        ("TargetHealthPercent", DecisionDataType.Float),     // 10
        ("TargetBlocking", DecisionDataType.Bool),           // 11
        ("TargetAbove", DecisionDataType.Bool),              // 12
        ("LeftDistToTarget", DecisionDataType.Float),        // 13
        ("ForwardDistToTarget", DecisionDataType.Float),     // 14
        ("UpDistToTarget", DecisionDataType.Float),          // 15
        ("TargetDirectlyAbove", DecisionDataType.Bool),      // 16
        ("TargetIsFrozen", DecisionDataType.Bool),           // 17
        ("TargetDoingCombatMove", DecisionDataType.Bool),    // 18
        ("GroundDistanceToTarget", DecisionDataType.Float),  // 19
        ("TargetRadarAngle", DecisionDataType.Float),        // 20
        ("InTheAir", DecisionDataType.Bool),                 // 21
        ("OnCamera", DecisionDataType.Bool),                 // 22
        ("TargetMoveName", DecisionDataType.Int),            // 23
        ("Aggressive", DecisionDataType.Bool),               // 24
        ("CanSpawn", DecisionDataType.Bool),                 // 25
        ("PlayerZone", DecisionDataType.Int),                // 26
        ("PlayerHitCount", DecisionDataType.Int),            // 27
    };

    private static readonly string[] OperatorSymbols = { "==", "!=", "<", "<=", ">", ">=" };

    public string InstanceName { get; set; } = "";
    public byte Flags { get; set; }
    public DTreNode[] Nodes { get; set; } = Array.Empty<DTreNode>();
    public byte[]? RawData { get; set; }

    public static DecisionTree? ParseFromTwkNode(TwkNode dtreNode)
    {
        var instanceNameNode = dtreNode.FindChild("Instance Name");
        var decisionTreeNode = dtreNode.FindChild("DecisionTree");

        if (decisionTreeNode?.Value == null)
        {
            return null;
        }

        var tree = new DecisionTree
        {
            RawData = decisionTreeNode.Value
        };

        if (instanceNameNode?.Value != null && instanceNameNode.Value.Length >= 4)
        {
            tree.InstanceName = Encoding.ASCII.GetString(instanceNameNode.Value, 0, 4).TrimEnd('\0');
        }

        if (decisionTreeNode.ValueBuf != null)
        {
            ParseBlob(tree, decisionTreeNode.ValueBuf);
        }
        else
        {
            var buf = new BufStack(decisionTreeNode.Value, $"DTre_{tree.InstanceName}");
            ParseBlob(tree, buf);
        }

        return tree;
    }

    private static void ParseBlob(DecisionTree tree, BufStack buf)
    {
        if (buf.Length < 4)
        {
            return;
        }

        // Format detection based on first byte (verified in Ghidra: tDTree::LoadFromBlob @ 0x001a1600):
        // - exactly 0x23: "new tree" format with 5-byte header (flags(1) + nodeCount(4)), 18-byte slot actions
        // - anything else: "old" format with 4-byte header (nodeCount(4) only, no flags byte), 16-byte slot actions
        byte firstByte = buf.ReadU8(0);
        bool isNewTree = firstByte == 0x23;
        int pos;
        int nodeCount;

        if (isNewTree)
        {
            var headerBuf = buf.SubBuf("header", 0, 5);
            tree.Flags = headerBuf.ReadU8();
            nodeCount = headerBuf.ReadI32();
            pos = 5;
        }
        else
        {
            var headerBuf = buf.SubBuf("header", 0, 4);
            tree.Flags = 0;
            nodeCount = headerBuf.ReadI32();
            pos = 4;
        }

        var nodes = new List<DTreNode>(nodeCount);
        for (int i = 0; i < nodeCount && pos < buf.Length; i++)
        {
            byte nodeType = buf.ReadU8(pos);

            switch (nodeType)
            {
                case 0:
                {
                    int nodeSize = 1 + 12; // type(1) + Operand1(2)+OperatorAndParam(2)+Operand2(4)+True(2)+False(2)
                    var nodeBuf = buf.SubBuf($"node{i}_decision", pos, nodeSize);
                    nodeBuf.Skip(1); // type byte
                    var node = new DTreDecisionNode
                    {
                        Operand1 = nodeBuf.ReadU16(),
                        OperatorAndParam = nodeBuf.ReadU16(),
                        Operand2AsInt = nodeBuf.ReadI32(),
                        TrueBranchIndex = nodeBuf.ReadI16(),
                        FalseBranchIndex = nodeBuf.ReadI16()
                    };
                    nodes.Add(node);
                    pos += nodeSize;
                    break;
                }
                case 1:
                {
                    int startPos = pos;
                    // We need to parse the slot node to know its size, then create the SubBuf
                    var slotNode = ParseSlotNodeFromBuf(buf, ref pos, isNewTree);
                    var nodeBuf = buf.SubBuf($"node{i}_slot_{slotNode.Name}", startPos, pos - startPos);

                    int innerOff = 0;
                    int saEntrySize = isNewTree ? 18 : 16;

                    nodeBuf.SubBuf("type", innerOff, 1);
                    innerOff += 1;

                    int nameLen = slotNode.Name.Length + 1;
                    nodeBuf.SubBuf("name", innerOff, nameLen);
                    innerOff += nameLen;

                    nodeBuf.SubBuf($"slotActionCount={slotNode.SlotActions.Length}", innerOff, 1);
                    innerOff += 1;
                    if (slotNode.SlotActions.Length > 0)
                    {
                        nodeBuf.SubBuf($"slotActions[{slotNode.SlotActions.Length}]", innerOff, slotNode.SlotActions.Length * saEntrySize);
                        innerOff += slotNode.SlotActions.Length * saEntrySize;
                    }

                    nodeBuf.SubBuf($"actionListCount={slotNode.ActionList.Length}", innerOff, 1);
                    innerOff += 1;
                    if (slotNode.ActionList.Length > 0)
                    {
                        nodeBuf.SubBuf($"actionList[{slotNode.ActionList.Length}]", innerOff, slotNode.ActionList.Length * 6);
                        innerOff += slotNode.ActionList.Length * 6;
                    }

                    nodeBuf.SubBuf($"blockListCount={slotNode.BlockList.Length}", innerOff, 1);
                    innerOff += 1;
                    if (slotNode.BlockList.Length > 0)
                    {
                        nodeBuf.SubBuf($"blockList[{slotNode.BlockList.Length}]", innerOff, slotNode.BlockList.Length * 6);
                    }

                    nodes.Add(slotNode);
                    break;
                }
                default:
                    throw new InvalidDataException($"Unknown DTre node type: {nodeType} at offset 0x{pos:X}");
            }
        }
        tree.Nodes = nodes.ToArray();
    }

    private static DTreSlotNode ParseSlotNodeFromBuf(BufStack buf, ref int pos, bool isNewTree)
    {
        var node = new DTreSlotNode();
        pos++; // skip type byte

        // Name: read byte-by-byte until null (max 16 chars)
        var nameChars = new List<byte>();
        for (int j = 0; j < 16; j++)
        {
            byte b = buf.ReadU8(pos);
            pos++;
            if (b == 0) break;
            nameChars.Add(b);
        }
        node.Name = Encoding.ASCII.GetString(nameChars.ToArray());

        // SlotActions: 2+4+2+2+2+2+2 = 16 bytes base, +2 if isNewTree (GlobalMoveRecoveryTime)
        byte slotActionCount = buf.ReadU8(pos);
        pos++;
        node.SlotActions = new DTreSlotAction[slotActionCount];
        for (int i = 0; i < slotActionCount; i++)
        {
            var sa = new DTreSlotAction();
            sa.MoveId = buf.ReadI16(pos); pos += 2;
            sa.ChanceAsInt = buf.ReadI32(pos); pos += 4;
            sa.MinRange = buf.ReadU16(pos); pos += 2;
            sa.MaxRange = buf.ReadU16(pos); pos += 2;
            sa.FightAggression = buf.ReadU16(pos); pos += 2;
            sa.ProjectileAggression = buf.ReadU16(pos); pos += 2;
            sa.RecoveryTime = buf.ReadU16(pos); pos += 2;
            if (isNewTree)
            {
                sa.GlobalMoveRecoveryTime = buf.ReadU16(pos); pos += 2;
            }
            node.SlotActions[i] = sa;
        }

        // ActionList
        byte actionListCount = buf.ReadU8(pos);
        pos++;
        node.ActionList = new DTreAction[actionListCount];
        for (int i = 0; i < actionListCount; i++)
        {
            node.ActionList[i] = new DTreAction
            {
                MoveId = buf.ReadI16(pos),
                ChanceAsInt = buf.ReadI32(pos + 2)
            };
            pos += 6;
        }

        // BlockList
        byte blockListCount = buf.ReadU8(pos);
        pos++;
        node.BlockList = new DTreAction[blockListCount];
        for (int i = 0; i < blockListCount; i++)
        {
            node.BlockList[i] = new DTreAction
            {
                MoveId = buf.ReadI16(pos),
                ChanceAsInt = buf.ReadI32(pos + 2)
            };
            pos += 6;
        }

        return node;
    }

    public string Dump()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== DecisionTree: \"{InstanceName}\" ===");
        sb.AppendLine($"Flags: 0x{Flags:X2} ({(Flags == 0x23 ? "new tree" : "old format")})");
        sb.AppendLine($"Nodes: {Nodes.Length}");
        sb.AppendLine();

        for (int i = 0; i < Nodes.Length; i++)
        {
            sb.AppendLine($"Node[{i}]: {Nodes[i].NodeTypeName}");
            sb.Append(Nodes[i].Dump("  "));
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static string GetEvalFunctionName(int index)
    {
        if (index >= 0 && index < EvalFunctions.Length)
            return EvalFunctions[index].Name;
        return $"Unknown({index})";
    }

    public static DecisionDataType GetEvalDataType(int index)
    {
        if (index >= 0 && index < EvalFunctions.Length)
            return EvalFunctions[index].DataType;
        return DecisionDataType.Float;
    }

    public static string GetOperatorSymbol(DecisionOperator op)
    {
        int idx = (int)op;
        if (idx >= 0 && idx < OperatorSymbols.Length)
            return OperatorSymbols[idx];
        return $"?op{idx}?";
    }
}

public abstract class DTreNode
{
    public abstract byte NodeType { get; }
    public abstract string NodeTypeName { get; }
    public abstract string Dump(string indent);
}

/// Type 0: Decision node (runtime tDTreeDecisionNode, 0x18 bytes)
/// Evaluates condition via DecisionTreeData[Operand1].m_pEvalFunc(decider, target, evalParam)
/// and compares result against Operand2 using Operator. Branches to TrueBranch/FalseBranch node index.
public class DTreDecisionNode : DTreNode
{
    public override byte NodeType => 0;
    public override string NodeTypeName => "Decision";

    public ushort Operand1 { get; set; }
    public ushort OperatorAndParam { get; set; }
    public int Operand2AsInt { get; set; }
    public short TrueBranchIndex { get; set; }
    public short FalseBranchIndex { get; set; }

    public DecisionOperator Operator => (DecisionOperator)(OperatorAndParam & 0xFF);
    public byte EvalParam => (byte)(OperatorAndParam >> 8);
    public float Operand2 => BitConverter.ToSingle(BitConverter.GetBytes(Operand2AsInt), 0);

    public string EvalFunctionName => DecisionTree.GetEvalFunctionName(Operand1);
    public DecisionDataType EvalDataType => DecisionTree.GetEvalDataType(Operand1);

    public override string Dump(string indent)
    {
        var sb = new StringBuilder();
        string opSym = DecisionTree.GetOperatorSymbol(Operator);
        string funcName = EvalFunctionName;
        string operand2Str = EvalDataType switch
        {
            DecisionDataType.Float => $"{Operand2:F3}",
            DecisionDataType.Bool => Operand2AsInt != 0 ? "true" : "false",
            _ => Operand2AsInt.ToString()
        };

        sb.AppendLine($"{indent}EvalFunc: {funcName} (#{Operand1}, {EvalDataType})");
        sb.AppendLine($"{indent}Operator: {Operator} ({opSym})");
        sb.AppendLine($"{indent}EvalParam: {EvalParam}");
        sb.AppendLine($"{indent}Operand2: {operand2Str} (raw: 0x{Operand2AsInt:X8})");
        sb.AppendLine($"{indent}TrueBranch: {TrueBranchIndex}, FalseBranch: {FalseBranchIndex}");
        sb.AppendLine($"{indent}Summary: {funcName} {opSym} {operand2Str} ? goto[{TrueBranchIndex}] : goto[{FalseBranchIndex}]");
        return sb.ToString();
    }
}

/// Type 1: Slot node (runtime tDTreeSlotNode, 0x2C bytes, vtable @ 0x002ba2c0)
/// Terminal node containing weighted action lists for AI move selection.
/// SlotActions: filtered by distance/aggression/recovery, then weighted random (GetRandomSlotAction).
/// ActionList: simple weighted random selection (GetRandomSimpleAction, Chance out of 100).
/// BlockList: block/counter move list.
public class DTreSlotNode : DTreNode
{
    public override byte NodeType => 1;
    public override string NodeTypeName => "Slot";

    public string Name { get; set; } = "";
    public DTreSlotAction[] SlotActions { get; set; } = Array.Empty<DTreSlotAction>();
    public DTreAction[] ActionList { get; set; } = Array.Empty<DTreAction>();
    public DTreAction[] BlockList { get; set; } = Array.Empty<DTreAction>();

    public override string Dump(string indent)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{indent}Name: \"{Name}\"");

        if (SlotActions.Length > 0)
        {
            sb.AppendLine($"{indent}SlotActions ({SlotActions.Length}):");
            for (int i = 0; i < SlotActions.Length; i++)
            {
                var sa = SlotActions[i];
                sb.AppendLine($"{indent}  [{i}] MoveId={sa.MoveId}, Chance={sa.Chance:F1}, Range=[{sa.MinRange}-{sa.MaxRange}], FightAggr={sa.FightAggression}, ProjAggr={sa.ProjectileAggression}, Recovery={sa.RecoveryTime}, GlobalRecovery={sa.GlobalMoveRecoveryTime}");
            }
        }

        if (ActionList.Length > 0)
        {
            sb.AppendLine($"{indent}ActionList ({ActionList.Length}):");
            for (int i = 0; i < ActionList.Length; i++)
            {
                var a = ActionList[i];
                sb.AppendLine($"{indent}  [{i}] MoveId={a.MoveId}, Chance={a.Chance:F1}");
            }
        }

        if (BlockList.Length > 0)
        {
            sb.AppendLine($"{indent}BlockList ({BlockList.Length}):");
            for (int i = 0; i < BlockList.Length; i++)
            {
                var a = BlockList[i];
                sb.AppendLine($"{indent}  [{i}] MoveId={a.MoveId}, Chance={a.Chance:F1}");
            }
        }

        return sb.ToString();
    }
}

/// Slot action entry (runtime tSlotAction, 0x1C bytes)
/// Used by GetRandomSlotAction for weighted random move selection with filtering:
///   - MinRange/MaxRange: distance filter in centimeters (runtime: range_cm * 0.16 = game units)
///   - FightAggression/ProjectileAggression: minimum aggression level required (unsigned threshold)
///   - RecoveryTime: per-slot cooldown in milliseconds (runtime: ms * timeScale, stored on creature)
///   - GlobalMoveRecoveryTime: global cooldown in milliseconds (runtime: ms * 0.001 * timeScale, frame-counted)
///   - Chance: weight for random selection (float, summed across eligible actions)
public class DTreSlotAction
{
    public short MoveId { get; set; }
    public int ChanceAsInt { get; set; }
    public ushort MinRange { get; set; }
    public ushort MaxRange { get; set; }
    public ushort FightAggression { get; set; }
    public ushort ProjectileAggression { get; set; }
    public ushort RecoveryTime { get; set; }
    public ushort GlobalMoveRecoveryTime { get; set; }

    public float Chance => BitConverter.ToSingle(BitConverter.GetBytes(ChanceAsInt), 0);
}

/// Simple action entry (runtime tDTreeAction, 0x10 bytes) used in ActionList and BlockList.
/// ActionList: used by GetRandomSimpleAction — picks move by weighted random (Chance out of 100).
/// BlockList: purpose TBD (block/counter moves?).
public class DTreAction
{
    public short MoveId { get; set; }
    public int ChanceAsInt { get; set; }

    public float Chance => BitConverter.ToSingle(BitConverter.GetBytes(ChanceAsInt), 0);
}
