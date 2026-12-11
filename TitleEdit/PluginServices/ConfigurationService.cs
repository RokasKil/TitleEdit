using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Plugin;
using Dalamud.Utility;
using Newtonsoft.Json;
using TitleEdit.Data.Lobby;
using TitleEdit.Data.Persistence;
using TitleEdit.Utility;

namespace TitleEdit.PluginServices;

[Serializable]
public class ConfigurationService
{
    public int Version { get; set; } = 2;

    public bool TrackPlayerLocation = false;
    public bool PeriodicSaving = true;
    public int SavePeriod = 10;
    public bool SaveLayout = true;
    public bool SaveLayoutInInstance = true;
    public bool SaveHousing = true;
    public bool SaveMount = true;
    public bool SaveBgm = true;
    public bool SaveTime = true;
    public bool SaveAnimation = true;
    public bool SaveAnimationIdleAsUnspecified = false;
    public bool SaveAnimationDisablePhysics = false;
    public bool DrawCharacterSelectButton = true;
    public CameraFollowMode CameraFollowMode = CameraFollowMode.ModelPosition;
    public CharacterDisplayTypeOption GlobalDisplayType = new()
    {
        Type = CharacterDisplayType.Preset,
        PresetPath = "?/AetherialSea.json"
    };
    public CharacterDisplayTypeOption NoCharacterDisplayType = new()
    {
        Type = CharacterDisplayType.Preset,
        PresetPath = "?/AetherialSea.json"
    };

    /// <remarks>
    /// Replaced by <see cref="CharacterOverrides"/>
    /// </remarks>
    [Obsolete]
    public List<KeyValuePair<ulong, CharacterDisplayTypeOption>> DisplayTypeOverrides = [];

    public TitleDisplayTypeOption TitleDisplayTypeOption = new()
    {
        Type = TitleDisplayType.Preset,
        PresetPath = "?/Dawntrail.json"
    };

    public TitleScreenLogo TitleScreenLogo = TitleScreenLogo.Dawntrail;
    public bool OverridePresetTitleScreenLogo = false;
    public bool DisplayTitleToast = false;
    public bool DebugLogging = false;
    public bool SettingsMigrated = false;
    public UiColorModel TitleScreenColor = UiColors.Dawntrail;
    public bool OverridePresetTitleScreenColor = false;
    public bool UseCharacterNameAsAuthor = true;
    public string DefaultAuthorName = "";
    public bool HideCharacterSelectNames = false;
    public TitleScreenMovie TitleScreenMovie = TitleScreenMovie.Dawntrail;
    public bool OverridePresetTitleScreenMovie = false;
    public string? LastExportLocation;
    public string? LastImportLocation;
    public bool DontInterruptMusicOnSceneSwitch = true;
    public bool SeasonalEasterEggs = true;
    public bool HideBuiltInPresets = false;
    public bool HideVanillaPresets = false;
    public AnimationModel Animation = new();
    public bool OverridePresetAnimation = false;
    public List<KeyValuePair<ulong, (CharacterDisplayTypeOption, AnimationModel)>> CharacterOverrides = [];

    [NonSerialized]
    public bool IgnoreSeasonalDateCheck = false;

    [NonSerialized]
    private string filePath = null!;

    public static ConfigurationService Initialize(IDalamudPluginInterface pluginInterface)
    {
        ConfigurationService configurationService;
        string filePath = Path.Join(GetBaseConfigDirectory().CreateSubdirectory(PersistanceConsts.ConfigFolder).FullName, PersistanceConsts.ConfigName);
        if (File.Exists(filePath))
        {
            configurationService = Services.MigrationService.MigrateConfigurationService(File.ReadAllText(filePath)) ?? new();
        }
        else
        {
            configurationService = new();
        }

        configurationService.filePath = filePath;
        return configurationService;
    }

    public (CharacterDisplayTypeOption, AnimationModel)? GetCharacterOverride(ulong contentId)
    {
        var index = CharacterOverrides.FindIndex(displayOverride => displayOverride.Key == contentId);
        if (index != -1)
            return CharacterOverrides[index].Value;
        return null;
    }

    public CharacterDisplayTypeOption? GetCharacterDisplayOverride(ulong contentId)
    {
        var displayOverride = GetCharacterOverride(contentId);
        if (displayOverride != null && displayOverride?.Item1.Type != CharacterDisplayType.Unspecified)
            return displayOverride!.Value.Item1;
        return null;
    }

    public AnimationModel? GetCharacterAnimationOverride(ulong contentId)
    {
        var displayOverride = GetCharacterOverride(contentId);
        if (displayOverride != null && displayOverride?.Item2.AnimationType != AnimationType.Unspecified)
            return displayOverride!.Value.Item2;
        return null;
    }

    public void Save()
    {
        Services.Log.Verbose("Saving configuration");
        FilesystemUtil.WriteAllTextSafe(filePath, JsonConvert.SerializeObject(this, Formatting.Indented));
    }

    public static DirectoryInfo GetBaseConfigDirectory()
    {
        return Services.PluginInterface.ConfigDirectory.CreateSubdirectory(PersistanceConsts.BaseFolder);
    }
}