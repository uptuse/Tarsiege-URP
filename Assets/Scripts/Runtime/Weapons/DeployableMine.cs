using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Proximity mine behaviour (lives on the "Mine" deployable prefab):
    /// arms after 2 s, triggers on hostile damageables within 2.5 m.
    /// </summary>
    public class DeployableMine : MonoBehaviour
    {
        public float armSeconds = 2f;
        public float triggerRadius = 2.5f;
        public float damage = 90f;
        public float splashRadius = 5f;
        public float impulseNs = 1600f;
        public string explosionFxName = "FX_Explosion_M";

        Health _health;
        float _armedAt;
        float _nextScan;
        bool _detonated;

        void Awake() => _health = GetComponent<Health>();

        void OnEnable()
        {
            _armedAt = Time.time + armSeconds;
            _detonated = false;
        }

        void Update()
        {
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
            Destroy(gameObject);
        }
    }
}
