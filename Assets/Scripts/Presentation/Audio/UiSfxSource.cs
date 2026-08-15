using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One 2D AudioSource for interface sounds, wired by SceneForge with the forged
    /// ui_click / ui_confirm clips (they live in Assets/Audio/Generated, not
    /// Resources, so forge wiring is the only path) and registered on the Ui bucket.
    /// The static facade in UiSfx.cs exists so Styles.Button — plain UI code with no
    /// scene reference — can click.
    ///
    /// This class must stay in a file named UiSfxSource.cs: Unity binds one MonoScript
    /// per file by filename, and a MonoBehaviour without one serializes into a scene as
    /// a headerless 32-byte stub that loads in the editor and kills the player build
    /// ("level0 is corrupted! / Position out of bounds!").
    /// </summary>
    public class UiSfxSource : MonoBehaviour, IUiSfxSink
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
}
