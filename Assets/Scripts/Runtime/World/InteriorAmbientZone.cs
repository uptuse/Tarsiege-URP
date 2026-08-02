using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Stands in for HDRP's IndirectLightingController inside a local Volume.
    ///
    /// With no baked GI, sky ambient reaches interiors straight through the walls, so a bunker
    /// hall renders as if it were outdoors — washed flat, and bright enough that its own punctual
    /// lights contribute almost nothing to the final pixel. HDRP fixed this per-volume
    /// (indirectDiffuseLightingMultiplier 0.15, reflection 0.4). URP has no equivalent override:
    /// ambient is a single global on RenderSettings, so it cannot be varied by Volume at all.
    ///
    /// The stand-in is to vary that global by where the view actually is. Zones register
    /// themselves, <see cref="Evaluate"/> reports the strongest zone containing a point, and
    /// SkyDirector folds the result into the ambient it already drives — so there is exactly one
    /// writer of RenderSettings.ambientIntensity, as before.
    ///
    /// Edit-mode-safe by design: ScreenshotTool captures bookmarks through
    /// SkyDirector.ApplyImmediate() outside play mode, so this must not depend on trigger
    /// callbacks or Update. Containment is tested geometrically against the colliders instead.
    /// </summary>
    [DisallowMultipleComponent]
    public class InteriorAmbientZone : MonoBehaviour
    {
        /// <summary>Sky ambient multiplier inside the zone. Matches HDRP's 0.15.</summary>
        [SerializeField] float ambientMultiplier = 0.15f;

        /// <summary>Sky reflection multiplier inside the zone. Matches HDRP's 0.4.</summary>
        [SerializeField] float reflectionMultiplier = 0.4f;

        /// <summary>
        /// Metres of fade outside the collider, mirroring the Volume blendDistance the interior
        /// volume was authored with so doorways do not pop.
        /// </summary>
        [SerializeField] float blendDistance = 1.5f;

        static readonly List<InteriorAmbientZone> Zones = new List<InteriorAmbientZone>();

        /// <summary>
        /// Domain reload is disabled, so this list carries the previous play session's
        /// zones — destroyed MonoBehaviours — into the next one. The rebuild path below
        /// only runs when the list is *empty*, so a list full of corpses never triggers it
        /// and the interior ambience resolves against a scene that no longer exists.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Zones.Clear();
        Collider[] _colliders;

        public float AmbientMultiplier => ambientMultiplier;
        public float ReflectionMultiplier => reflectionMultiplier;

        void OnEnable()
        {
            _colliders = GetComponents<Collider>();
            if (!Zones.Contains(this)) Zones.Add(this);
        }

        void OnDisable() => Zones.Remove(this);

        /// <summary>
        /// Strongest containment at <paramref name="worldPos"/>, as a 0-1 weight plus the
        /// multipliers of the zone that produced it. Returns false when the point is outside
        /// every zone, leaving the caller's ambient untouched.
        /// </summary>
        public static bool Evaluate(Vector3 worldPos, out float weight,
                                    out float ambient, out float reflection)
        {
            weight = 0f;
            ambient = 1f;
            reflection = 1f;

            // Edit mode can hold zones whose OnEnable never ran (freshly forged, not reloaded).
            if (Zones.Count == 0)
            {
                InteriorAmbientZone[] found =
#if UNITY_2023_1_OR_NEWER
                    Object.FindObjectsByType<InteriorAmbientZone>();
#else
                    Object.FindObjectsOfType<InteriorAmbientZone>();
#endif
                foreach (InteriorAmbientZone z in found)
                    if (z != null && !Zones.Contains(z)) Zones.Add(z);
                if (Zones.Count == 0) return false;
            }

            bool any = false;
            foreach (InteriorAmbientZone zone in Zones)
            {
                if (zone == null || !zone.isActiveAndEnabled) continue;
                float w = zone.Containment(worldPos);
                if (w <= weight) continue;
                weight = w;
                ambient = zone.ambientMultiplier;
                reflection = zone.reflectionMultiplier;
                any = true;
            }
            return any && weight > 0f;
        }

        /// <summary>
        /// 1 inside a collider, falling to 0 across <see cref="blendDistance"/> outside it.
        /// ClosestPoint returns the query point unchanged when it is inside, which is what makes
        /// the inside case fall out for free.
        /// </summary>
        float Containment(Vector3 worldPos)
        {
            if (_colliders == null || _colliders.Length == 0)
                _colliders = GetComponents<Collider>();

            float best = 0f;
            foreach (Collider c in _colliders)
            {
                if (c == null || !c.enabled) continue;
                float dist = Vector3.Distance(c.ClosestPoint(worldPos), worldPos);
                float w = blendDistance > 0.001f
                    ? Mathf.Clamp01(1f - dist / blendDistance)
                    : (dist <= 0.001f ? 1f : 0f);
                if (w > best) best = w;
            }
            return best;
        }

        /// <summary>Forge-time setup; public because ArchitectureForge lives in the editor
        /// assembly, which cannot see internals of the runtime assembly.</summary>
        public void Configure(float ambient, float reflection, float blend)
        {
            ambientMultiplier = ambient;
            reflectionMultiplier = reflection;
            blendDistance = blend;
        }
    }
}
