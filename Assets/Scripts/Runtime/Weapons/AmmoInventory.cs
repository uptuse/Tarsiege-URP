using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Per-avatar ammo storage. Caps are registered from the equipped weapon defs
    /// (WeaponController.SetLoadout); the Ammo pack raises capMultiplier to 1.5.
    /// Grenades and mines are carried counts, separate from typed ammo.
    /// </summary>
    public class AmmoInventory : MonoBehaviour
    {
        [Tooltip("Ammo pack sets 1.5.")]
        public float capMultiplier = 1f;

        readonly Dictionary<string, int> _current = new Dictionary<string, int>();
        readonly Dictionary<string, int> _caps = new Dictionary<string, int>();

        public int Grenades { get; private set; }
        public int Mines { get; private set; }

        public event Action Changed;

        /// <summary>Called by WeaponController.SetLoadout for each weapon's ammo type.</summary>
        public void RegisterCap(string ammoType, int maxAmmo)
        {
            if (string.IsNullOrEmpty(ammoType)) return;
            if (!_caps.TryGetValue(ammoType, out int existing) || maxAmmo > existing)
                _caps[ammoType] = maxAmmo;
            if (!_current.ContainsKey(ammoType))
                _current[ammoType] = 0;
        }

        public int GetAmmo(string ammoType)
        {
            if (string.IsNullOrEmpty(ammoType)) return 0;
            return _current.TryGetValue(ammoType, out int v) ? v : 0;
        }

        public int GetCap(string ammoType)
        {
            if (string.IsNullOrEmpty(ammoType)) return 0;
            return _caps.TryGetValue(ammoType, out int cap)
                ? Mathf.RoundToInt(cap * Mathf.Max(1f, capMultiplier))
                : 0;
        }

        public bool TryConsume(string ammoType, int count)
        {
            if (string.IsNullOrEmpty(ammoType)) return true; // infinite
            if (!_current.TryGetValue(ammoType, out int have) || have < count) return false;
            _current[ammoType] = have - count;
            Changed?.Invoke();
            return true;
        }

        /// <summary>Adds ammo of a type (pickups / stations), clamped to cap.</summary>
        public void Add(string ammoType, int count)
        {
            if (string.IsNullOrEmpty(ammoType) || count <= 0) return;
            int cap = GetCap(ammoType);
            int have = GetAmmo(ammoType);
            _current[ammoType] = cap > 0 ? Mathf.Min(cap, have + count) : have + count;
            Changed?.Invoke();
        }

        public void RestockFull()
        {
            var keys = new List<string>(_caps.Keys);
            foreach (var key in keys)
                _current[key] = GetCap(key);
            Changed?.Invoke();
        }

        public void SetCarriedCounts(int grenades, int mines)
        {
            Grenades = Mathf.Max(0, grenades);
            Mines = Mathf.Max(0, mines);
            Changed?.Invoke();
        }

        public bool TryUseGrenade()
        {
            if (Grenades <= 0) return false;
            Grenades--;
            Changed?.Invoke();
            return true;
        }

        public bool TryUseMine()
        {
            if (Mines <= 0) return false;
            Mines--;
            Changed?.Invoke();
            return true;
        }

        public void AddGrenades(int count)
        {
            Grenades += Mathf.Max(0, count);
            Changed?.Invoke();
        }

        public void AddMines(int count)
        {
            Mines += Mathf.Max(0, count);
            Changed?.Invoke();
        }
    }
}
