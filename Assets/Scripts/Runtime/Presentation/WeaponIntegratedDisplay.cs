using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Drives the static readout meshes authored into a first-person weapon.
    /// The display is presentation-only: it reads existing ammo/energy/firing state
    /// and never changes simulation values or fire cadence.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class WeaponIntegratedDisplay : MonoBehaviour
    {
        static readonly int BaseMapStId = Shader.PropertyToID("_BaseMap_ST");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        const float AtlasCells = 11f;

        [SerializeField] string weaponId = "";
        [SerializeField] int previewValue = 100;
        [SerializeField] Renderer[] digits = Array.Empty<Renderer>();
        [SerializeField] Renderer[] readinessTicks = Array.Empty<Renderer>();
        [SerializeField] Color readyColor = new Color(0.04f, 0.86f, 1f, 1f);
        [SerializeField] Color recoverColor = new Color(1f, 0.46f, 0.08f, 1f);
        [SerializeField] Color emptyColor = new Color(1f, 0.075f, 0.035f, 1f);
        [SerializeField] Color darkColor = new Color(0.004f, 0.022f, 0.028f, 1f);

        WeaponController _controller;
        AmmoInventory _ammo;
        EnergyPool _energy;
        MaterialPropertyBlock _block;
        float _cooldownEnd;
        float _cooldownDuration = 0.01f;
        float _flashEnd;
        float _nextRefresh;

        public string WeaponId => weaponId;
        public int DigitCount => digits != null ? digits.Length : 0;
        public int ReadinessTickCount => readinessTicks != null ? readinessTicks.Length : 0;

        public void Configure(string id, int fallbackValue, Renderer[] digitRenderers,
            Renderer[] tickRenderers)
        {
            weaponId = id ?? "";
            previewValue = Mathf.Clamp(fallbackValue, 0, 999);
            digits = digitRenderers ?? Array.Empty<Renderer>();
            readinessTicks = tickRenderers ?? Array.Empty<Renderer>();
            EnsureBlock();
            Refresh(true);
        }

        void OnEnable()
        {
            ResolveSources();
            if (Application.isPlaying && _controller != null)
                _controller.Fired += HandleFired;
            EnsureBlock();
            Refresh(true);
        }

        void OnDisable()
        {
            if (_controller != null)
                _controller.Fired -= HandleFired;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.033f;
            Refresh(false);
        }

        void ResolveSources()
        {
            _controller = GetComponentInParent<WeaponController>(true);
            if (_controller == null) return;
            _ammo = _controller.GetComponent<AmmoInventory>();
            _energy = _controller.GetComponent<EnergyPool>();
        }

        void HandleFired(WeaponDefinition definition)
        {
            if (definition == null ||
                !string.Equals(definition.weaponId, weaponId,
                    StringComparison.OrdinalIgnoreCase))
                return;

            _cooldownDuration = Mathf.Max(0.01f, definition.fireInterval);
            _cooldownEnd = Time.unscaledTime + _cooldownDuration;
            _flashEnd = Time.unscaledTime + 0.075f;
            Refresh(true);
        }

        void Refresh(bool force)
        {
            EnsureBlock();
            if (_controller == null) ResolveSources();

            WeaponDefinition definition = _controller != null ? _controller.Current : null;
            bool selected = definition == null ||
                string.Equals(definition.weaponId, weaponId,
                    StringComparison.OrdinalIgnoreCase);

            int value = previewValue;
            float resourceFraction = 1f;
            bool canFire = true;

            if (selected && definition != null)
            {
                if (!string.IsNullOrEmpty(definition.ammoType))
                {
                    int cap = _ammo != null ? _ammo.GetCap(definition.ammoType) : definition.maxAmmo;
                    value = _ammo != null ? _ammo.GetAmmo(definition.ammoType) :
                        Mathf.Max(0, definition.maxAmmo);
                    resourceFraction = cap > 0 ? Mathf.Clamp01((float)value / cap) :
                        (value > 0 ? 1f : 0f);
                    canFire = value >= Mathf.Max(1, definition.ammoPerShot);
                }
                else
                {
                    float capacity = _energy != null ? Mathf.Max(0.01f, _energy.capacity) : 100f;
                    float energy = _energy != null ? _energy.Value : previewValue;
                    value = Mathf.Clamp(Mathf.RoundToInt(energy), 0, 999);
                    resourceFraction = Mathf.Clamp01(energy / capacity);
                    canFire = energy + 0.0001f >=
                        Mathf.Max(0f, definition.energyCostPerShot);
                }
            }

            value = Mathf.Clamp(value, 0, 999);
            float now = Application.isPlaying ? Time.unscaledTime : 0f;
            bool recovering = now < _cooldownEnd;
            bool flashing = now < _flashEnd;
            Color stateColor = !canFire ? emptyColor :
                recovering ? recoverColor : readyColor;
            if (flashing) stateColor = Color.Lerp(stateColor, Color.white, 0.78f);

            SetDigits(value, stateColor, flashing ? 5.0f : 2.6f);
            SetReadiness(resourceFraction, stateColor, flashing ? 4.0f : 2.0f,
                recovering ? 1f - Mathf.Clamp01((_cooldownEnd - now) /
                    _cooldownDuration) : 1f);
        }

        void SetDigits(int value, Color color, float intensity)
        {
            int[] values = { (value / 100) % 10, (value / 10) % 10, value % 10 };
            int count = digits != null ? Mathf.Min(3, digits.Length) : 0;
            for (int i = 0; i < count; i++)
            {
                Renderer renderer = digits[i];
                if (renderer == null) continue;
                renderer.GetPropertyBlock(_block);
                _block.SetVector(BaseMapStId,
                    new Vector4(1f / AtlasCells, 1f, values[i] / AtlasCells, 0f));
                ApplyColor(_block, color, intensity);
                renderer.SetPropertyBlock(_block);
            }
        }

        void SetReadiness(float resourceFraction, Color color, float intensity,
            float recoveryFraction)
        {
            int count = readinessTicks != null ? readinessTicks.Length : 0;
            float visibleFraction = Mathf.Min(resourceFraction,
                Mathf.Lerp(0.18f, 1f, recoveryFraction));
            int lit = Mathf.Clamp(Mathf.CeilToInt(visibleFraction * count), 0, count);
            for (int i = 0; i < count; i++)
            {
                Renderer renderer = readinessTicks[i];
                if (renderer == null) continue;
                renderer.GetPropertyBlock(_block);
                bool active = i < lit;
                ApplyColor(_block, active ? color : darkColor,
                    active ? intensity : 0.18f);
                renderer.SetPropertyBlock(_block);
            }
        }

        static void ApplyColor(MaterialPropertyBlock block, Color color, float intensity)
        {
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            block.SetColor(EmissionColorId, new Color(
                color.r * intensity, color.g * intensity, color.b * intensity, color.a));
        }

        void EnsureBlock()
        {
            if (_block == null) _block = new MaterialPropertyBlock();
        }
    }
}
