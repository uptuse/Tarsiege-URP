using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    public enum SeatRole
    {
        Pilot,
        Passenger,
        Bombardier
    }

    /// <summary>
    /// One enterable seat on a vehicle. Handles the avatar handoff (shell parented to
    /// the seat anchor), routes relay input to the FlyerMotor while piloted, fires
    /// seat-mounted weapons / drops bombs, and places the avatar safely on exit.
    /// </summary>
    public class VehicleSeat : MonoBehaviour, IInteractable
    {
        public SeatRole role = SeatRole.Pilot;
        public Transform seatAnchor;         // forge-set
        public Transform[] exitPoints;       // forge-set
        public CinemachineCamera seatCamera; // forge-set

        [Header("Seat weapons (optional, forge-set — e.g. Shrike blasters)")]
        public WeaponDefinition[] seatWeapons;
        public Transform[] seatMuzzles;
        public float fireInterval = 0.22f;

        [Header("Bomb drop (optional, forge-set — e.g. Havoc belly bombs, G key)")]
        public Transform bombBay;
        public ProjectileWeaponDef bombDef;
        public float bombInterval = 0.6f;

        public PlayerAvatar Occupant => _occupant;
        public bool IsOccupied => _occupant != null;

        PlayerAvatar _occupant;
        PlayerInputRelay _relay;
        CameraDirector _director;

        Health _rootHealth;
        Rigidbody _rb;
        FlyerMotor _motor;
        FlareDispenser _dispenser;
        EnergyPool _energy;

        bool _fireHeld;
        float _nextFireTime;
        float _nextBombTime;
        int _shotIndex;

        bool HasSeatWeapons => seatWeapons != null && seatWeapons.Length > 0;

        void Awake()
        {
            _rootHealth = GetComponentInParent<Health>();
            _rb = GetComponentInParent<Rigidbody>();
            _motor = GetComponentInParent<FlyerMotor>();
            _dispenser = GetComponentInParent<FlareDispenser>();
            _energy = _motor != null
                ? _motor.GetComponent<EnergyPool>()
                : GetComponentInParent<EnergyPool>();
        }

        // ---------------- IInteractable ----------------

        public string Prompt
        {
            get
            {
                string vehicleName = _rootHealth != null && !string.IsNullOrEmpty(_rootHealth.displayName)
                    ? _rootHealth.displayName
                    : "Vehicle";
                return $"Enter {vehicleName} (E)";
            }
        }

        public bool CanInteract(GameObject interactor)
        {
            if (_occupant != null) return false;
            if (_rootHealth != null && !_rootHealth.IsAlive) return false;
            if (interactor == null) return false;
            var avatar = interactor.GetComponentInParent<PlayerAvatar>();
            // Any team may steal parked vehicles — fine for the sandbox.
            return avatar != null && !avatar.InVehicle;
        }

        public void Interact(GameObject interactor)
        {
            if (!CanInteract(interactor)) return;
            var avatar = interactor.GetComponentInParent<PlayerAvatar>();
            if (avatar == null || avatar.relay == null) return;
            Enter(avatar);
        }

        // ---------------- Enter / occupy ----------------

        void Enter(PlayerAvatar avatar)
        {
            _occupant = avatar;
            _relay = avatar.relay;
            _fireHeld = false;

            avatar.CurrentSeat = this;
            avatar.DisableForSeat();

            Transform anchor = seatAnchor != null ? seatAnchor : transform;
            avatar.transform.SetParent(anchor, false);
            avatar.transform.localPosition = Vector3.zero;
            avatar.transform.localRotation = Quaternion.identity;

            _relay.ExitVehicleRequested += OnExitRequested;
            _relay.Interacted += OnExitRequested; // E exits too
            _relay.FlarePopped += OnFlare;
            _relay.FirePressed += OnFirePressed;
            _relay.FireReleased += OnFireReleased;
            _relay.GrenadeThrown += OnBombRequested;

            _director = avatar.GetComponentInChildren<CameraDirector>(true);
            if (_director == null) _director = FindFirstObjectByType<CameraDirector>();
            if (_director != null && seatCamera != null)
                _director.EnterVehicleCamera(seatCamera);

            if (role == SeatRole.Pilot && _motor != null)
            {
                _motor.moveInput = Vector2.zero;
                _motor.liftInput = 0f;
                _motor.lookInput = Vector2.zero;
                _motor.boostHeld = false;
                _motor.PilotPresent = true;
            }
        }

        void Update()
        {
            if (_occupant == null || _relay == null) return;

            if (role == SeatRole.Pilot && _motor != null)
            {
                _motor.moveInput = _relay.Move;
                _motor.lookInput += _relay.Look; // motor consumes + zeroes in its own Update
                _motor.liftInput = _relay.SpaceHeld ? 1f : (_relay.AltHeld ? -1f : 0f);
                var kb = Keyboard.current;
                _motor.boostHeld = kb != null && kb.leftShiftKey.isPressed;
            }

            if (_fireHeld && HasSeatWeapons && Time.time >= _nextFireTime)
                FireOnce();
        }

        // ---------------- Seat weapons / bombs / flares ----------------

        void OnFirePressed()
        {
            if (HasSeatWeapons)
            {
                _fireHeld = true;
                if (Time.time >= _nextFireTime) FireOnce();
            }
            else if (bombDef != null && role == SeatRole.Bombardier)
            {
                OnBombRequested();
            }
        }

        void OnFireReleased() => _fireHeld = false;

        void FireOnce()
        {
            if (!HasSeatWeapons) return;
            var weapon = seatWeapons[_shotIndex % seatWeapons.Length];
            Transform muzzle = seatMuzzles != null && seatMuzzles.Length > 0
                ? seatMuzzles[_shotIndex % seatMuzzles.Length]
                : transform;
            _shotIndex++;
            _nextFireTime = Time.time + Mathf.Max(fireInterval, 0.02f);
            if (weapon == null || muzzle == null) return;

            var ctx = new FireContext
            {
                origin = muzzle.position,
                direction = muzzle.forward, // muzzles ride the hull, hull rotates with aim
                shooterVelocity = _rb != null ? _rb.linearVelocity : Vector3.zero,
                team = _rootHealth != null ? _rootHealth.team : Team.Neutral,
                owner = _rootHealth != null ? _rootHealth.gameObject : gameObject,
                lockTarget = null,
                energyPool = _energy
            };
            weapon.Fire(in ctx);
            if (!weapon.IsAutomatic) _fireHeld = false;
            if (_occupant != null) _occupant.MarkFired();
        }

        void OnBombRequested()
        {
            if (bombDef == null || _occupant == null) return;
            if (Time.time < _nextBombTime) return;
            _nextBombTime = Time.time + Mathf.Max(bombInterval, 0.1f);

            Transform bay = bombBay != null ? bombBay : transform;
            var ctx = new FireContext
            {
                origin = bay.position,
                direction = Vector3.down,
                shooterVelocity = _rb != null ? _rb.linearVelocity : Vector3.zero,
                team = _rootHealth != null ? _rootHealth.team : Team.Neutral,
                owner = _rootHealth != null ? _rootHealth.gameObject : gameObject,
                lockTarget = null,
                energyPool = _energy
            };
            bombDef.Fire(in ctx);
            _occupant.MarkFired();
        }

        void OnFlare()
        {
            if (_dispenser != null) _dispenser.Pop();
        }

        // ---------------- Exit ----------------

        void OnExitRequested() => ExitSeat();

        public void ExitSeat() => ExitInternal(Vector3.zero);

        /// <summary>Vehicle death: kick the occupant out with extra upward velocity.</summary>
        public void ForceEject(Vector3 extraVel) => ExitInternal(extraVel + Vector3.up * 10f);

        void ExitInternal(Vector3 extraVel)
        {
            if (_occupant == null) return;
            var avatar = _occupant;
            var relay = _relay;
            _occupant = null;
            _relay = null;
            _fireHeld = false;

            if (relay != null)
            {
                relay.ExitVehicleRequested -= OnExitRequested;
                relay.Interacted -= OnExitRequested;
                relay.FlarePopped -= OnFlare;
                relay.FirePressed -= OnFirePressed;
                relay.FireReleased -= OnFireReleased;
                relay.GrenadeThrown -= OnBombRequested;
            }

            if (role == SeatRole.Pilot && _motor != null)
            {
                _motor.PilotPresent = false;
                _motor.moveInput = Vector2.zero;
                _motor.liftInput = 0f;
                _motor.boostHeld = false;
            }

            avatar.transform.SetParent(null, true);
            Vector3 exitPos = PickExitPosition();
            Vector3 vel = (_rb != null ? _rb.linearVelocity : Vector3.zero) + extraVel;
            avatar.EnableAfterSeat(exitPos, vel);

            if (_director != null) _director.ExitVehicleCamera();
            _director = null;
        }

        Vector3 PickExitPosition()
        {
            Transform rootT = _rootHealth != null ? _rootHealth.transform : transform;
            if (exitPoints != null)
            {
                foreach (var p in exitPoints)
                {
                    if (p == null) continue;
                    if (IsClear(p.position, rootT)) return p.position;
                }
            }
            // Unconditional last resort: above the hull.
            return rootT.position + Vector3.up * 3f;
        }

        static bool IsClear(Vector3 basePos, Transform ownRoot)
        {
            // Player-sized capsule (r 0.5, h ~2) standing at the candidate.
            Vector3 p0 = basePos + Vector3.up * 0.6f;
            Vector3 p1 = basePos + Vector3.up * 1.5f;
            var hits = Physics.OverlapCapsule(p0, p1, 0.5f, GameLayers.SolidMask,
                QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h == null) continue;
                if (ownRoot != null && h.transform.IsChildOf(ownRoot)) continue; // ignore own hull
                return false;
            }
            return true;
        }

        void OnDestroy()
        {
            // Safety: never let the avatar be destroyed with the vehicle hierarchy.
            if (_occupant != null) ExitInternal(Vector3.up * 10f);
        }
    }
}
