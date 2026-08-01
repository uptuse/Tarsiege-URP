using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Supply drop: a kinematic flyover visual crosses ~120 m above a point near the
    /// player at 40 m/s and releases a parachuted SupplyCrate at closest approach.
    /// Crate prefab + flyover visual are forge-wired; both degrade to procedural
    /// stand-ins so the event works before Wave-2 wiring.
    /// </summary>
    public class SupplyDropEvent : MonoBehaviour, IWorldEvent
    {
        [Tooltip("Forge-wired SupplyCrate prefab (PrefabForge 'SupplyCrate'). Optional.")]
        public GameObject cratePrefab;
        [Tooltip("Forge-wired flyover visual (havoc hull mesh, no physics). Optional.")]
        public GameObject flyoverVisualPrefab;

        public float flySpeed = 40f;
        public float flyAltitude = 120f;
        public float dropRadius = 300f;

        public string DisplayName => "Supply Drop";
        public bool Running { get; private set; }
        public bool PlayerParticipated { get; private set; }

        GameObject _flyer;
        Vector3 _dropPoint;
        bool _dropped;
        float _elapsed;
        GameObject _crate;

        public void Begin(System.Random rng)
        {
            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            Vector3 center = avatar != null ? avatar.transform.position : Vector3.zero;

            float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float dist = (float)(rng.NextDouble() * dropRadius);
            _dropPoint = center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist;
            _dropPoint.y = SampleGround(_dropPoint);

            float approachAng = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            Vector3 dir = new Vector3(Mathf.Cos(approachAng), 0f, Mathf.Sin(approachAng));
            Vector3 start = new Vector3(_dropPoint.x, 0f, _dropPoint.z) - dir * 1200f;
            start.y = _dropPoint.y + flyAltitude;

            _flyer = BuildFlyer();
            _flyer.transform.SetPositionAndRotation(start, Quaternion.LookRotation(dir));

            Running = true;
            PlayerParticipated = false;
            _dropped = false;
            _elapsed = 0f;
        }

        public void NotifyCrateTaken()
        {
            PlayerParticipated = true;
            _crate = null;
        }

        void Update()
        {
            if (!Running) return;
            _elapsed += Time.deltaTime;

            if (_flyer != null)
            {
                _flyer.transform.position += _flyer.transform.forward * (flySpeed * Time.deltaTime);

                if (!_dropped)
                {
                    Vector3 flat = MathsUtil.Horizontal(_flyer.transform.position - _dropPoint);
                    Vector3 fwdFlat = MathsUtil.Horizontal(_flyer.transform.forward);
                    if (Vector3.Dot(flat, fwdFlat) >= 0f) // passed closest approach
                        DropCrate();
                }

                // Despawn once far past the drop.
                if (_dropped && MathsUtil.Horizontal(
                        _flyer.transform.position - _dropPoint).magnitude > 1500f)
                {
                    Destroy(_flyer);
                    _flyer = null;
                }
            }

            // Event runs until the crate is gone (taken or expired) and flyer left.
            if (_dropped && _flyer == null && _crate == null)
                Running = false;
            if (_elapsed > 200f) // hard stop safety
            {
                if (_flyer != null) Destroy(_flyer);
                _flyer = null;
                Running = false;
            }
        }

        void DropCrate()
        {
            _dropped = true;
            Vector3 spawn = _flyer != null
                ? _flyer.transform.position
                : _dropPoint + Vector3.up * flyAltitude;

            _crate = cratePrefab != null
                ? Instantiate(cratePrefab, spawn, Quaternion.identity)
                : BuildFallbackCrate(spawn);

            var rb = _crate.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearDamping = 2.5f; // ~8 m/s terminal under g=20 feel
                rb.linearVelocity = _flyer != null
                    ? _flyer.transform.forward * (flySpeed * 0.4f)
                    : Vector3.zero;
            }
            if (_crate.GetComponent<SupplyCrate>() == null)
                _crate.AddComponent<SupplyCrate>();

            var wp = _crate.GetComponent<Waypoint>();
            if (wp == null) wp = _crate.AddComponent<Waypoint>();
            wp.label = "SUPPLY DROP";

            GameEvents.Notify("Supply crate inbound");
        }

        GameObject BuildFlyer()
        {
            if (flyoverVisualPrefab != null)
            {
                var go = Instantiate(flyoverVisualPrefab);
                StripPhysics(go);
                return go;
            }
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "SupplyFlyover";
            Destroy(box.GetComponent<Collider>());
            box.transform.localScale = new Vector3(7f, 3f, 13f);
            return box;
        }

        static void StripPhysics(GameObject go)
        {
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>()) Destroy(rb);
            foreach (var col in go.GetComponentsInChildren<Collider>()) Destroy(col);
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>()) Destroy(mb);
        }

        static GameObject BuildFallbackCrate(Vector3 spawn)
        {
            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.name = "SupplyCrate";
            crate.layer = GameLayers.Interactable;
            crate.transform.position = spawn;
            crate.transform.localScale = new Vector3(1.4f, 1.2f, 1.4f);
            var rb = crate.AddComponent<Rigidbody>();
            rb.mass = 120f;

            var trigger = crate.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = 1.6f;

            // Simple visual chute cone.
            var chute = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            chute.name = "Chute";
            Destroy(chute.GetComponent<Collider>());
            chute.transform.SetParent(crate.transform, false);
            chute.transform.localPosition = new Vector3(0f, 2.6f, 0f);
            chute.transform.localScale = new Vector3(2.6f, 1.4f, 2.6f);
            return crate;
        }

        static float SampleGround(Vector3 pos)
        {
            if (Physics.Raycast(pos + Vector3.up * 600f, Vector3.down, out RaycastHit hit,
                    1200f, GameLayers.GroundMask, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return pos.y;
        }
    }
}
