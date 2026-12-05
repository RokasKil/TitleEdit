using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;
using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Utility.Numerics;
using TitleEdit.Data.Persistence;
using TitleEdit.PluginServices;
using Action = System.Action;

namespace TitleEdit.Utility
{
    public static class GuiUtils
    {
        public const float IconSize = 24f;
        public const float BaseFontSize = 16f;

        public static float IconRatio => ImGui.GetFontSize() / BaseFontSize;

        public static readonly Vector4 WarningColor = new Vector4(1, 0.8f, 0, 1);
        private static readonly Dictionary<uint, bool> OpenCombos = [];
        private static readonly Dictionary<uint, string> ComboFilters = [];

        private static readonly Dictionary<uint, UiColorExpansion> UiColorPickerSelections = [];
        private static uint? FilterComboIdHash = null;
        private static bool FilterDrawSeperator = true;
        private static bool FilterDrawTooltip = false;

        public static bool Combo(string title, string value, Func<bool> elementsAction, ImGuiComboFlags flags = ImGuiComboFlags.None, bool popStyleColor = false) =>
            Combo(title, value, (_) => elementsAction.Invoke(), flags, popStyleColor);

        public static bool Combo(string title, string value, Func<bool, bool> elementsAction, ImGuiComboFlags flags = ImGuiComboFlags.None, bool popStyleColor = false)
        {
            bool selected = false;
            using var id = ImRaii.PushId(title);
            var idHash = ImGui.GetID("");
            using var combo = ImRaii.Combo(title, value, flags);
            if (combo)
            {
                if (popStyleColor)
                {
                    ImGui.PopStyleColor();
                }

                selected = elementsAction.Invoke(!OpenCombos.GetValueOrDefault(idHash));
                OpenCombos[idHash] = true;
            }
            else
            {
                if (popStyleColor)
                {
                    ImGui.PopStyleColor();
                }

                OpenCombos[idHash] = false;
            }

            return selected;
        }

        public static bool FilterCombo(string title, string value, Func<bool> elementsAction, ImGuiComboFlags flags = ImGuiComboFlags.None, bool popStyleColor = false) =>
            FilterCombo(title, value, (_, _) => elementsAction.Invoke(), flags, popStyleColor);

        public static bool FilterCombo(string title, string value, Func<bool, string, bool> elementsAction, ImGuiComboFlags flags = ImGuiComboFlags.None, bool popStyleColor = false)
        {
            return Combo(title, value, (justOpened) =>
            {
                var idHash = ImGui.GetID("");
                bool selected = false;
                if (justOpened)
                {
                    ImGui.SetKeyboardFocusHere();
                    ComboFilters[idHash] = "";
                }

                string filter = ComboFilters[idHash];
                ImGui.InputText($"Search", ref filter, 256);
                ComboFilters[idHash] = filter;
                ImGui.Separator();
                using var id = ImRaii.PushId("child");
                using var child = ImRaii.Child(title, new Vector2(-1, ImGui.GetTextLineHeightWithSpacing() * 8));
                if (child)
                {
                    FilterComboIdHash = idHash;
                    FilterDrawSeperator = false;
                    if (elementsAction.Invoke(justOpened, filter))
                    {
                        selected = true;
                        ImGui.CloseCurrentPopup();
                    }

                    FilterComboIdHash = null;
                }

                return selected;
            }, flags | ImGuiComboFlags.HeightLargest, popStyleColor);
        }

        public static bool FilterSelectable(string label, bool selected)
        {
            FilterDrawTooltip = false;
            if (FilterComboIdHash != null)
            {
                var visibleLabel = label.Contains("##") ? label[..label.IndexOf("##")] : label;
                if (!visibleLabel.Contains(ComboFilters[(uint)FilterComboIdHash], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            FilterDrawSeperator = true;
            FilterDrawTooltip = true;
            return ImGui.Selectable(label, selected);
        }

        // TODO: This style of icon drawing breaks with hover tooltips, but nothing uses them yes so that's a problem for another day
        public static bool FilterIconSelectable(string label, uint iconId, bool selected)
        {
            FilterDrawTooltip = false;
            var visibleLabel = label.Contains("##") ? label[..label.IndexOf("##")] : label;
            if (FilterComboIdHash != null)
            {
                if (!visibleLabel.Contains(ComboFilters[(uint)FilterComboIdHash], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            FilterDrawSeperator = true;
            FilterDrawTooltip = true;
            if (iconId == 0)
            {
                return ImGui.Selectable(label, selected);
            }
            else
            {
                using var id = ImRaii.PushId($"{label}_{iconId}");
                var cursorPos = ImGui.GetCursorPos();
                bool changed;
                using (Services.IconService.IconFont.Push())
                    changed = ImGui.Selectable("", selected);

                ImGui.SetCursorPos(new(cursorPos.X + IconSize * IconRatio, cursorPos.Y + (IconSize - BaseFontSize) / 2));
                ImGui.Text(" " + visibleLabel);
                ImGui.SetCursorPos(cursorPos);
                ImGui.Image(Services.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty().Handle, new Vector2(IconSize, IconSize) * IconRatio);


                return changed;
            }
        }

        public static void FilterSeperator()
        {
            if (FilterDrawSeperator)
            {
                ImGui.Separator();
                FilterDrawSeperator = false;
            }
        }

        public static bool Combo<T>(string title, ref T value, ImGuiComboFlags flags = ImGuiComboFlags.None, Func<T, bool>? filter = null) where T : System.Enum
        {
            bool selected = false;

            using var id = ImRaii.PushId(title);
            using var combo = ImRaii.Combo(title, value.ToText(), flags);
            var idHash = ImGui.GetID("");
            HoverTooltip(value);
            if (combo)
            {
                foreach (T enumValue in Enum.GetValues(typeof(T)))
                {
                    if ((filter == null || filter.Invoke(enumValue)) && enumValue.IsInAvailableExpansion())
                    {
                        if (ImGui.Selectable(enumValue.ToText(), value.Equals(enumValue)))
                        {
                            value = enumValue;
                            selected = true;
                        }

                        HoverTooltip(enumValue);
                    }
                }

                OpenCombos[idHash] = true;
            }
            else
            {
                OpenCombos[idHash] = false;
            }

            return selected;
        }

        public static bool AngleSlider(string title, ref float value)
        {
            var rotation = value * Utils.RadToDegreeRatio;
            if (ImGui.SliderFloat(title, ref rotation, -180, 180, "%.2f", ImGuiSliderFlags.AlwaysClamp))
            {
                value = rotation * Utils.DegreeToRadRatio;
                return true;
            }

            return false;
        }

        public static bool AngleDrag(string title, ref float value)
        {
            var rotation = Utils.NormalizeAngle(value) * Utils.RadToDegreeRatio;
            if (ImGui.DragFloat(title, ref rotation, 1, float.NegativeInfinity, float.PositiveInfinity, rotation.ToString("0.00")))
            {
                value = Utils.NormalizeAngle(rotation * Utils.DegreeToRadRatio);
                return true;
            }

            return false;
        }


        public static void HoverTooltip(string text, ImGuiHoveredFlags flags = ImGuiHoveredFlags.None, bool ignoreFilter = false) => HoverTooltip(() => ImGui.TextUnformatted(text), flags, ignoreFilter);

        public static void HoverTooltip(Action element, ImGuiHoveredFlags flags = ImGuiHoveredFlags.None, bool ignoreFilter = false)
        {
            if (!ignoreFilter && FilterComboIdHash != null && !FilterDrawTooltip) return;
            if (ImGui.IsItemHovered(flags))
            {
                using var tooltip = ImRaii.Tooltip();
                element.Invoke();
            }
        }


        public static void HoverTooltip(Enum enumValue, ImGuiHoveredFlags flags = ImGuiHoveredFlags.None, bool ignoreFilter = false)
        {
            var tooltip = enumValue.ToTooltip();
            if (!tooltip.IsNullOrEmpty())
            {
                HoverTooltip(tooltip, flags, ignoreFilter);
            }
        }

        public static float GuiScale(float f)
        {
            return f * ImGui.GetIO().FontGlobalScale;
        }

        public static void DrawDisplayTypeTooltip(CharacterDisplayTypeOption value) => DrawDisplayTypeTooltip(value.Type, value.PresetPath);

        public static void DrawDisplayTypeTooltip(CharacterDisplayType type, string? path = null)
        {
            DrawDisplayTypeTooltip(() =>
            {
                switch (type)
                {
                    case CharacterDisplayType.LastLocation:
                        ImGui.TextWrapped("Last recorded character location, if nothing was recorded will default to the Nothing selected option");
                        break;
                    case CharacterDisplayType.Preset:
                        DrawDisplayTypeTooltipPresetInfo(path, LocationType.CharacterSelect);
                        break;
                    case CharacterDisplayType.Random:
                        DrawDisplayTypeTooltipGroupInfo(path, LocationType.CharacterSelect);
                        break;
                    case CharacterDisplayType.Unspecified:
                        ImGui.TextWrapped("User global location setting");
                        break;
                }
            });
        }

        public static void DrawDisplayTypeTooltip(TitleDisplayTypeOption value) => DrawDisplayTypeTooltip(value.Type, value.PresetPath);

        public static void DrawDisplayTypeTooltip(TitleDisplayType type, string? path = null)
        {
            DrawDisplayTypeTooltip(() =>
            {
                switch (type)
                {
                    case TitleDisplayType.Preset:
                        DrawDisplayTypeTooltipPresetInfo(path, LocationType.TitleScreen);
                        break;
                    case TitleDisplayType.Random:
                        DrawDisplayTypeTooltipGroupInfo(path, LocationType.TitleScreen);
                        break;
                }
            });
        }

        public static void DrawPresetTooltip(string? path, LocationType? type = null) => DrawDisplayTypeTooltip(() => DrawDisplayTypeTooltipPresetInfo(path, type));
        public static void DrawGroupTooltip(string? path, LocationType? type = null) => DrawDisplayTypeTooltip(() => DrawDisplayTypeTooltipGroupInfo(path, type));

        private static void DrawDisplayTypeTooltip(Action contentAction)
        {
            HoverTooltip(() =>
            {
                using var wrapPos = ImRaii.TextWrapPos(ImGui.GetFont().FontSize * 16);
                contentAction.Invoke();
            });
        }


        private static void DrawDisplayTypeTooltipPresetInfo(string? path = null, LocationType? type = null)
        {
            if (path != null && Services.PresetService.TryGetPreset(path, out var preset, type))
            {
                ImGui.TextWrapped($"{preset.LocationModel.LocationType.ToText()} preset");
                if (preset.Tooltip != null)
                {
                    ImGui.TextWrapped(preset.Tooltip.Replace("%", "%%"));
                }
                else
                {
                    if (Services.DataManager.GetExcelSheet<TerritoryType>().TryGetRow(preset.LocationModel.TerritoryTypeId, out var territory))
                    {
                        ImGui.TextWrapped($"Zone: {territory.RowId} - {territory.PlaceNameRegion.Value.Name} > {territory.PlaceName.Value.Name}");
                    }
                    else
                    {
                        ImGui.TextWrapped($"Zone: Unknown");
                    }

                    if (!string.IsNullOrEmpty(preset.Author))
                    {
                        ImGui.TextWrapped($"Author: {preset.Author.Replace("%", "%%")}");
                    }
                }
            }
            else
            {
                ImGui.TextWrapped("Selected preset does not exist or failed to load");
            }
        }

        private static void DrawDisplayTypeTooltipGroupInfo(string? path = null, LocationType? type = null)
        {
            if (path != null && Services.GroupService.TryGetGroup(path, out var group, type))
            {
                ImGui.TextWrapped($"{group.LocationType.ToText()} group");
                if (group.Tooltip != null)
                {
                    ImGui.TextWrapped(group.Tooltip.Replace("%", "%%"));
                }
                else
                {
                    ImGui.TextWrapped($"Contains {group.PresetFileNames.Count} preset{(group.PresetFileNames.Count > 1 ? "s" : "")}");
                }
            }
            else
            {
                ImGui.TextWrapped("Selected group does not exist or failed to load");
            }
        }

        public static bool DrawUiColorPicker(string title, ref UiColorModel colorModel, bool allowUnspecified = false)
        {
            using var id = ImRaii.PushId(title);
            bool changed = Combo(title, ref colorModel.Expansion, filter: (entry) => allowUnspecified || entry != UiColorExpansion.Unspecified);

            if (colorModel.Expansion == UiColorExpansion.Custom)
            {
                if (ImGui.ColorEdit4("Text color", ref colorModel.Color, ImGuiColorEditFlags.NoInputs))
                {
                    changed = true;
                }

                if (ImGui.ColorEdit4("Edge color", ref colorModel.EdgeColor, ImGuiColorEditFlags.NoInputs))
                {
                    changed = true;
                }

                if (ImGui.ColorEdit4("Button highlight color", ref colorModel.HighlightColor, ImGuiColorEditFlags.NoInputs))
                {
                    changed = true;
                }

                ImGuiComponents.HelpMarker("The button highlight color will not be accurate, because the highlight image itself is blue, I tried to work around that by offsetting the color but it's not perfect");
                var idHash = ImGui.GetID("");
                var selection = UiColorPickerSelections.GetValueOrDefault(idHash, UiColorExpansion.Dawntrail);
                if (Combo($"##selectExpansionToApply", ref selection, filter: (entry) => entry != UiColorExpansion.Unspecified && entry != UiColorExpansion.Custom))
                {
                    UiColorPickerSelections[idHash] = selection;
                }

                ImGui.SameLine();
                if (ImGui.Button($"Apply expansion colors"))
                {
                    colorModel = UiColors.GetColorModelByExpansion(selection);
                    colorModel.Expansion = UiColorExpansion.Custom;
                    changed = true;
                }
            }

            return changed;
        }

        public static int CountAnimationControlCount(AnimationModel model)
        {
            if (model.AnimationType == AnimationType.Unspecified)
                return 1;
            // type select and face override
            int count = 2;

            var poseType = Services.EmoteService.GetPoseType(model);
            // pose select
            if (poseType != null)
                count++;
            // skip intro checkbox
            if ((model.AnimationType == AnimationType.Idle && model.CPose != 0) ||
                model.AnimationType == AnimationType.DrawWeapon ||
                model.AnimationType == AnimationType.Emote && Services.DataManager.Excel.GetSheet<Emote>().GetRowOrDefault(model.EmoteId)?.ActionTimeline[1].RowId != 0
               )
                count++;
            return count;
        }

        public static bool DrawAnimationControls(string title, ref AnimationModel animationModel, bool allowUnspecified = false, string? helpText = null)
        {
            using var id = ImRaii.PushId(title);
            var model = animationModel;
            var emoteSheet = Services.DataManager.GetExcelSheet<Emote>();
            var changed = false;

            if (!allowUnspecified && model.AnimationType == AnimationType.Unspecified)
            {
                model.AnimationType = AnimationType.Idle;
                changed = true;
            }

            string comboLabel = model.AnimationType switch
            {
                AnimationType.Unspecified => AnimationType.Unspecified.ToText(),
                AnimationType.Idle => AnimationType.Idle.ToText(),
                AnimationType.DrawWeapon => AnimationType.DrawWeapon.ToText(),
                AnimationType.Emote => emoteSheet.GetRowOrDefault(model.EmoteId)?.Name.ToString() ?? $"Unknown emote {model.EmoteId}",
                _ => throw new ArgumentOutOfRangeException()
            };
            changed |= FilterCombo(title, comboLabel, () =>
            {
                bool comboChanged = false;
                if (allowUnspecified && FilterSelectable(AnimationType.Unspecified.ToText(), model.AnimationType == AnimationType.Unspecified))
                {
                    model.AnimationType = AnimationType.Unspecified;
                    comboChanged = true;
                }

                if (FilterSelectable(AnimationType.Idle.ToText(), model.AnimationType == AnimationType.Idle))
                {
                    model.AnimationType = AnimationType.Idle;
                    comboChanged = true;
                }

                if (FilterIconSelectable(AnimationType.DrawWeapon.ToText(), 16, model.AnimationType == AnimationType.DrawWeapon))
                {
                    model.AnimationType = AnimationType.DrawWeapon;
                    comboChanged = true;
                }

                FilterSeperator();
                foreach (var emote in Services.EmoteService.SortedEmotes)
                {
                    if (!Services.EmoteService.Emotes.Contains(emote.RowId))
                        continue;
                    if (FilterIconSelectable(emote.Name.ToString(), Services.EmoteService.GetIcon(emote), model.AnimationType == AnimationType.Emote && model.EmoteId == emote.RowId))
                    {
                        model.AnimationType = AnimationType.Emote;
                        model.EmoteId = emote.RowId;
                        comboChanged = true;
                    }
                }

                return comboChanged;
            });
            if (helpText != null)
            {
                ImGuiComponents.HelpMarker(helpText);
            }

            if (model.AnimationType != AnimationType.Unspecified)
            {
                using var indent = ImRaii.PushIndent();
                using var width = ImRaii.ItemWidth(16f * ImGui.GetFontSize() - ImGui.GetStyle().IndentSpacing);

                changed |= FilterCombo("Expression override", emoteSheet.GetRowOrDefault(model.FaceId)?.Name.ToString() ?? $"Unknown emote {model.FaceId}", () =>
                {
                    bool comboChanged = false;
                    if (FilterSelectable("None", model.FaceId == 0))
                    {
                        model.FaceId = 0;
                        comboChanged = true;
                    }

                    foreach (var emote in Services.EmoteService.SortedExpressions)
                    {
                        if (FilterIconSelectable(emote.Name.ToString(), emote.Icon, model.FaceId == emote.RowId))
                        {
                            model.FaceId = emote.RowId;
                            comboChanged = true;
                        }

                        HoverTooltip(emote.Name.ToString());
                    }

                    return comboChanged;
                });

                var poseType = Services.EmoteService.GetPoseType(model);
                if (poseType != null)
                {
                    string PoseLabelFunc(int x) => x == 0 ? "Base pose" : $"Pose {x}";
                    changed |= Combo("Pose", PoseLabelFunc(model.CPose), () =>
                    {
                        bool comboChanged = false;

                        if (FilterSelectable(PoseLabelFunc(0), model.CPose == 0))
                        {
                            model.CPose = 0;
                            comboChanged = true;
                        }

                        var cPoses = Services.EmoteService.GetEmotesByPoseType(poseType.Value);
                        for (byte i = 1; i <= cPoses.Length; i++)
                        {
                            if (FilterSelectable(PoseLabelFunc(i), model.CPose == i))
                            {
                                model.CPose = i;
                                comboChanged = true;
                            }
                        }

                        return comboChanged;
                    });
                }
                else if (model.CPose != 0)
                {
                    changed = true;
                    model.CPose = 0;
                }

                if ((model.AnimationType == AnimationType.Idle && model.CPose != 0) ||
                    model.AnimationType == AnimationType.DrawWeapon ||
                    model.AnimationType == AnimationType.Emote && emoteSheet.GetRowOrDefault(model.EmoteId)?.ActionTimeline[1].RowId != 0
                   )
                    changed |= ImGui.Checkbox("Skip animation intro", ref model.SkipIntro);
                else if (model.SkipIntro)
                {
                    changed = true;
                    model.SkipIntro = false;
                }

                if (model.SkipIntro)
                {
                    ImGui.SameLine();
                    changed |= ImGui.Checkbox("Disable physics", ref model.DisablePhysics);
                    ImGuiComponents.HelpMarker("Animation into skipping can cause excessive jiggling, check this to disable physics if that bothers you.");
                }
                else if (model.DisablePhysics)
                {
                    changed = true;
                    model.DisablePhysics = false;
                }

                if (changed && poseType != null && model.CPose > Services.EmoteService.GetEmotesByPoseType(poseType.Value).Length)
                {
                    changed = true;
                    model.CPose = 0;
                }
#if DEBUG
                //ImGui.Text($"PoseType: {poseType}");
#endif
            }

            animationModel = model;
            return changed;
        }
    }
}