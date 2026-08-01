using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// The disabled-but-repairable pattern: when the sibling Health (destroyOnDeath=false)
    /// dies, functional behaviours are disabled and the object darkens + sparks until
    /// repaired past the revive threshold.
    /// </summary>
    [RequireComponent(typeof(Health))]
    public class RepairableSwitch : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [Tooltip("Extra behaviours to disable while destroyed (forge-filled).")]
        public Behaviour[] disableOnDeath = new Behaviour[0];

        public bool IsFunctional { get; private set; } = true;
        public event Action<bool> FunctionalChanged;

        Health _health;
        readonly List<Behaviour> _managed = new List<Behaviour>(8);
        Renderer[] _renderers;
        Color[] _originalBase;
        bool[] _hasBase;
        MaterialPropertyBlock _mpb;
        GameObject _sparksInstance;

        void Awake()
        {
            _health = GetComponent<Health>();
            _mpb = new MaterialPropertyBlock();

            _renderers = GetComponentsInChildren<Renderer>(true);
            _originalBase = new Color[_renderers.Length];
            _hasBase = new bool[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
            {
                var mat = _renderers[i] != null ? _renderers[i].sharedMaterial : null;
                if (mat != null && mat.HasProperty(BaseColorId))
                {
                    _hasBase[i] = true;
                    _originalBase[i] = mat.GetColor(BaseColorId);
                }
            }

            CollectManagedBehaviours();
        }

        void CollectManagedBehaviours()
        {
            _managed.Clear();
            if (disableOnDeath != null)
                foreach (var b in disableOnDeath)
                    if (b != null && !_managed.Contains(b)) _managed.Add(b);

            // Auto-disable known functional components living on the same object.
            foreach (var b in GetComponents<Behaviour>())
            {
                if (b == null || b == this) continue;
                if (b is TurretBrain || b is InventoryStation || b is VehicleStation || b is PulseSensor)
                    if (!_managed.Contains(b)) _managed.Add(b);
            }
        }

        void OnEnable()
        {
            if (_health == null) _health = GetComponent<Health>();
            if (_health != null)
            {
                _health.Died += OnDied;
                _health.Revived += OnRevived;
            }
        }

        void OnDisable()
        {
            if (_health != null)
            {
                _health.Died -= OnDied;
                _health.Revived -= OnRevived;
            }
        }

        void OnDied(Health health, DamageInfo info)
        {
            if (!IsFunctional) return;
            IsFunctional = false;

            foreach (var b in _managed)
                if (b != null) b.enabled = false;

            SpawnSparks();
            ApplyTint(true);
            FunctionalChanged?.Invoke(false);
        }

        void OnRevived(Health health)
        {
            if (IsFunctional) return;
            IsFunctional = true;

            foreach (var b in _managed)
                if (b != null) b.enabled = true;

            if (_sparksInstance != null)
            {
                Destroy(_sparksInstance);
                _sparksInstance = null;
            }
            ApplyTint(false);
            FunctionalChanged?.Invoke(true);
        }

        void SpawnSparks()
        {
            if (_sparksInstance != null) return;
            var prefab = Resources.Load<GameObject>(TarsiegePaths.FxPrefabDir + "FX_Sparks");
            if (prefab == null) return;
            _sparksInstance = Instantiate(prefab, transform.position + Vector3.up * 0.5f,
                Quaternion.identity, transform);
        }

        void ApplyTint(bool darkened)
        {
            if (_renderers == null) return;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null || !_hasBase[i]) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(BaseColorId, darkened ? _originalBase[i] * 0.4f : _originalBase[i]);
                r.SetPropertyBlock(_mpb);
            }
        }
    }
}
