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
        [SerializeField, Range(6, 16)] int boltCount = 12;
        [SerializeField, Min(0.05f)] float radius = 0.42f;
        [SerializeField, Min(0.005f)] float coreWidth = 0.016f;
        [SerializeField, Range(2f, 15f)] float refreshHz = 8f;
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

        void RebuildBolts(float time)
        {
            for (int boltIndex = 0; boltIndex < _bolts.Length; boltIndex++)
            {
                LineRenderer bolt = _bolts[boltIndex];
                if (bolt == null) continue;
                bool upper = (boltIndex & 1) == 0;
                float sign = upper ? 1f : -1f;
                float seed = _generation * 19.17f + boltIndex * 7.31f;
                float a0 = Hash(seed) * Mathf.PI * 2f;
                float sweep = Mathf.Lerp(.58f, 1.82f, Hash(seed + 2.4f));
                float a1 = a0 + (boltIndex % 3 == 0 ? -sweep : sweep);
                float r0 = radius * Mathf.Lerp(.62f, 1f, Hash(seed + 4.9f));
                float r1 = radius * Mathf.Lerp(.48f, 1f, Hash(seed + 8.1f));
                Vector3 start = new Vector3(Mathf.Cos(a0) * r0,
                    sign * Mathf.Lerp(.035f, .12f, Hash(seed + 1.2f)),
                    Mathf.Sin(a0) * r0);
                Vector3 end = new Vector3(Mathf.Cos(a1) * r1,
                    sign * Mathf.Lerp(.045f, .16f, Hash(seed + 6.7f)),
                    Mathf.Sin(a1) * r1);
                Vector3 chord = end - start;
                Vector3 lateral = Vector3.Cross(Vector3.up, chord).normalized;
                for (int point = 0; point < PointCount; point++)
                {
                    float t = point / (PointCount - 1f);
                    float envelope = Mathf.Sin(t * Mathf.PI);
                    float jag = (Hash(seed + point * 3.77f) - .5f) * radius * .16f;
                    float vertical = (Hash(seed + point * 5.13f + 11f) - .5f) *
                                     .10f * envelope;
                    _points[point] = Vector3.Lerp(start, end, t) +
                                     lateral * jag * envelope +
                                     Vector3.up * vertical;
                }
                bolt.SetPositions(_points);
            }
        }

        static float Hash(float value) =>
            Mathf.Repeat(Mathf.Sin(value * 12.9898f) * 43758.5453f, 1f);
    }
}
