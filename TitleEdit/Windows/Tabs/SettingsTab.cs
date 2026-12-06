using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using TitleEdit.Utility;

namespace TitleEdit.Windows.Tabs
{
    internal class SettingsTab : AbstractTab
    {
        public override string Title => "Settings";

        public override void Draw()
        {
            base.Draw();
            if (SettingCheckbox($"Track player location##{Title}", ref Services.ConfigurationService.TrackPlayerLocation))
            {
                Services.LayoutService.SettingsUpdated();
            }

            ImGuiComponents.HelpMarker("Continously track player location to show your character at the location you logged off");
            using (ImRaii.Disabled(!Services.ConfigurationService.TrackPlayerLocation))
            {
                SettingCheckbox($"Save periodically", ref Services.ConfigurationService.PeriodicSaving);
                using (ImRaii.Enabled()) ImGuiComponents.HelpMarker("Periodically save incase of a crash or process termination");

                ImGui.SetNextItemWidth(6f * ImGui.GetFontSize());
                var savePeriod = Services.ConfigurationService.SavePeriod;
                if (ImGui.InputInt($"Save period in seconds", ref savePeriod))
                {
                    Services.ConfigurationService.SavePeriod = Math.Max(1, savePeriod);
                    Services.ConfigurationService.Save();
                }

                using var color = ImRaii.PushColor(ImGuiCol.Text, GuiUtils.WarningColor);
                if (SettingCheckbox($"Experimental: Save layout", ref Services.ConfigurationService.SaveLayout))
                {
                    Services.LayoutService.SettingsUpdated();
                    Services.LocationService.LayoutSettingsUpdated();
                }

                color.Pop();
                using (ImRaii.Enabled()) ImGuiComponents.HelpMarker("Experimental feature to save world layout (e.g. changes that happen when you progress MSQ).\nWorks fairly well out in the world but often has issues in instances.");
                color.Push(ImGuiCol.Text, GuiUtils.WarningColor);
                if (SettingCheckbox($"Experimental: Save layout in instance", ref Services.ConfigurationService.SaveLayoutInInstance))
                {
                    Services.LayoutService.SettingsUpdated();
                    Services.LocationService.LayoutSettingsUpdated();
                }

                color.Pop();
                using (ImRaii.Enabled()) ImGuiComponents.HelpMarker("Rescanning the layout after something changes may potentially cause stuttering on low-end systems.\nYou can switch that functionality off while specifically in instance");
                color.Push(ImGuiCol.Text, GuiUtils.WarningColor);
                if (SettingCheckbox($"Experimental: Save housing layout", ref Services.ConfigurationService.SaveHousing))
                {
                    Services.LayoutService.SettingsUpdated();
                    Services.LocationService.LayoutSettingsUpdated();
                }

                color.Pop();

                SettingCheckbox($"Save emote", ref Services.ConfigurationService.SaveAnimation);
                using (ImRaii.Enabled()) ImGuiComponents.HelpMarker("Saves your /cpose type, drawn weapon state and looping emotes like dances and sitting.");
                using (ImRaii.Disabled(!Services.ConfigurationService.SaveAnimation))
                {
                    SettingCheckbox($"Disable character physics", ref Services.ConfigurationService.SaveAnimationDisablePhysics);
                    using (ImRaii.Enabled()) ImGuiComponents.HelpMarker("Some emotes or poses can cause excessive jiggling, check this to disable physics if that bothers you.\nThis only affects character select screen when this specific Last Location preset is used.");
                    SettingCheckbox($"Save idle state as unspecified", ref Services.ConfigurationService.SaveAnimationIdleAsUnspecified);
                    using (ImRaii.Enabled()) ImGuiComponents.HelpMarker("Saves the base standing pose as an unspecified emote which allows your global emote setting to override it.\nUseful when you want the plugin to remember that you were sitting on a bench but still play something else when you were just standing.");
                }

                SettingCheckbox($"Save mount", ref Services.ConfigurationService.SaveMount);
                SettingCheckbox($"Save song", ref Services.ConfigurationService.SaveBgm);
                SettingCheckbox($"Save Eorzea time", ref Services.ConfigurationService.SaveTime);
                ImGuiComponents.HelpMarker("If unchecked in-game time will be used instead of the time you logged off at.");
            }

            ImGui.Separator();
            SettingCheckbox($"Don't restart the BGM when switching between scenes where the same BGM is used", ref Services.ConfigurationService.DontInterruptMusicOnSceneSwitch);
            SettingCheckbox($"Enable seasonal easter eggs", ref Services.ConfigurationService.SeasonalEasterEggs);
            ImGui.Separator();
            SettingCheckbox($"Add a button to character select screen that opens this window", ref Services.ConfigurationService.DrawCharacterSelectButton);
            SettingCheckbox($"Display the name of the current screen when loaded", ref Services.ConfigurationService.DisplayTitleToast);
            if (SettingCheckbox($"Hide character names in character select", ref Services.ConfigurationService.HideCharacterSelectNames))
            {
                Services.LobbyService.HideCharacterSelectNamesSettingUpdated();
            }

            ImGuiComponents.HelpMarker("To hide your name when sharing character select presets");
            ImGui.Separator();
            SettingCheckbox($"Use the logged in character's name as default preset author name", ref Services.ConfigurationService.UseCharacterNameAsAuthor);
            using (ImRaii.Disabled(Services.ConfigurationService.UseCharacterNameAsAuthor))
                if (ImGui.InputText($"Default author name", ref Services.ConfigurationService.DefaultAuthorName, 256))
                    Services.ConfigurationService.Save();
            SettingCheckbox($"Hide built in presets", ref Services.ConfigurationService.HideBuiltInPresets);
            ImGuiComponents.HelpMarker("This will also remove them from the random pool");
            SettingCheckbox($"Hide vanilla presets", ref Services.ConfigurationService.HideVanillaPresets);
            ImGuiComponents.HelpMarker("This will also remove them from the random pool");
        }

        private bool SettingCheckbox(string label, ref bool value, bool save = true)
        {
            if (ImGui.Checkbox(label, ref value))
            {
                if (save) Services.ConfigurationService.Save();
                return true;
            }

            return false;
        }
    }
}