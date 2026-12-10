using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Hooking;
using Dalamud.Utility.Signatures;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Physics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Interop;
using Lumina.Excel.Sheets.Experimental;
using TitleEdit.Data.Character;
using TitleEdit.Data.Lobby;
using TitleEdit.Data.Persistence;
using TitleEdit.Utility;
using Character = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

#pragma warning disable PendingExcelSchema

namespace TitleEdit.PluginServices.Lobby;

public unsafe partial class LobbyService
{
    private const double DefaultPoseDelay = 0.5;
    private const uint BaseTimelineSlot = 0;
    private const uint UpperBodyTimelineSlot = 1; // covers weapon unsheathing
    private const ushort IdleStandingTimeline = 3;
    private const ushort IdleDrawnWeaponTimeline = 34;
    private const ushort IdleSittingTimeline = 643;
    private const ushort IdleGroundSittingTimeline = 654;
    private const ushort IdleSleepingTimeline = 585;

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
    // TODO: Swap with CS one, once it's merged 
    [Signature("E8 ?? ?? ?? ?? 66 89 7B ?? EB")]
    private readonly delegate* unmanaged<EmoteController*, int, byte, EmoteController.PlayEmoteOption*, void> setPose = null!;
    // not sure what the pointer does, maybe the target object when in gameobject mode
    [Signature("E8 ?? ?? ?? ?? 8B D7 48 8D 8B")]
    private readonly delegate* unmanaged<CharacterLookAtController*, CharacterLookAtTargetParamExpanded*, int, IntPtr, byte> setLookAt = null!;

    private Hook<TimelineContainer.Delegates.PlayActionTimeline> playActionTimelineHook = null!;
    private Hook<CharacterFinalizerDelegate> characterFinalizerHook = null!;
    private Hook<GetRedrawTransitionOpacityDelegate> getRedrawTransitionOpacityHook = null!;
    private MemoryRewriter? drawOffsetNopRewriter;

    private delegate void GetRedrawTransitionOpacityDelegate(IntPtr unk, float* f1, float* f2);

    private delegate void CharacterFinalizerDelegate(Character* character);

    private bool animationSkipIntro = false;
    private bool animationSkipLoop = false;

    // Tracks characters with disabled physics
    private readonly HashSet<IntPtr> debonedCharacters = [];
    private ulong? contentIdToDebone = null;

    // Tracks enqueued pose information (after emoting/drawing weapon)
    private double queuedPoseDelay;
    private byte queuedPoseId;
    private EmoteController.PoseType queuedPoseType;
    private ulong? contentIdToPose;

    // Set when switching worlds, there's an issue where a character will t-pose for a frame or so before animating
    // this hides the character via SetVisibility until it's timeline has progressed at least a single frame
    private bool hideOnNextAnimation = false;
    // Should prevent the gameobject fade in via getRedrawTransitionOpacityHook, the idea is to prevent fade in when switching characters within the same world
    // when we redraw because of SkipIntro animations but keep it when switching between worlds because that's how vanilla does it
    private bool preventNextFadeIn = true;
    private bool preventFadeIn = true;

    // Checked every frame to set LookAt data for the character
    private LookAtCameraType lookAtCameraType = LookAtCameraType.None;

    private void HookAnimation()
    {
        // allows us to prevent intro part of a looping animation from playing
        playActionTimelineHook = Hook<TimelineContainer.Delegates.PlayActionTimeline>(TimelineContainer.Addresses.PlayActionTimeline.String, PlayActionTimelineHookDetour);
        // Used to remove entires from debonedCharacters so we don't mess with characters created later 
        characterFinalizerHook = Hook<CharacterFinalizerDelegate>("48 89 5C 24 ?? 48 89 74 24 ?? 57 48 83 EC ?? 48 8D 05 ?? ?? ?? ?? 48 8B D9 48 89 01 48 8D 05 ?? ?? ?? ?? 48 89 81 ?? ?? ?? ?? 48 81 C1", CharacterFinalizerHookDetour);
        // When a character is getting redrawn this method gets called to check what the opacity should be, we use this to make character appear instantly instead of fading in
        getRedrawTransitionOpacityHook = Hook<GetRedrawTransitionOpacityDelegate>("E8 ?? ?? ?? ?? 0F B6 46 ?? 33 D2 44 0F B6 76", GetRedrawTransitionOpacityHookDetour);
        // There is a method that gets called by LobbyAgent every frame that resets the character draw offset when hovering over a world
        // this messes with emotes like /sit that set the offset themselves so we just nop the SetDrawOffset call, I haven't seen any other consequences of this
        drawOffsetNopRewriter = new MemoryRewriter("E8 ?? ?? ?? ?? 0F 28 74 24 ?? 80 3D", "90 90 90 90 90");
    }

    private AnimationModel GetAnimationModel(ulong contentId, LocationModel model)
    {
        if (liveEditCharacterSelectLoaded)
            return model.Animation;
        var characterAnimationOverride = Services.ConfigurationService.GetCharacterAnimationOverride(contentId);
        var globalAnimationOverride = Services.ConfigurationService.Animation;
        return characterAnimationOverride ??
               (Services.ConfigurationService.OverridePresetAnimation ||
                model.Animation.AnimationType == AnimationType.Unspecified
                   ? globalAnimationOverride
                   : model.Animation);
    }


    private void AnimationTick()
    {
        if (LobbyType != GameLobbyType.CharaSelect) return;
        if (CurrentCharacter != null && CurrentCharacter->Visibility != 0)
        {
            var timeline = CurrentCharacter->Timeline.TimelineSequencer.GetSchedulerTimeline(BaseTimelineSlot);
            if (timeline != null && timeline->CurrentTimestamp != 0)
                CurrentCharacter->SetVisibility(0);
        }

        if (CurrentCharacter != null)
        {
            var groupId = lookAtCameraType switch
            {
                LookAtCameraType.None => -1,
                LookAtCameraType.Head => -1, // all
                LookAtCameraType.Eyes => 2, // eyes only
                _ => throw new ArgumentOutOfRangeException() // here so the compiler shuts up
            };
            var lookAtParam = new CharacterLookAtTargetParamExpanded
            {
                Type = lookAtCameraType == LookAtCameraType.None ? CharacterLookAtTargetParam.TargetInfoType.None : CharacterLookAtTargetParam.TargetInfoType.Unk3,
                TargetPosition = Services.CameraService.LobbyCamera->LobbyCamera.Camera.SceneCamera.Position
            };
            setLookAt(&CurrentCharacter->LookAt.Controller, &lookAtParam, groupId, IntPtr.Zero);
        }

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
        setPose(&CurrentCharacter->EmoteController, (int)queuedPoseType, queuedPoseId, null);
    }

    public void Animate() => Animate(CurrentCharacter, CurrentContentId, characterSelectLocationModel);

    private void Animate(Character* character, ulong contentId, LocationModel locationModel)
    {
        if (character == null) return;
        var model = GetAnimationModel(contentId, locationModel);
        var poseType = Services.EmoteService.GetPoseType(model);
        Services.Log.Debug($"Animating {contentId:X}: {model.AnimationType} {model.EmoteId} {model.FaceId} {model.CPose} {model.SkipIntro}");
        SetupCharacterAnimations(character, contentId);
        ResetCharacterAnimationState(character);
        lookAtCameraType = model.LookAtCameraType;
        if (hideOnNextAnimation)
        {
            CurrentCharacter->SetVisibility(1);
            hideOnNextAnimation = false;
        }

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

            using var skipIntro = SkipAnimationIntro(model.SkipIntro);
            var options = new EmoteController.PlayEmoteOption();
            character->EmoteController.PlayEmote(poseId.Value, &options);
            setPose(&character->EmoteController, (int)poseType!.Value, model.CPose, null);
            // updateCharacterAnimations(character);
        }
        else if (model.AnimationType == AnimationType.Emote)
        {
            if (Services.DataManager.Excel.GetSheet<Emote>().TryGetRow(model.EmoteId, out var emote) &&
                (character->Mode != CharacterModes.Mounted || emote.UsableWhenMounted))
            {
                if (model.SkipIntro)
                    RedrawCharacter(character);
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
        using var skipIntro = SkipAnimationIntro();
        using (SkipAnimationLoop())
            if (character->Mode != CharacterModes.Mounted)
                character->SetMode(CharacterModes.Normal, 0);
        character->Timeline.LipsOverride = 0;
        character->Timeline.BaseOverride = 0;
        stopEmote(&character->EmoteController, 0, 0);
        setWeaponDrawnState(&character->Timeline, 0, 0);
        var lookAtParam = new CharacterLookAtTargetParamExpanded
        {
            Type = CharacterLookAtTargetParam.TargetInfoType.None
        };
        setLookAt(&character->LookAt.Controller, &lookAtParam, -1, IntPtr.Zero);
        updateCharacterAnimations(character);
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
        character->Timeline.TimelineSequencer.GetSlotTimeline(BaseTimelineSlot) is (
            IdleStandingTimeline or IdleDrawnWeaponTimeline or IdleSittingTimeline or IdleGroundSittingTimeline or IdleSleepingTimeline
            )
        && character->Timeline.TimelineSequencer.GetSlotTimeline(UpperBodyTimelineSlot) == 0;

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

    private bool PlayActionTimelineHookDetour(TimelineContainer* thisPtr, ushort introId, ushort loopId, void* a4)
    {
        if (animationSkipLoop)
            loopId = 0;
        if (animationSkipIntro)
            introId = 0;
        return playActionTimelineHook.Original(thisPtr, introId, loopId, a4);
    }

    private void CharacterFinalizerHookDetour(Character* character)
    {
        debonedCharacters.Remove((IntPtr)character);
        characterFinalizerHook.Original(character);
    }


    private void GetRedrawTransitionOpacityHookDetour(IntPtr unk, float* modelOpacity, float* lodOpacity)
    {
        getRedrawTransitionOpacityHook.Original(unk, modelOpacity, lodOpacity);
        if (LobbyType != GameLobbyType.CharaSelect) return;
        if (preventFadeIn)
            *modelOpacity = 1f;
        else if (Math.Abs(*modelOpacity - 1f) < 0.01f)
            preventFadeIn = true;
        if (contentIdToDebone == null) return;
        if (contentIdToDebone == CurrentContentId && CurrentCharacter != null)
            DeboneCharacter(CurrentCharacter);
        contentIdToDebone = null;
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