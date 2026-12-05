using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Dalamud.Hooking;
using Dalamud.Utility.Signatures;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Physics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Scheduler;
using FFXIVClientStructs.Interop;
using Lumina.Excel.Sheets.Experimental;
using TitleEdit.Data.Animation;
using TitleEdit.Data.Lobby;
using TitleEdit.Data.Persistence;
using TitleEdit.Utility;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

#pragma warning disable PendingExcelSchema

namespace TitleEdit.PluginServices.Lobby;

public unsafe partial class LobbyService
{
    private const double DefaultPoseDelay = 0.5;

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
    // Finalizes the timeline, wiping the animation state, used for resetting
    [Signature("40 53 48 83 EC ?? 48 8B 41 ?? 48 8B D9 48 8B 0D")]
    private readonly delegate* unmanaged<TimelineContainer*, void> finalizeTimeline = null!;
    // Initializes a finalized time, allowing for animations to play again
    [Signature("E8 ?? ?? ?? ?? 48 8D 8B ?? ?? ?? ?? E8 ?? ?? ?? ?? 44 8B E8")]
    private readonly delegate* unmanaged<TimelineContainer*, void> initializeTimeline = null!;
    // [Signature("E8 ?? ?? ?? ?? 66 89 7B ?? EB")]
    // private readonly delegate* unmanaged<EmoteController*, EmoteController.PoseType, byte, EmoteController.PlayEmoteOption*, void> setPose = null!;


    private Hook<TimelineContainer.Delegates.PlayActionTimeline> playActionTimelineHook = null!;
    private Hook<StartWeaponTimelineDelegate> startWeaponTimelineDelegateHook = null!;
    private Hook<TimelineGroupPlayActionDelegate> timelineGroupPlayActionHook = null!;
    // private Hook<PlayTimelineInnerDelegate> playTimelineInnerHook = null!;
    private Hook<CharacterFinalizerDelegate> characterFinalizerHook = null!;
    private Hook<GetRedrawTransitionOpacityDelegate> getRedrawTransitionOpacityHook = null!;

    private delegate void StartWeaponTimelineDelegate(ActionTimelineManager* param1, ulong param2, int param3, ulong param4, ulong param5, uint param6, int animationTransitionLength, byte param8, ulong param9, ulong param10, float param11);

    private delegate IntPtr TimelineGroupPlayActionDelegate(ulong param1, ulong param2, AnimationSettings* infoData, uint param4, ulong param5, ulong param6, byte param7);

    private delegate IntPtr PlayTimelineInnerDelegate(ActionTimelineSequencer* sequencer, ushort param2, uint param3, ulong param4, ulong param5);

    private delegate void GetRedrawTransitionOpacityDelegate(IntPtr unk, float* f1, float* f2);

    private delegate void CharacterFinalizerDelegate(Character* character);

    private MemoryRewriter? drawOffsetNopRewriter;

    private int? animationTransitionLengthOverride = null;
    private bool animationSkipIntro = false;
    private bool animationSkipLoop = false;

    private readonly HashSet<IntPtr> debonedCharacters = [];
    private readonly HashSet<IntPtr> delayedRenderCharacters = [];
    private readonly Dictionary<IntPtr, CancellationTokenSource> characterRenderCts = [];

    private ulong? contentIdToDebone = null;

    private double queuedPoseDelay;
    private uint queuedPoseEmoteId;
    private byte queuedPoseId;
    private EmoteController.PoseType queuedPoseType;
    private ulong? contentIdToPose;

    private void HookAnimation()
    {
        playActionTimelineHook = Hook<TimelineContainer.Delegates.PlayActionTimeline>(TimelineContainer.Addresses.PlayActionTimeline.String, PlayActionTimelineHookDetour);
        // startWeaponTimelineDelegateHook = Hook<StartWeaponTimelineDelegate>("E8 ?? ?? ?? ?? 41 0F B7 55 ?? 44 0F B7 C5", StartWeaponTimelineDelegateHookDetour);
        timelineGroupPlayActionHook = Hook<TimelineGroupPlayActionDelegate>("E8 ?? ?? ?? ?? 48 8B 4C 24 ?? 8D 7E", TimelineGroupPlayActionHookDetour);
        // playTimelineInnerHook = Hook<PlayTimelineInnerDelegate>("E8 ?? ?? ?? ?? E9 ?? ?? ?? ?? 44 38 75", PlayTimelineInnerHookDetour);
        characterFinalizerHook = Hook<CharacterFinalizerDelegate>("48 89 5C 24 ?? 48 89 74 24 ?? 57 48 83 EC ?? 48 8D 05 ?? ?? ?? ?? 48 8B D9 48 89 01 48 8D 05 ?? ?? ?? ?? 48 89 81 ?? ?? ?? ?? 48 81 C1", CharacterFinalizerHookDetour);
        getRedrawTransitionOpacityHook = Hook<GetRedrawTransitionOpacityDelegate>("E8 ?? ?? ?? ?? 0F B6 46 ?? 33 D2 44 0F B6 76", GetRedrawTransitionOpacityHookDetour);
        drawOffsetNopRewriter = new MemoryRewriter("E8 ?? ?? ?? ?? 0F 28 74 24 ?? 80 3D", "90 90 90 90 90");
    }

    private void GetRedrawTransitionOpacityHookDetour(IntPtr unk, float* modelOpacity, float* lodOpacity)
    {
        getRedrawTransitionOpacityHook.Original(unk, modelOpacity, lodOpacity);
        if (LobbyType != GameLobbyType.CharaSelect) return;
        *modelOpacity = 1f;
        if (contentIdToDebone == null) return;
        if (contentIdToDebone == CurrentContentId && CurrentCharacter != null)
            DeboneCharacter(CurrentCharacter);
        contentIdToDebone = null;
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
        using (SkipAnimationLoop())
            if (character->Mode != CharacterModes.Mounted)
                character->SetMode(CharacterModes.Normal, 0);
        character->Timeline.LipsOverride = 0;
        character->Timeline.BaseOverride = 0;
        stopEmote(&character->EmoteController, 0, 0);
        setWeaponDrawnState(&character->Timeline, 0, 0);
        updateCharacterAnimations(character);
    }

    public void Animate() => Animate(CurrentCharacter, CurrentContentId, characterSelectLocationModel);

    private void Animate(Character* character, ulong contentId, LocationModel locationModel)
    {
        if (character == null) return;
        var model = GetAnimationModel(contentId, locationModel);
        var poseType = Services.EmoteService.GetPoseType(model);
        Services.Log.Debug($"Animating {contentId:X}: {model.AnimationType} {model.EmoteId} {model.FaceId} {model.CPose} {model.SkipIntro} {Services.LayoutService.LayoutInitialized} {Services.LayoutService.LayoutManager->InitState}");
        SetupCharacterAnimations(character, contentId);
        ResetCharacterAnimationState(character);
        ClearPoseQueue();
        if (model is { DisablePhysics: false, SkipIntro: false } && debonedCharacters.Contains((IntPtr)character))
        {
            contentIdToDebone = null;
            RedrawCharacter(character);
            debonedCharacters.Remove((IntPtr)character);
        }

        if (model.AnimationType == AnimationType.Unspecified) return; // shouldn't ever happen

        if (model.FaceId != 0 && Services.DataManager.GetExcelSheet<Emote>().TryGetRow(model.FaceId, out var faceEmote))
            character->Timeline.LipsOverride = (ushort)faceEmote.ActionTimeline[0].RowId;
        // TODO: The whole mount thing needs improving before I attempt to tack emotes on top
        if (character->Mode == CharacterModes.Mounted)
            return;

        if (model.AnimationType == AnimationType.DrawWeapon)
        {
            if (character->Mode == CharacterModes.Mounted)
                return;
            if (model.SkipIntro)
            {
                RedrawCharacter(character);
                using var skipTransition = SkipAnimationTransition();
                setWeaponDrawnState(&character->Timeline, 1, 0);
                updateCharacterAnimations(character);
            }
            else
            {
                setWeaponDrawnState(&character->Timeline, 1, 1);
                QueuePose(contentId, model.CPose, poseType);
            }
        }

        if (model.CPose != 0 && character->Mode != CharacterModes.Mounted && (model.SkipIntro || model.AnimationType == AnimationType.Idle))
        {
            if (model.AnimationType != AnimationType.DrawWeapon)
                RedrawCharacter(character);
            var poseId = Services.EmoteService.GetPoseEmote(poseType, model.CPose);
            if (poseId == null) return;

            using var skipTransition = SkipAnimationTransition(model.SkipIntro);
            using var skipIntro = SkipAnimationIntro(model.SkipIntro);
            var options = new EmoteController.PlayEmoteOption();
            character->EmoteController.PlayEmote(poseId.Value, &options);
            character->EmoteController.SetPose(poseType!.Value, model.CPose);
            // updateCharacterAnimations(character);
        }
        else if (model.AnimationType == AnimationType.Emote)
        {
            if (Services.DataManager.Excel.GetSheet<Emote>().TryGetRow(model.EmoteId, out var emote) &&
                (character->Mode != CharacterModes.Mounted || emote.UsableWhenMounted))
            {
                if (model.SkipIntro)
                    RedrawCharacter(character);
                using var skipTransition = SkipAnimationTransition(model.SkipIntro);
                using var skipIntro = SkipAnimationIntro(model.SkipIntro);
                var options = new EmoteController.PlayEmoteOption();
                character->EmoteController.PlayEmote(model.EmoteId, &options);
                if (model.SkipIntro)
                    updateCharacterAnimations(character);
                else
                    QueuePose(contentId, model.CPose, poseType);
            }
            else
                return;
        }

        if (model.DisablePhysics)
            contentIdToDebone = contentId;
    }

    private void QueuePose(ulong contentId, byte poseIdx, EmoteController.PoseType? poseType)
    {
        var poseId = Services.EmoteService.GetPoseEmote(poseType, poseIdx);
        if (poseId == null)
        {
            ClearPoseQueue();
            return;
        }

        queuedPoseDelay = DefaultPoseDelay;
        queuedPoseEmoteId = poseId.Value;
        queuedPoseType = poseType!.Value;
        queuedPoseId = poseIdx;
        contentIdToPose = contentId;
    }

    private void ClearPoseQueue()
    {
        contentIdToPose = null;
    }

    private void RedrawCharacter(Character* character)
    {
        character->DisableDraw();
        character->EnableDraw();
    }


    public bool IsCharacterIdle(Character* character) =>
        character->Timeline.TimelineSequencer.GetSlotTimeline(0) is (3 or 34 or 654 or 643 or 585) && character->Timeline.TimelineSequencer.GetSlotTimeline(1) == 0;

    private void AnimationTick()
    {
        if (LobbyType != GameLobbyType.CharaSelect) return;
        if (contentIdToPose == null) return;
        if (contentIdToPose != CurrentContentId)
        {
            ClearPoseQueue();
            return;
        }

        if (CurrentCharacter == null || !IsCharacterIdle(CurrentCharacter)) return;
        queuedPoseDelay -= Services.Framework.UpdateDelta.TotalSeconds;
        if (queuedPoseDelay > 0) return;
        ClearPoseQueue();
        CurrentCharacter->EmoteController.SetPose(queuedPoseType, queuedPoseId);
    }

    private IEnumerable<Pointer<BoneSimulator>> GetCharacterBoneSimulators(Character* character)
    {
        var drawObject = (CharacterBase*)(character->DrawObject);
        if (drawObject == null) return [];
        var bonePhysicsModule = drawObject->BonePhysicsModule;
        if (bonePhysicsModule == null) return [];
        return bonePhysicsModule->BoneSimulators.BoneSimulator_1
            .Concat(bonePhysicsModule->BoneSimulators.BoneSimulator_2)
            .Concat(bonePhysicsModule->BoneSimulators.BoneSimulator_3)
            .Concat(bonePhysicsModule->BoneSimulators.BoneSimulator_4);
    }

    private void DeboneCharacter(Character* character)
    {
        foreach (var characterBoneSimulator in GetCharacterBoneSimulators(character))
        {
            if (characterBoneSimulator.IsNull) continue;
            var skeleton = characterBoneSimulator.Value->Skeleton;
            // clearing and setting the skeleton just brick the simulator
            characterBoneSimulator.Value->ClearSkeleton();
            characterBoneSimulator.Value->SetSkeleton(skeleton);
        }

        debonedCharacters.Add((IntPtr)character);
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

    private IntPtr TimelineGroupPlayActionHookDetour(ulong param1, ulong param2, AnimationSettings* infoData, uint param4, ulong param5, ulong param6, byte param7)
    {
        if (animationTransitionLengthOverride != null && infoData != null)
        {
            infoData->AnimationTransitionLength = animationTransitionLengthOverride.Value;
        }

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
        return playActionTimelineHook.Original(thisPtr, introId, loopId, a4);
    }

    // private IntPtr PlayTimelineInnerHookDetour(ActionTimelineSequencer* sequencer, ushort param2, uint param3, ulong param4, ulong param5)
    // {
    //     var container = (TimelineContainer*)((IntPtr)sequencer - 0x10);
    //     var ownerAddress = (IntPtr)container->OwnerObject;
    //     if (delayedRenderCharacters.Contains(ownerAddress))
    //     {
    //         Services.Log.Debug($"[PlayTimelineInnerHookDetour] drawing {ownerAddress:X}");
    //         // when characters get drawn for the first time the weapon animations only start on the next frame which
    //         // when combined with skip intro can show character with their weapon drawn but the book just opening
    //         animationTransitionLengthOverride = 0;
    //         if (characterRenderCts.TryGetValue(ownerAddress, out var previousCts)) previousCts.Cancel();
    //         var cts = new CancellationTokenSource();
    //         characterRenderCts[ownerAddress] = cts;
    //         Services.Framework.RunOnTick(() => container->OwnerObject->SetVisibility(0), delayTicks: 1, cancellationToken: cts.Token);
    //         Services.Framework.RunOnTick(() => animationTransitionLengthOverride = null, delayTicks: 1);
    //         delayedRenderCharacters.Remove(ownerAddress);
    //         return playTimelineInnerHook.Original(sequencer, param2, param3, param4, param5);
    //     }
    //
    //     return playTimelineInnerHook.Original(sequencer, param2, param3, param4, param5);
    // }

    private void CharacterFinalizerHookDetour(Character* character)
    {
        Services.Log.Debug($"[CharacterFinalizerHookDetour]");
        debonedCharacters.Remove((IntPtr)character);
        delayedRenderCharacters.Remove((IntPtr)character);
        if (characterRenderCts.Remove((IntPtr)character, out var cts)) cts.Cancel();
        characterFinalizerHook.Original(character);
    }


    private IDisposable SkipAnimationTransition(bool condition = true)
    {
        if (condition) animationTransitionLengthOverride = 0;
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

    private void DisposeAnimation()
    {
        drawOffsetNopRewriter?.Dispose();
    }
}