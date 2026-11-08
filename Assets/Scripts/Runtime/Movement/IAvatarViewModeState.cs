namespace Tarsiege
{
    public interface IAvatarViewModeState
    {
        bool IsThirdPerson { get; }
        bool FreeLookActive { get; }
        bool FreeLookUnclamped { get; }
        float FreeLookYaw { get; set; }
        void PrepareForDeathCamera();
    }
}
