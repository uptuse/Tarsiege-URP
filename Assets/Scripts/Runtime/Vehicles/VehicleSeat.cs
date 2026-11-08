using System;
using UnityEngine;
using Tarsiege.Simulation;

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
        [SimField(SimFieldClass.SimConfig)] public SeatRole role = SeatRole.Pilot;
        [SimField(SimFieldClass.SimConfig)] public Transform seatAnchor; // forge-set
        [SimField(SimFieldClass.SimConfig)] public Transform[] exitPoints; // forge-set
        [SimField(SimFieldClass.Presentation)] public Component seatCamera; // forge-set

        [Header("Movable passenger tether (optional, forge-set — e.g. R35 cargo bay)")]
        [Tooltip("Keeps the passenger visible and mobile inside a cord radius. Space snaps the cord.")]
        [SimField(SimFieldClass.SimConfig)] public bool flexibleTether;
        [SimField(SimFieldClass.SimConfig)] public Transform tetherAnchor;
        [Min(1f)] [SimField(SimFieldClass.SimConfig)] public float tetherLength = 6f;
        [SimField(SimFieldClass.Presentation)] public LineRenderer tetherLine;
        [Header("Seat weapons (optional, forge-set — e.g. Shrike blasters)")]
        [SimField(SimFieldClass.SimConfig)] public WeaponDefinition[] seatWeapons;
        [SimField(SimFieldClass.SimConfig)] public Transform[] seatMuzzles;
        [SimField(SimFieldClass.SimConfig)] public float fireInterval = 0.22f;

        [Header("Bomb drop (optional, forge-set — e.g. Havoc belly bombs, G key)")]
        [SimField(SimFieldClass.SimConfig)] public Transform bombBay;
        [SimField(SimFieldClass.SimConfig)] public ProjectileWeaponDef bombDef;
        [SimField(SimFieldClass.SimConfig)] public float bombInterval = 0.6f;

        public PlayerAvatar Occupant => _occupant;
        public bool IsOccupied => _occupant != null;
        public bool AllowsPassengerMovement => flexibleTether && role == SeatRole.Passenger;
        public event Action BombDropped;

        PlayerAvatar _occupant;
        PlayerInputRelay _relay;
        Transform _followAnchor;   // non-null = manual pose follow instead of parenting
        bool _parentedAvatar;      // avatar was reparented under the anchor (must unparent on exit)
        Vector3 _lastTetherOrigin;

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
                return AllowsPassengerMovement
                    ? $"Hook into {vehicleName} tether (E)"
                    : $"Enter {vehicleName} (E)";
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
            if (AllowsPassengerMovement)
            {
                Transform start = seatAnchor != null ? seatAnchor : transform;
                // The dropship frame is applied explicitly in LateUpdate, so the
                // passenger motor stores only velocity relative to that frame.
                avatar.EnableTetheredSeat(start.position, Vector3.zero);
                _lastTetherOrigin = TetherOrigin;
                if (tetherLine != null) tetherLine.enabled = true;
                UpdateTetherLine();
            }
            else
            {
                avatar.DisableForSeat();
                AttachToAnchor(avatar);
            }

            _relay.ExitVehicleRequested += OnExitRequested;
            _relay.Interacted += OnExitRequested; // E exits too
            _relay.FlarePopped += OnFlare;
            _relay.FirePressed += OnFirePressed;
            _relay.FireReleased += OnFireReleased;
            _relay.GrenadeThrown += OnBombRequested;

            if (!AllowsPassengerMovement)
                RuntimePresentationHooks.VehicleSeatCamera?.Invoke(this, avatar, true);

            if (role == SeatRole.Pilot && _motor != null)
            {
                _motor.moveInput = Vector2.zero;
                _motor.liftInput = 0f;
                _motor.lookInput = Vector2.zero;
                _motor.boostHeld = false;
                _motor.PilotPresent = true;
            }
        }

        /// <summary>
        /// Seats the avatar on the anchor. Avatars that carry a NetworkObject are NEVER
        /// reparented: with a non-listening NetworkManager in the scene, NGO's
        /// OnTransformParentChanged reverts the parent and throws (playtest NRE at
        /// NetworkObject.cs:2294), leaving the avatar stranded at the world origin —
        /// the "insta-eject" seen on the force-spawned Sparrow. Those avatars are pose-
        /// followed in LateUpdate instead; plain avatars are parented as before.
        /// (Runtime cannot reference Unity.Netcode — the asmdef ladder points the other
        /// way — hence the string-typed component check.)
        /// </summary>
        void AttachToAnchor(PlayerAvatar avatar)
        {
            Transform anchor = seatAnchor != null ? seatAnchor : transform;
            _followAnchor = null;
            _parentedAvatar = false;

            bool hasNetworkObject = avatar.GetComponent("NetworkObject") != null;
            if (!hasNetworkObject)
            {
                avatar.transform.SetParent(anchor, false);
                _parentedAvatar = avatar.transform.parent == anchor;
            }

            if (_parentedAvatar)
            {
                avatar.transform.localPosition = Vector3.zero;
                avatar.transform.localRotation = Quaternion.identity;
            }
            else
            {
                // Reparent unavailable (NetworkObject) or intercepted: follow manually.
                _followAnchor = anchor;
                avatar.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
            }
        }

        void LateUpdate()
        {
            if (_occupant != null && AllowsPassengerMovement)
            {
                Vector3 origin = TetherOrigin;
                Vector3 frameDelta = origin - _lastTetherOrigin;
                if (_occupant.motor != null)
                    _occupant.motor.ApplyExternalFrameMotion(frameDelta);
                else
                    _occupant.transform.position += frameDelta;
                _lastTetherOrigin = origin;

                Vector3 offset = _occupant.transform.position - origin;
                float maxLength = Mathf.Max(1f, tetherLength);
                if (offset.sqrMagnitude > maxLength * maxLength)
                {
                    Vector3 outward = offset.normalized;
                    Vector3 correction = origin + outward * maxLength -
                                         _occupant.transform.position;
                    if (_occupant.motor != null)
                    {
                        _occupant.motor.ApplyExternalFrameMotion(correction);
                        Vector3 vehicleVelocity = _rb != null
                            ? _rb.linearVelocity
                            : Vector3.zero;
                        Vector3 relativeVelocity = _occupant.motor.Velocity - vehicleVelocity;
                        float escapingSpeed = Vector3.Dot(relativeVelocity, outward);
                        if (escapingSpeed > 0f)
                            _occupant.motor.SetVelocity(
                                _occupant.motor.Velocity - outward * escapingSpeed);
                    }
                    else
                        _occupant.transform.position += correction;
                }
                UpdateTetherLine();
            }
            else if (_occupant != null && _followAnchor != null)
                _occupant.transform.SetPositionAndRotation(
                    _followAnchor.position, _followAnchor.rotation);
        }

        void Update()
        {
            if (_occupant == null || _relay == null) return;

            // Jet intent is deliberately a release gesture for a cargo tether. The
            // avatar suppresses jet thrust while attached; once released, normal Space
            // flight resumes on the next player-motor frame.
            if (AllowsPassengerMovement && _relay.SpaceHeld)
            {
                BreakTether();
                return;
            }

            if (role == SeatRole.Pilot && _motor != null)
            {
                _motor.moveInput = _relay.Move;
                _motor.lookInput += _relay.Look; // motor consumes + zeroes in its own Update
                _motor.liftInput = _relay.SpaceHeld ? 1f : (_relay.AltHeld ? -1f : 0f);
                _motor.boostHeld = _relay.BoostHeld;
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
            if (_occupant == null) return;

            // Solo-friendly bomb routing: an occupied bombardier owns the release; when
            // that seat is EMPTY the pilot drops from the bombardier's rack instead, so
            // the Havoc is not dead content offline. Other roles only drop their own.
            VehicleSeat rack = this;
            if (role == SeatRole.Pilot)
            {
                var bombardier = SiblingBombardierSeat();
                if (bombardier != null)
                {
                    if (bombardier.IsOccupied) return; // bombardier's call, not the pilot's
                    rack = bombardier;
                }
            }
            if (rack.bombDef == null) return; // vehicle carries no bombs: normal no-op
            rack.DropBombFor(_occupant);
        }

        VehicleSeat SiblingBombardierSeat()
        {
            Transform root = _rootHealth != null ? _rootHealth.transform : transform.root;
            foreach (var seat in root.GetComponentsInChildren<VehicleSeat>())
                if (seat != null && seat != this &&
                    seat.role == SeatRole.Bombardier && seat.bombDef != null)
                    return seat;
            return null;
        }

        /// <summary>Drops one bomb from THIS seat's rack, credited to the given avatar.
        /// Guards every forge-wired reference — a missing bay or def is a logged no-op,
        /// never a throw.</summary>
        public void DropBombFor(PlayerAvatar shooter)
        {
            if (bombDef == null)
            {
                Debug.LogWarning($"[VehicleSeat] '{name}' has no bombDef; bomb request ignored.");
                return;
            }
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
            BombDropped?.Invoke();
            if (shooter != null) shooter.MarkFired();
        }

        void OnFlare()
        {
            if (_dispenser != null) _dispenser.Pop();
        }

        // ---------------- Exit ----------------

        void OnExitRequested() => ExitSeat();

        public void ExitSeat() => ExitInternal(Vector3.zero, AllowsPassengerMovement);

        /// <summary>Snaps a flexible passenger cord without relocating the passenger.</summary>
        public void BreakTether() => ExitInternal(Vector3.zero, true);

        /// <summary>Vehicle death: kick the occupant out with extra upward velocity.</summary>
        public void ForceEject(Vector3 extraVel) =>
            ExitInternal(extraVel + Vector3.up * 10f, AllowsPassengerMovement);

        void ExitInternal(Vector3 extraVel, bool preserveCurrentPosition = false)
        {
            if (_occupant == null) return;
            bool wasTetheredPassenger = AllowsPassengerMovement;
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

            if (_parentedAvatar)
                avatar.transform.SetParent(null, true);
            _parentedAvatar = false;
            _followAnchor = null;
            if (wasTetheredPassenger)
            {
                if (tetherLine != null) tetherLine.enabled = false;
            }
            Vector3 exitPos = preserveCurrentPosition
                ? avatar.transform.position
                : PickExitPosition();
            Vector3 vehicleVelocity = _rb != null ? _rb.linearVelocity : Vector3.zero;
            Vector3 vel = preserveCurrentPosition && avatar.motor != null
                ? avatar.motor.Velocity + vehicleVelocity + extraVel
                : vehicleVelocity + extraVel;
            if (wasTetheredPassenger)
                avatar.ReleaseTetheredSeat(exitPos, vel);
            else
                avatar.EnableAfterSeat(exitPos, vel);

            if (!wasTetheredPassenger)
                RuntimePresentationHooks.VehicleSeatCamera?.Invoke(this, avatar, false);
        }

        Vector3 TetherOrigin => tetherAnchor != null
            ? tetherAnchor.position
            : (seatAnchor != null ? seatAnchor.position : transform.position);

        void UpdateTetherLine()
        {
            if (tetherLine == null || _occupant == null) return;
            tetherLine.positionCount = 2;
            tetherLine.SetPosition(0, TetherOrigin);
            tetherLine.SetPosition(1,
                _occupant.transform.position + Vector3.up * 1.25f);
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
            if (_occupant != null)
                ExitInternal(Vector3.up * 10f, AllowsPassengerMovement);
        }
    }
}
