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
    /// </summary>
    public class FlagShieldVisual : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Tooltip("The team whose power sustains this shield (the flag's owner).")]
        public Team team = Team.Alpha;
        [Tooltip("Emission pulse rate, rad/s — slow breathing, not a strobe.")]
        public float pulseSpeed = 2.2f;
        [Tooltip("Dome tint alpha at rest (the material is transparent).")]
        public float baseAlpha = 0.18f;

        Renderer _renderer;
        MaterialPropertyBlock _mpb;
        bool _visible = true;

        void Awake()
        {
            _renderer = GetComponentInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();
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
            if (_renderer != null) _renderer.enabled = visible;
        }

        void Update()
        {
            if (!_visible || _renderer == null) return;
            Color accent = TeamUtil.AccentColor(team);
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * pulseSpeed);
            Color tint = accent;
            tint.a = baseAlpha * pulse;
            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(BaseColorId, tint);
            _mpb.SetColor(EmissionColorId, accent * (0.6f * pulse));
            _renderer.SetPropertyBlock(_mpb);
        }
    }
}
