using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Walk-on resupply pad + loadout terminal. Standing on the pad heals/recharges/
    /// restocks friendly avatars while the station is powered and functional.
    /// Interaction opens the inventory screen; usable by any team while powered
    /// (sneaking into a live hostile base to refit is intended).
    /// </summary>
    public class InventoryStation : MonoBehaviour, IInteractable
    {
        public Team team = Team.Alpha;
        [Tooltip("Trigger volume of the walk-on pad (forge-wired; may live on a child).")]
        public Collider padTrigger;
        public float healPerSecond = 75f;
        public float energyPerSecond = 40f;

        Health _health;
        PoweredObject _powered;
        RepairableSwitch _switch;
        PlayerAvatar _occupant;
        bool _restocked;

        public bool IsPoweredNow => _powered == null || _powered.IsPowered;
        public bool IsFunctional => _switch == null || _switch.IsFunctional;
        bool Usable => IsPoweredNow && IsFunctional && (_health == null || _health.IsAlive);

        void Awake()
        {
            _health = GetComponent<Health>();
            _powered = GetComponent<PoweredObject>();
            _switch = GetComponent<RepairableSwitch>();
            if (_health != null && _health.team != Team.Neutral)
                team = _health.team;

            if (padTrigger != null && padTrigger.gameObject != gameObject &&
                padTrigger.GetComponent<PadRelay>() == null)
            {
                padTrigger.gameObject.AddComponent<PadRelay>().owner = this;
            }
        }

        /// <summary>Forwards trigger events when the pad collider lives on a child object.</summary>
        public class PadRelay : MonoBehaviour
        {
            public InventoryStation owner;
            void OnTriggerEnter(Collider other) { if (owner != null) owner.HandlePadEnter(other); }
            void OnTriggerStay(Collider other) { if (owner != null) owner.HandlePadStay(other); }
            void OnTriggerExit(Collider other) { if (owner != null) owner.HandlePadExit(other); }
        }

        void OnTriggerEnter(Collider other) => HandlePadEnter(other);
        void OnTriggerStay(Collider other) => HandlePadStay(other);
        void OnTriggerExit(Collider other) => HandlePadExit(other);

        bool IsFriendly(PlayerAvatar avatar) =>
            avatar != null && (team == Team.Neutral || avatar.team == team);

        internal void HandlePadEnter(Collider other)
        {
            var avatar = other.GetComponentInParent<PlayerAvatar>();
            if (!IsFriendly(avatar)) return;
            // A second collider of the already-registered occupant is not a new
            // visit — don't re-arm the restock (that was the toast spam).
            if (avatar != _occupant)
            {
                _occupant = avatar;
                _restocked = false;
            }
            TryRestock(avatar);
        }

        internal void HandlePadStay(Collider other)
        {
            var avatar = other.GetComponentInParent<PlayerAvatar>();
            if (!IsFriendly(avatar) || !Usable) return;
            if (_occupant == null) _occupant = avatar;
            if (avatar != _occupant) return;

            TryRestock(avatar);

            float dt = Time.deltaTime;
            if (avatar.health != null && avatar.health.Current < avatar.health.maxHealth)
                avatar.health.Repair(healPerSecond * dt);

            var energy = avatar.energy;
            if (energy != null && energy.Value < energy.capacity)
            {
                float add = Mathf.Min(energy.capacity - energy.Value, energyPerSecond * dt);
                if (add > 0f) energy.ForceDrain(-add); // negative drain = clamped restore
            }
        }

        internal void HandlePadExit(Collider other)
        {
            var avatar = other.GetComponentInParent<PlayerAvatar>();
            if (avatar != null && avatar == _occupant)
            {
                _occupant = null;
                _restocked = false;
            }
        }

        void TryRestock(PlayerAvatar avatar)
        {
            if (_restocked || !Usable || avatar == null) return;
            if (avatar.ammo != null) avatar.ammo.RestockFull();
            _restocked = true;
            // Residual burst dedupe (pad-edge exit/re-enter flutter) lives in the
            // HUD's notification handler — no wall-clock in this simulation file.
            GameEvents.Notify("Resupplied");
        }

        // ---- IInteractable ----

        public string Prompt => "Access Inventory (E)";

        public bool CanInteract(GameObject interactor)
        {
            if (!Usable || interactor == null) return false;
            return interactor.GetComponentInParent<PlayerAvatar>() != null;
        }

        public void Interact(GameObject interactor)
        {
            if (!Usable || interactor == null) return;
            var avatar = interactor.GetComponentInParent<PlayerAvatar>();
            if (avatar == null) return;
            if (UIRouter.Instance != null)
                UIRouter.Instance.OpenInventory(this, avatar);
        }

        /// <summary>Called by the inventory UI when the player hits Apply.</summary>
        public void Refit(PlayerAvatar avatar, Loadout loadout)
        {
            if (avatar == null || loadout == null || !Usable) return;
            avatar.ApplyLoadout(loadout, refill: true);
            GameEvents.Notify("Loadout applied");
        }
    }
}
