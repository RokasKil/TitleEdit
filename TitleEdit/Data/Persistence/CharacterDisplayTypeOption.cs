using System;
using TitleEdit.Utility;

namespace TitleEdit.Data.Persistence
{
    public struct CharacterDisplayTypeOption : IPresetContainer
    {
        public CharacterDisplayType Type;
        public string? PresetPath { get; set; }
    }

    public enum CharacterDisplayType
    {
        [EnumTranslation("Last location")]
        LastLocation,
        Preset,
        [Obsolete]
        AetherialSea,
        Random,
        [EnumTranslation("Unspecified")]
        Unspecified
    }
}