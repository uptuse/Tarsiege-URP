using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Proximity mine behaviour (lives on the "Mine" deployable prefab):
    /// arms after 2 s, triggers on hostile damageables within 2.5 m.
    ///
    /// <para><b>Multiplayer split, added by the base-defense wave.</b> Dep_Mine is
    /// network prefab 7014, so a placed mine now exists on every peer — which makes two
    /// things that were previously invisible into live defects, and both are closed here:
    /// the proximity SCAN ran on every client (so a mine detonated once per peer, each
    /// with its own local blast), and the removal was a raw <c>Destroy(gameObject)</c>
    /// (which for a backend-owned instance leaks the lifecycle slot and destroys a live
    /// <c>NetworkObject</c> out from under NGO).</para>
    /// </summary>
    public class DeployableMine : MonoBehaviour
    {
        [SimField(SimFieldClass.SimConfig)] public float armSeconds = 2f;
        [SimField(SimFieldClass.SimConfig)] public float triggerRadius = 2.5f;
        [SimField(SimFieldClass.SimConfig)] public float damage = 90f;
        [SimField(SimFieldClass.SimConfig)] public float splashRadius = 5f;
        [SimField(SimFieldClass.SimConfig)] public float impulseNs = 1600f;
        // Which explosion is DRAWN, and nothing else — a peer that drew a different one
        // would still take the same damage at the same tick. Excluded from the canonical
        // prefab digest on exactly the grounds Projectile.explosionFxName is.
        public string explosionFxName = "FX_Explosion_M";

        [SimField(SimFieldClass.DerivedCache)] Health _health;
        [SimField(SimFieldClass.SimState)] float _armedAt;
        [SimField(SimFieldClass.SimState)] float _nextScan;
        [SimField(SimFieldClass.SimState)] bool _detonated;

        void Awake() => _health = GetComponent<Health>();

        void OnEnable()
        {
            _armedAt = Time.time + armSeconds;
            _detonated = false;
        }

        void Update()
        {
            // THE AUTHORITY GATE. A mine's proximity scan is gameplay, not presentation:
            // it decides when a blast happens and who it kills. Running it on a client
            // meant a replicated mine would have detonated once on the server and once
            // more on every peer that happened to be looking. Fail-open on an unbound
            // composition so the offline sandbox and the bot soak are unchanged.
            if (!TurretBrain.IsFiringAuthority) return;

            if (_detonated || Time.time < _armedAt || Time.time < _nextScan) return;
            _nextScan = Time.time + 0.1f;

            Team myTeam = _health != null ? _health.team : Team.Neutral;
            Collider[] cols = Physics.OverlapSphere(transform.position, triggerRadius,
                GameLayers.DamageableMask, QueryTriggerInteraction.Ignore);
            foreach (var col in cols)
            {
                if (col == null) continue;
                var target = col.GetComponentInParent<Health>();
                if (target == null || !target.IsAlive) continue;
                if (target.transform.root == transform.root) continue;
                if (!TeamUtil.IsHostile(myTeam, target.team)) continue;
                Detonate();
                return;
            }
        }

        public void Detonate()
        {
            if (_detonated) return;
            _detonated = true;
            Team myTeam = _health != null ? _health.team : Team.Neutral;
            Explosion.Apply(transform.position, damage, splashRadius, impulseNs,
                DamageType.Explosive, myTeam, gameObject);
            FxUtil.Spawn(explosionFxName, transform.position, Quaternion.identity, 3f);
            Remove();
        }

        /// <summary>
        /// Ends the mine through whichever mechanism OWNS it.
        ///
        /// <para><b>A bound mine must not be Destroyed.</b> When the session spawned this
        /// instance through the entity lifecycle, its <c>Health</c> carries a durable
        /// entity id and the shipped removal path is the committed one: lethal damage →
        /// <c>Health.TryCommitDespawn</c> → <c>DespawnExecutionSystem</c> → the lifecycle
        /// despawn, which is what returns the pooled instance AND despawns the
        /// <c>NetworkObject</c>. Calling <c>Destroy</c> instead would tear the GameObject
        /// out from under both, leaving the backend holding a slot for an object that no
        /// longer exists and NGO holding a spawned object it can never despawn — a mine
        /// that stays on every client's screen for the rest of the match.</para>
        ///
        /// <para>The damage is dealt to ITSELF and is deliberately enormous rather than
        /// exactly lethal: <c>Health.ApplyDamage</c> scales by category multiplier and
        /// halves self-inflicted damage, and a mine that survived its own detonation by a
        /// rounding margin would sit armed-and-detonated forever.</para>
        ///
        /// <para>Unbound (offline sandbox, EditMode fixtures, the bot soak) keeps the
        /// pre-existing <c>Destroy</c> exactly as it was.</para>
        /// </summary>
        void Remove()
        {
            if (_health != null && _health.BoundEntity != 0UL)
            {
                _health.ApplyDamage(new DamageInfo
                {
                    amount = Mathf.Max(1f, _health.maxHealth) * 1000f,
                    type = DamageType.Explosive,
                    impulse = Vector3.zero,
                    hitPoint = transform.position,
                    source = gameObject,
                    sourceTeam = _health.team,
                    selfInflicted = true,
                });
                return;
            }

            Destroy(gameObject);
        }
    }
}
