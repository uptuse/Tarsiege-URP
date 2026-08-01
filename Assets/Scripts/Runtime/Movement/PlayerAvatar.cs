using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Top-level player hub: wires input relay → motor / weapons / packs / interaction,
    /// owns the camera rig look, applies loadouts, and handles vehicle-seat handoff.
    /// </summary>
    public class PlayerAvatar : MonoBehaviour
    {
        public Team team = Team.Alpha;
        public Transform cameraRig;   // pitch pivot at eye height (assigned by PrefabForge)

        [HideInInspector] public PlayerMotor motor;
        [HideInInspector] public PlayerInputRelay relay;
        [HideInInspector] public EnergyPool energy;
        [HideInInspector] public Health health;
        [HideInInspector] public WeaponController weapons;
        [HideInInspector] public PackController packs;
        [HideInInspector] public AmmoInventory ammo;
        [HideInInspector] public InteractionProbe interaction;
        [HideInInspector] public TargetableEntity targetable;

        public Loadout CurrentLoadout { get; private set; } = new Loadout();
        public bool InVehicle { get; private set; }
        public ArmorDefinition Armor => motor != null ? motor.armor : null;

        /// <summary>Set while seated so vehicles can read intents. Null otherwise.</summary>
        public object CurrentSeat { get; set; }

        float _pitch;

        void Awake()
        {
            motor = GetComponent<PlayerMotor>();
            relay = GetComponent<PlayerInputRelay>();
            energy = GetComponent<EnergyPool>();
            health = GetComponent<Health>();
            weapons = GetComponent<WeaponController>();
            packs = GetComponent<PackController>();
            ammo = GetComponent<AmmoInventory>();
            interaction = GetComponent<InteractionProbe>();
            targetable = GetComponent<TargetableEntity>();

            if (cameraRig != null)
            {
                motor.SetYawReference(cameraRig);
                if (interaction != null) interaction.viewOrigin = cameraRig;
            }
        }

        void OnEnable()
        {
            RegistryOf<PlayerAvatar>.Register(this);
            if (relay == null) return;
            relay.SpaceTapped += OnSpaceTapped;
            relay.Interacted += OnInteract;
            relay.WeaponSlotSelected += OnSlotSelected;
            relay.WeaponCycle += OnWeaponCycle;
            relay.FirePressed += OnFirePressed;
            relay.FireReleased += OnFireReleased;
            relay.GrenadeThrown += OnGrenade;
            relay.MineDropped += OnMine;
            relay.PackActivated += OnPack;
        }

        void OnDisable()
        {
            RegistryOf<PlayerAvatar>.Unregister(this);
            if (relay == null) return;
            relay.SpaceTapped -= OnSpaceTapped;
            relay.Interacted -= OnInteract;
            relay.WeaponSlotSelected -= OnSlotSelected;
            relay.WeaponCycle -= OnWeaponCycle;
            relay.FirePressed -= OnFirePressed;
            relay.FireReleased -= OnFireReleased;
            relay.GrenadeThrown -= OnGrenade;
            relay.MineDropped -= OnMine;
            relay.PackActivated -= OnPack;
        }

        void Update()
        {
            if (InVehicle) return;

            // Look: yaw on root, pitch on camera rig.
            Vector2 look = relay.Look;
            transform.Rotate(0f, look.x, 0f);
            _pitch = Mathf.Clamp(_pitch - look.y, -89f, 89f);
            if (cameraRig != null)
                cameraRig.localRotation = Quaternion.Euler(_pitch, 0f, 0f);

            motor.moveInput = relay.Move;
            motor.spaceHeld = relay.SpaceHeld;
        }

        void OnSpaceTapped() { if (!InVehicle) motor.TryJump(); }
        void OnInteract() { if (!InVehicle) interaction?.TryInteract(); }
        void OnSlotSelected(int slot) { if (!InVehicle && weapons != null) weapons.SelectSlot(slot); }
        void OnWeaponCycle(int dir) { if (!InVehicle && weapons != null) weapons.Cycle(dir); }
        void OnFirePressed() { if (!InVehicle && weapons != null) weapons.SetFireHeld(true); }
        void OnFireReleased() { if (weapons != null) weapons.SetFireHeld(false); }
        void OnGrenade() { if (!InVehicle && weapons != null) weapons.ThrowGrenade(); }
        void OnMine() { if (!InVehicle && weapons != null) weapons.DropMine(); }
        void OnPack() { if (!InVehicle && packs != null) packs.ToggleActive(); }

        /// <summary>Applies a loadout by loading SO assets from Resources by name.</summary>
        public void ApplyLoadout(Loadout loadout, bool refill = true)
        {
            CurrentLoadout = loadout.Clone();

            var armorDef = Resources.Load<ArmorDefinition>(TarsiegePaths.ArmorDir + loadout.armor);
            if (armorDef != null) motor.ApplyArmor(armorDef);

            if (weapons != null)
            {
                var defs = new List<WeaponDefinition>();
                foreach (var name in loadout.weapons)
                {
                    if (armorDef != null && !armorDef.AllowsWeapon(name)) continue;
                    var def = Resources.Load<WeaponDefinition>(TarsiegePaths.WeaponDir + name);
                    if (def != null) defs.Add(def);
                }
                int slots = armorDef != null ? armorDef.weaponSlots : 4;
                if (defs.Count > slots) defs.RemoveRange(slots, defs.Count - slots);
                weapons.SetLoadout(defs);
            }

            if (packs != null)
            {
                var packDef = string.IsNullOrEmpty(loadout.pack)
                    ? null
                    : Resources.Load<PackDefinition>(TarsiegePaths.PackDir + loadout.pack);
                packs.Equip(packDef);
            }

            if (ammo != null)
            {
                ammo.SetCarriedCounts(loadout.grenades, loadout.mines);
                if (refill) ammo.RestockFull();
            }

            if (refill)
            {
                if (health != null) health.SetHealth(health.maxHealth);
                if (energy != null) energy.SetFull();
            }
        }

        /// <summary>Vehicle seat handoff: hide + freeze the avatar while seated.</summary>
        public void DisableForSeat()
        {
            InVehicle = true;
            motor.enabled = false;
            GetComponent<CharacterController>().enabled = false;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
            if (weapons != null) weapons.SetFireHeld(false);
        }

        public void EnableAfterSeat(Vector3 position, Vector3 velocity)
        {
            InVehicle = false;
            CurrentSeat = null;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = true;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = true;
            GetComponent<CharacterController>().enabled = true;
            motor.enabled = true;
            motor.Teleport(position, velocity);
        }

        public void MarkFired()
        {
            if (targetable != null) targetable.LastFiredTime = Time.time;
        }
    }
}
