using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Walk-on resupply pad + loadout terminal. Standing on the pad heals/recharges/
    /// restocks friendly avatars while the station is powered and functional.
    /// Interaction opens the inventory screen; usable by any team while powered
    /// (sneaking into a live hostile base to refit is intended).
    ///
    /// <para><b>Multiplayer split, added by the deployables-breadth wave.</b> This component
    /// sits on TWO very different objects and the difference matters. Dep_InvStation is
    /// network prefab 7015 — a pack deployment that now exists on every peer — while
    /// BaseObjects/InventoryStation is SCENE-AUTHORED and exists on every peer because both
    /// sides load the same scene. Either way the component ran its whole pad loop on every
    /// client, and that loop MUTATES: it repairs health, restores energy and restocks ammo.
    /// On a replicated station that is the same defect DeployableMine had — the server heals
    /// you and then every client heals its own local copy of you as well. The pad half is
    /// therefore gated on <see cref="TurretBrain.IsFiringAuthority"/>, the same
    /// session-authority predicate the mine and the turret trigger use, fail-open on an
    /// unbound composition so the offline sandbox and the bot soak are unchanged.</para>
    ///
    /// <para><b>What is deliberately NOT gated:</b> <see cref="Prompt"/>,
    /// <see cref="CanInteract"/> and <see cref="Interact"/>. Those are the UI seam — opening
    /// a screen is a client act — and gating them would close the inventory screen on the
    /// one machine that has a screen. The honest gap that leaves is recorded in the DoD row:
    /// v13 moved InteractionProbe server-side, so on a dedicated server it is the SERVER
    /// that calls Interact, where UIRouter.Instance is null and nothing opens. A remote
    /// client cannot reach the loadout screen at all today.</para>
    /// </summary>
    public class InventoryStation : MonoBehaviour, IInteractable
    {
        [SimField(SimFieldClass.SimConfig)] public Team team = Team.Alpha;
        [Tooltip("Trigger volume of the walk-on pad (forge-wired; may live on a child).")]
        [SimField(SimFieldClass.SimConfig)] public Collider padTrigger;
        [SimField(SimFieldClass.SimConfig)] public float healPerSecond = 75f;
        [SimField(SimFieldClass.SimConfig)] public float energyPerSecond = 40f;

        [SimField(SimFieldClass.DerivedCache)] Health _health;
        [SimField(SimFieldClass.DerivedCache)] PoweredObject _powered;
        [SimField(SimFieldClass.DerivedCache)] RepairableSwitch _switch;
        [SimField(SimFieldClass.SimState)] PlayerAvatar _occupant;
        [SimField(SimFieldClass.SimState)] bool _restocked;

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

        // PadRelay moved to PadRelay.cs — a nested MonoBehaviour never gets a MonoScript.

        void OnTriggerEnter(Collider other) => HandlePadEnter(other);
        void OnTriggerStay(Collider other) => HandlePadStay(other);
        void OnTriggerExit(Collider other) => HandlePadExit(other);

        bool IsFriendly(PlayerAvatar avatar) =>
            avatar != null && (team == Team.Neutral || avatar.team == team);

        internal void HandlePadEnter(Collider other)
        {
            if (!TurretBrain.IsFiringAuthority) return;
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
            // THE AUTHORITY GATE, and the reason it is on all three pad handlers rather
            // than only on the one that heals: enter/exit maintain _occupant and
            // _restocked, which are the state the heal reads. Gating the effect but not
            // its bookkeeping would leave a client tracking an occupancy nothing consumes.
            if (!TurretBrain.IsFiringAuthority) return;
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
            if (!TurretBrain.IsFiringAuthority) return;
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

        /// <summary>
        /// Called by the inventory UI when the player hits Apply.
        ///
        /// <para>Gated with the pad, and this one is worth naming because it is the seam
        /// that reopens PackController's local-only spawn path: a loadout applied on a
        /// client equips a pack there, and a client PackController with a pack but no bound
        /// lifecycle falls through to a plain <c>Instantiate</c> — an unreplicated
        /// deployable only that client can see. Today a pure client is saved from that by
        /// accident (its loadout is never equipped because ApplyLoadout is IsServer-gated),
        /// and an accident is not a guard.</para>
        /// </summary>
        public void Refit(PlayerAvatar avatar, Loadout loadout)
        {
            if (!TurretBrain.IsFiringAuthority) return;
            if (avatar == null || loadout == null || !Usable) return;
            avatar.ApplyLoadout(loadout, refill: true);
            GameEvents.Notify("Loadout applied");
        }
    }
}
