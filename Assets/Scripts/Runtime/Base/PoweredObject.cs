using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Mirrors the team's PowerNetwork state onto this object: toggles child Lights,
    /// HDRP emissive (_EmissiveColor via MaterialPropertyBlock) and an optional hum
    /// AudioSource. Other components on the object poll IsPowered.
    /// </summary>
    public class PoweredObject : MonoBehaviour
    {
        static readonly int EmissiveColorId = Shader.PropertyToID("_EmissionColor");

        public Team team = Team.Neutral;
        [Tooltip("Optional looping hum, played while powered.")]
        public AudioSource hum;

        public bool IsPowered { get; private set; } = true;
        public event Action<bool> PowerStateChanged;

        Health _health;
        Light[] _lights;
        Renderer[] _renderers;
        Color[] _originalEmissive;
        bool[] _hasEmissive;
        MaterialPropertyBlock _mpb;
        bool _initialized;

        void Awake()
        {
            _health = GetComponent<Health>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;

            _lights = GetComponentsInChildren<Light>(true);
            _renderers = GetComponentsInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();

            _originalEmissive = new Color[_renderers.Length];
            _hasEmissive = new bool[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
            {
                var mat = _renderers[i] != null ? _renderers[i].sharedMaterial : null;
                if (mat != null && mat.HasProperty(EmissiveColorId))
                {
                    _hasEmissive[i] = true;
                    _originalEmissive[i] = mat.GetColor(EmissiveColorId);
                }
            }
        }

        void OnEnable() => GameEvents.PowerChanged += OnPowerChanged;
        void OnDisable() => GameEvents.PowerChanged -= OnPowerChanged;

        void Start()
        {
            SetPowered(ComputePowered(), force: true);
            _initialized = true;
        }

        bool ComputePowered() => team == Team.Neutral || PowerNetwork.IsPowered(team);

        void OnPowerChanged(Team changedTeam, bool powered)
        {
            if (changedTeam != team || team == Team.Neutral) return;
            if (!_initialized) return;
            SetPowered(powered);
        }

        void SetPowered(bool powered, bool force = false)
        {
            if (!force && powered == IsPowered) return;
            IsPowered = powered;

            if (_lights != null)
                foreach (var l in _lights)
                    if (l != null) l.enabled = powered;

            ApplyEmission(powered);

            if (hum != null)
            {
                if (powered && !hum.isPlaying) hum.Play();
                else if (!powered && hum.isPlaying) hum.Stop();
            }

            PowerStateChanged?.Invoke(powered);
        }

        void ApplyEmission(bool powered)
        {
            if (_renderers == null) return;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null || !_hasEmissive[i]) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissiveColorId, powered ? _originalEmissive[i] : Color.black);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
