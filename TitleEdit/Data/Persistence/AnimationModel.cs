namespace TitleEdit.Data.Persistence;

public struct AnimationModel
{
    public AnimationType AnimationType = AnimationType.Unspecified;
    public uint EmoteId = 0;
    public uint FaceId = 0;
    public bool SkipIntro = false;
    public bool DisablePhysics = false;
    public byte CPose = 0;
    public LookAtCameraType LookAtCameraType = LookAtCameraType.None;

    public AnimationModel()
    {
    }
}