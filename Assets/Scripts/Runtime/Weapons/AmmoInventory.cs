using System;
using UnityEngine;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// Per-avatar ammo storage, keyed by <see cref="AmmoTypeIds"/> slot.
    ///
    /// Caps are registered from the equipped weapon defs (WeaponController.SetLoadout); the Ammo
    /// pack raises <see cref="capMultiplier"/> to 1.5. Grenades and mines are carried counts,
    /// separate from typed ammo.
    ///
    /// **What changed and why.** The old storage was two `Dictionary&lt;string,int&gt;` keyed on
    /// `WeaponDefinition.ammoType`. §C8: "Identity is never a path, a name … Stable IDs are explicit
    /// and registered." Three concrete consequences of the old form, all removed here:
    ///
    /// * a renamed authored token silently created a second, empty ammo pool;
    /// * `RestockFull` enumerated `_caps.Keys`, and §C8 names dictionary enumeration order as
    ///   something a hash may never be built from — the fixed slot array removes the question;
    ///   and
    /// * .NET string hashing decided bucket layout, which §C7 forbids from any protocol role.
    ///
    /// The cap ratchet in <see cref="RegisterCap"/> is preserved verbatim — including the fact that
    /// it never lowers. See <see cref="AmmoInventoryState"/> and ../AMMO_STABLE_ID_MIGRATION.md §6.
    /// </summary>
    public class AmmoInventory : MonoBehaviour
    {
        [Tooltip("Ammo pack sets 1.5.")]
        [SimField(SimFieldClass.SimState)] public float capMultiplier = 1f;

        [SimField(SimFieldClass.SimState)] readonly int[] _current = new int[AmmoTypeIds.SlotCount];
        [SimField(SimFieldClass.SimState)] readonly int[] _caps = new int[AmmoTypeIds.SlotCount];

        [field: SimField(SimFieldClass.SimState)] public int Grenades { get; private set; }
        [field: SimField(SimFieldClass.SimState)] public int Mines { get; private set; }

        /// <summary>Presentation notification; suppressed during restore. See EnergyPool.Changed.</summary>
        [field: SimField(SimFieldClass.Presentation)] public event Action Changed;

        [SimField(SimFieldClass.Presentation)] bool _suppressNotifications;

        public bool NotificationsSuppressed => _suppressNotifications;

        public void SuppressNotifications(bool suppress) => _suppressNotifications = suppress;

        // --- typed API (G8 target shape) ---

        /// <summary>Called by WeaponController.SetLoadout for each weapon's ammo type.</summary>
        public void RegisterCap(StableContentId ammoType, int maxAmmo)
        {
            int slot = AmmoTypeIds.SlotOf(ammoType);
            if (slot < 0) return;
            // Raise-only, exactly as before. This is a ratchet across loadouts, not a per-loadout
            // value — AmmoInventoryState explains why that forces the cap table into the capture.
            if (maxAmmo > _caps[slot]) _caps[slot] = maxAmmo;
        }

        public int GetAmmo(StableContentId ammoType)
        {
            int slot = AmmoTypeIds.SlotOf(ammoType);
            return slot < 0 ? 0 : _current[slot];
        }

        public int GetCap(StableContentId ammoType)
        {
            int slot = AmmoTypeIds.SlotOf(ammoType);
            if (slot < 0) return 0;
            int cap = _caps[slot];
            return cap > 0 ? Mathf.RoundToInt(cap * Mathf.Max(1f, capMultiplier)) : 0;
        }

        public bool TryConsume(StableContentId ammoType, int count)
        {
            int slot = AmmoTypeIds.SlotOf(ammoType);
            if (slot < 0) return false;
            if (_current[slot] < count) return false;
            _current[slot] -= count;
            Notify();
            return true;
        }

        /// <summary>Adds ammo of a type (pickups / stations), clamped to cap.</summary>
        public void Add(StableContentId ammoType, int count)
        {
            if (count <= 0) return;
            int slot = AmmoTypeIds.SlotOf(ammoType);
            if (slot < 0) return;
            int cap = GetCap(ammoType);
            int have = _current[slot];
            _current[slot] = cap > 0 ? Mathf.Min(cap, have + count) : have + count;
            Notify();
        }

        public void RestockFull()
        {
            // Slot order, not dictionary order. The result was already order-independent; the point
            // is that now it is order-independent by construction rather than by luck.
            for (int slot = 0; slot < _current.Length; slot++)
            {
                if (_caps[slot] <= 0) continue;
                _current[slot] = GetCap(AmmoTypeIds.AtSlot(slot));
            }
            Notify();
        }

        public void SetCarriedCounts(int grenades, int mines)
        {
            Grenades = Mathf.Max(0, grenades);
            Mines = Mathf.Max(0, mines);
            Notify();
        }

        public bool TryUseGrenade()
        {
            if (Grenades <= 0) return false;
            Grenades--;
            Notify();
            return true;
        }

        public bool TryUseMine()
        {
            if (Mines <= 0) return false;
            Mines--;
            Notify();
            return true;
        }

        public void AddGrenades(int count)
        {
            Grenades += Mathf.Max(0, count);
            Notify();
        }

        public void AddMines(int count)
        {
            Mines += Mathf.Max(0, count);
            Notify();
        }

        // --- legacy string bridge: DELETE IN MIGRATION PHASE 4 ---
        //
        // Every one of these resolves the authored token to an ID and forwards. They exist so that
        // WeaponController, HudScreen, BEDiscCradle, SupplyCrate, InventoryStation and PlayerAvatar
        // keep compiling while the call sites migrate one at a time
        // (../AMMO_STABLE_ID_MIGRATION.md §3). The empty token keeps its old meaning — "infinite
        // ammo, no slot" — which is why TryConsume("") still returns true.

        public void RegisterCap(string ammoType, int maxAmmo)
        {
            if (AmmoTypeIds.TryFromLegacyToken(ammoType, out StableContentId id))
                RegisterCap(id, maxAmmo);
        }

        public int GetAmmo(string ammoType) =>
            AmmoTypeIds.TryFromLegacyToken(ammoType, out StableContentId id) ? GetAmmo(id) : 0;

        public int GetCap(string ammoType) =>
            AmmoTypeIds.TryFromLegacyToken(ammoType, out StableContentId id) ? GetCap(id) : 0;

        public bool TryConsume(string ammoType, int count)
        {
            if (string.IsNullOrEmpty(ammoType)) return true; // infinite
            return AmmoTypeIds.TryFromLegacyToken(ammoType, out StableContentId id) &&
                   TryConsume(id, count);
        }

        public void Add(string ammoType, int count)
        {
            if (AmmoTypeIds.TryFromLegacyToken(ammoType, out StableContentId id)) Add(id, count);
        }

        // --- §C6 capture / restore ---

        public AmmoInventoryState CaptureSimulationState() =>
            AmmoInventoryState.Create(_current, _caps, capMultiplier, Grenades, Mines);

        /// <summary>Writes captured state back without raising <see cref="Changed"/>.</summary>
        public void RestoreSimulationState(in AmmoInventoryState state)
        {
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid ammo state: {validation.Code}", nameof(state));

            Array.Copy(state.Counts, _current, _current.Length);
            Array.Copy(state.Caps, _caps, _caps.Length);
            capMultiplier = state.CapMultiplier;
            Grenades = state.Grenades;
            Mines = state.Mines;
        }

        void Notify()
        {
            if (_suppressNotifications) return;
            Changed?.Invoke();
        }
    }
}
