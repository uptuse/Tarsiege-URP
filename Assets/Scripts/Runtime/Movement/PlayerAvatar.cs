using System;
using System.Collections.Generic;
using Tarsiege.Simulation;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Top-level player hub: wires input relay → motor / weapons / packs / interaction,
    /// owns the camera rig look, applies loadouts, and handles vehicle-seat handoff.
    /// </summary>
    public class PlayerAvatar : MonoBehaviour
    {        [SimField(SimFieldClass.SimConfig)] public Team team = Team.Alpha;
        [SimField(SimFieldClass.Presentation)] public Transform cameraRig;   // pitch pivot at eye height (assigned by PrefabForge)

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


        public float YawDegrees => _externalInput ? _externalYaw : _yaw;
        public float PitchDegrees => _externalInput ? _externalPitch : _pitch;
public object CurrentSeat { get; set; }


        float _yaw;
        bool _externalInput;
        Vector2 _externalMove;
        bool _externalSpace;
        bool _externalSki;
        bool _externalFire;
        float _externalYaw;
        float _externalPitch;
float _pitch;

        // Tribes 2 PlayerData: maxFreelookAngle = 3.0 rad. Deliberately just short of
        // a full 180° — you can check your six, but never quite see straight back.
        const float MaxFreeLookAngle = 171.9f;
        // T2 recentred by halving the view offset each 32 ms tick.
        const float FreeLookRecenterTick = 0.032f;

        float _freeLookYaw;
        IAvatarViewModeState _cameraMode;

        /// <summary>View-only yaw offset from body facing, degrees. Presentation.</summary>
        public float FreeLookYawDegrees => _freeLookYaw;

        /// <summary>True while the chase camera owns the view. Presentation.</summary>
        public bool IsThirdPerson => _cameraMode != null && _cameraMode.IsThirdPerson;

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
            _cameraMode = GetComponent<IAvatarViewModeState>();

            _yaw = transform.eulerAngles.y;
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

            if (_externalInput)
            {
                transform.rotation = Quaternion.Euler(0f, _externalYaw, 0f);
                if (cameraRig != null)
                    cameraRig.localRotation = Quaternion.Euler(_externalPitch, 0f, 0f);
                if (motor != null)
                {
                    motor.moveInput = _externalMove;
                    motor.spaceHeld = _externalSpace;
                    motor.skiHeld = _externalSki;
                }
                if (weapons != null) weapons.SetFireHeld(_externalFire);
                return;
            }

            // Look: yaw on root, pitch on camera rig.
            //
            // Free look follows the Tribes 2 model (Player::updateMove): while held,
            // mouse yaw is diverted to a VIEW-ONLY offset and the body does not turn,
            // so heading and trajectory are preserved — that is the entire point of
            // the feature in a momentum game. Released, the offset decays back to
            // centre and yaw returns to the body, which turns instantly (T2 applied
            // mRot.z directly; there was no lerp and no turn-in-place animation).
            //
            // The offset is presentation-only: it never reaches moveInput, the motor's
            // yaw reference, or the muzzle, so it stays off the wire and out of the
            // frozen command protocol.
            Vector2 look = relay != null ? relay.Look : Vector2.zero;
            bool freeLook = _cameraMode != null && _cameraMode.FreeLookActive;

            if (freeLook)
            {
                _freeLookYaw += look.x;
                // Latched orbit is a free camera: full 360°, no recentre. Held free
                // look keeps T2's clamp just shy of straight back.
                _freeLookYaw = _cameraMode.FreeLookUnclamped
                    ? Mathf.Repeat(_freeLookYaw + 180f, 360f) - 180f
                    : Mathf.Clamp(_freeLookYaw, -MaxFreeLookAngle, MaxFreeLookAngle);
            }
            else
            {
                _yaw = Mathf.Repeat(_yaw + look.x, 360f);
                // T2 halved the view offset every 32 ms tick on release (~0.2 s to
                // settle). Framerate-independent form of the same curve.
                _freeLookYaw *= Mathf.Pow(0.5f, Time.deltaTime / FreeLookRecenterTick);
                if (Mathf.Abs(_freeLookYaw) < 0.01f) _freeLookYaw = 0f;
            }

            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            _pitch = Mathf.Clamp(_pitch - look.y, -89f, 89f);
            if (cameraRig != null)
                cameraRig.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            if (_cameraMode != null) _cameraMode.FreeLookYaw = _freeLookYaw;

            // Movement is BODY-relative in every camera mode — the motor's yaw
            // reference is the camera rig, which carries body yaw and pitch only.
            // Making it camera-relative would defeat free look entirely.
            if (motor != null && relay != null)
            {
                motor.moveInput = relay.Move;
                motor.spaceHeld = relay.SpaceHeld;
            }
        }

/// <summary>
        /// Applies validated input intent supplied by the authoritative networking adapter.
        /// No displacement, velocity, damage, or hit result crosses this boundary.
        /// </summary>
public void SetExternalInput(
            Vector2 move,
            bool space,
            bool ski,
            bool fire,
            float yawDegrees,
            float pitchDegrees)
        {
            _externalInput = true;
            _externalMove = Vector2.ClampMagnitude(move, 1f);
            _externalSpace = space;
            _externalSki = ski;
            _externalFire = fire;
            _externalYaw = Mathf.Repeat(yawDegrees, 360f);
            _externalPitch = Mathf.Clamp(pitchDegrees, -89f, 89f);

            // This method is called by SimCommandIngestSystem at the acceptance stage.
            // Apply intent immediately so movement substep 1 sees it in the same tick;
            // waiting for this MonoBehaviour's Update would add a frame of input delay.
            transform.rotation = Quaternion.Euler(0f, _externalYaw, 0f);
            if (cameraRig != null)
                cameraRig.localRotation = Quaternion.Euler(_externalPitch, 0f, 0f);
            if (motor != null)
            {
                motor.ExternalInput = true;
                motor.moveInput = _externalMove;
                motor.spaceHeld = _externalSpace;
                motor.skiHeld = _externalSki;
            }
            if (weapons != null) weapons.SetFireHeld(_externalFire);
        }

        /// <summary>
        /// Applies the four v13 ACTION EDGES the authoritative command applier derived. NEW AT
        /// v13, and it is deliberately the only new seam this bump opens on the avatar.
        ///
        /// <para>EDGES, NOT LEVELS, AND THAT ASYMMETRY WITH <see cref="SetExternalInput"/> IS THE
        /// POINT. Move/jet/ski/fire are continuous states the motor and the weapon re-read every
        /// tick, so the wire carries a level and the consumer holds it. Pack, grenade, mine and
        /// interact are one-shot ACTIONS whose consumers (<c>PackController.ToggleActive</c>,
        /// <c>WeaponController.ThrowGrenade</c> / <c>DropMine</c>,
        /// <c>InteractionProbe.TryInteract</c>) have no level to hold — calling them once per tick
        /// while a button is down would toggle a cloak sixty times a second. The wire still
        /// carries LEVELS (§C16); the edge is derived from consecutive applied levels by
        /// <c>ButtonEdges.Pressed</c> in <c>PlayerAvatarCommandApplier</c>, which is the one place
        /// that holds the previous level, and only the resulting press edges arrive here.</para>
        ///
        /// <para>It routes into the SAME four private handlers the local input path uses, so the
        /// in-vehicle guard and the null checks are shared rather than duplicated: a rule that
        /// held for a local player and not for a networked one is exactly the divergence
        /// server-authority exists to prevent.</para>
        /// </summary>
        public void ApplyExternalActionEdges(
            bool packPressed, bool grenadePressed, bool minePressed, bool interactPressed)
        {
            if (packPressed) OnPack();
            if (grenadePressed) OnGrenade();
            if (minePressed) OnMine();
            if (interactPressed) OnInteract();
        }

        public void ClearExternalInput()
        {
            _externalInput = false;
            _externalMove = Vector2.zero;
            _externalSpace = false;
            _externalSki = false;
            _externalFire = false;
            if (motor != null)
            {
                motor.ExternalInput = false;
                motor.moveInput = Vector2.zero;
                motor.spaceHeld = false;
                motor.skiHeld = false;
            }
            if (weapons != null) weapons.SetFireHeld(false);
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

        /// <summary>
        /// Applies a team to every component on this avatar that carries one.
        ///
        /// Team is currently duplicated across the avatar, health, targetable entity and
        /// weapon controller (BOT_PLAN.md T1.4 catalogues the full set). Unifying that
        /// behind an authority-owned roster is T1.4 work, gated on A2 — this is not that.
        /// It is the one seam that makes the duplication *consistent*, so that spawning as
        /// Beta produces an avatar hostile turrets shoot at and flags respond to, instead
        /// of one wearing three different teams.
        ///
        /// <see cref="WeaponController.Initialize"/> is called rather than written through,
        /// because it caches the team in <c>Awake</c> from <c>Health</c> — by the time a
        /// spawner holds this reference, that read has already happened. Its other
        /// arguments are null-tolerant by design, which is what makes it usable as a
        /// team-only update. BOT_PLAN.md T1.4 names it as the existing seam; this uses it
        /// rather than adding a competing one.
        /// </summary>
        public void SetTeam(Team value)
        {
            team = value;
            if (health != null) health.team = value;
            if (targetable != null) targetable.team = value;
            if (weapons != null) weapons.Initialize(null, value, null, null, null);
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
            if (targetable != null) targetable.MarkFiredForLegacyPresentation();
        }
    }
}
