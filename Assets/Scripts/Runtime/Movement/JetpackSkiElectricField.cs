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
        // Rotor-blur surface: two thin rails can never read as a platform at any
        // frame rate (their silhouette repeats every half turn), so a streaked
        // translucent disc carries the surface read while the physical rails and
        // a restrained rim crackle carry the mechanism. The owner review said the
        // arc effect alone read as fake ("I detest the electricity") — the disc
        // is the primary read now and the bolts are support.
        [SerializeField] Material rotorDiscMaterial;
        // OWNER RULING (2026-08-26): rotation is retired — the film reads speed
        // by scrolling its streaks backward along travel and stretching with it.
        [SerializeField, Min(0f)] float filmScrollPerSecond = 3.5f;
        [SerializeField, Range(0f, 1f)] float filmAlpha = 0.38f;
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
        Transform _disc;
        MeshRenderer _discRenderer;
        MaterialPropertyBlock _discBlock;
        float _filmScroll;
        float _filmYawRad;
        float _filmWidthScale = 1f;
        float _filmLengthScale = 1f;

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

        public void Configure(
            JetpackVisualController owner, Material material, Material discMaterial)
        {
            Configure(owner, material);
            rotorDiscMaterial = discMaterial;
        }

        void Awake()
        {
            if (controller == null)
                controller = GetComponentInParent<JetpackVisualController>();
            EnsureBolts();
            EnsureDisc();
            SetBoltsEnabled(false);
        }

        void OnEnable()
        {
            EnsureBolts();
            EnsureDisc();
            _nextRefresh = 0f;
        }

        void OnDisable()
        {
            SetBoltsEnabled(false);
            if (_discRenderer != null) _discRenderer.enabled = false;
            _visibility = 0f;
        }

        void LateUpdate()
        {
            Tick(Time.deltaTime);
        }

        /// <summary>
        /// The whole per-frame drive with an explicit delta so editor capture
        /// harnesses can step the effect deterministically — LateUpdate never
        /// runs (and Time.deltaTime is zero) outside play mode.
        /// </summary>
        public void Tick(float dt)
        {
            if (controller == null)
            {
                SetBoltsEnabled(false);
                if (_discRenderer != null) _discRenderer.enabled = false;
                return;
            }
            // Lazy build: Awake/OnEnable never fire outside play mode, and both
            // helpers are idempotent, so edit-mode capture stays covered.
            EnsureBolts();
            EnsureDisc();

            // JetpackVisualController starts rotor spin at 0.58 deployment. Matching
            // that threshold prevents a stationary pre-spin circle from appearing.
            float target = Mathf.SmoothStep(0f, 1f,
                Mathf.InverseLerp(.58f, .78f, controller.SkiDeployment01));
            _visibility = Mathf.MoveTowards(
                _visibility, target, dt * (target > _visibility ? 7f : 10f));
            bool show = _visibility > .01f && controller.SkiRotorCount == 2;
            SetBoltsEnabled(show);
            if (!show)
            {
                // DriveDisc won't run again, so hide the film here or it stays
                // enabled at its last alpha after the ski retracts.
                if (_discRenderer != null) _discRenderer.enabled = false;
                return;
            }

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

            // The disc is the primary surface read now; the arcs support it as a
            // restrained rim crackle instead of carrying the whole effect.
            float pulse = .52f + .48f * Mathf.Sin(now * 3.1f + .7f);
            // If the disc material isn't wired (pre-rebuild prefab), the arcs
            // are still the only read — keep them at full strength.
            float boltScale = rotorDiscMaterial != null ? .30f : 1f;
            float alpha = _visibility * Mathf.Lerp(.34f, .92f, pulse) * boltScale;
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
                bolt.widthMultiplier = coreWidth *
                    Mathf.Lerp(.72f, 1.35f, individuality) *
                    (rotorDiscMaterial != null ? .72f : 1f);
            }

            DriveDisc(dt);
        }

        void DriveDisc(float dt)
        {
            if (_disc == null || _discRenderer == null) return;
            bool show = _visibility > .01f;
            _discRenderer.enabled = show;
            if (!show) return;

            float boardRadius = controller.SkiBoardRadius > 0.05f
                ? controller.SkiBoardRadius
                : radius;
            float speed01 = controller.SkiSpeed01;

            // Ground-effect film: an oval stretched along travel whose streaks
            // scroll backward with speed — motion read with zero rotation.
            Vector3 localTravel = transform.InverseTransformDirection(
                controller.SkiTravelPlanar);
            if (localTravel.sqrMagnitude > 0.0001f)
                _filmYawRad = Mathf.Atan2(localTravel.x, localTravel.z);
            _filmWidthScale = 0.72f;
            _filmLengthScale = 1.00f + speed01 * 0.5f;
            _disc.localRotation = Quaternion.Euler(
                0f, _filmYawRad * Mathf.Rad2Deg, 0f);
            _disc.localScale = new Vector3(
                boardRadius * _filmWidthScale, 1f,
                boardRadius * _filmLengthScale);
            _filmScroll = Mathf.Repeat(
                _filmScroll + dt * (filmScrollPerSecond * (0.4f + speed01)), 10f);

            if (_discBlock == null) _discBlock = new MaterialPropertyBlock();
            Color tint = Color.Lerp(blue, white, .30f);
            tint.a = filmAlpha * _visibility;
            _discRenderer.GetPropertyBlock(_discBlock);
            _discBlock.SetColor("_BaseColor", tint);
            _discBlock.SetColor("_Color", tint);
            _discBlock.SetVector("_BaseMap_ST",
                new Vector4(1f, 1f, -_filmScroll, 0f));
            _discRenderer.SetPropertyBlock(_discBlock);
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

        void EnsureDisc()
        {
            if (_disc != null || rotorDiscMaterial == null) return;
            var go = new GameObject("SkiRotorDisc");
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, false);
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = BuildDiscMesh();
            _discRenderer = go.AddComponent<MeshRenderer>();
            _discRenderer.sharedMaterial = rotorDiscMaterial;
            _discRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _discRenderer.receiveShadows = false;
            _discRenderer.lightProbeUsage = LightProbeUsage.Off;
            _discRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _discRenderer.enabled = false;
            _disc = go.transform;
        }

        /// <summary>
        /// Unit-radius double-sided fan in the XZ plane. Polar UVs (u = angle,
        /// v = radius) let a horizontally streaked texture read as tangential
        /// motion blur; vertex alpha shapes a soft hub, a bright band toward the
        /// rim, and a feathered outer edge.
        /// </summary>
        static Mesh BuildDiscMesh()
        {
            const int segments = 48;
            float[] rings = { 0f, 0.30f, 0.55f, 0.74f, 0.87f, 1f };
            float[] ringAlpha = { 0.06f, 0.22f, 0.42f, 0.78f, 1f, 0f };

            int ringCount = rings.Length;
            int columns = segments + 1;
            var vertices = new Vector3[ringCount * columns];
            var uv = new Vector2[vertices.Length];
            var colors = new Color[vertices.Length];
            for (int ring = 0; ring < ringCount; ring++)
            {
                for (int column = 0; column < columns; column++)
                {
                    float angle01 = column / (float)segments;
                    float angle = angle01 * Mathf.PI * 2f;
                    float r = rings[ring];
                    int index = ring * columns + column;
                    Vector3 position = new Vector3(
                        Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
                    vertices[index] = position;
                    // Planar longitudinal UVs: u runs along local +Z (travel) so
                    // the streak texture scrolls backward with speed; v is the
                    // lateral distance so the texture's bright band lands on the
                    // two runner edges instead of a circular rim.
                    uv[index] = new Vector2(
                        (position.z + 1f) * 1.1f,
                        Mathf.Abs(position.x));
                    colors[index] = new Color(1f, 1f, 1f, ringAlpha[ring]);
                }
            }

            var triangles = new int[(ringCount - 1) * segments * 6 * 2];
            int write = 0;
            for (int ring = 0; ring < ringCount - 1; ring++)
            {
                for (int column = 0; column < segments; column++)
                {
                    int a = ring * columns + column;
                    int b = a + 1;
                    int c = a + columns;
                    int d = c + 1;
                    triangles[write++] = a; triangles[write++] = d; triangles[write++] = b;
                    triangles[write++] = a; triangles[write++] = c; triangles[write++] = d;
                    // Reversed shell so the surface survives being viewed from
                    // below on a slope; alpha-blended, so no z-fight concern.
                    triangles[write++] = a; triangles[write++] = b; triangles[write++] = d;
                    triangles[write++] = a; triangles[write++] = d; triangles[write++] = c;
                }
            }

            var mesh = new Mesh { name = "ski_rotor_disc" };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.colors = colors;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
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
                    // Trace the stretched film outline (not a circle): scale the
                    // rim anisotropically, then rotate into the film's travel yaw.
                    float px = Mathf.Cos(angle) * radial * _filmWidthScale;
                    float pz = Mathf.Sin(angle) * radial * _filmLengthScale;
                    float cosYaw = Mathf.Cos(_filmYawRad);
                    float sinYaw = Mathf.Sin(_filmYawRad);
                    _points[point] = new Vector3(
                        px * cosYaw + pz * sinYaw, vertical,
                        pz * cosYaw - px * sinYaw);
                }
                bolt.SetPositions(_points);
            }
        }

        static float Hash(float value) =>
            Mathf.Repeat(Mathf.Sin(value * 12.9898f) * 43758.5453f, 1f);
    }
}
