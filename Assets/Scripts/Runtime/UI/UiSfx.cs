using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One 2D AudioSource for interface sounds, wired by SceneForge with the forged
    /// ui_click / ui_confirm clips (they live in Assets/Audio/Generated, not
    /// Resources, so forge wiring is the only path) and registered on the Ui bucket.
    /// The static facade exists so Styles.Button — plain UI code with no scene
    /// reference — can click.
    /// </summary>
    public class UiSfxSource : MonoBehaviour
    {
        public AudioClip click;
        public AudioClip confirm;

        AudioSource _source;

        void Awake()
        {
            _source = GetComponent<AudioSource>();
            if (_source == null) _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            SoundMixer.Register(_source, SoundBucket.Ui);
            UiSfx.Bind(this);
        }

        void OnDestroy()
        {
            SoundMixer.Unregister(_source);
            UiSfx.Unbind(this);
        }

        public void PlayClick()
        {
            if (click != null && _source != null) _source.PlayOneShot(click);
        }

        public void PlayConfirm()
        {
            if (confirm != null && _source != null) _source.PlayOneShot(confirm);
        }
    }

    /// <summary>UI audio facade. Null-safe everywhere: silence is a supported look.</summary>
    public static class UiSfx
    {
        static UiSfxSource _source;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _source = null;

        public static void Bind(UiSfxSource source) => _source = source;

        public static void Unbind(UiSfxSource source)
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
}
