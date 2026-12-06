using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace TitleEdit.Data.Animation;

[StructLayout(LayoutKind.Explicit, Size = 0x60)]
public struct AnimationSettings
{
    [FieldOffset(0x28)] public float AnimationFrameSkip;
    // -1 for default, other numbers are some form of ticks it should last, feels like 20-30 ticks per second but I haven't actually checked
    [FieldOffset(0x48)] public int AnimationTransitionLength;

    public AnimationSettings()
    {
    }
}