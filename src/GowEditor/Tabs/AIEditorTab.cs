using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Serialization;
using GowEditor.UI;
using ImGuiNET;

namespace GowEditor.Tabs;

public class AIEditorTab : IEditorTab
{
    private readonly Project _project;
    private readonly EditorConfig _config;

    public string TabName => "AI";
    public string TabIcon => "[AI]";
    public bool IsDirty => false;
    public WadFile? CurrentWad { get; private set; }

    // Entity-centric data model
    private List<AIEntity> _entities = new();
    private List<AITreeEntry> _orphanTrees = new();
    private List<AICombatEntry> _orphanCombatFiles = new();
    private List<AICombatFileSetEntry> _orphanCombatFileSets = new();
    private Dictionary<short, string> _moveIdToName = new();
    private Dictionary<int, DecisionTree> _dtreByIndex = new();
    private Dictionary<int, GowCombatFile> _combatFileByIndex = new();
    private Dictionary<int, CombatFileSetTemplate> _combatFileSetByIndex = new();

    private string _searchFilter = "";
    private object? _selectedItem; // AIEntity, AITreeEntry, AICombatEntry, AICombatFileSetEntry
    private int _selectedNodeIndex = -1;
    private int _entitySubTab = 0; // 0=Overview, 1=DecisionTree, 2=CombatMoves, 3=CombatFileSet

    public AIEditorTab(Project project, EditorConfig config)
    {
        _project = project;
        _config = config;
    }

    public void OnActivate(WadFile wad)
    {
        CurrentWad = wad;
        _selectedItem = null;
        _selectedNodeIndex = -1;
        _entitySubTab = 0;
        _searchFilter = "";

        _entities.Clear();
        _orphanTrees.Clear();
        _orphanCombatFiles.Clear();
        _orphanCombatFileSets.Clear();
        _moveIdToName.Clear();
        _dtreByIndex.Clear();
        _combatFileByIndex.Clear();
        _combatFileSetByIndex.Clear();

        // Index all TWK resources by type and template index
        var ai1ByIndex = new Dictionary<int, (GowTweak Tweak, AI1Template Template)>();
        var usedDtreIndices = new HashSet<int>();
        var usedCombatFileSetIndices = new HashSet<int>();

        foreach (var tweak in wad.GetResourcesOfType<GowTweak>())
        {
            var templateType = tweak.TemplateType;
            var templateIndex = tweak.TemplateIndex;

            if (templateType == "AI1" && templateIndex.HasValue)
            {
                foreach (var ai1 in tweak.AI1Templates)
                {
                    ai1ByIndex[templateIndex.Value] = (tweak, ai1);
                }
            }
            else if (templateType == "DTre" && templateIndex.HasValue)
            {
                foreach (var tree in tweak.DecisionTrees)
                {
                    _dtreByIndex[templateIndex.Value] = tree;
                }
            }
            else if (templateType == "CombatFileSet" && templateIndex.HasValue)
            {
                foreach (var cfs in tweak.CombatFileSets)
                {
                    _combatFileSetByIndex[templateIndex.Value] = cfs;
                }
            }
            else if (templateType == "CombatFile" && templateIndex.HasValue)
            {
                // CombatFile TWK entries don't have parsed data — the actual data is in GowCombatFile
            }

            // Collect orphan trees (DTre not linked via AI1)
            foreach (var tree in tweak.DecisionTrees)
            {
                _orphanTrees.Add(new AITreeEntry { Tweak = tweak, Tree = tree });
            }
        }

        // Index combat files by TWK index
        foreach (var combat in wad.GetResourcesOfType<GowCombatFile>())
        {
            // CombatFile resource names don't encode index directly, but we can match by path
            _orphanCombatFiles.Add(new AICombatEntry { Combat = combat });

            foreach (var move in combat.Data.Moves)
            {
                _moveIdToName[(short)move.MoveIndex] = move.AnimName ?? $"Move_{move.MoveIndex}";
            }
        }

        // Build entities from AI1 templates
        foreach (var (index, (tweak, ai1)) in ai1ByIndex)
        {
            var entity = new AIEntity
            {
                Name = ai1.InstanceName,
                AI1Resource = tweak,
                AI1 = ai1,
                TemplateIndex = index,
            };

            // Resolve decision tree
            if (_dtreByIndex.TryGetValue(ai1.DecisionTreeTemplateIndex, out var dtree))
            {
                entity.DecisionTree = dtree;
                usedDtreIndices.Add(ai1.DecisionTreeTemplateIndex);
            }

            // Resolve combat file set
            if (_combatFileSetByIndex.TryGetValue(ai1.SoldierTemplateIndex, out var cfs))
            {
                entity.CombatFileSet = cfs;
                usedCombatFileSetIndices.Add(ai1.SoldierTemplateIndex);
            }

            _entities.Add(entity);
        }

        // Remove used DTre entries from orphans
        _orphanTrees.RemoveAll(t =>
        {
            var twkIndex = t.Tweak.TemplateIndex;
            return twkIndex.HasValue && usedDtreIndices.Contains(twkIndex.Value);
        });

        // Build orphan combat file sets
        foreach (var (index, cfs) in _combatFileSetByIndex)
        {
            if (!usedCombatFileSetIndices.Contains(index))
            {
                _orphanCombatFileSets.Add(new AICombatFileSetEntry { Template = cfs, TemplateIndex = index });
            }
        }

        // Sort
        _entities.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _orphanTrees.Sort((a, b) => string.Compare(a.Tree.InstanceName, b.Tree.InstanceName, StringComparison.OrdinalIgnoreCase));
        _orphanCombatFiles.Sort((a, b) => string.Compare(a.Combat.Data.Name, b.Combat.Data.Name, StringComparison.OrdinalIgnoreCase));
    }

    public void OnDeactivate()
    {
        _entities.Clear();
        _orphanTrees.Clear();
        _orphanCombatFiles.Clear();
        _orphanCombatFileSets.Clear();
        _moveIdToName.Clear();
        _dtreByIndex.Clear();
        _combatFileByIndex.Clear();
        _combatFileSetByIndex.Clear();
        _selectedItem = null;
        _selectedNodeIndex = -1;
        CurrentWad = null;
    }

    public void OnRenderUI()
    {
        if (SplitPanel.StartFixed("aiList", _config.PanelSizes, SplitSide.Left, 300))
            RenderResourceList();
        SplitPanel.End();

        if (SplitPanel.StartFixed("aiContent", _config.PanelSizes, SplitSide.Left, 600, minSize: 200))
            RenderMiddlePanel();
        SplitPanel.End();

        if (SplitPanel.StartFill("aiInspector"))
            RenderInspector();
        SplitPanel.End();
    }

    // ───────────────────────── Left Panel ─────────────────────────

    private void RenderResourceList()
    {
        ImGui.Text("AI Resources");
        ImGui.Separator();

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##aiSearch", "Search...", ref _searchFilter, 256);
        ImGui.Separator();

        ImGui.BeginChild("AIResourceScroll");

        // AI Entities (main section)
        if (_entities.Count > 0 &&
            ImGui.CollapsingHeader($"AI Entities ({_entities.Count})###entities", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var entity in _entities)
            {
                string label = $"\"{entity.Name}\"";
                string sublabel = $"ID:{entity.AI1.ID} L:{entity.AI1.Level} HP:{entity.AI1.HitPoints}/{entity.AI1.MaxHitPoints}";

                if (!MatchesFilter(label) && !MatchesFilter(sublabel))
                    continue;

                bool selected = _selectedItem == entity;

                // Color by GoodGuy flag
                if (entity.AI1.GoodGuy)
                    ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.3f, 1.0f, 0.5f, 1.0f));

                if (ImGui.Selectable($"{label}###{entity.GetHashCode()}", selected))
                {
                    _selectedItem = entity;
                    _selectedNodeIndex = -1;
                    _entitySubTab = 0;
                }

                if (entity.AI1.GoodGuy)
                    ImGui.PopStyleColor();

                // Sub-info
                ImGui.SameLine();
                ImGui.TextDisabled(sublabel);

                if (ImGui.IsItemHovered())
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine($"Name: {entity.Name}");
                    sb.AppendLine($"ID: {entity.AI1.ID}, Level: {entity.AI1.Level}");
                    sb.AppendLine($"HP: {entity.AI1.HitPoints}/{entity.AI1.MaxHitPoints}");
                    sb.AppendLine($"Fight Radius: {entity.AI1.FightRadius}");
                    sb.AppendLine($"DTre: {(entity.DecisionTree != null ? entity.DecisionTree.InstanceName : "none")}");
                    sb.AppendLine($"CombatFileSet: {(entity.CombatFileSet != null ? entity.CombatFileSet.InstanceName : "none")}");
                    ImGui.SetTooltip(sb.ToString());
                }
            }
        }

        // Orphan Decision Trees
        if (_orphanTrees.Count > 0 &&
            ImGui.CollapsingHeader($"Decision Trees ({_orphanTrees.Count})###dtrees"))
        {
            foreach (var entry in _orphanTrees)
            {
                string label = $"{entry.Tweak.Metadata.Name} / {entry.Tree.InstanceName}";
                if (!MatchesFilter(label)) continue;

                bool selected = _selectedItem == entry;
                if (ImGui.Selectable($"{label}###{entry.GetHashCode()}", selected))
                {
                    _selectedItem = entry;
                    _selectedNodeIndex = -1;
                }
            }
        }

        // Combat Files
        if (_orphanCombatFiles.Count > 0 &&
            ImGui.CollapsingHeader($"Combat Files ({_orphanCombatFiles.Count})###cfiles"))
        {
            foreach (var entry in _orphanCombatFiles)
            {
                string label = !string.IsNullOrEmpty(entry.Combat.InternalPath)
                    ? entry.Combat.InternalPath
                    : entry.Combat.Metadata.Name;
                if (!MatchesFilter(label)) continue;

                bool selected = _selectedItem == entry;
                if (ImGui.Selectable($"{label}###{entry.GetHashCode()}", selected))
                {
                    _selectedItem = entry;
                    _selectedNodeIndex = -1;
                }
            }
        }

        // CombatFileSets
        if (_orphanCombatFileSets.Count > 0 &&
            ImGui.CollapsingHeader($"Combat File Sets ({_orphanCombatFileSets.Count})###cfsets"))
        {
            foreach (var entry in _orphanCombatFileSets)
            {
                string label = $"#{entry.TemplateIndex}: {entry.Template.InstanceName}";
                if (!MatchesFilter(label)) continue;

                bool selected = _selectedItem == entry;
                if (ImGui.Selectable($"{label}###{entry.GetHashCode()}", selected))
                {
                    _selectedItem = entry;
                    _selectedNodeIndex = -1;
                }
            }
        }

        ImGui.EndChild();
    }

    private bool MatchesFilter(string text)
    {
        return string.IsNullOrEmpty(_searchFilter) ||
               text.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase);
    }

    // ───────────────────────── Middle Panel ─────────────────────────

    private void RenderMiddlePanel()
    {
        if (_selectedItem is AIEntity entity)
        {
            RenderEntityView(entity);
        }
        else if (_selectedItem is AITreeEntry treeEntry)
        {
            RenderDecisionTree(treeEntry.Tree);
        }
        else if (_selectedItem is AICombatEntry combatEntry)
        {
            RenderCombatMoveTable(combatEntry.Combat);
        }
        else if (_selectedItem is AICombatFileSetEntry cfsEntry)
        {
            RenderCombatFileSetView(cfsEntry.Template);
        }
        else
        {
            ImGui.TextDisabled("Select a resource from the left panel");
        }
    }

    private void RenderEntityView(AIEntity entity)
    {
        ImGui.Text($"AI Entity: \"{entity.Name}\"");
        ImGui.TextDisabled($"TWK index: {entity.TemplateIndex}  Resource: {entity.AI1Resource.Metadata.Name}");
        ImGui.Separator();

        if (ImGui.BeginTabBar("EntityTabs"))
        {
            if (ImGui.BeginTabItem("Overview"))
            {
                _entitySubTab = 0;
                ImGui.BeginChild("EntityOverview");
                RenderEntityOverview(entity);
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            bool hasDTre = entity.DecisionTree != null;
            if (hasDTre && ImGui.BeginTabItem($"Decision Tree ({entity.DecisionTree!.Nodes.Length} nodes)"))
            {
                _entitySubTab = 1;
                RenderDecisionTree(entity.DecisionTree);
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Combat Moves"))
            {
                _entitySubTab = 2;
                RenderEntityCombatMoves(entity);
                ImGui.EndTabItem();
            }

            if (entity.CombatFileSet != null && ImGui.BeginTabItem("CombatFileSet"))
            {
                _entitySubTab = 3;
                RenderCombatFileSetView(entity.CombatFileSet);
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
    }

    private void RenderEntityOverview(AIEntity entity)
    {
        var ai = entity.AI1;

        if (ImGui.CollapsingHeader("Identity & Stats", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderField("Name", ai.InstanceName);
            RenderField("ID", ai.ID.ToString());
            RenderField("Level", ai.Level.ToString());
            RenderField("HitPoints", $"{ai.HitPoints} / {ai.MaxHitPoints}");
            RenderField("Damage Multiplier", $"{ai.DamageMultiplier:F2}");
            if (ai.GoodGuy) RenderFieldColored("Alignment", "Ally (GoodGuy)", 0.3f, 1f, 0.5f);
            else RenderField("Alignment", "Enemy");
            RenderField("Scale", $"{ai.ScaleCenter:F1} +/- {ai.ScaleRange:F1}");
        }

        if (ImGui.CollapsingHeader("Combat", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderField("AI Mode", ai.AIMode.ToString());
            RenderField("Fight Radius", ai.FightRadius.ToString());
            if (ai.HasSecondRadius)
                RenderField("Second Fight Radius", ai.SecondFightRadius.ToString());
            RenderField("Block", $"{ai.Block:F2}");
            RenderField("Projectile Block", $"{ai.ProjectileBlock:F2}");
            RenderField("First Contact Move", FormatMoveRef(ai.FirstContactMove));
            RenderField("Search Move", FormatMoveRef(ai.SearchMove));
            RenderField("World Idle Move", FormatMoveRef(ai.WorldIdleMove));
            RenderField("Timed Retaliate Move", FormatMoveRef(ai.TimedRetaliateMove));
        }

        if (ImGui.CollapsingHeader("Perception & Radii", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderField("Alert Radius", $"{ai.AlertRadius:F1}");
            RenderField("Visual Radius", $"{ai.VisualRadius:F1}");
            RenderField("Visual Degree", $"{ai.VisualDegree:F1}");
            RenderField("Prox Radius", $"{ai.ProxRadius:F1}");
            RenderField("Cull Radius", $"{ai.CullRadius:F1}");
            RenderField("Safe Zone Radius", $"{ai.SafeZoneRadius:F1}");
        }

        if (ImGui.CollapsingHeader("Movement"))
        {
            RenderField("Wander Speed", $"{ai.WanderSpeed:F1}");
            RenderField("Chase Speed", $"{ai.ChaseSpeed:F1}");
            RenderField("Toward Mult", ai.TowardMult.ToString());
            RenderField("Away Mult", ai.AwayMult.ToString());
            RenderField("Flight Height", $"{ai.FlightHeight:F1}");
        }

        if (ImGui.CollapsingHeader("Capabilities"))
        {
            RenderCapabilities(ai);
        }

        if (ImGui.CollapsingHeader("Timing"))
        {
            RenderField("Pause Time", ai.PauseTime.ToString());
            RenderField("Anticipate Jump Time", ai.AnticipateJumpTime.ToString());
            RenderField("Frames Till Lost", ai.FramesTillLost.ToString());
            RenderField("Family Distract Time", $"{ai.FamilyDistractTime:F2}");
            RenderField("Auto Smash Time", ai.AutoSmashTime.ToString());
            RenderField("Inside Square Time", ai.InsideSquareTime.ToString());
            RenderField("Force Action Time", ai.ForceActionTime.ToString());
            RenderField("Pass Frc Act Time", ai.PassFrcActTime.ToString());
        }

        if (ImGui.CollapsingHeader("Flags"))
        {
            RenderBoolField("SwitchView", ai.SwitchView);
            RenderBoolField("Don't Reaquire", ai.DontReaquire);
            RenderBoolField("Ignore AI Block", ai.IgnoreAIBlock);
            RenderBoolField("Show Health Meter", ai.ShowHealthMeter);
            RenderBoolField("Get Stuck", ai.GetStuck);
            RenderBoolField("Ignore Hits", ai.IgnoreHits);
            RenderBoolField("Has Grid", ai.HasGrid);
            RenderBoolField("Initial Underwater", ai.InitialUnderwater);
            RenderBoolField("Omnipotent", ai.Omnipotent);
            RenderBoolField("No Turn Damp Cancel", ai.NoTurnDampCancel);
        }

        if (ImGui.CollapsingHeader("Cross-References"))
        {
            RenderField("SoldierTemplate", $"#{ai.SoldierTemplateIndex}");
            RenderField("DecisionTreeTemplate", $"#{ai.DecisionTreeTemplateIndex}");
            RenderField("Block Modifier Tweaks", $"#{ai.BlockModifierTweaksIndex}");
            if (entity.DecisionTree != null)
                RenderField("  -> DTre", $"\"{entity.DecisionTree.InstanceName}\" ({entity.DecisionTree.Nodes.Length} nodes)");
            if (entity.CombatFileSet != null)
                RenderField("  -> CombatFileSet", $"\"{entity.CombatFileSet.InstanceName}\"");
        }

        if (ImGui.CollapsingHeader("Circle Prompt"))
        {
            for (int i = 0; i < 6; i++)
            {
                string name = i == 0 ? "Circle Health Threshold" : $"Circle Health Threshold {i}";
                RenderField(name, ai.CircleHealthThresholds[i].ToString());
            }
            RenderField("Circle Scale", $"{ai.CircleScale:F2}");
            RenderField("Circle Offset", $"({ai.CircleXOffset:F1}, {ai.CircleYOffset:F1}, {ai.CircleZOffset:F1})");
        }
    }

    private void RenderCapabilities(AI1Template ai)
    {
        var caps = new (string Name, bool Value)[]
        {
            ("Climb", ai.Climb), ("Balance", ai.Balance), ("Fly", ai.Fly),
            ("Swim", ai.Swim), ("Dive", ai.Dive), ("DiveDash", ai.DiveDash),
            ("Jump", ai.Jump), ("DblJmp", ai.DblJmp), ("Rope", ai.Rope),
            ("Pole", ai.Pole), ("Zipline", ai.Zipline), ("BiPinnedRope", ai.BiPinnedRope),
            ("LadderSlide", ai.LadderSlide), ("RopeSlide", ai.RopeSlide),
            ("InteractiveObjects", ai.InteractiveObjects), ("WallPullup", ai.WallPullup),
            ("DiveIntoWater", ai.DiveIntoWater), ("Lean Turns", ai.LeanTurns),
        };

        int col = 0;
        foreach (var (name, value) in caps)
        {
            if (col > 0 && col % 4 != 0) ImGui.SameLine(0, 20);

            if (value)
                ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1.0f, 0.5f, 1.0f), $"[+] {name}");
            else
                ImGui.TextDisabled($"[-] {name}");

            col++;
        }
    }

    private string FormatMoveRef(short moveIndex)
    {
        if (moveIndex < 0) return "none (-1)";
        if (_moveIdToName.TryGetValue(moveIndex, out var name))
            return $"{moveIndex} ({name})";
        return moveIndex.ToString();
    }

    private static void RenderField(string label, string value)
    {
        ImGui.Text($"{label}:");
        ImGui.SameLine(200);
        ImGui.Text(value);
    }

    private static void RenderFieldColored(string label, string value, float r, float g, float b)
    {
        ImGui.Text($"{label}:");
        ImGui.SameLine(200);
        ImGui.TextColored(new System.Numerics.Vector4(r, g, b, 1.0f), value);
    }

    private static void RenderBoolField(string label, bool value)
    {
        ImGui.Text($"{label}:");
        ImGui.SameLine(200);
        if (value)
            ImGui.TextColored(new System.Numerics.Vector4(0.3f, 1.0f, 0.5f, 1.0f), "Yes");
        else
            ImGui.TextDisabled("No");
    }

    private void RenderEntityCombatMoves(AIEntity entity)
    {
        // Find combat files linked to this entity via CombatFileSet
        if (entity.CombatFileSet != null)
        {
            ImGui.TextDisabled($"CombatFileSet: \"{entity.CombatFileSet.InstanceName}\"");
            ImGui.Separator();
        }

        // Show all combat files from the WAD (they're shared)
        if (_orphanCombatFiles.Count == 0)
        {
            ImGui.TextDisabled("No combat files in this WAD");
            return;
        }

        // If there's only one, show it directly; otherwise let user pick
        if (_orphanCombatFiles.Count == 1)
        {
            RenderCombatMoveTable(_orphanCombatFiles[0].Combat);
        }
        else
        {
            if (ImGui.BeginTabBar("CombatFileTabs"))
            {
                foreach (var entry in _orphanCombatFiles)
                {
                    string tabName = !string.IsNullOrEmpty(entry.Combat.InternalPath)
                        ? entry.Combat.InternalPath
                        : entry.Combat.Metadata.Name;

                    if (ImGui.BeginTabItem($"{tabName}###{entry.GetHashCode()}"))
                    {
                        RenderCombatMoveTable(entry.Combat);
                        ImGui.EndTabItem();
                    }
                }
                ImGui.EndTabBar();
            }
        }
    }

    private void RenderCombatFileSetView(CombatFileSetTemplate cfs)
    {
        ImGui.Text($"CombatFileSet: \"{cfs.InstanceName}\"");
        ImGui.Separator();

        ImGui.BeginChild("CfsView");

        if (ImGui.CollapsingHeader("Properties", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderField("ID", cfs.ID.ToString());
            RenderField("Reticle Scale", $"{cfs.ReticleScale:F2}");
            RenderField("Reticle Y Offset", $"{cfs.ReticleYOffset:F2}");
            RenderField("Target Weight", $"{cfs.TargetWeight:F2}");
            RenderField("Physics", cfs.Physics.ToString());
        }

        if (ImGui.CollapsingHeader("Impulse Scales", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderField("Away", $"{cfs.ImpulseAwayScale:F2}");
            RenderField("Up", $"{cfs.ImpulseUpScale:F2}");
            RenderField("Right", $"{cfs.ImpulseRightScale:F2}");
        }

        if (ImGui.CollapsingHeader("Flags", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderBoolField("No Aiming", cfs.NoAiming);
            RenderBoolField("Invulnerable", cfs.Invulnerable);
            RenderBoolField("Trail Left", cfs.TrailLeft);
            RenderBoolField("Trail Right", cfs.TrailRight);
            RenderBoolField("Friendly Fire", cfs.FriendlyFire);
        }

        if (ImGui.CollapsingHeader("Combat File References", ImGuiTreeNodeFlags.DefaultOpen))
        {
            for (int i = 0; i < 8; i++)
            {
                short fileIdx = cfs.FileIndices[i];
                if (fileIdx >= 0)
                    RenderField($"File {i}", $"#{fileIdx}");
                else
                    RenderField($"File {i}", "none (-1)");
            }
        }

        if (ImGui.CollapsingHeader("Circle"))
        {
            RenderField("Circle Health Threshold", cfs.CircleHealthThreshold.ToString());
            RenderField("Circle Scale", $"{cfs.CircleScale:F2}");
            RenderField("Circle Offset", $"({cfs.CircleXOffset:F1}, {cfs.CircleYOffset:F1}, {cfs.CircleZOffset:F1})");
        }

        ImGui.EndChild();
    }

    // ───────────────────────── Decision Tree Visualization ─────────────────────────

    private void RenderDecisionTree(DecisionTree tree)
    {
        ImGui.Text($"Decision Tree: \"{tree.InstanceName}\"");
        ImGui.TextDisabled($"Nodes: {tree.Nodes.Length}  Flags: 0x{tree.Flags:X2}");
        ImGui.Separator();

        ImGui.BeginChild("TreeView");

        if (tree.Nodes.Length > 0)
        {
            RenderTreeNode(tree, 0, 0);
        }
        else
        {
            ImGui.TextDisabled("Empty tree");
        }

        ImGui.EndChild();
    }

    private void RenderTreeNode(DecisionTree tree, int nodeIndex, int depth)
    {
        if (nodeIndex < 0 || nodeIndex >= tree.Nodes.Length)
        {
            ImGui.TextColored(new System.Numerics.Vector4(1, 0.3f, 0.3f, 1), $"[Invalid index: {nodeIndex}]");
            return;
        }

        if (depth > 50)
        {
            ImGui.TextColored(new System.Numerics.Vector4(1, 0.3f, 0.3f, 1), "[Max depth exceeded]");
            return;
        }

        var node = tree.Nodes[nodeIndex];

        if (node is DTreDecisionNode decision)
        {
            string opSym = DecisionTree.GetOperatorSymbol(decision.Operator);
            string operand2Str = FormatOperand2(decision);
            string label = $"[{nodeIndex}] {decision.EvalFunctionName} {opSym} {operand2Str} ?";

            bool selected = _selectedNodeIndex == nodeIndex;
            var flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.OpenOnArrow;
            if (selected) flags |= ImGuiTreeNodeFlags.Selected;
            if (depth == 0) flags |= ImGuiTreeNodeFlags.DefaultOpen;

            ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.6f, 0.8f, 1.0f, 1.0f));
            bool open = ImGui.TreeNodeEx($"{label}###node{nodeIndex}", flags);
            ImGui.PopStyleColor();

            if (ImGui.IsItemClicked())
                _selectedNodeIndex = nodeIndex;

            if (open)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(0.3f, 1.0f, 0.3f, 1.0f));
                ImGui.Text("T:");
                ImGui.PopStyleColor();
                ImGui.SameLine();
                RenderTreeNode(tree, decision.TrueBranchIndex, depth + 1);

                ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1.0f, 0.3f, 0.3f, 1.0f));
                ImGui.Text("F:");
                ImGui.PopStyleColor();
                ImGui.SameLine();
                RenderTreeNode(tree, decision.FalseBranchIndex, depth + 1);

                ImGui.TreePop();
            }
        }
        else if (node is DTreSlotNode slot)
        {
            string label = $"[{nodeIndex}] Slot: \"{slot.Name}\"  ({slot.SlotActions.Length} actions)";

            bool selected = _selectedNodeIndex == nodeIndex;
            var flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.OpenOnArrow;
            if (selected) flags |= ImGuiTreeNodeFlags.Selected;
            if (!slot.SlotActions.Any() && !slot.ActionList.Any() && !slot.BlockList.Any())
                flags |= ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen;

            ImGui.PushStyleColor(ImGuiCol.Text, new System.Numerics.Vector4(1.0f, 0.75f, 0.3f, 1.0f));
            bool isLeaf = (flags & ImGuiTreeNodeFlags.Leaf) != 0;
            bool open = ImGui.TreeNodeEx($"{label}###node{nodeIndex}", flags);
            ImGui.PopStyleColor();

            if (ImGui.IsItemClicked())
                _selectedNodeIndex = nodeIndex;

            if (open && !isLeaf)
            {
                RenderSlotActionTable(slot);
                ImGui.TreePop();
            }
        }
    }

    private void RenderSlotActionTable(DTreSlotNode slot)
    {
        if (slot.SlotActions.Length > 0 &&
            ImGui.BeginTable("##slotActions", 8, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("MoveId");
            ImGui.TableSetupColumn("Name");
            ImGui.TableSetupColumn("Chance");
            ImGui.TableSetupColumn("Range");
            ImGui.TableSetupColumn("FightAggr");
            ImGui.TableSetupColumn("ProjAggr");
            ImGui.TableSetupColumn("Recovery");
            ImGui.TableSetupColumn("GlblRecov");
            ImGui.TableHeadersRow();

            foreach (var sa in slot.SlotActions)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text($"{sa.MoveId}");
                ImGui.TableNextColumn();
                if (_moveIdToName.TryGetValue(sa.MoveId, out var name))
                    ImGui.Text(name);
                else
                    ImGui.TextDisabled("-");
                ImGui.TableNextColumn(); ImGui.Text($"{sa.Chance:F1}");
                ImGui.TableNextColumn(); ImGui.Text($"{sa.MinRange}-{sa.MaxRange}");
                ImGui.TableNextColumn(); ImGui.Text($"{sa.FightAggression}");
                ImGui.TableNextColumn(); ImGui.Text($"{sa.ProjectileAggression}");
                ImGui.TableNextColumn(); ImGui.Text($"{sa.RecoveryTime}");
                ImGui.TableNextColumn(); ImGui.Text($"{sa.GlobalMoveRecoveryTime}");
            }
            ImGui.EndTable();
        }
    }

    // ───────────────────────── Combat Move Table ─────────────────────────

    private void RenderCombatMoveTable(GowCombatFile combat)
    {
        ImGui.Text($"Combat File: {combat.InternalPath}");
        ImGui.TextDisabled($"Moves: {combat.Data.Moves.Count}  Branches: {combat.Data.Branches.Count}  Actions: {combat.Data.Actions.Count}  Collisions: {combat.Data.Collisions.Count}");

        if (combat.Data.ParseWarnings.Count > 0)
            ImGui.TextColored(new System.Numerics.Vector4(1, 0.7f, 0.3f, 1), $"Warnings: {combat.Data.ParseWarnings.Count}");

        ImGui.Separator();

        ImGui.BeginChild("MoveTable");

        if (ImGui.BeginTable("##moves", 7,
            ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable |
            ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Idx", ImGuiTableColumnFlags.WidthFixed, 40);
            ImGui.TableSetupColumn("MoveIdx", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("AnimName", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Flags", ImGuiTableColumnFlags.WidthFixed, 50);
            ImGui.TableSetupColumn("Branches", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("Actions", ImGuiTableColumnFlags.WidthFixed, 55);
            ImGui.TableSetupColumn("Collisions", ImGuiTableColumnFlags.WidthFixed, 65);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();

            for (int i = 0; i < combat.Data.Moves.Count; i++)
            {
                var move = combat.Data.Moves[i];
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                bool selected = _selectedNodeIndex == i &&
                    (_selectedItem is AICombatEntry || (_selectedItem is AIEntity && _entitySubTab == 2));
                if (ImGui.Selectable($"{i}###move{i}", selected, ImGuiSelectableFlags.SpanAllColumns))
                    _selectedNodeIndex = i;
                ImGui.TableNextColumn(); ImGui.Text($"{move.MoveIndex}");
                ImGui.TableNextColumn();
                if (!string.IsNullOrEmpty(move.AnimName))
                    ImGui.Text(move.AnimName);
                else
                    ImGui.TextDisabled($"0x{move.AnimHash:X8}");
                ImGui.TableNextColumn(); ImGui.Text($"0x{move.Flags:X4}");
                ImGui.TableNextColumn(); ImGui.Text($"{move.BranchCount}");
                ImGui.TableNextColumn(); ImGui.Text($"{move.ActionCount}");
                ImGui.TableNextColumn(); ImGui.Text($"{move.CollisionCount}");
            }

            ImGui.EndTable();
        }

        ImGui.EndChild();
    }

    // ───────────────────────── Right Panel — Inspector ─────────────────────────

    private void RenderInspector()
    {
        ImGui.Text("Inspector");
        ImGui.Separator();

        // Entity selected with DTre sub-tab and a node selected
        if (_selectedItem is AIEntity entity)
        {
            if (_entitySubTab == 1 && entity.DecisionTree != null &&
                _selectedNodeIndex >= 0 && _selectedNodeIndex < entity.DecisionTree.Nodes.Length)
            {
                RenderNodeInspector(entity.DecisionTree.Nodes[_selectedNodeIndex]);
            }
            else if (_entitySubTab == 2 && _selectedNodeIndex >= 0)
            {
                RenderMoveInspectorForEntity(entity);
            }
            else if (_entitySubTab == 0)
            {
                ImGui.TextDisabled($"Entity: \"{entity.Name}\"");
                ImGui.TextDisabled($"All fields shown in the overview panel");
            }
            else
            {
                ImGui.TextDisabled("Select a node or move to inspect");
            }
            return;
        }

        if (_selectedItem is AITreeEntry treeEntry)
        {
            if (_selectedNodeIndex >= 0 && _selectedNodeIndex < treeEntry.Tree.Nodes.Length)
            {
                RenderNodeInspector(treeEntry.Tree.Nodes[_selectedNodeIndex]);
            }
            else
            {
                ImGui.TextDisabled($"Tree: {treeEntry.Tree.InstanceName}");
                ImGui.TextDisabled($"Nodes: {treeEntry.Tree.Nodes.Length}");
                ImGui.Spacing();
                ImGui.TextDisabled("Click a node in the tree to inspect it");
            }
            return;
        }

        if (_selectedItem is AICombatEntry combatEntry &&
            _selectedNodeIndex >= 0 && _selectedNodeIndex < combatEntry.Combat.Data.Moves.Count)
        {
            RenderMoveInspector(combatEntry.Combat.Data.Moves[_selectedNodeIndex]);
            return;
        }

        if (_selectedItem is AICombatEntry ce2)
        {
            ImGui.TextDisabled($"Combat: {ce2.Combat.InternalPath}");
            ImGui.TextDisabled($"Moves: {ce2.Combat.Data.Moves.Count}");
            ImGui.Spacing();
            ImGui.TextDisabled("Click a move to inspect it");
            return;
        }

        ImGui.TextDisabled("Select an item to inspect");
    }

    private void RenderNodeInspector(DTreNode node)
    {
        if (node is DTreDecisionNode decision)
            RenderDecisionInspector(decision);
        else if (node is DTreSlotNode slot)
            RenderSlotInspector(slot);
    }

    private void RenderMoveInspectorForEntity(AIEntity entity)
    {
        // Find the combat file that contains the selected move index
        foreach (var entry in _orphanCombatFiles)
        {
            if (_selectedNodeIndex >= 0 && _selectedNodeIndex < entry.Combat.Data.Moves.Count)
            {
                RenderMoveInspector(entry.Combat.Data.Moves[_selectedNodeIndex]);
                return;
            }
        }
        ImGui.TextDisabled("Select a move to inspect");
    }

    private void RenderDecisionInspector(DTreDecisionNode decision)
    {
        ImGui.Text($"Decision Node [{_selectedNodeIndex}]");
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Condition", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Text($"EvalFunction: {decision.EvalFunctionName} (#{decision.Operand1})");
            ImGui.Text($"DataType: {decision.EvalDataType}");
            ImGui.Text($"Operator: {DecisionTree.GetOperatorSymbol(decision.Operator)} ({decision.Operator})");
            ImGui.Text($"EvalParam: {decision.EvalParam}");

            string operand2Str = FormatOperand2(decision);
            ImGui.Text($"Operand2: {operand2Str}");
            ImGui.TextDisabled($"  (raw: 0x{decision.Operand2AsInt:X8})");
        }

        if (ImGui.CollapsingHeader("Branches", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Text($"True -> Node[{decision.TrueBranchIndex}]");
            ImGui.Text($"False -> Node[{decision.FalseBranchIndex}]");
        }

        ImGui.Separator();
        string summary = $"{decision.EvalFunctionName} {DecisionTree.GetOperatorSymbol(decision.Operator)} {FormatOperand2(decision)}";
        ImGui.TextWrapped($"Summary: {summary} ? [{decision.TrueBranchIndex}] : [{decision.FalseBranchIndex}]");
    }

    private void RenderSlotInspector(DTreSlotNode slot)
    {
        ImGui.Text($"Slot Node [{_selectedNodeIndex}]");
        ImGui.TextDisabled($"Name: \"{slot.Name}\"");
        ImGui.Separator();

        if (slot.SlotActions.Length > 0 && ImGui.CollapsingHeader($"Slot Actions ({slot.SlotActions.Length})###sa", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("##saInsp", 9, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableSetupColumn("MoveId");
                ImGui.TableSetupColumn("Name");
                ImGui.TableSetupColumn("Chance");
                ImGui.TableSetupColumn("Min(cm)");
                ImGui.TableSetupColumn("Max(cm)");
                ImGui.TableSetupColumn("FightAggr");
                ImGui.TableSetupColumn("ProjAggr");
                ImGui.TableSetupColumn("Recov(ms)");
                ImGui.TableSetupColumn("GRecov(ms)");
                ImGui.TableHeadersRow();

                foreach (var sa in slot.SlotActions)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.MoveId}");
                    ImGui.TableNextColumn();
                    if (_moveIdToName.TryGetValue(sa.MoveId, out var name))
                        ImGui.Text(name);
                    else
                        ImGui.TextDisabled("-");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.Chance:F1}");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.MinRange}");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.MaxRange}");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.FightAggression}");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.ProjectileAggression}");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.RecoveryTime}");
                    ImGui.TableNextColumn(); ImGui.Text($"{sa.GlobalMoveRecoveryTime}");
                }
                ImGui.EndTable();
            }
        }

        if (slot.ActionList.Length > 0 && ImGui.CollapsingHeader($"Action List ({slot.ActionList.Length})###al", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderActionListTable("##alInsp", slot.ActionList);
        }

        if (slot.BlockList.Length > 0 && ImGui.CollapsingHeader($"Block List ({slot.BlockList.Length})###bl", ImGuiTreeNodeFlags.DefaultOpen))
        {
            RenderActionListTable("##blInsp", slot.BlockList);
        }
    }

    private void RenderActionListTable(string id, DTreAction[] actions)
    {
        if (ImGui.BeginTable(id, 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("MoveId");
            ImGui.TableSetupColumn("Name");
            ImGui.TableSetupColumn("Chance");
            ImGui.TableHeadersRow();

            foreach (var a in actions)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text($"{a.MoveId}");
                ImGui.TableNextColumn();
                if (_moveIdToName.TryGetValue(a.MoveId, out var name))
                    ImGui.Text(name);
                else
                    ImGui.TextDisabled("-");
                ImGui.TableNextColumn(); ImGui.Text($"{a.Chance:F1}");
            }
            ImGui.EndTable();
        }
    }

    private void RenderMoveInspector(CombatMove move)
    {
        ImGui.Text($"Move [{move.Index}]");
        ImGui.Separator();

        if (ImGui.CollapsingHeader("Properties", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.Text($"MoveIndex: {move.MoveIndex}");
            if (!string.IsNullOrEmpty(move.AnimName))
                ImGui.Text($"AnimName: {move.AnimName}");
            ImGui.Text($"AnimHash: 0x{move.AnimHash:X8}");
            ImGui.Text($"PlaybackSpeed: {move.PlaybackSpeedFloat:F4}");
            ImGui.Text($"Flags: 0x{move.Flags:X4}");
            if (move.IsPairedMove)
                ImGui.TextColored(new System.Numerics.Vector4(1, 0.8f, 0.3f, 1), "  Paired Move");
            ImGui.Text($"Unknown: 0x{move.Unknown10:X2} 0x{move.Unknown11:X2} 0x{move.Unknown12:X2} 0x{move.Unknown13:X2} 0x{move.Unknown17:X2}");
        }

        if (move.Actions.Count > 0 && ImGui.CollapsingHeader($"Actions ({move.Actions.Count})###moveAct", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("##moveActions", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableSetupColumn("Type");
                ImGui.TableSetupColumn("Resource");
                ImGui.TableSetupColumn("OnTime");
                ImGui.TableSetupColumn("OffTime");
                ImGui.TableSetupColumn("Condition");
                ImGui.TableHeadersRow();

                foreach (var action in move.Actions)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text(action.ActionTypeName);
                    ImGui.TableNextColumn();
                    if (!string.IsNullOrEmpty(action.ResourceName))
                        ImGui.Text(action.ResourceName);
                    else if (action.ResourceHash != 0)
                        ImGui.TextDisabled($"0x{action.ResourceHash:X8}");
                    else
                        ImGui.TextDisabled("-");
                    ImGui.TableNextColumn(); ImGui.Text($"{action.OnTime:F3}");
                    ImGui.TableNextColumn(); ImGui.Text($"{action.OffTime:F3}");
                    ImGui.TableNextColumn(); ImGui.Text(action.ConditionTypeName);
                }
                ImGui.EndTable();
            }
        }

        if (move.Collisions.Count > 0 && ImGui.CollapsingHeader($"Collisions ({move.Collisions.Count})###moveColl", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("##moveColls", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableSetupColumn("Type");
                ImGui.TableSetupColumn("Idx");
                ImGui.TableSetupColumn("OnTime");
                ImGui.TableSetupColumn("OffTime");
                ImGui.TableSetupColumn("Flags");
                ImGui.TableHeadersRow();

                foreach (var coll in move.Collisions)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.Text($"{coll.CollisionType}");
                    ImGui.TableNextColumn(); ImGui.Text($"{coll.CollisionIdx}");
                    ImGui.TableNextColumn(); ImGui.Text($"{coll.OnTime:F3}");
                    ImGui.TableNextColumn(); ImGui.Text($"{coll.OffTime:F3}");
                    ImGui.TableNextColumn(); ImGui.Text($"0x{coll.Flags:X4}");
                }
                ImGui.EndTable();
            }
        }
    }

    private static string FormatOperand2(DTreDecisionNode decision)
    {
        return decision.EvalDataType switch
        {
            DecisionDataType.Float => $"{decision.Operand2:F3}",
            DecisionDataType.Bool => decision.Operand2AsInt != 0 ? "true" : "false",
            DecisionDataType.Enum => decision.Operand2AsInt.ToString(),
            DecisionDataType.Int => decision.Operand2AsInt.ToString(),
            _ => $"0x{decision.Operand2AsInt:X8}"
        };
    }

    public void OnUpdate(float deltaTime) { }
    public void OnKeyboardInput(ImGuiKey key, bool isPressed) { }
    public bool CanClose() => true;

    public void Dispose()
    {
        OnDeactivate();
        GC.SuppressFinalize(this);
    }
}

class AIEntity
{
    public string Name { get; set; } = "";
    public GowTweak AI1Resource { get; set; } = null!;
    public AI1Template AI1 { get; set; } = null!;
    public int TemplateIndex { get; set; }
    public DecisionTree? DecisionTree { get; set; }
    public CombatFileSetTemplate? CombatFileSet { get; set; }
}

class AITreeEntry
{
    public GowTweak Tweak { get; set; } = null!;
    public DecisionTree Tree { get; set; } = null!;
}

class AICombatEntry
{
    public GowCombatFile Combat { get; set; } = null!;
}

class AICombatFileSetEntry
{
    public CombatFileSetTemplate Template { get; set; } = null!;
    public int TemplateIndex { get; set; }
}
