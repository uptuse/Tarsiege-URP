using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Progressive part-shedding for multi-part structures: the generator loses its outer
    /// plating first, then rings, then rotators, as its Health falls — and pulls every piece
    /// back when it is repaired.
    ///
    /// This is PRESENTATION ONLY and deliberately carries no networking. It listens to
    /// Health.Changed, which the server already drives, and derives everything else from the
    /// health fraction. That means no RPCs, no NetworkVariables, and no ownership rules to
    /// get wrong — a late joiner reaches the correct visual state the first time Health
    /// reports a value, because the state is a pure function of the fraction rather than a
    /// replay of past events.
    ///
    /// The detach impulses are seeded per part index rather than random, so every client
    /// produces the same debris without a byte of sync traffic. Reproducibility here is not
    /// pedantry: unsynced Random would have two players watching the same generator blow its
    /// plating in different directions.
    ///
    /// Part ORDER is the artist's naming, not geometry analysis. The Sci-Fi Shield Generator
    /// ships parts called ShieldPlates / MetalRings / OuterRotator / …, so shedding can be
    /// authored to read as structural failure — armour first, core last — instead of the
    /// arbitrary order a bounding-box heuristic would pick.
    /// </summary>
    [DisallowMultipleComponent]
    public class StructureShatter : MonoBehaviour
    {
        [System.Serializable]
        public class Stage
        {
            [Tooltip("Substring matched against child object names, e.g. 'ShieldPlates'.")]
            public string partName = "";

            [Tooltip("Health fraction at or below which this part detaches. 1 = first to go.")]
            [Range(0f, 1f)] public float detachAt = 0.8f;

            [Tooltip("Metres/second the piece leaves at. Scaled by the shortfall past the threshold.")]
            public float launchSpeed = 3.5f;
        }

        [Tooltip("Leave EMPTY to derive stages automatically from the geometry. Only author " +
                 "this by hand when a structure deserves a specific failure story.")]
        public List<Stage> stages = new List<Stage>();

        [Header("Automatic staging")]
        [Tooltip("Fraction of parts that stay permanently attached (the structural core). " +
                 "There must always be something left to shoot at and repair from.")]
        [Range(0f, 0.9f)] public float keepCoreFraction = 0.25f;

        [Tooltip("Health fraction at which the first (outermost) part sheds.")]
        [Range(0.1f, 1f)] public float firstDetachAt = 0.9f;

        [Tooltip("Health fraction at which the last sheddable part goes.")]
        [Range(0f, 0.9f)] public float lastDetachAt = 0.08f;

        [Tooltip("Seconds a detached piece takes to fly home on repair.")]
        public float reassembleSeconds = 0.7f;

        [Tooltip("Health to bind to. Empty = search this object and its parents.")]
        public Health health;

        // ------------------------------------------------------------------ runtime state

        sealed class Piece
        {
            public Stage stage;
            public Transform tf;
            public Transform parent;
            public Vector3 localPos;
            public Quaternion localRot;
            public Rigidbody body;

            public bool detached;
            public float returnT;        // >0 while flying home
            public Vector3 returnFromPos;
            public Quaternion returnFromRot;

            /// <summary>Set while a rigged piece is flying as baked static geometry.</summary>
            public SkinnedMeshRenderer bakedFrom;
            public Mesh bakedMesh;
        }

        readonly List<Piece> _pieces = new List<Piece>();
        bool _bound;

        void Awake()
        {
            if (health == null) health = GetComponentInParent<Health>();
            Collect();
        }

        void OnEnable()
        {
            if (health == null || _bound) return;
            health.Changed += OnHealthChanged;
            _bound = true;
            // Seed from the current value: enabling mid-match must not present a pristine
            // structure that is actually at 20% health.
            OnHealthChanged(health.Current, health.maxHealth);
        }

        void OnDisable()
        {
            if (health == null || !_bound) return;
            health.Changed -= OnHealthChanged;
            _bound = false;
        }

        /// <summary>
        /// Derive a shed order from geometry when none is authored, so ANY multi-part
        /// structure — turret, sensor mast, station — gets damage and repair by dropping this
        /// component on, with no per-asset setup.
        ///
        /// Order is outermost-and-smallest first. Distance from the structure centre carries
        /// most of the weight because that is what reads as armour coming off; renderer size
        /// breaks ties so a big central drum is not flung away before the greebles bolted to
        /// it. The largest, most central `keepCoreFraction` never sheds, which guarantees a
        /// silhouette survives at 0 health — the disabled-repairable pattern Health already
        /// documents depends on the object still being there.
        /// </summary>
        void AutoStage()
        {
            var rends = GetComponentsInChildren<Renderer>(true);
            if (rends.Length < 2) return;

            Vector3 centre = rends[0].bounds.center;
            var acc = new Bounds(centre, Vector3.zero);
            foreach (var r in rends) acc.Encapsulate(r.bounds);
            centre = acc.center;
            float span = Mathf.Max(acc.extents.magnitude, 1e-4f);

            var scored = new List<KeyValuePair<float, Renderer>>();
            foreach (var r in rends)
            {
                if (r.transform == transform) continue;
                float dist = Vector3.Distance(r.bounds.center, centre) / span;   // 0..~1
                float bulk = r.bounds.extents.magnitude / span;                   // 0..~1
                // High score sheds first: far out and small.
                scored.Add(new KeyValuePair<float, Renderer>(dist - bulk * 0.75f, r));
            }
            if (scored.Count == 0) return;

            scored.Sort((a, b) => b.Key.CompareTo(a.Key));
            int shed = Mathf.Max(1, Mathf.RoundToInt(scored.Count * (1f - keepCoreFraction)));

            stages = new List<Stage>(shed);
            for (int i = 0; i < shed; i++)
            {
                float t = shed == 1 ? 0f : i / (float)(shed - 1);
                stages.Add(new Stage
                {
                    // Exact object name, so Collect's Contains match cannot pull in siblings
                    // that merely share a prefix.
                    partName = scored[i].Value.gameObject.name,
                    detachAt = Mathf.Lerp(firstDetachAt, lastDetachAt, t),
                    launchSpeed = Mathf.Lerp(4.5f, 2f, t),
                });
            }
            Debug.Log("[StructureShatter] " + name + ": auto-staged " + stages.Count +
                      " of " + scored.Count + " parts.");
        }

        void Collect()
        {
            _pieces.Clear();
            if (stages == null || stages.Count == 0) AutoStage();
            if (stages == null) return;

            foreach (Stage s in stages)
            {
                if (s == null || string.IsNullOrEmpty(s.partName)) continue;
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                {
                    if (t == transform || !t.name.Contains(s.partName)) continue;
                    _pieces.Add(new Piece
                    {
                        stage = s,
                        tf = t,
                        parent = t.parent,
                        localPos = t.localPosition,
                        localRot = t.localRotation,
                    });
                }
            }

            if (_pieces.Count == 0)
                Debug.LogWarning("[StructureShatter] " + name + ": no child matched any stage " +
                                 "partName. Nothing will ever shed — check the imported part names.");
        }

        // -------------------------------------------------------------------------- drive

        void OnHealthChanged(float current, float max)
        {
            float f = max > 0f ? Mathf.Clamp01(current / max) : 0f;

            for (int i = 0; i < _pieces.Count; i++)
            {
                Piece p = _pieces[i];
                bool shouldBeOff = f <= p.stage.detachAt;

                if (shouldBeOff && !p.detached) Detach(p, i, p.stage.detachAt - f);
                else if (!shouldBeOff && p.detached) BeginReturn(p);
            }
        }

        void Detach(Piece p, int index, float overshoot)
        {
            p.detached = true;
            p.returnT = 0f;
            FreezeSkinning(p);
            p.tf.SetParent(null, true);

            var rb = p.tf.gameObject.GetComponent<Rigidbody>();
            if (rb == null) rb = p.tf.gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = false;
            rb.useGravity = true;
            p.body = rb;

            // Deterministic direction: outward from the structure centre, jittered by a hash
            // of the part index so pieces do not all fly along the same vector, but every
            // machine computes the same jitter.
            Vector3 outward = (p.tf.position - transform.position);
            if (outward.sqrMagnitude < 1e-4f) outward = Vector3.up;
            outward.Normalize();

            float h = Hash01(index);
            var jitter = new Vector3(h - 0.5f, Hash01(index * 7 + 3) * 0.6f, Hash01(index * 13 + 5) - 0.5f);
            Vector3 dir = (outward + jitter * 0.7f).normalized;

            float speed = p.stage.launchSpeed * (0.6f + Mathf.Clamp01(overshoot * 3f));
            rb.linearVelocity = dir * speed;
            rb.angularVelocity = new Vector3(h - 0.5f, Hash01(index * 3 + 1) - 0.5f,
                                             Hash01(index * 11 + 2) - 0.5f) * 6f;
        }

        /// <summary>
        /// A SkinnedMeshRenderer is posed by its bone hierarchy, not its own transform, so
        /// reparenting one to the world leaves it visually pinned to the rig — it detaches
        /// and does not move. That matters here because the turrets are rigged (the rocket +
        /// MG turret carries 104 bones), and "everything is destructible" has to include them.
        ///
        /// Baking the current pose into a static mesh converts the piece into something the
        /// physics detach path can actually move. The bake happens once, at the moment of
        /// detachment, so animated structures cost nothing until they start losing parts.
        /// </summary>
        static void FreezeSkinning(Piece p)
        {
            var smr = p.tf.GetComponent<SkinnedMeshRenderer>();
            if (smr == null) return;

            var baked = new Mesh { name = smr.name + "_baked" };
            smr.BakeMesh(baked, true);

            var mf = p.tf.gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = baked;
            var mr = p.tf.gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterials = smr.sharedMaterials;

            p.bakedFrom = smr;
            p.bakedMesh = baked;
            smr.enabled = false;
        }

        /// <summary>Undo FreezeSkinning so a repaired piece animates with the rig again.</summary>
        static void RestoreSkinning(Piece p)
        {
            if (p.bakedFrom == null) return;
            var mf = p.tf.GetComponent<MeshFilter>();
            var mr = p.tf.GetComponent<MeshRenderer>();
            if (mr != null) Object.Destroy(mr);
            if (mf != null) Object.Destroy(mf);
            if (p.bakedMesh != null) Object.Destroy(p.bakedMesh);
            p.bakedMesh = null;
            p.bakedFrom.enabled = true;
            p.bakedFrom = null;
        }

        void BeginReturn(Piece p)
        {
            p.detached = false;
            RestoreSkinning(p);
            if (p.body != null)
            {
                // Kinematic first, then destroy: a live body for one more physics step would
                // fight the lerp and make the piece stutter on its way home.
                p.body.isKinematic = true;
                Destroy(p.body);
                p.body = null;
            }
            p.returnFromPos = p.tf.position;
            p.returnFromRot = p.tf.rotation;
            p.returnT = 0.0001f;
        }

        void Update()
        {
            if (reassembleSeconds <= 0f) return;

            for (int i = 0; i < _pieces.Count; i++)
            {
                Piece p = _pieces[i];
                if (p.returnT <= 0f) continue;

                p.returnT += Time.deltaTime / reassembleSeconds;
                float t = Mathf.Clamp01(p.returnT);
                float e = t * t * (3f - 2f * t);   // smoothstep: eases in AND out

                // Target is recomputed every frame from the parent, so a structure that is
                // itself moving or rotating still reassembles correctly.
                Vector3 target = p.parent != null
                    ? p.parent.TransformPoint(p.localPos) : p.localPos;
                Quaternion targetRot = p.parent != null
                    ? p.parent.rotation * p.localRot : p.localRot;

                p.tf.position = Vector3.Lerp(p.returnFromPos, target, e);
                p.tf.rotation = Quaternion.Slerp(p.returnFromRot, targetRot, e);

                if (t >= 1f)
                {
                    p.tf.SetParent(p.parent, true);
                    p.tf.localPosition = p.localPos;
                    p.tf.localRotation = p.localRot;
                    p.returnT = 0f;
                }
            }
        }

        /// <summary>Deterministic 0..1 from an int. Same on every machine, unlike Random.</summary>
        static float Hash01(int n)
        {
            unchecked
            {
                uint x = (uint)n * 2654435761u;
                x ^= x >> 15;
                x *= 2246822519u;
                x ^= x >> 13;
                return (x & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>
        /// The Sci-Fi Shield Generator's shed order, using the artist's own part names.
        /// Armour sheds early and cheap; the rotators only go once the thing is nearly dead;
        /// Frame and PowerCable never detach, so there is always a silhouette to shoot at
        /// and to repair back from.
        /// </summary>
        public void ApplyShieldGeneratorDefaults()
        {
            stages = new List<Stage>
            {
                new Stage { partName = "ShieldPlates",       detachAt = 0.85f, launchSpeed = 4.5f },
                new Stage { partName = "MetalRods",          detachAt = 0.70f, launchSpeed = 3.5f },
                new Stage { partName = "SmallPressureTanks", detachAt = 0.58f, launchSpeed = 4.0f },
                new Stage { partName = "MetalRings",         detachAt = 0.46f, launchSpeed = 3.0f },
                new Stage { partName = "LargePressureTanks", detachAt = 0.34f, launchSpeed = 3.8f },
                new Stage { partName = "SpringCoil",         detachAt = 0.24f, launchSpeed = 2.5f },
                new Stage { partName = "OuterRotator",       detachAt = 0.15f, launchSpeed = 2.2f },
                new Stage { partName = "InnerRotator",       detachAt = 0.07f, launchSpeed = 2.0f },
            };
        }
    }
}
