using UnityEngine;

namespace Tarsiege
{
    [CreateAssetMenu(menuName = "Let Gravity Wait/Presentation/Surface Response Profile")]
    public sealed class SurfaceResponseProfile : ScriptableObject
    {
        public SurfaceEffectSet[] effects;

        public SurfaceEffectSet Resolve(SurfaceKind surface)
        {
            if (effects != null)
            {
                SurfaceEffectSet fallback = null;
                foreach (SurfaceEffectSet effect in effects)
                {
                    if (effect == null) continue;
                    if (effect.surface == surface) return effect;
                    if (effect.surface == SurfaceKind.Default) fallback = effect;
                }
                if (fallback != null) return fallback;
            }
            return new SurfaceEffectSet();
        }
    }
}
