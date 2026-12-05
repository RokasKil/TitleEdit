using TitleEdit.Utility;

namespace TitleEdit.Data.Persistence;

public enum AnimationType
{
    [EnumTranslation("Unspecified")]
    Unspecified,
    [EnumTranslation("Idle")]
    Idle,
    [EnumTranslation("Unsheathe weapon")]
    DrawWeapon,
    [EnumTranslation("Emote")]
    Emote
}