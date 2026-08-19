using System;
using UnityEngine;

namespace Tarsiege
{
    public enum SurfaceKind { Default, Soil, Grass, Rock, Armor, Shield, Character }

    public readonly struct ImpactContext
    {
        public readonly Vector3 point;
        public readonly Vector3 normal;
        public readonly Vector3 incomingVelocity;
        public readonly float energy;
        public readonly Team team;
        public readonly SurfaceKind surface;
        public readonly Collider collider;

        public ImpactContext(Vector3 point, Vector3 normal, Vector3 incomingVelocity,
            float energy, Team team, SurfaceKind surface, Collider collider)
        {
            this.point = point;
            this.normal = normal.sqrMagnitude > 0.01f ? normal.normalized : Vector3.up;
            this.incomingVelocity = incomingVelocity;
            this.energy = Mathf.Max(0f, energy);
            this.team = team;
            this.surface = surface;
            this.collider = collider;
        }
    }

    [Serializable]
    public sealed class SurfaceEffectSet
    {
        public SurfaceKind surface;
        public string lightFx = "FX_Impact";
        public string heavyFx = "FX_Explosion_M";
        public float heavyEnergy = 75f;
        public float lifetime = 3f;
    }

    public static class ImpactPresentation
    {
        const string ProfilePath = "Data/Presentation/SurfaceResponses";
        static SurfaceResponseProfile _profile;

        /// <summary>
        /// Domain reload is disabled. The cached profile is a Resources asset rather than a
        /// scene object, so this is not a dangling-reference fix — it is a reload fix: an
        /// edit to the surface response profile between play sessions would otherwise not
        /// take effect until the Editor was restarted.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _profile = null;

        public static SurfaceKind Classify(Collider collider)
        {
            if (collider == null) return SurfaceKind.Default;
            if (collider.GetComponentInParent<Health>() != null) return SurfaceKind.Character;
            if (collider.gameObject.layer == GameLayers.ForceField) return SurfaceKind.Shield;
            if (collider.GetComponent<TerrainCollider>() != null)
            {
                string n = collider.sharedMaterial != null ? collider.sharedMaterial.name : "";
                return n.IndexOf("rock", StringComparison.OrdinalIgnoreCase) >= 0
                    ? SurfaceKind.Rock : SurfaceKind.Grass;
            }
            var renderer = collider.GetComponentInParent<Renderer>();
            if (renderer != null && renderer.sharedMaterial != null)
            {
                string n = renderer.sharedMaterial.name;
                if (n.IndexOf("rock", StringComparison.OrdinalIgnoreCase) >= 0) return SurfaceKind.Rock;
                if (n.IndexOf("hull", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("metal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("armor", StringComparison.OrdinalIgnoreCase) >= 0) return SurfaceKind.Armor;
            }
            return SurfaceKind.Default;
        }

        public static GameObject Spawn(in ImpactContext context, string fallbackFx = "FX_Impact")
        {
            if (_profile == null) _profile = Resources.Load<SurfaceResponseProfile>(ProfilePath);
            SurfaceEffectSet set = _profile != null ? _profile.Resolve(context.surface) : null;
            string fx = set == null
                ? fallbackFx
                : (context.energy >= set.heavyEnergy ? set.heavyFx : set.lightFx);
            float life = set != null ? set.lifetime : 3f;
            Quaternion rotation = Quaternion.LookRotation(context.normal);
            GameObject spawned = FxUtil.Spawn(
                fx, context.point + context.normal * 0.03f, rotation, life);
            var explosion = spawned != null
                ? spawned.GetComponent<ExplosionVfxController>() : null;
            if (explosion != null)
            {
                bool surfaceBound = context.collider != null &&
                    context.surface != SurfaceKind.Character;
                explosion.ConfigureImpact(
                    context.normal, context.incomingVelocity, surfaceBound);
            }
            return spawned;
        }
    }
}
