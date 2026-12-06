using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;
using TitleEdit.Data.Persistence;
using TitleEdit.Utility;

namespace TitleEdit.PluginServices;

public class EmoteService() : GenericUnlockService<Emote>(Path.Join(ConfigurationService.GetBaseConfigDirectory().CreateSubdirectory(PersistanceConsts.DataFolder).FullName, PersistanceConsts.EmotesName))
{
    private const uint ExpressionCategoryRowId = 3;
    private const uint GroundSitModeRowId = 1;
    private const uint SitModeRowId = 2;
    private const uint SleepModeRowId = 3;
    private const uint DozeEmoteId = 13;
    private const uint SleepEmoteId = 88;
    private uint dozeIcon;

    private static readonly IReadOnlySet<uint> EmoteWhitelist = new HashSet<uint> { SleepEmoteId };

    public IReadOnlyList<Emote> SortedEmotes => sortedEmotes;
    public IReadOnlyList<Emote> SortedExpressions => sortedExpressions;
    public IReadOnlySet<uint> Emotes => emotes;

    private readonly HashSet<uint> emotes = [];
    private readonly List<Emote> sortedEmotes = [];
    private readonly List<Emote> sortedExpressions = [];

    public override void LoadData()
    {
        base.LoadData();
        dozeIcon = Services.DataManager.GetExcelSheet<Emote>()[DozeEmoteId].Icon;
        foreach (var emote in Services.DataManager.GetExcelSheet<Emote>())
        {
            if (!AllowedEmote(emote))
                continue;
            emotes.Add(emote.RowId);
        }

        BuildSortedEmoteList();
    }


    public unsafe AnimationModel GetCurrentAnimation(bool lastLocation = false)
    {
        var localPlayer = Services.ObjectTable.LocalPlayer;
        if (localPlayer == null || (lastLocation && !Services.ConfigurationService.SaveAnimation))
            return new();


        var cLocalPlayer = (BattleChara*)localPlayer.Address;
        if (cLocalPlayer->Mode == CharacterModes.EmoteLoop)
        {
            return new()
            {
                AnimationType = AnimationType.Emote,
                EmoteId = cLocalPlayer->EmoteController.EmoteId,
                SkipIntro = true,
                DisablePhysics = lastLocation && Services.ConfigurationService.SaveAnimationDisablePhysics
            };
        }
        else if (cLocalPlayer->Mode == CharacterModes.InPositionLoop)
        {
            if (Services.DataManager.Excel.GetSheet<Emote>().TryGetRow(cLocalPlayer->EmoteController.EmoteId, out var emote) && emote.EmoteMode is { IsValid: true, RowId: SitModeRowId or GroundSitModeRowId or SleepModeRowId })
            {
                return new()
                {
                    AnimationType = AnimationType.Emote,
                    EmoteId = emote.EmoteMode.Value.StartEmote.RowId,
                    CPose = cLocalPlayer->EmoteController.CPoseState,
                    SkipIntro = true,
                    DisablePhysics = lastLocation && Services.ConfigurationService.SaveAnimationDisablePhysics
                };
            }
        }
        else if (cLocalPlayer->IsWeaponDrawn)
        {
            return new()
            {
                AnimationType = AnimationType.DrawWeapon,
                CPose = cLocalPlayer->EmoteController.CurrentPoseType == EmoteController.PoseType.WeaponDrawn ? cLocalPlayer->EmoteController.CPoseState : (byte)0,
                SkipIntro = true,
                DisablePhysics = lastLocation && Services.ConfigurationService.SaveAnimationDisablePhysics
            };
        }

        if (lastLocation && Services.ConfigurationService.SaveAnimationIdleAsUnspecified)
            return new();
        return new()
        {
            AnimationType = AnimationType.Idle,
            CPose = cLocalPlayer->EmoteController.CurrentPoseType == EmoteController.PoseType.Idle ? cLocalPlayer->EmoteController.CPoseState : (byte)0,
            SkipIntro = true,
            DisablePhysics = lastLocation && Services.ConfigurationService.SaveAnimationDisablePhysics
        };
    }

    protected override void ItemUnlocked(Emote emote)
    {
        if (!AllowedEmote(emote)) return;
        emotes.Add(emote.RowId);
        BuildSortedEmoteList();
    }

    private bool AllowedEmote(Emote emote) =>
        // Filter out emotes that are hidden, nameless, commandless, timelineless or aren't unlocked
        EmoteWhitelist.Contains(emote.RowId) || !(
            emote.ActionTimeline[0].RowId == 0 || emote.Order == 0 ||
            emote.TextCommand.RowId == 0 || emote.Name.IsEmpty ||
            (emote.UnlockLink != 0 && !UnlockedItems.Contains(emote.RowId))
        );


    private void BuildSortedEmoteList()
    {
        sortedEmotes.Clear();
        sortedExpressions.Clear();
        foreach (var emote in Services.DataManager.GetExcelSheet<Emote>().OrderBy(row => row.Name.ToString()))
        {
            if (emotes.Contains(emote.RowId))
            {
                sortedEmotes.Add(emote);
                if (emote.EmoteCategory.RowId == ExpressionCategoryRowId)
                    sortedExpressions.Add(emote);
            }
        }
    }

    public uint GetIcon(Emote emote)
    {
        if (emote.RowId == SleepEmoteId)
            return dozeIcon;
        return emote.Icon;
    }


    public EmoteController.PoseType? GetPoseType(AnimationModel model)
    {
        switch (model.AnimationType)
        {
            case AnimationType.Idle:
                return EmoteController.PoseType.Idle;
            case AnimationType.DrawWeapon:
                return EmoteController.PoseType.WeaponDrawn;
            case AnimationType.Emote:
            {
                var nullableEmote = Services.DataManager.Excel.GetSheet<Emote>().GetRowOrDefault(model.EmoteId);
                if (nullableEmote == null)
                {
                    return EmoteController.PoseType.Idle;
                }

                var emote = nullableEmote.Value;
                // Looping emote
                if (emote.EmoteMode.ValueNullable?.ConditionMode == (byte)CharacterModes.EmoteLoop)
                {
                    return null;
                }

                // Sit on ground emote
                if (emote.EmoteMode.RowId == GroundSitModeRowId)
                {
                    return EmoteController.PoseType.GroundSit;
                }

                // Sit emote
                if (emote.EmoteMode.RowId == SitModeRowId)
                {
                    return EmoteController.PoseType.Sit;
                }

                // Sleep emote
                if (emote.EmoteMode.RowId == SleepModeRowId)
                {
                    return EmoteController.PoseType.Doze;
                }

                // Emote that leaves you with a drawn weapon
                if (emote.DrawsWeapon)
                {
                    return EmoteController.PoseType.WeaponDrawn;
                }

                return EmoteController.PoseType.Idle;
            }
            default:
                return null;
        }
    }


    public Span<ushort> GetEmotesByPoseType(EmoteController.PoseType poseType)
    {
        unsafe
        {
            return PoseTypeInfoList.Instance()->PoseTypeInfo[(int)poseType].EmotesSpan;
        }
    }

    public ushort? GetPoseEmote(EmoteController.PoseType? poseType, int poseId)
    {
        if (poseType == null || poseId == 0) return null;
        var poseEmotes = Services.EmoteService.GetEmotesByPoseType(poseType.Value);
        if (poseEmotes.Length <= poseId - 1) return null;
        return poseEmotes[poseId - 1];
    }

    protected override bool IsUnlocked(Emote item) => Services.UnlockState.IsEmoteUnlocked(item);

    protected override string StringValue(Emote item) => item.Name.ToString();
}