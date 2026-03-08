using System.Numerics;
using GowEditor.Core;
using GowEditor.Core.Resources;
using GowEditor.Rendering;
using GowEditor.Serialization;
using ImGuiNET;

namespace GowEditor.Editors;

public static class MaterialInspector
{
    private static MatSnapshot? _dragSnapshot;
    private static Guid _dragMaterialId;

    public static void Render(GowMaterial material, CommandManager commands, TextureManager? texMgr)
    {
        if (_dragMaterialId != material.Id)
        {
            _dragSnapshot = null;
            _dragMaterialId = material.Id;
        }

        var mat = material.MatData;

        ImGui.Text(material.Metadata.Name);
        ImGui.Separator();

        RenderHeader(material, mat, commands);
        ImGui.Spacing();
        RenderLayers(material, mat, commands, texMgr);
        ImGui.Spacing();
        RenderComputed(mat);
    }

    private static void RenderHeader(GowMaterial material, Mat mat, CommandManager commands)
    {
        if (!ImGui.CollapsingHeader("Material Properties", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        // AmbientDiffuseSpecCoeff as color
        var adc = new Vector3(mat.m_AmbientDiffuseSpecCoeff.X, mat.m_AmbientDiffuseSpecCoeff.Y, mat.m_AmbientDiffuseSpecCoeff.Z);
        if (ImGui.ColorEdit3("AmbDiffSpec##hdr", ref adc))
        {
            mat.m_AmbientDiffuseSpecCoeff = adc;
        }
        HandleDragUndo(material, mat, commands, "Edit AmbDiffSpec");

        // Specular focus
        float specFocus = mat.m_fSpecularFocusCoeff;
        if (ImGui.DragFloat("SpecularFocus##hdr", ref specFocus, 1f, 0f, 256f))
        {
            mat.m_fSpecularFocusCoeff = specFocus;
        }
        HandleDragUndo(material, mat, commands, "Edit SpecularFocus");

        // Emissive color
        var em = new Vector3(mat.m_EmissiveColor.X, mat.m_EmissiveColor.Y, mat.m_EmissiveColor.Z);
        if (ImGui.ColorEdit3("Emissive##hdr", ref em))
        {
            mat.m_EmissiveColor = em;
        }
        HandleDragUndo(material, mat, commands, "Edit Emissive");

        // Alpha
        float alpha = mat.m_fAlpha;
        if (ImGui.DragFloat("Alpha##hdr", ref alpha, 0.01f, 0f, 1f))
        {
            mat.m_fAlpha = alpha;
        }
        HandleDragUndo(material, mat, commands, "Edit Alpha");

        // DefaultAlpha
        float defAlpha = mat.m_fDefaultAlpha;
        if (ImGui.DragFloat("DefaultAlpha##hdr", ref defAlpha, 0.01f, 0f, 1f))
        {
            mat.m_fDefaultAlpha = defAlpha;
        }
        HandleDragUndo(material, mat, commands, "Edit DefaultAlpha");

        // Unk0x2c
        float unk2c = mat.Unk0x2c;
        if (ImGui.DragFloat("Unk0x2c##hdr", ref unk2c, 0.1f))
        {
            mat.Unk0x2c = unk2c;
        }
        HandleDragUndo(material, mat, commands, "Edit Unk0x2c");

        // Unk0x04 (hex)
        int unk04 = (int)mat.Unk0x04;
        if (ImGui.InputInt("Unk0x04 (hex)##hdr", ref unk04, 1, 16, ImGuiInputTextFlags.CharsHexadecimal))
        {
            mat.Unk0x04 = (uint)unk04;
        }
        HandleDragUndo(material, mat, commands, "Edit Unk0x04");

        // Unk0x30 (hex)
        int unk30 = (int)mat.Unk0x30;
        if (ImGui.InputInt("Unk0x30 (hex)##hdr", ref unk30, 1, 16, ImGuiInputTextFlags.CharsHexadecimal))
        {
            mat.Unk0x30 = (uint)unk30;
        }
        HandleDragUndo(material, mat, commands, "Edit Unk0x30");
    }

    private static void RenderLayers(GowMaterial material, Mat mat, CommandManager commands, TextureManager? texMgr)
    {
        for (int i = 0; i < mat.Layers.Length; i++)
        {
            var layer = mat.Layers[i];
            string blendName = layer.MatFlagGSAlphaRegister switch
            {
                0x44 => "Standard",
                0x48 => "Additive",
                0x42 => "Subtractive",
                0x01 => "EnvMap",
                0x00 => "Copy",
                _ => $"0x{layer.MatFlagGSAlphaRegister:X2}"
            };

            if (!ImGui.CollapsingHeader($"Layer {i}: {layer.Texture} [{blendName}]##layer{i}", ImGuiTreeNodeFlags.DefaultOpen))
                continue;

            ImGui.PushID(i);

            // Texture thumbnail + name (read-only)
            GowTexture? layerTex = i < material.Textures.Count ? material.Textures[i] : null;
            if (layerTex != null && texMgr != null)
            {
                int glTexId = texMgr.GetOrUploadTexture(layerTex);
                if (glTexId != 0)
                {
                    ImGui.Image((IntPtr)glTexId, new Vector2(64, 64),
                        new Vector2(0, 1), new Vector2(1, 0));
                    ImGui.SameLine();
                }
            }
            ImGui.BeginGroup();
            ImGui.TextDisabled(layer.Texture);
            if (layerTex != null)
            {
                var gfx = layerTex.Gfx.Value?.GfxData;
                if (gfx != null) ImGui.TextDisabled($"{gfx.Width}x{gfx.Height}");
            }
            ImGui.EndGroup();

            ImGui.Spacing();

            // GS ALPHA register combo
            RenderGSAlphaCombo(material, mat, layer, commands, i);

            ImGui.Spacing();

            // Flag checkboxes
            RenderLayerFlags(material, mat, layer, commands, i);

            ImGui.Spacing();

            // Color offset
            var col = layer.m_NormalisedColorOffset;
            if (ImGui.ColorEdit4($"ColorOffset##co{i}", ref col))
            {
                layer.m_NormalisedColorOffset = col;
            }
            HandleDragUndo(material, mat, commands, $"Edit Layer{i} ColorOffset");

            // Layer alpha
            float layerAlpha = layer.m_fAlpha;
            if (ImGui.DragFloat($"Alpha##la{i}", ref layerAlpha, 0.01f, 0f, 1f))
            {
                layer.m_fAlpha = layerAlpha;
            }
            HandleDragUndo(material, mat, commands, $"Edit Layer{i} Alpha");

            // Layer selection
            int layerSel = layer.MatFlagLayerSelection;
            string[] layerNames = { "0: Background", "1: Sky", "2: Main (default)", "3: Overlay", "4: UI/Flash" };
            int layerIdx = layerSel switch
            {
                0x01 => 0, 0x02 => 1, 0x04 => 2, 0x08 => 3, 0x10 => 4, _ => 2
            };
            if (ImGui.Combo($"Layer##ls{i}", ref layerIdx, layerNames, layerNames.Length))
            {
                var before = new MatSnapshot(mat);
                layer.MatFlagLayerSelection = (byte)(1 << layerIdx);
                if (layerIdx == 2) layer.MatFlagLayerSelection = 0; // default = no bits set
                layer.BuildFlags();
                mat.CalculateLayerFromFlags();
                mat.CalculateSortKey();
                PushImmediateCommand(material, mat, commands, before, $"Edit Layer{i} Selection");
            }

            // Animation flags
            RenderCheckbox(material, mat, layer, commands,
                () => layer.FlagAnimationUVEnabled,
                v => layer.FlagAnimationUVEnabled = v,
                $"UV Animation##uva{i}", $"Toggle Layer{i} UVAnim");
            RenderCheckbox(material, mat, layer, commands,
                () => layer.FlagAnimationColorEnabled,
                v => layer.FlagAnimationColorEnabled = v,
                $"Color Animation##ca{i}", $"Toggle Layer{i} ColorAnim");

            // Advanced: raw flags
            if (ImGui.TreeNode($"Raw Flags##raw{i}"))
            {
                // _Flags as two hex inputs (low/high dwords for readability)
                ImGui.Text($"_Flags: 0x{layer._Flags:X16}");
                ImGui.Text($"_FlagsMask: 0x{layer._FlagsMask:X16}");
                ImGui.Text($"_uFlags: 0x{layer._uFlags:X8}");

                // Editable raw _FlagsMask
                int maskLow = (int)(layer._FlagsMask & 0xFFFFFFFF);
                if (ImGui.InputInt($"FlagsMask Low##fml{i}", ref maskLow, 0, 0, ImGuiInputTextFlags.CharsHexadecimal))
                {
                    var before = new MatSnapshot(mat);
                    layer._FlagsMask = (layer._FlagsMask & 0xFFFFFFFF00000000) | (uint)maskLow;
                    PushImmediateCommand(material, mat, commands, before, $"Edit Layer{i} FlagsMask");
                }
                int maskHigh = (int)((layer._FlagsMask >> 32) & 0xFFFFFFFF);
                if (ImGui.InputInt($"FlagsMask High##fmh{i}", ref maskHigh, 0, 0, ImGuiInputTextFlags.CharsHexadecimal))
                {
                    var before = new MatSnapshot(mat);
                    layer._FlagsMask = ((ulong)(uint)maskHigh << 32) | (layer._FlagsMask & 0xFFFFFFFF);
                    PushImmediateCommand(material, mat, commands, before, $"Edit Layer{i} FlagsMask");
                }

                ImGui.TreePop();
            }

            ImGui.PopID();
        }
    }

    private static void RenderGSAlphaCombo(GowMaterial material, Mat mat, RenMaterialStage layer, CommandManager commands, int layerIdx)
    {
        string[] gsItems = { "0x44 Standard Alpha", "0x48 Additive", "0x42 Subtractive", "0x01 EnvMap", "0x00 Source Copy", "Custom" };
        byte[] gsValues = { 0x44, 0x48, 0x42, 0x01, 0x00 };

        int currentIdx = Array.IndexOf(gsValues, layer.MatFlagGSAlphaRegister);
        if (currentIdx < 0) currentIdx = gsItems.Length - 1; // Custom

        if (ImGui.Combo($"GS ALPHA##gs{layerIdx}", ref currentIdx, gsItems, gsItems.Length))
        {
            var before = new MatSnapshot(mat);
            if (currentIdx < gsValues.Length)
            {
                layer.MatFlagGSAlphaRegister = gsValues[currentIdx];
                // Sync individual blend bools from new GS byte
                layer.MatFlagBlendStrange = (layer.MatFlagGSAlphaRegister & 1) != 0;
                layer.MatFlagBlendSubtract = ((layer.MatFlagGSAlphaRegister >> 1) & 1) != 0;
                layer.MatFlagBlendAlpha = ((layer.MatFlagGSAlphaRegister >> 2) & 1) != 0;
                layer.MatFlagBlendAdditive = ((layer.MatFlagGSAlphaRegister >> 3) & 1) != 0;
                layer.BuildFlags();
                mat.CalculateSubLayer();
                mat.CalculateLayerFromFlags();
                mat.CalculateSortKey();
            }
            PushImmediateCommand(material, mat, commands, before, $"Change Layer{layerIdx} GS ALPHA");
        }

        // Show raw byte for Custom
        if (currentIdx == gsItems.Length - 1)
        {
            int gsRaw = layer.MatFlagGSAlphaRegister;
            if (ImGui.InputInt($"GS ALPHA Raw##gsr{layerIdx}", ref gsRaw, 1, 16, ImGuiInputTextFlags.CharsHexadecimal))
            {
                var before = new MatSnapshot(mat);
                layer.MatFlagGSAlphaRegister = (byte)(gsRaw & 0xFF);
                layer.MatFlagBlendStrange = (layer.MatFlagGSAlphaRegister & 1) != 0;
                layer.MatFlagBlendSubtract = ((layer.MatFlagGSAlphaRegister >> 1) & 1) != 0;
                layer.MatFlagBlendAlpha = ((layer.MatFlagGSAlphaRegister >> 2) & 1) != 0;
                layer.MatFlagBlendAdditive = ((layer.MatFlagGSAlphaRegister >> 3) & 1) != 0;
                layer.BuildFlags();
                mat.CalculateSubLayer();
                mat.CalculateLayerFromFlags();
                mat.CalculateSortKey();
                PushImmediateCommand(material, mat, commands, before, $"Edit Layer{layerIdx} GS ALPHA");
            }
        }
    }

    private static void RenderLayerFlags(GowMaterial material, Mat mat, RenMaterialStage layer, CommandManager commands, int layerIdx)
    {
        if (!ImGui.TreeNode($"Flags##flags{layerIdx}"))
            return;

        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagAlphaCutout, v => layer.MatFlagAlphaCutout = v,
            $"AlphaCutout##f{layerIdx}", $"Toggle Layer{layerIdx} AlphaCutout");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagClipping, v => layer.MatFlagClipping = v,
            $"Clipping##f{layerIdx}", $"Toggle Layer{layerIdx} Clipping");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagHaveTexture, v => layer.MatFlagHaveTexture = v,
            $"HaveTexture##f{layerIdx}", $"Toggle Layer{layerIdx} HaveTexture");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagFilterLinear, v => layer.MatFlagFilterLinear = v,
            $"FilterLinear##f{layerIdx}", $"Toggle Layer{layerIdx} FilterLinear");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagDisableDepthWrite, v => layer.MatFlagDisableDepthWrite = v,
            $"DisableDepthWrite##f{layerIdx}", $"Toggle Layer{layerIdx} DisableDepthWrite");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagDynamicLight, v => layer.MatFlagDynamicLight = v,
            $"DynamicLight##f{layerIdx}", $"Toggle Layer{layerIdx} DynamicLight");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagForceTransparency, v => layer.MatFlagForceTransparency = v,
            $"ForceTransparency##f{layerIdx}", $"Toggle Layer{layerIdx} ForceTransparency");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagMaybeVertexColors, v => layer.MatFlagMaybeVertexColors = v,
            $"MaybeVertexColors##f{layerIdx}", $"Toggle Layer{layerIdx} MaybeVertexColors");

        ImGui.Separator();
        ImGui.TextDisabled("Sorting / View");

        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagBillboard, v => layer.MatFlagBillboard = v,
            $"Billboard##f{layerIdx}", $"Toggle Layer{layerIdx} Billboard");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagFaceCamera, v => layer.MatFlagFaceCamera = v,
            $"FaceCamera##f{layerIdx}", $"Toggle Layer{layerIdx} FaceCamera");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagZBias, v => layer.MatFlagZBias = v,
            $"ZBias##f{layerIdx}", $"Toggle Layer{layerIdx} ZBias");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagMirrorViewOnly, v => layer.MatFlagMirrorViewOnly = v,
            $"MirrorViewOnly##f{layerIdx}", $"Toggle Layer{layerIdx} MirrorViewOnly");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagBothViews, v => layer.MatFlagBothViews = v,
            $"BothViews##f{layerIdx}", $"Toggle Layer{layerIdx} BothViews");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagSortFirst, v => layer.MatFlagSortFirst = v,
            $"SortFirst##f{layerIdx}", $"Toggle Layer{layerIdx} SortFirst");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagSortSecond, v => layer.MatFlagSortSecond = v,
            $"SortSecond##f{layerIdx}", $"Toggle Layer{layerIdx} SortSecond");

        ImGui.Separator();
        ImGui.TextDisabled("Unknown / Sort Special");

        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagUnk8, v => layer.MatFlagUnk8 = v,
            $"Unk8##f{layerIdx}", $"Toggle Layer{layerIdx} Unk8");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagUnk9, v => layer.MatFlagUnk9 = v,
            $"Unk9##f{layerIdx}", $"Toggle Layer{layerIdx} Unk9");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagUnk10, v => layer.MatFlagUnk10 = v,
            $"Unk10##f{layerIdx}", $"Toggle Layer{layerIdx} Unk10");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagMaybeAlphaBlendEnable, v => layer.MatFlagMaybeAlphaBlendEnable = v,
            $"MaybeAlphaBlendEnable##f{layerIdx}", $"Toggle Layer{layerIdx} MaybeAlphaBlendEnable");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagMaybeAdditiveEnable, v => layer.MatFlagMaybeAdditiveEnable = v,
            $"MaybeAdditiveEnable##f{layerIdx}", $"Toggle Layer{layerIdx} MaybeAdditiveEnable");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagKeyNotSortedAlphaBlend, v => layer.MatFlagKeyNotSortedAlphaBlend = v,
            $"KeyNotSortedAlphaBlend##f{layerIdx}", $"Toggle Layer{layerIdx} KeyNotSortedAlphaBlend");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagKeyNotSortedSubAlpha, v => layer.MatFlagKeyNotSortedSubAlpha = v,
            $"KeyNotSortedSubAlpha##f{layerIdx}", $"Toggle Layer{layerIdx} KeyNotSortedSubAlpha");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagKeyNotSortedAddAlpha, v => layer.MatFlagKeyNotSortedAddAlpha = v,
            $"KeyNotSortedAddAlpha##f{layerIdx}", $"Toggle Layer{layerIdx} KeyNotSortedAddAlpha");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagKeyNotSubAlpha2, v => layer.MatFlagKeyNotSubAlpha2 = v,
            $"KeyNotSubAlpha2##f{layerIdx}", $"Toggle Layer{layerIdx} KeyNotSubAlpha2");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagUnkSortSpecial44, v => layer.MatFlagUnkSortSpecial44 = v,
            $"UnkSortSpecial44##f{layerIdx}", $"Toggle Layer{layerIdx} UnkSortSpecial44");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagUnkSortSpecial50, v => layer.MatFlagUnkSortSpecial50 = v,
            $"UnkSortSpecial50##f{layerIdx}", $"Toggle Layer{layerIdx} UnkSortSpecial50");
        RenderCheckbox(material, mat, layer, commands,
            () => layer.MatFlagUnkSortSpecial56, v => layer.MatFlagUnkSortSpecial56 = v,
            $"UnkSortSpecial56##f{layerIdx}", $"Toggle Layer{layerIdx} UnkSortSpecial56");

        ImGui.TreePop();
    }

    private static void RenderComputed(Mat mat)
    {
        if (!ImGui.CollapsingHeader("Computed"))
            return;

        string blendStr = mat.BlendMode.ToString();
        string subLayerStr = mat.m_uTransparencySubLayer.ToString();

        ImGui.TextDisabled($"BlendMode: {blendStr}");
        ImGui.TextDisabled($"SubLayer: {subLayerStr}");
        ImGui.TextDisabled($"LayerID: {mat._uLayerID}");
        ImGui.TextDisabled($"SortKey: {mat.m_uSortKey}");
    }

    private static void RenderCheckbox(GowMaterial material, Mat mat, RenMaterialStage layer,
        CommandManager commands, Func<bool> getter, Action<bool> setter, string label, string desc)
    {
        bool val = getter();
        if (ImGui.Checkbox(label, ref val))
        {
            var before = new MatSnapshot(mat);
            setter(val);
            layer.BuildFlags();
            mat.CalculateSubLayer();
            mat.CalculateLayerFromFlags();
            mat.CalculateSortKey();
            PushImmediateCommand(material, mat, commands, before, desc);
        }
    }

    private static void HandleDragUndo(GowMaterial material, Mat mat, CommandManager commands, string desc)
    {
        if (ImGui.IsItemActivated())
            _dragSnapshot = new MatSnapshot(mat);
        if (ImGui.IsItemDeactivatedAfterEdit() && _dragSnapshot.HasValue)
        {
            var snap = _dragSnapshot.Value;
            if (!snap.Equals(new MatSnapshot(mat)))
                commands.Push(desc, () => { snap.Apply(mat); material.Metadata.IsDirty = true; });
            _dragSnapshot = null;
        }
    }

    private static void PushImmediateCommand(GowMaterial material, Mat mat, CommandManager commands,
        MatSnapshot before, string desc)
    {
        var after = new MatSnapshot(mat);
        if (!before.Equals(after))
        {
            commands.Push(desc, () => { before.Apply(mat); material.Metadata.IsDirty = true; });
            material.Metadata.IsDirty = true;
        }
    }
}
