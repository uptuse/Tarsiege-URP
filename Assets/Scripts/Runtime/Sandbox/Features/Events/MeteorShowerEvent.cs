using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// 60 s meteor shower: every 1.5–3 s an emissive streak falls at 45 degrees onto
    /// a point at least 400 m from the player; impact = small explosion + FX + a
    /// brief vignette kick. Sky-level dressing is delegated to the Wave-2
    /// SkyDirector through SkyHook. Participation = taking or dealing no action
    /// (spectacle event, never grants participation XP).
    /// </summary>
    public class MeteorShowerEvent : MonoBehaviour, IWorldEvent
    {
        public float duration = 60f;
        public float minDistanceFromPlayer = 400f;
        public float spawnBand = 350f;    // meteors land 400..750 m out
        public float impactDamage = 25f;
        public float impactRadius = 6f;
        public float impactImpulse = 800f;
        public float streakSpeed = 220f;

        public string DisplayName => "Meteor Shower";
        public bool Running { get; private set; }
        public bool PlayerParticipated => false;

        class Meteor
        {
            public GameObject go;
            public Vector3 velocity;
            public Vector3 impact;
        }

        System.Random _rng;
        float _elapsed;
        float _nextSpawnAt;
        readonly List<Meteor> _live = new List<Meteor>();
        Material _streakMaterial;

        public void Begin(System.Random rng)
        {
            _rng = rng;
            _elapsed = 0f;
            _nextSpawnAt = 1f;
            Running = true;
            SkyHook.Director?.TriggerMeteorShower(duration);
        }

        void Update()
        {
            if (!Running) return;
            float dt = Time.deltaTime;
            _elapsed += dt;

            if (_elapsed >= _nextSpawnAt && _elapsed < duration)
            {
                _nextSpawnAt = _elapsed + 1.5f + (float)_rng.NextDouble() * 1.5f;
                SpawnMeteor();
            }

            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var m = _live[i];
                m.go.transform.position += m.velocity * dt;
                if (m.go.transform.position.y <= m.impact.y)
                {
                    Impact(m.impact);
                    Destroy(m.go);
                    _live.RemoveAt(i);
                }
            }

            if (_elapsed >= duration && _live.Count == 0)
                Running = false;
        }

        void SpawnMeteor()
        {
            var avatar = LocalPlayerContext.Avatar;
            Vector3 center = avatar != null ? avatar.transform.position : Vector3.zero;

            float ang = (float)(_rng.NextDouble() * Mathf.PI * 2.0);
            float dist = minDistanceFromPlayer + (float)_rng.NextDouble() * spawnBand;
            Vector3 impact = center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist;
            if (Physics.Raycast(impact + Vector3.up * 800f, Vector3.down, out RaycastHit hit,
                    1600f, GameLayers.GroundMask, QueryTriggerInteraction.Ignore))
                impact = hit.point;

            // 45° incoming direction with random azimuth.
            float inAng = (float)(_rng.NextDouble() * Mathf.PI * 2.0);
            Vector3 inDir = (new Vector3(Mathf.Cos(inAng), 0f, Mathf.Sin(inAng)) + Vector3.down)
                .normalized;
            Vector3 spawn = impact - inDir * 900f;

            var m = new Meteor
            {
                go = BuildStreak(spawn, inDir),
                velocity = inDir * streakSpeed,
                impact = impact
            };
            _live.Add(m);
        }

        GameObject BuildStreak(Vector3 pos, Vector3 dir)
        {
            // Stretched emissive capsule reads as a streak at distance (FX_Tracer trick).
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "Meteor";
            Destroy(go.GetComponent<Collider>());
            go.transform.position = pos;
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, -dir);
            go.transform.localScale = new Vector3(1.6f, 14f, 1.6f);
            var renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                // Null material is legal and renders nothing; null SHADER is not (see
                // StreakMaterial). The primitive itself is kept unconditionally because
                // Update reads its transform to detect the impact — the streak is the
                // meteor's position carrier, not only its visual.
                Material streak = StreakMaterial();
                if (streak != null) renderer.sharedMaterial = streak;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return go;
        }

        /// <summary>
        /// Lazily builds the emissive streak material, or returns null when this process
        /// has no shaders to build it from.
        ///
        /// <para>A dedicated-server build strips the shader payload, so both URP Unlit and
        /// the built-in sprite fallback resolve to null and <c>new Material(null)</c> threw
        /// <c>ArgumentNullException: Parameter name: shader</c> once per meteor shower on the
        /// 2026-08-17 two-VM rehearsal server (R3). This component is serialized into
        /// <c>TarsiegeSandbox.unity</c>, so the guard is INTERNAL — gating the whole type out
        /// of the server build would trade a log line for a missing-script scene fatal.</para>
        /// </summary>
        Material StreakMaterial()
        {
            if (_streakMaterial != null) return _streakMaterial;
            Shader shader = UrpShaders.FindUnlitOrNull();
            if (shader == null) return null;
            _streakMaterial = new Material(shader) { name = "M_MeteorStreak" };
            var hot = new Color(1f, 0.55f, 0.2f) * 8f;
            if (_streakMaterial.HasProperty("_BaseColor"))
                _streakMaterial.SetColor("_BaseColor", hot);
            if (_streakMaterial.HasProperty("_Color"))
                _streakMaterial.SetColor("_Color", hot);
            return _streakMaterial;
        }

        void Impact(Vector3 point)
        {
            Explosion.Apply(point, impactDamage, impactRadius, impactImpulse,
                DamageType.Explosive, Team.Neutral, gameObject);
            FxUtil.Spawn("FX_Explosion_M", point, Quaternion.identity, 2f);
            PresentationFeedbackEvents.SkiFlowKick?.Invoke(0.12f);
        }
    }
}
