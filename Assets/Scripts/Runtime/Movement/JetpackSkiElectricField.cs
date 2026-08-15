using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tarsiege
{
    /// <summary>
    /// Slow-reading electrical containment field for the ultra-fast ski rotor.
    /// The mechanical rails spin too quickly to carry readable arcs, so this field
    /// updates on its own 8 Hz cadence and crackles above and below the terrain-aligned
    /// board. It has no collision geometry and is hidden until rotor spin begins.
    /// </summary>
    [DefaultExecutionOrder(170)]
    [DisallowMultipleComponent]
    public sealed class JetpackSkiElectricField : MonoBehaviour
    {
        const int PointCount = 9;

        [SerializeField] JetpackVisualController controller;
        [SerializeField] Material electricityMaterial;
        [SerializeField, Range(6, 16)] int boltCount = 7;
        // Fallback only. The live radius is the ACTIVE TIER's board radius, read from
        // the controller each frame — a hardcoded 0.42 put the rim inside Heavy's own
        // 0.55 m capsule, so the widest class skied inside its own effect.
        [SerializeField, Min(0.05f)] float radius = 0.52f;
        [SerializeField, Min(0.005f)] float coreWidth = 0.016f;
        // 8 Hz reseeded the entire field on a visible beat, which is most of why this
        // read as fake rather than electrical. 24 Hz sits above the eye's ability to
        // lock onto the cadence.
        [SerializeField, Range(2f, 30f)] float refreshHz = 24f;
        [SerializeField] Color blue = new Color(0.12f, 0.72f, 1f, 1f);
        [SerializeField] Color white = new Color(0.88f, 0.97f, 1f, 1f);

        LineRenderer[] _bolts = Array.Empty<LineRenderer>();
        readonly Vector3[] _points = new Vector3[PointCount];
        float _nextRefresh;
        int _generation;
        float _visibility;

        public bool Visible => _visibility > 0.01f;
        public int ActiveBoltCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _bolts.Length; i++)
                    if (_bolts[i] != null && _bolts[i].enabled) count++;
                return count;
            }
        }
        public float RefreshHz => refreshHz;

        public void Configure(JetpackVisualController owner, Material material)
        {
            controller = owner;
            electricityMaterial = material;
        }

        void Awake()
        {
            if (controller == null)
                controller = GetComponentInParent<JetpackVisualController>();
            EnsureBolts();
            SetBoltsEnabled(false);
        }

        void OnEnable()
        {
            EnsureBolts();
            _nextRefresh = 0f;
        }

        void OnDisable()
        {
            SetBoltsEnabled(false);
            _visibility = 0f;
        }

        void LateUpdate()
        {
            if (controller == null)
            {
                SetBoltsEnabled(false);
                return;
            }

            // JetpackVisualController starts rotor spin at 0.58 deployment. Matching
            // that threshold prevents a stationary pre-spin circle from appearing.
            float target = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(.58f, .78f, controller.SkiDeployment01));
            _visibility = Mathf.MoveTowards(
                _visibility, target, Time.deltaTime * (target > _visibility ? 7f : 10f));
            bool show = _visibility > .01f && controller.SkiRotorCount == 2;
            SetBoltsEnabled(show);
            if (!show) return;

            transform.SetPositionAndRotation(
                controller.SkiBoardCenter,
                Quaternion.FromToRotation(Vector3.up, controller.SkiBoardNormal));

            float now = Time.unscaledTime;
            if (now >= _nextRefresh)
            {
                _nextRefresh = now + 1f / Mathf.Max(1f, refreshHz);
                _generation++;
                RebuildBolts(now);
            }

            float pulse = .52f + .48f * Mathf.Sin(now * 3.1f + .7f);
            float alpha = _visibility * Mathf.Lerp(.34f, .92f, pulse);
            for (int i = 0; i < _bolts.Length; i++)
            {
                LineRenderer bolt = _bolts[i];
                if (bolt == null) continue;
                float individuality = .68f + .32f * Mathf.Sin(now * 2.2f + i * 1.73f);
                Color start = Color.Lerp(blue, white, .72f);
                Color end = Color.Lerp(blue, white, .28f);
                start.a = alpha * individuality;
                end.a = alpha * individuality * .72f;
                bolt.startColor = start;
                bolt.endColor = end;
                bolt.widthMultiplier = coreWidth * Mathf.Lerp(.72f, 1.35f, individuality);
            }
        }

        void EnsureBolts()
        {
            int wanted = Mathf.Clamp(boltCount, 6, 16);
            if (_bolts != null && _bolts.Length == wanted) return;
            _bolts = new LineRenderer[wanted];
            for (int i = 0; i < wanted; i++)
            {
                var go = new GameObject("SkiElectricArc_" + i);
                go.layer = gameObject.layer;
                go.transform.SetParent(transform, false);
                var line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = electricityMaterial;
                line.useWorldSpace = false;
                line.positionCount = PointCount;
                line.alignment = LineAlignment.View;
                line.textureMode = LineTextureMode.Tile;
                line.numCornerVertices = 2;
                line.numCapVertices = 2;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.lightProbeUsage = LightProbeUsage.Off;
                line.reflectionProbeUsage = ReflectionProbeUsage.Off;
                _bolts[i] = line;
            }
        }

        void SetBoltsEnabled(bool enabled)
        {
            for (int i = 0; i < _bolts.Length; i++)
                if (_bolts[i] != null) _bolts[i].enabled = enabled;
        }

        /// <summary>
        /// Arcs that HUG THE RIM of the board, not chords across it.
        /// </summary>
        /// <remarks>
        /// The previous build picked two random angles anywhere on the circle and ran a
        /// jagged line between them. Long chords cutting through the middle of the disc
        /// are what made this read as cartoon lightning rather than a charged edge: the
        /// field had no silhouette, just a scribble inside a circle.
        ///
        /// Now each arc walks a SHORT angular sweep at a near-constant radius, so the
        /// population traces the board's outline and the disc reads as an object with a
        /// live edge. Jag is applied radially and vertically about that arc, scaled by
        /// the live board radius so it stays proportionate across armor tiers.
        /// </remarks>
        void RebuildBolts(float time)
        {
            float boardRadius = controller != null && controller.SkiBoardRadius > 0.05f
                ? controller.SkiBoardRadius
                : radius;

            for (int boltIndex = 0; boltIndex < _bolts.Length; boltIndex++)
            {
                LineRenderer bolt = _bolts[boltIndex];
                if (bolt == null) continue;
                float sign = (boltIndex & 1) == 0 ? 1f : -1f;
                float seed = _generation * 19.17f + boltIndex * 7.31f;

                // Spread the population around the rim, then jitter, so the arcs never
                // clump into one glowing side of the board.
                float a0 = (boltIndex / (float)_bolts.Length) * Mathf.PI * 2f +
                           (Hash(seed) - .5f) * .55f;
                // Short sweeps only: ~14 to ~40 degrees of rim each.
                float sweep = Mathf.Lerp(.24f, .70f, Hash(seed + 2.4f)) *
                              (boltIndex % 3 == 0 ? -1f : 1f);

                for (int point = 0; point < PointCount; point++)
                {
                    float t = point / (PointCount - 1f);
                    // Fade the jag in and out so each arc lands cleanly on the rim at
                    // both ends instead of terminating in mid-air.
                    float envelope = Mathf.Sin(t * Mathf.PI);
                    float angle = a0 + sweep * t;
                    float radial = boardRadius *
                        (1f + (Hash(seed + point * 3.77f) - .5f) * .14f * envelope);
                    float vertical = sign *
                        Mathf.Lerp(.012f, .055f, Hash(seed + point * 5.13f + 11f)) *
                        envelope;
                    _points[point] = new Vector3(
                        Mathf.Cos(angle) * radial, vertical, Mathf.Sin(angle) * radial);
                }
                bolt.SetPositions(_points);
            }
        }

        static float Hash(float value) =>
            Mathf.Repeat(Mathf.Sin(value * 12.9898f) * 43758.5453f, 1f);
    }
}
