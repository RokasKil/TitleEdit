using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;
using TitleEdit.Data.Persistence;
using TitleEdit.Utility;

namespace TitleEdit.PluginServices;

public class EmoteService : AbstractService
{
    private const uint ExpressionCategoryRowId = 3;
    private const uint GroundSitModeRowId = 1;
    private const uint SitModeRowId = 2;
    private const uint SleepModeRowId = 3;
    private const uint DozeEmoteId = 88;
    private const uint SleepEmoteId = 88;
    private uint dozeIcon;

    private static readonly IReadOnlySet<uint> EmoteBlacklist = new HashSet<uint> { 0 };
    private static readonly IReadOnlySet<uint> EmoteWhitelist = new HashSet<uint> { SleepEmoteId };

    public IReadOnlyList<Emote> SortedEmotes => sortedEmotes;
    public IReadOnlyList<Emote> SortedExpressions => sortedExpressions;
    public IReadOnlySet<uint> Emotes => emotes;

    private readonly HashSet<uint> emotes = [];
    private readonly List<Emote> sortedEmotes = [];
    private readonly List<Emote> sortedExpressions = [];

    public override void LoadData()
    {
        dozeIcon = Services.DataManager.GetExcelSheet<Emote>()[13].Icon;
        var unlockedEmotes = ReadEmotes();
        foreach (var emote in Services.DataManager.GetExcelSheet<Emote>())
        {
            // if (!EmoteWhitelist.Contains(emote.RowId) && (
            //         EmoteBlacklist.Contains(emote.RowId) ||
            //         emote.Order == 0 || emote.TextCommand.RowId == 0 || emote.Name.IsEmpty ||
            //         (emote.UnlockLink != 0 && !unlockedEmotes.Contains(emote.UnlockLink)))
            //    )
            if (!EmoteWhitelist.Contains(emote.RowId) && (
                    EmoteBlacklist.Contains(emote.RowId) ||
                    emote.Order == 0 || emote.TextCommand.RowId == 0 || emote.Name.IsEmpty)
               )
                continue;
            emotes.Add(emote.RowId);
        }

        BuildSortedEmoteList();
    }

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

    private HashSet<uint> ReadEmotes()
    {
        return [];
    }

    public override void Init()
    {
        base.Init();
    }

    public override void Dispose()
    {
        base.Dispose();
    }
}