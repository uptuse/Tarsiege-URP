using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Marks a prefab-baked AudioSource as SFX-bucket so the volume slider actually
    /// reaches it — before this, only two scene sources ever registered and the SFX
    /// slider was a no-op for weapons, explosions, vehicles and turrets.
    ///
    /// PrefabForge attaches this beside every AudioSource it bakes. Register dedupes
    /// by source and Apply prunes destroyed entries, so pooled FX instances cost one
    /// list scan on first enable and nothing after. SkiFlowFeedback deliberately does
    /// NOT get one — it drives its own volume from speed.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class SfxSourceTag : MonoBehaviour
    {
        void OnEnable() => SoundMixer.Register(GetComponent<AudioSource>(), SoundBucket.Sfx);
    }
}
