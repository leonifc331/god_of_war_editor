using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.UI;
using ImGuiNET;
using System.Numerics;

namespace GowEditor.Tabs;

/// Editor tab for viewing and editing sound banks in a WAD.
/// Full-panel mode - no 3D viewport, displays sound commands and samples.
public class SoundBankEditorTab : EditorTabBase
{
    public override string TabName => "Sounds";
    public override string TabIcon => "[S]";

    private List<GowSoundBank> _soundBanks = new();
    private GowSoundBank? _selectedSoundBank;
    private string _searchFilter = "";

    private int _selectedSoundIndex = -1;
    private int _selectedCommandIndex = -1;
    private SbkSampleRef? _selectedSample;

    private bool _showHex = true;

    private HashSet<int> _highlightedCommands = new();
    private Vector4 _highlightColor = new Vector4(0.3f, 0.5f, 0.7f, 0.3f);

    public SoundBankEditorTab(Project project, EditorConfig config) : base(project, config)
    {
    }

    protected override void OnWadActivated(WadFile wad)
    {
        _soundBanks = wad.GetResourcesOfType<GowSoundBank>().ToList();
        _selectedSoundBank = null;
        _searchFilter = "";
        _selectedSoundIndex = -1;
        _selectedCommandIndex = -1;
        _selectedSample = null;
        _highlightedCommands.Clear();
    }

    protected override void OnWadDeactivated(WadFile wad)
    {
        _soundBanks.Clear();
        _selectedSoundBank = null;
        _selectedSoundIndex = -1;
        _selectedCommandIndex = -1;
        _selectedSample = null;
        _highlightedCommands.Clear();
    }

    public void SelectSoundBank(GowSoundBank soundBank)
    {
        if (_selectedSoundBank == soundBank) return;

        _selectedSoundBank = soundBank;
        _selectedSoundIndex = -1;
        _selectedCommandIndex = -1;
        _selectedSample = null;
        _highlightedCommands.Clear();
    }

    public override void OnRenderUI()
    {
        if (SplitPanel.StartFixed("sbkBankList", Config.PanelSizes, SplitSide.Left, 200))
            RenderSoundBankList();
        SplitPanel.End();

        if (SplitPanel.StartFill("sbkContent"))
            RenderSoundBankContent();
        SplitPanel.End();
    }

    private void RenderSoundBankList()
    {
        ResourceListPanel.Render(
            "Sound Banks", "soundBank", _soundBanks, _selectedSoundBank,
            ref _searchFilter,
            s => s.Metadata.Name,
            customRenderer: (soundBank, isSelected) =>
            {
                string formatIcon = soundBank.IsVagFormat ? "[V]" : "[B]";
                if (ImGui.Selectable($"{formatIcon} {soundBank.Metadata.Name}", isSelected))
                    SelectSoundBank(soundBank);
            },
            getTooltip: s => $"Format: {(s.IsVagFormat ? "VAG (external)" : "SBLK")}\nSounds: {s.Bank?.BankSounds.Length ?? 0}");
    }

    private void RenderSoundBankContent()
    {
        if (_selectedSoundBank == null)
        {
            ImGui.TextDisabled("Select a sound bank to view");
            return;
        }

        RenderHeader();
        ImGui.Separator();
        RenderToolbar();
        ImGui.Separator();

        if (SplitPanel.StartFixed("sbkSoundList", Config.PanelSizes, SplitSide.Left, 300, minSize: 150))
            RenderSoundList();
        SplitPanel.End();

        if (SplitPanel.StartFill("sbkCommands"))
            RenderCommandsPanel();
        SplitPanel.End();
    }

    private void RenderHeader()
    {
        ImGui.Text($"Sound Bank: {_selectedSoundBank?.Metadata.Name ?? "Unknown"}");

        if (_selectedSoundBank != null)
        {
            ImGui.SameLine();
            var magicStr = _selectedSoundBank.Magic switch
            {
                GowSoundBank.SBK_SBLK_MAGIC => "SBLK",
                GowSoundBank.SBK_VAG_MAGIC => "VAG",
                GowSoundBank.GOW2_SBP_MAGIC => "SBP (GoW2)",
                _ => $"0x{_selectedSoundBank.Magic:X8}"
            };
            ImGui.TextDisabled($"({magicStr})");

            if (_selectedSoundBank.Bank != null)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"| Bank: {_selectedSoundBank.Bank.MagicString}");
                ImGui.SameLine();
                ImGui.TextDisabled($"| Sounds: {_selectedSoundBank.Bank.BankSounds.Length}");
                ImGui.SameLine();
                ImGui.TextDisabled($"| ADPCM: {FormatBytes(_selectedSoundBank.Bank.StreamData.Length)}");
            }
        }
    }

    private void RenderToolbar()
    {
        ImGui.Checkbox("Hex", ref _showHex);
        ImGui.SameLine();
        ImGui.TextDisabled($"| Named: {_selectedSoundBank?.NamedSounds.Length ?? 0}");
    }

    private void RenderSoundList()
    {
        if (_selectedSoundBank?.Bank == null)
        {
            if (_selectedSoundBank?.IsVagFormat == true)
            {
                ImGui.TextDisabled("VAG format - external files");
                ImGui.Separator();

                foreach (var ns in _selectedSoundBank.NamedSounds)
                {
                    ImGui.Text($"{ns.Name}");
                    ImGui.SameLine();
                    ImGui.TextDisabled($"@ 0x{ns.StreamId:X}");
                }
            }
            else
            {
                ImGui.TextDisabled("No bank data available");
            }
            return;
        }

        var bank = _selectedSoundBank.Bank;

        for (int i = 0; i < bank.BankSounds.Length; i++)
        {
            var sound = bank.BankSounds[i];

            bool isSelected = _selectedSoundIndex == i;
            var (typeName, _) = GetSoundTypeInfo(sound);

            if (ImGui.Selectable($"[{i:D3}] {typeName}##sound{i}", isSelected))
            {
                SelectSound(i);
            }

            if (!string.IsNullOrEmpty(sound.Name))
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1f, 0.9f, 0.3f, 1f), sound.Name);
            }

            ImGui.SameLine();
            ImGui.TextDisabled($"({sound.CommandCount} cmds)");
        }
    }

    private (string name, Vector4 color) GetSoundTypeInfo(SbkBankSound sound)
    {
        byte type = (byte)sound.SoundType;

        return type switch
        {
            110 => ("Multi", new Vector4(0.4f, 0.8f, 1f, 1f)),
            120 => ("Single", new Vector4(0.5f, 1f, 0.5f, 1f)),
            125 => ("Stream", new Vector4(1f, 0.8f, 0.4f, 1f)),
            0 => ("Null", new Vector4(0.5f, 0.5f, 0.5f, 1f)),
            _ => ($"Type_{type}", new Vector4(0.7f, 0.7f, 0.7f, 1f))
        };
    }

    private void SelectSound(int index)
    {
        _selectedSoundIndex = index;
        _selectedCommandIndex = -1;
        _selectedSample = null;
        _highlightedCommands.Clear();
    }

    private void SelectCommand(int index)
    {
        _selectedCommandIndex = index;
        UpdateHighlightedCommands();

        if (_selectedSoundBank?.Bank != null && _selectedSoundIndex >= 0 &&
            _selectedSoundIndex < _selectedSoundBank.Bank.BankSounds.Length)
        {
            var sound = _selectedSoundBank.Bank.BankSounds[_selectedSoundIndex];
            if (index >= 0 && index < sound.Commands.Length)
            {
                _selectedSample = sound.Commands[index].SampleRef;
            }
        }
    }

    private void UpdateHighlightedCommands()
    {
        _highlightedCommands.Clear();

        if (_selectedSoundBank?.Bank == null || _selectedSoundIndex < 0 ||
            _selectedSoundIndex >= _selectedSoundBank.Bank.BankSounds.Length ||
            _selectedCommandIndex < 0)
            return;

        var sound = _selectedSoundBank.Bank.BankSounds[_selectedSoundIndex];
        if (_selectedCommandIndex >= sound.Commands.Length)
            return;

        var cmd = sound.Commands[_selectedCommandIndex];

        switch (cmd.Type)
        {
            case SbkCommandType.Marker:
                byte markerId = cmd.Param0;
                for (int i = 0; i < sound.Commands.Length; i++)
                {
                    var c = sound.Commands[i];
                    if ((c.Type == SbkCommandType.GotoMarker || c.Type == SbkCommandType.GotoRandomMarker) &&
                        c.Param0 <= markerId && (c.Type == SbkCommandType.GotoMarker ? c.Param0 == markerId : c.Param1 >= markerId))
                    {
                        _highlightedCommands.Add(i);
                    }
                }
                break;

            case SbkCommandType.GotoMarker:
                byte targetMarker = cmd.Param0;
                for (int i = 0; i < sound.Commands.Length; i++)
                {
                    if (sound.Commands[i].Type == SbkCommandType.Marker && sound.Commands[i].Param0 == targetMarker)
                    {
                        _highlightedCommands.Add(i);
                    }
                }
                break;

            case SbkCommandType.LoopStart:
                for (int i = _selectedCommandIndex + 1; i < sound.Commands.Length; i++)
                {
                    if (sound.Commands[i].Type == SbkCommandType.LoopEnd)
                    {
                        _highlightedCommands.Add(i);
                        break;
                    }
                }
                break;

            case SbkCommandType.LoopEnd:
                for (int i = _selectedCommandIndex - 1; i >= 0; i--)
                {
                    if (sound.Commands[i].Type == SbkCommandType.LoopStart)
                    {
                        _highlightedCommands.Add(i);
                        break;
                    }
                }
                break;
        }

        _highlightedCommands.Add(_selectedCommandIndex);
    }

    private void RenderCommandsPanel()
    {
        if (_selectedSoundBank?.Bank == null || _selectedSoundIndex < 0 ||
            _selectedSoundIndex >= _selectedSoundBank.Bank.BankSounds.Length)
        {
            ImGui.TextDisabled("Select a sound to view commands");
            return;
        }

        var sound = _selectedSoundBank.Bank.BankSounds[_selectedSoundIndex];

        ImGui.Text($"Sound [{_selectedSoundIndex}]");
        if (!string.IsNullOrEmpty(sound.Name))
        {
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.9f, 0.3f, 1f), sound.Name);
        }

        var (typeName, _) = GetSoundTypeInfo(sound);
        ImGui.Text($"Type: {typeName} (0x{(byte)sound.SoundType:X2}) | Channels: {sound.Channels} | Flags: [{sound.Flags1:X2}, {sound.Flags2:X2}]");
        ImGui.Separator();

        if (ImGui.BeginTable("Commands", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY))
        {
            ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 30);
            ImGui.TableSetupColumn("Command", ImGuiTableColumnFlags.WidthFixed, 120);
            ImGui.TableSetupColumn("Params", ImGuiTableColumnFlags.WidthFixed, 100);
            ImGui.TableSetupColumn("Delay", ImGuiTableColumnFlags.WidthFixed, 50);
            ImGui.TableSetupColumn("Target", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            for (int i = 0; i < sound.Commands.Length; i++)
            {
                var cmd = sound.Commands[i];
                bool isSelected = _selectedCommandIndex == i;
                bool isHighlighted = _highlightedCommands.Contains(i) && !isSelected;

                ImGui.TableNextRow();

                if (isHighlighted)
                {
                    ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(_highlightColor));
                    ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(_highlightColor));
                }

                ImGui.TableNextColumn();
                if (ImGui.Selectable($"{i}##cmd{i}", isSelected))
                {
                    SelectCommand(i);
                }

                ImGui.TableNextColumn();
                RenderCommandType(cmd);

                ImGui.TableNextColumn();
                RenderCommandParams(cmd);

                ImGui.TableNextColumn();
                if (cmd.Delay > 0)
                    ImGui.Text($"{cmd.Delay}");
                else
                    ImGui.TextDisabled("-");

                ImGui.TableNextColumn();
                RenderCommandTarget(cmd);
            }

            ImGui.EndTable();
        }
    }

    private void RenderCommandType(SbkCommand cmd)
    {
        Vector4 color = cmd.Type switch
        {
            SbkCommandType.StartTone or SbkCommandType.StartToneAlias => new Vector4(0.5f, 1f, 0.5f, 1f),
            SbkCommandType.PlayChildSound => new Vector4(0.5f, 1f, 0.5f, 1f),
            SbkCommandType.LoopStart or SbkCommandType.LoopEnd or SbkCommandType.LoopContinue => new Vector4(0.5f, 0.7f, 1f, 1f),
            SbkCommandType.GotoMarker or SbkCommandType.GotoRandomMarker => new Vector4(0.5f, 0.7f, 1f, 1f),
            SbkCommandType.Marker => new Vector4(0.5f, 0.7f, 1f, 1f),
            SbkCommandType.StopSound or SbkCommandType.StopAllVoices => new Vector4(1f, 0.5f, 0.5f, 1f),
            _ => new Vector4(0.7f, 0.7f, 0.7f, 1f)
        };

        ImGui.TextColored(color, cmd.TypeName);
    }

    private void RenderCommandParams(SbkCommand cmd)
    {
        if (_showHex)
            ImGui.TextDisabled($"[{cmd.Param0:X2} {cmd.Param1:X2} {cmd.Param2:X2}]");
        else
            ImGui.TextDisabled($"[{cmd.Param0}, {cmd.Param1}, {cmd.Param2}]");
    }

    private void RenderCommandTarget(SbkCommand cmd)
    {
        switch (cmd.Type)
        {
            case SbkCommandType.StartTone:
            case SbkCommandType.StartToneAlias:
                if (cmd.SampleRef != null)
                {
                    var sr = cmd.SampleRef;
                    ImGui.Text($"Sample @0x{sr.AdpcmOffset:X} ({sr.DurationSeconds:F2}s)");
                }
                else
                {
                    ImGui.TextDisabled($"addr=0x{cmd.Address:X}");
                }
                break;

            case SbkCommandType.PlayChildSound:
            case SbkCommandType.BranchToChild:
                if (cmd.ChildSoundParams != null)
                {
                    ImGui.Text($"Sound[{cmd.ChildSoundParams.SoundIndex}]");
                }
                break;

            case SbkCommandType.Marker:
                ImGui.TextColored(new Vector4(0.5f, 0.7f, 1f, 1f), $"#{cmd.Param0}");
                break;

            case SbkCommandType.GotoMarker:
                ImGui.Text($"-> marker #{cmd.Param0}");
                break;

            case SbkCommandType.LoopStart:
                ImGui.TextColored(new Vector4(0.5f, 0.7f, 1f, 1f), "BEGIN");
                break;

            case SbkCommandType.LoopEnd:
                ImGui.TextColored(new Vector4(0.5f, 0.7f, 1f, 1f), "END");
                break;

            default:
                if (cmd.Address != 0)
                    ImGui.TextDisabled($"0x{cmd.Address:X}");
                break;
        }
    }

    private static string FormatBytes(int bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }
}
