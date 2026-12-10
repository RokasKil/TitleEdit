using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Common.Math;

namespace TitleEdit.Data.Character;

[StructLayout(LayoutKind.Explicit, Size = 0x28)]
public struct CharacterLookAtTargetParamExpanded
{
    [FieldOffset(0x8)] public CharacterLookAtTargetParam.TargetInfoType Type;
    [FieldOffset(0x10)] public Vector3 TargetPosition;
    // the game sets -1 and so do I :)
    [FieldOffset(0x20)] public int Unk20 = -1;

    public CharacterLookAtTargetParamExpanded()
    {
    }
}