using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The flag lock made visible (playtest F0029: pickup is correctly gated on the
    /// owner's POWER state, but nothing ever rendered — players stood ON a locked
    /// flag confused). A team-colored energy dome over the flag stand that exists
    /// while the owning team is powered and collapses the moment their last
    /// generator dies.
    ///
    /// Pure presentation: the authoritative gate stays MatchCore.CanTakeFlagOf.
    /// This only mirrors PowerNetwork.IsPowered(team), the same signal that gate
    /// reads for a flag at its stand, so what the player sees is what the rule is.
    /// Placed by SceneForge.BuildFlagArea (forge-emitted — change the generator).
    ///
    /// Drives EVERY renderer under it, not one: the forge builds the shield as a dome
    /// plus a ground ring plus an axis beam, and the whole point is that they collapse
    /// together on one power signal. The first version of this shipped a lone 0.16-alpha
    /// dome and the 2026-08-02 playtest still logged "no force field is visible
    /// anywhere" — the dome had no silhouette from inside it, which is precisely where
    /// a player who wants the flag is standing.
    /// </summary>
    public class FlagShieldVisual : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Tooltip("The team whose power sustains this shield (the flag's owner).")]
        public Team team = Team.Alpha;
        [Tooltip("Emission pulse rate, rad/s — slow breathing, not a strobe.")]
        public float pulseSpeed = 2.2f;
        [Tooltip("Fallback tint alpha for a part whose material declares none.")]
        public float baseAlpha = 0.34f;
        [Tooltip("Emission multiplier over the team accent.")]
        public float emissionStrength = 2.4f;

        Renderer[] _renderers;
        float[] _partAlpha;
        MaterialPropertyBlock _mpb;
        bool _visible = true;

        /// <summary>True while the shield is being rendered. Read by tests.</summary>
        public bool IsRaised => _visible;

        void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();

            // Each part keeps the opacity its own material asks for — the ring and
            // beam are thin slivers on screen and need to sit far more opaque than
            // the broad dome. Tinting them all to one alpha would erase that, so the
            // material stays the source of truth and this component only pulses it.
            _partAlpha = new float[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
            {
                var mat = _renderers[i] != null ? _renderers[i].sharedMaterial : null;
                _partAlpha[i] = mat != null && mat.HasProperty(BaseColorId)
                    ? mat.GetColor(BaseColorId).a
                    : baseAlpha;
            }
        }

        void OnEnable() => GameEvents.PowerChanged += OnPowerChanged;
        void OnDisable() => GameEvents.PowerChanged -= OnPowerChanged;

        void Start() => Apply(PowerNetwork.IsPowered(team));

        void OnPowerChanged(Team changedTeam, bool powered)
        {
            if (changedTeam != team) return;
            Apply(powered);
        }

        void Apply(bool visible)
        {
            _visible = visible;
            if (_renderers == null) return;
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].enabled = visible;
        }

        void Update()
        {
            if (!_visible || _renderers == null) return;
            Color accent = TeamUtil.AccentColor(team);
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * pulseSpeed);
            Color emission = accent * (emissionStrength * pulse);
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                Color tint = accent;
                tint.a = _partAlpha[i] * pulse;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, tint);
                _mpb.SetColor(EmissionColorId, emission);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
