using UnityEngine;

namespace Tarsiege
{
    /// <summary>UI audio facade. Null-safe everywhere: silence is a supported look.
    /// The MonoBehaviour it fronts lives in UiSfxSource.cs — see the note there on why
    /// it may not move back into this file.</summary>
    public static class UiSfx
    {
        static IUiSfxSink _source;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _source = null;

        public static void Bind(IUiSfxSink source) => _source = source;

        public static void Unbind(IUiSfxSink source)
        {
            if (_source == source) _source = null;
        }

        public static void Click()
        {
            if (_source != null) _source.PlayClick();
        }

        public static void Confirm()
        {
            if (_source != null) _source.PlayConfirm();
        }
    }

    public interface IUiSfxSink
    {
        void PlayClick();
        void PlayConfirm();
    }
}
