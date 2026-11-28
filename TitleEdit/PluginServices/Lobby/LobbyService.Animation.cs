using System;
using System.Linq;
using Dalamud.Hooking;
using Dalamud.Utility.Signatures;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.System.Scheduler;
using Lumina.Excel.Sheets;
using TitleEdit.Data.Animation;
using TitleEdit.Data.BGM;
using TitleEdit.Data.Character;
using TitleEdit.Data.Lobby;
using TitleEdit.Data.Persistence;
using TitleEdit.Extensions;
using TitleEdit.Utility;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace TitleEdit.PluginServices.Lobby;

public unsafe partial class LobbyService
{
    // timeline, bool drawn, bool playAnimation
    [Signature("E8 ?? ?? ?? ?? E9 ?? ?? ?? ?? C6 85")]
    private readonly delegate* unmanaged<TimelineContainer*, byte, byte, void> setWeaponDrawnState = null!;
    // Not sure what it exactly sets up but calling this fixes weapon stance animations
    [Signature("E8 ?? ?? ?? ?? 48 8B 43 ?? 48 8B 0D")]
    private readonly delegate* unmanaged<TimelineContainer*, void> setupTimeline = null!;
    // Processes changes to emote state, activates timelines and so on
    [Signature("E8 ?? ?? ?? ?? EB ?? 41 C6 46 ?? ?? EB")]
    private readonly delegate* unmanaged<Character*, void> updateCharacterAnimations = null!;
    // Not sure what the byte params do, always pass 0
    [Signature("E9 ?? ?? ?? ?? 48 8B 43 ?? 0F B6 88")]
    private readonly delegate* unmanaged<EmoteController*, byte, byte, void> stopEmote = null!;

    private Hook<TimelineContainer.Delegates.PlayActionTimeline> playActionTimelineHook = null!;
    private Hook<StartWeaponTimelineDelegate> startWeaponTimelineDelegateHook = null!;
    private Hook<TimelineGroupPlayActionDelegate> timelineGroupPlayActionHook = null!;

    private delegate void StartWeaponTimelineDelegate(ActionTimelineManager* param1, ulong param2, int param3, ulong param4, ulong param5, uint param6, int animationTransitionLength, byte param8, ulong param9, ulong param10, float param11);

    private delegate IntPtr TimelineGroupPlayActionDelegate(ulong param1, ulong param2, AnimationSettings* infoData, uint param4, ulong param5, ulong param6, byte param7);

    private int? animationTransitionLengthOverride = null;
    private bool animationSkipIntro = false;
    private bool animationSkipLoop = false;

    private IDisposable SkipAnimationTransition(bool condition = true)
    {
        if (condition) animationTransitionLengthOverride = 1;
        return new ActionDisposable(() => animationTransitionLengthOverride = null);
    }

    private IDisposable SkipAnimationIntro(bool condition = true)
    {
        if (condition) animationSkipIntro = true;
        return new ActionDisposable(() => animationSkipIntro = false);
    }

    private IDisposable SkipAnimationLoop(bool condition = true)
    {
        if (condition) animationSkipLoop = true;
        return new ActionDisposable(() => animationSkipLoop = false);
    }

    private void HookAnimation()
    {
        playActionTimelineHook = Hook<TimelineContainer.Delegates.PlayActionTimeline>(TimelineContainer.Addresses.PlayActionTimeline.String, PlayActionTimelineHookDetour);
        startWeaponTimelineDelegateHook = Hook<StartWeaponTimelineDelegate>("E8 ?? ?? ?? ?? 41 0F B7 55 ?? 44 0F B7 C5", StartWeaponTimelineDelegateHookDetour);
        timelineGroupPlayActionHook = Hook<TimelineGroupPlayActionDelegate>("E8 ?? ?? ?? ?? 48 8B 4C 24 ?? 8D 7E", TimelineGroupPlayActionHookDetour);
    }

    private IntPtr TimelineGroupPlayActionHookDetour(ulong param1, ulong param2, AnimationSettings* infoData, uint param4, ulong param5, ulong param6, byte param7)
    {
        if (animationTransitionLengthOverride != null && infoData != null)
            infoData->AnimationTransitionLength = animationTransitionLengthOverride.Value;
        return timelineGroupPlayActionHook.Original(param1, param2, infoData, param4, param5, param6, param7);
    }

    private void StartWeaponTimelineDelegateHookDetour(ActionTimelineManager* param1, ulong param2, int param3, ulong param4, ulong param5, uint param6, int animationTransitionLength, byte param8, ulong param9, ulong param10, float param11)
    {
        // Services.Log.Debug($"StartWeaponTimelineDelegateHookDetour {(IntPtr)param1:X} {param2:x} {param3:x} {param4:x} {param5:x} {param6:x} {animationTransitionLength:x} {param8:x} {param9:x} {param10:x} {param11}");
        if (animationTransitionLengthOverride != null)
            animationTransitionLength = animationTransitionLengthOverride.Value;
        startWeaponTimelineDelegateHook.Original.Invoke(param1, param2, param3, param4, param5, param6, animationTransitionLength, param8, param9, param10, param11);
    }

    private bool PlayActionTimelineHookDetour(TimelineContainer* thisPtr, ushort introId, ushort loopId, void* a4)
    {
        if (animationSkipLoop)
            loopId = 0;
        if (animationSkipIntro)
            introId = 0;


        if (a4 != null && animationTransitionLengthOverride != null)
        {
            ((AnimationSettings*)a4)->AnimationTransitionLength = animationTransitionLengthOverride.Value;
        }

        return playActionTimelineHook.Original(thisPtr, introId, loopId, a4);
    }

    private void SetupCharacterAnimations(Character* character, ulong contentId)
    {
        setupTimeline(&character->Timeline);
        character->Vfx.VoiceId = AgentLobby->LobbyData.LobbyUIClient.CurrentDataCenterCharacters
            .Where(entry => entry.ContentId == contentId)
            .Select(entry => entry.ClientSelectData.VoiceId)
            .FirstOrDefault();
    }

    private void ResetCharacterAnimationState(Character* character)
    {
        if (character == null) return;
        using var skipTransitionLength = SkipAnimationTransition();
        using var skipIntro = SkipAnimationIntro();
        // using (SkipAnimationLoop())
        //     if (character->Mode != CharacterModes.Mounted)
        //         character->SetMode(CharacterModes.Normal, 0);
        updateCharacterAnimations(character);
        character->Timeline.LipsOverride = 0;
        stopEmote(&character->EmoteController, 0, 0);
        updateCharacterAnimations(character);
        setWeaponDrawnState(&character->Timeline, 0, 0);
        updateCharacterAnimations(character);
    }

    public void Animate() => Animate(CurrentCharacter, CurrentContentId, characterSelectLocationModel);

    private void Animate(Character* character, ulong contentId, LocationModel locationModel)
    {
        if (character == null) return;
        var model = GetAnimationModel(contentId, locationModel);
        Services.Log.Debug($"Animating {contentId:X}: {model.AnimationType} {model.EmoteId} {model.FaceId} {model.CPose} {model.SkipIntro} {Services.LayoutService.LayoutInitialized} {Services.LayoutService.LayoutManager->InitState}");
        SetupCharacterAnimations(character, contentId);
        ResetCharacterAnimationState(character);
        if (model.AnimationType == AnimationType.Unspecified) return; // shouldn't ever happen
        if (model.FaceId != 0 && Services.DataManager.GetExcelSheet<Emote>().TryGetRow(model.FaceId, out var faceEmote))
            character->Timeline.LipsOverride = (ushort)faceEmote.ActionTimeline[0].RowId;
        if (model.AnimationType == AnimationType.DrawWeapon)
        {
            if (model.SkipIntro)
            {
                using var skipTransition = SkipAnimationTransition();
                setWeaponDrawnState(&character->Timeline, 1, 0);
                updateCharacterAnimations(character);
            }
            else
                setWeaponDrawnState(&character->Timeline, 1, 1);
        }

        if (model.AnimationType == AnimationType.Emote)
        {
            var options = new EmoteController.PlayEmoteOption();
            options.DisableLogMessage = true;
            options.DisableSitDownAnimation = true;
            using var skipTransition = SkipAnimationTransition(model.SkipIntro);
            using var skipIntro = SkipAnimationIntro(model.SkipIntro);
            character->EmoteController.PlayEmote(model.EmoteId, &options);
            if (model.SkipIntro)
                updateCharacterAnimations(character);
        }

        if (model.CPose != 0)
        {
            var poseId = model.CPose - 1;
            var poseType = Services.EmoteService.GetPoseType(model);
            if (poseType == null) return;
            var emotes = Services.EmoteService.GetEmotesByPoseType(poseType.Value);
            if (emotes.Length <= poseId) return;
            var options = new EmoteController.PlayEmoteOption();
            using var skipTransition = SkipAnimationTransition(model is { SkipIntro: true, AnimationType: (AnimationType.Idle or AnimationType.DrawWeapon) });
            using var skipIntro = SkipAnimationIntro(model is { SkipIntro: true, AnimationType: (AnimationType.Idle or AnimationType.DrawWeapon) });
            character->EmoteController.PlayEmote(emotes[poseId], &options);
            updateCharacterAnimations(character);
        }

        // character->RenderFlags = (VisibilityFlags)0x0;
    }

    private AnimationModel GetAnimationModel(ulong contentId, LocationModel model)
    {
        var characterAnimationOverride = Services.ConfigurationService.GetCharacterAnimationOverride(contentId);
        var globalAnimationOverride = Services.ConfigurationService.Animation;
        return characterAnimationOverride ??
               (Services.ConfigurationService.OverridePresetAnimation ||
                model.Animation.AnimationType == AnimationType.Unspecified
                   ? globalAnimationOverride
                   : model.Animation);
    }
}