using System;
using System.Collections.Generic;
using UnityEngine;
using Tarsiege.Simulation;
using Tarsiege.SimulationUnity;
using EntityId = Tarsiege.Simulation.EntityId;


namespace Tarsiege
{
    /// <summary>
    /// Owns the equipped pack: applies passive effects (energy boost / shield / ammo),
    /// runs active toggles (repair / jammer / cloak) on the shared energy pool with
    /// auto-off at empty, and handles deployable packs including the two-press satchel.
    /// </summary>
    public class PackController : MonoBehaviour, IBoundProjectileOwner
    {
        [field: SimField(SimFieldClass.DerivedCache)]
        public PackDefinition Current { get; private set; }
        [field: SimField(SimFieldClass.SimState)]
        public bool IsActive { get; private set; }
        [field: SimField(SimFieldClass.Presentation)]
        public event Action<PackDefinition, bool> PackChanged;

        [SimField(SimFieldClass.DerivedCache)]
        EnergyPool _energy;
        [SimField(SimFieldClass.DerivedCache)]
        Health _health;
        [SimField(SimFieldClass.DerivedCache)]
        AmmoInventory _ammo;
        [SimField(SimFieldClass.DerivedCache)]
        PlayerMotor _motor;
        [SimField(SimFieldClass.DerivedCache)]
        CloakState _cloak;
        [SimField(SimFieldClass.DerivedCache)]
        TargetableEntity _targetable;
        [SimField(SimFieldClass.DerivedCache)]
        JammerField _jammer;
        [SimField(SimFieldClass.DerivedCache)]
        PlayerAvatar _avatar;

        [SimField(SimFieldClass.SimState)]
        float _energyCapBonus;
        [SimField(SimFieldClass.SimState)]
        uint _equippedPackId;

        [SimField(SimFieldClass.SimState)]
        ulong _cloakBreakUntilTick;

        [SimField(SimFieldClass.SimState)]
        bool _shieldInstalled;

        /// <summary>
        /// One tracked deployable. <see cref="Entity"/> is zero exactly when the spawn
        /// went through the legacy unbound path — those entries keep the C3 fail-closed
        /// capture gate; bound entries carry durable identity and capture as ids.
        /// </summary>
        struct DeployedEntry
        {
            [SimField(SimFieldClass.SimState)] public ulong Entity;
            [SimField(SimFieldClass.SimState)] public uint ContentRaw;
            [SimField(SimFieldClass.SimState)] public GameObject Instance;
        }

        [SimField(SimFieldClass.SimState)]
        readonly List<DeployedEntry> _deployed = new List<DeployedEntry>();
        [SimField(SimFieldClass.SimState)]
        GameObject _satchel;
        [SimField(SimFieldClass.SimState)]
        ulong _satchelEntity;
        [SimField(SimFieldClass.SimState)]
        uint _satchelContent;
        [SimField(SimFieldClass.SimState)]
        ulong _deploySequence;

        /// <summary>
        /// One in-flight projectile this shooter owns. C5 milestone 5 — the per-shooter
        /// answer from PROJECTILE_COLLECTION_CAPTURE.md §1, and it is the same shape as
        /// <see cref="DeployedEntry"/> one section up on purpose: the set of live
        /// projectiles is state, it is minted by a counter this component already owns,
        /// and it must be restored together with that counter.
        /// </summary>
        struct ProjectileEntry
        {
            [SimField(SimFieldClass.SimState)] public ulong Entity;
            [SimField(SimFieldClass.SimState)] public uint ContentRaw;
            [SimField(SimFieldClass.SimState)] public Projectile Instance;
        }

        /// <summary>
        /// Live projectiles, maintained <b>EntityId ASCENDING</b>. Capture writes this
        /// array, the exact hash walks it, and <c>ProjectileSystem</c> ticks it — three
        /// readers of one list, which is why they cannot disagree about order.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        readonly List<ProjectileEntry> _projectiles = new List<ProjectileEntry>();

        /// <summary>
        /// The launch-sequence counter. It plays for projectiles exactly the role
        /// <see cref="_deploySequence"/> plays for deployables: it is the number the
        /// entity id and the request sequence are derived FROM, so restoring it is what
        /// makes a replayed shot re-derive the identity the original spent.
        /// </summary>
        [SimField(SimFieldClass.SimState)]
        ulong _projectileSequence;

        [SimField(SimFieldClass.SimConfig)]
        IEntityLifecycle _entityLifecycle;
        [SimField(SimFieldClass.SimConfig)]
        IEntityInstanceResolver _instanceResolver;
        [SimField(SimFieldClass.SimConfig)]
        EntityId _ownerEntity;
        [SimField(SimFieldClass.DerivedCache)]
        ulong _lastSimTick;

        const float SatchelDamage = 400f;
        const float SatchelRadius = 12f;
        const float SatchelImpulse = 4000f;

        const float CloakBreakSeconds = 2f;

        void Awake()
        {
            _energy = GetComponent<EnergyPool>();
            _health = GetComponent<Health>();
            _ammo = GetComponent<AmmoInventory>();
            _motor = GetComponent<PlayerMotor>();
            _targetable = GetComponent<TargetableEntity>();
            _avatar = GetComponent<PlayerAvatar>();
        }

        Team MyTeam => _health != null ? _health.team : Team.Alpha;

bool HasBehaviour(PackDefinition def, PackBehaviour required)
        {
            if (def == null || required == PackBehaviour.None) return false;
            uint raw = StablePackId(def);
            if (raw == PackTypeIds.None) return false;

            PackBehaviour behaviour =
                PackTypeIds.BehaviourOf(new StableContentId(raw));
            return (behaviour & required) != 0;
        }

static uint StablePackId(PackDefinition def)
        {
            if (def == null) return PackTypeIds.None;
            if (!PackTypeIds.TryFromLegacyPackId(
                    def.packId, out StableContentId id))
                throw new InvalidOperationException(
                    $"Pack '{def.name}' has no registered StableContentId.");
            return id.Value;
        }


        /// <summary>
        /// C4 item 6: installs the durable-identity seam. Once bound, every deployable
        /// spawn/despawn goes through the lifecycle service with ids derived by
        /// <see cref="SimulationSpawnedEntityIds"/>, and capture/restore carries them.
        /// Unbound controllers keep the legacy Instantiate path and its fail-closed
        /// capture gate.
        /// </summary>
        public void BindEntityLifecycle(
            IEntityLifecycle lifecycle,
            IEntityInstanceResolver resolver,
            EntityId owner)
        {
            if (lifecycle == null) throw new ArgumentNullException(nameof(lifecycle));
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            if (owner.Value == 0UL) throw new ArgumentOutOfRangeException(nameof(owner));
            if (_entityLifecycle != null && !ReferenceEquals(_entityLifecycle, lifecycle))
                throw new InvalidOperationException(
                    "PackController is already bound to a different lifecycle.");

            _entityLifecycle = lifecycle;
            _instanceResolver = resolver;
            _ownerEntity = owner;
        }

        public void Equip(PackDefinition def)
        {
            uint stableId = StablePackId(def);
            Unequip();
            Current = def;
            _equippedPackId = stableId;
            if (def != null && def.passiveEffect != PassiveEffect.None)
                ApplyPassive(def);
            PackChanged?.Invoke(Current, IsActive);
        }

        void Unequip()
        {
            IsActive = false;
            _cloakBreakUntilTick = 0;
            ApplySimulationTargetability();
            if (_cloak != null) _cloak.enabled = false;
            if (_jammer != null) _jammer.gameObject.SetActive(false);

            if (_energy != null)
            {
                _energy.regenMultiplier = 1f;
                if (_motor != null && _motor.armor != null)
                    _energy.capacity = _motor.armor.energyCapacity;
                else if (_energyCapBonus > 0f)
                    _energy.capacity = Mathf.Max(1f, _energy.capacity - _energyCapBonus);
                _energyCapBonus = 0f;
                if (_energy.Value > _energy.capacity)
                    _energy.ForceDrain(_energy.Value - _energy.capacity);
            }

            if (_shieldInstalled && _health != null)
            {
                _health.damageModifier = null;
                _shieldInstalled = false;
            }

            if (_ammo != null) _ammo.capMultiplier = 1f;
            Current = null;
            _equippedPackId = PackTypeIds.None;
        }

        void ApplyPassive(PackDefinition def)
        {
            switch (def.passiveEffect)
            {
                case PassiveEffect.EnergyBoost:
                    if (_energy != null)
                    {
                        _energy.regenMultiplier = def.param1 > 0f ? def.param1 : 1.35f;
                        _energyCapBonus = def.param2 > 0f ? def.param2 : 15f;
                        _energy.capacity += _energyCapBonus;
                    }
                    break;

                case PassiveEffect.Shield:
                    if (_health != null)
                    {
                        _health.damageModifier = ShieldModifier;
                        _shieldInstalled = true;
                    }
                    break;

                case PassiveEffect.AmmoBoost:
                    if (_ammo != null)
                    {
                        _ammo.capMultiplier = def.param1 > 0f ? def.param1 : 1.5f;
                        _ammo.AddGrenades(2);
                        _ammo.AddMines(2);
                    }
                    break;
            }
        }

        /// <summary>Absorbs 65% of damage at 1 energy per point; partial when low.</summary>
        DamageInfo ShieldModifier(DamageInfo info)
        {
            if (_energy == null || info.amount <= 0f) return info;
            float wanted = info.amount * 0.65f;
            float absorbed = Mathf.Min(wanted, _energy.Value);
            if (absorbed > 0f)
            {
                _energy.ForceDrain(absorbed);
                info.amount -= absorbed;
            }
            return info;
        }

        public void ToggleActive()
        {
            if (Current == null) return;

            switch (Current.kind)
            {
                case PackKind.ActiveToggle:
                    SetActiveState(!IsActive);
                    break;

                case PackKind.Deployable:
                    if (HasBehaviour(Current, PackBehaviour.Satchel))
                    {
                        if (_satchel == null && _satchelEntity == 0UL) Deploy(Current, true);
                        else DetonateSatchel();
                    }
                    else
                    {
                        Deploy(Current, false);
                    }
                    PackChanged?.Invoke(Current, IsActive);
                    break;
            }
        }

        void SetActiveState(bool on)
        {
            IsActive = on;

            if (HasBehaviour(Current, PackBehaviour.Cloak))
                EnsureCloakComponent().enabled = on;

            if (HasBehaviour(Current, PackBehaviour.Jammer))
            {
                float radius = Current.param1 > 0f ? Current.param1 : 40f;
                EnsureJammerComponent(radius, MyTeam).gameObject.SetActive(on);
            }

            ApplySimulationTargetability();

            PackChanged?.Invoke(Current, IsActive);
        }

        /// <summary>
        /// Lazily creates (once) and returns the presentation-only cloak fade component.
        /// Shared by <see cref="SetActiveState"/> (the local toggle path) and
        /// <see cref="RestoreSimulationState"/> (the replicated-baseline path) so a REMOTE
        /// observer — who never calls <see cref="SetActiveState"/> for someone else's
        /// avatar — still gets the component instantiated the first time a restored
        /// baseline says this avatar is cloaking. Before this seam existed, only the
        /// process that had locally toggled the pack ever saw the fade; every other peer's
        /// copy of that avatar carried a correctly-set <see cref="TargetableEntity.IsCloaked"/>
        /// with nothing subscribed to render it.
        /// </summary>
        CloakState EnsureCloakComponent()
        {
            if (_cloak == null)
            {
                _cloak = GetComponent<CloakState>();
                if (_cloak == null) _cloak = gameObject.AddComponent<CloakState>();
            }
            return _cloak;
        }

        /// <summary>
        /// Lazily creates (once) and returns the sensor-jamming field, keyed to the pack's
        /// authored radius and this avatar's team. Same replicated-baseline gap as
        /// <see cref="EnsureCloakComponent"/>: without this shared seam a jammer only ever
        /// existed as a GameObject on whichever single process had directly toggled it,
        /// so <c>SensorNetwork</c> queries evaluated on any other peer never saw the field.
        /// </summary>
        JammerField EnsureJammerComponent(float radius, Team team)
        {
            if (_jammer == null)
            {
                _jammer = GetComponentInChildren<JammerField>(true);
                if (_jammer == null)
                {
                    var go = new GameObject("JammerField");
                    go.transform.SetParent(transform, false);
                    _jammer = go.AddComponent<JammerField>();
                }
                _jammer.radius = radius;
            }

            // OUTSIDE THE CREATE-ONCE GUARD, deliberately. The radius is authored per pack
            // and cannot change under a live jammer; the TEAM can, because `MyTeam` reads
            // the replicated `Health.team` and the authority may move a participant at any
            // point in a match. With the write inside the guard above — where it used to
            // sit — the first activation pinned the team for the life of this avatar's
            // jammer object, and a player the roster moved to the other side went on
            // hiding the side they had left from its own sensors. Re-derived every call
            // instead of listening for `Health.TeamChanged`, because this method is already
            // on the per-step path (`StepPack`) and a listener would be a second place the
            // same value is decided.
            _jammer.team = team;
            return _jammer;
        }

        public void StepPack(in SimTime time)
        {
            _lastSimTick = time.Tick.Value;
            RefreshSimulationTargetability(time.Tick);

            if (!IsActive || Current == null || Current.kind != PackKind.ActiveToggle) return;
            float dt = (float)time.TickSeconds;

            float fraction = 1f;
            if (Current.energyDrainPerSecond > 0f)
            {
                if (_energy == null) fraction = 0f;
                else fraction = _energy.DrainUpTo(Current.energyDrainPerSecond * dt);
            }

            if (fraction <= 0.001f)
            {
                SetActiveState(false);
                return;
            }

            if (HasBehaviour(Current, PackBehaviour.Repair) && _health != null)
            {
                float healRate = Current.param1 > 0f ? Current.param1 : 12f;
                _health.Repair(healRate * fraction * dt);
            }
        }

        /// <summary>
        /// Commits the authoritative two-second cloak break at the weapon tick boundary.
        /// Presentation timestamps never participate in this state.
        /// </summary>
        public void NotifyWeaponFired(in SimTime time)
        {
            uint duration = SimDuration.TicksFromSeconds(CloakBreakSeconds, time.TickRate);
            _cloakBreakUntilTick = SimDuration.Deadline(time.Tick, duration).Value;
            ApplySimulationTargetability();
        }

        void RefreshSimulationTargetability(SimTick tick)
        {
            if (_cloakBreakUntilTick != 0 &&
                SimDuration.HasExpired(tick, new SimTick(_cloakBreakUntilTick)))
                _cloakBreakUntilTick = 0;
            ApplySimulationTargetability();
        }

        void ApplySimulationTargetability()
        {
            if (_targetable == null)
                _targetable = GetComponent<TargetableEntity>();
            if (_targetable == null) return;

            bool broken = _cloakBreakUntilTick != 0;
            bool cloaked = IsActive &&
                HasBehaviour(Current, PackBehaviour.Cloak) &&
                !broken;
            _targetable.SetSimulationTargetability(cloaked, broken);
        }

static PackDefinition ResolvePackDefinition(uint rawId)
        {
            if (rawId == PackTypeIds.None) return null;

            PackDefinition match = null;
            PackDefinition[] definitions =
                Resources.LoadAll<PackDefinition>(TarsiegePaths.PackDir);
            for (int i = 0; i < definitions.Length; i++)
            {
                PackDefinition candidate = definitions[i];
                if (StablePackId(candidate) != rawId) continue;
                if (match != null)
                    throw new InvalidOperationException(
                        $"Duplicate pack StableContentId {rawId}.");
                match = candidate;
            }

            if (match == null)
                throw new InvalidOperationException(
                    $"Pack StableContentId {rawId} is absent from frozen content.");
            return match;
        }

        public PackControllerState CaptureSimulationState()
        {
            PruneDeadDeployables();
            PruneDeadProjectiles();
            RequireIdentityForLiveDeployables("capture");

            var state = new PackControllerState
            {
                EquippedPack = _equippedPackId,
                IsActive = IsActive,
                EnergyCapBonus = _energyCapBonus,
                ShieldInstalled = _shieldInstalled,
                CloakBreakUntilTick = _cloakBreakUntilTick,
                TableVersion = PackTypeIds.TableVersion,
                DeploySequence = _deploySequence,
                SatchelEntity = _satchelEntity,
                DeployedCount = (byte)_deployed.Count,
                ProjectileSequence = _projectileSequence,
                ProjectileCount = (byte)_projectiles.Count
            };
            if (_deployed.Count > 0)
            {
                state.DeployedEntities = new ulong[_deployed.Count];
                for (int i = 0; i < _deployed.Count; i++)
                    state.DeployedEntities[i] = _deployed[i].Entity;
            }
            if (_projectiles.Count > 0)
            {
                // The list is maintained EntityId-ascending, so this copy IS the canonical
                // order rather than a sort applied at capture time — which is the property
                // that lets the tick walk and the hash walk read the same array.
                state.ProjectileEntities = new ulong[_projectiles.Count];
                for (int i = 0; i < _projectiles.Count; i++)
                    state.ProjectileEntities[i] = _projectiles[i].Entity;
            }
            return state;
        }


public void RestoreSimulationState(in PackControllerState state)
        {
            PruneDeadDeployables();
            PruneDeadProjectiles();
            RequireIdentityForLiveDeployables("restore");
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid pack state: {validation.Code}", nameof(state));

            RestoreDeployables(state);
            RestoreProjectiles(state);

            PackDefinition definition =
                ResolvePackDefinition(state.EquippedPack);
            Current = definition;
            _equippedPackId = state.EquippedPack;
            IsActive = state.IsActive;
            _energyCapBonus = state.EnergyCapBonus;
            _shieldInstalled = state.ShieldInstalled;
            _cloakBreakUntilTick = state.CloakBreakUntilTick;

            if (_health != null)
                _health.damageModifier =
                    _shieldInstalled ? ShieldModifier : null;

            PackBehaviour behaviour = definition == null
                ? PackBehaviour.None
                : PackTypeIds.BehaviourOf(
                    new StableContentId(state.EquippedPack));

            // Create the presentation companions on demand rather than only reading an
            // existing instance: a REMOTE peer restoring someone else's avatar never runs
            // SetActiveState locally, so if creation stayed exclusive to that path a
            // cloaked/jammed remote avatar would carry correct simulation targetability
            // (below) with no component anywhere to render or register it.
            if (IsActive && (behaviour & PackBehaviour.Cloak) != 0)
            {
                EnsureCloakComponent().enabled = true;
            }
            else
            {
                if (_cloak == null) _cloak = GetComponent<CloakState>();
                if (_cloak != null) _cloak.enabled = false;
            }

            ApplySimulationTargetability();

            if (IsActive && (behaviour & PackBehaviour.Jammer) != 0)
            {
                float radius = Current != null && Current.param1 > 0f ? Current.param1 : 40f;
                EnsureJammerComponent(radius, MyTeam).gameObject.SetActive(true);
            }
            else
            {
                if (_jammer == null) _jammer = GetComponentInChildren<JammerField>(true);
                if (_jammer != null) _jammer.gameObject.SetActive(false);
            }
        }




        // --- Deployables ---

        /// <summary>Last wall-clock time a deploy-blocked notice was shown (local player only).</summary>
        [SimField(SimFieldClass.Presentation)]
        float _lastDeployBlockedNotice = -10f;

        /// <summary>
        /// F0048: a refused deploy used to be a silent no-op — the key did nothing and
        /// the player could not tell why. Presentation side effect only (mirrors
        /// WorldBoundsSentinel's use of GameEvents.Notify): fires solely for the local
        /// player, mutates no sim state, and is throttled against key-mash spam.
        /// </summary>
        void NotifyDeployBlocked(string reason)
        {
            if (_avatar == null || !ReferenceEquals(_avatar, LocalPlayerContext.Avatar)) return;
            if (Time.unscaledTime - _lastDeployBlockedNotice < 0.5f) return;
            _lastDeployBlockedNotice = Time.unscaledTime;
            GameEvents.Notify("Cannot deploy: " + reason);
        }

        void Deploy(PackDefinition def, bool isSatchel)
        {
            if (string.IsNullOrEmpty(def.deployPrefabName)) return;

            Vector3 probe = transform.position + Vector3.up * 1.2f + transform.forward * 1.5f;
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 4f,
                    GameLayers.GroundMask, QueryTriggerInteraction.Ignore))
            {
                NotifyDeployBlocked("no ground ahead");
                return;
            }
            if (Vector3.Angle(hit.normal, Vector3.up) > 40f)
            {
                NotifyDeployBlocked("surface too steep");
                return;
            }

            Vector3 pos = hit.point + hit.normal * 0.02f;
            Collider[] blockers = Physics.OverlapSphere(pos + hit.normal * 0.5f, 0.5f,
                GameLayers.DamageableMask, QueryTriggerInteraction.Ignore);
            foreach (var col in blockers)
            {
                if (col == null) continue;
                if (col.transform.root == transform.root) continue;
                NotifyDeployBlocked("placement blocked");
                return;
            }

            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, hit.normal);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(Vector3.forward, hit.normal);
            Quaternion rotation = Quaternion.LookRotation(fwd.normalized, hit.normal);

            GameObject go;
            ulong entityValue = 0UL;
            uint contentValue = 0U;
            // (feedback is fired above; from here on a failure is a real defect
            // and already logs, not a quiet aim problem)
            if (_entityLifecycle != null)
            {
                contentValue = StablePackId(def);
                if (!TrySpawnBound(contentValue, pos, rotation, out go, out entityValue))
                    return;
            }
            else
            {
                var prefab = Resources.Load<GameObject>(
                    TarsiegePaths.DeployablePrefabDir + def.deployPrefabName);
                if (prefab == null)
                {
                    Debug.LogWarning($"[PackController] Missing deployable prefab " +
                        $"'{TarsiegePaths.DeployablePrefabDir}{def.deployPrefabName}'");
                    return;
                }
                go = Instantiate(prefab, pos, rotation);
            }

            foreach (var h in go.GetComponentsInChildren<Health>(true)) h.team = MyTeam;
            foreach (var t in go.GetComponentsInChildren<TargetableEntity>(true)) t.team = MyTeam;

            if (isSatchel)
            {
                _satchel = go;
                _satchelEntity = entityValue;
                _satchelContent = contentValue;
            }
            else
            {
                PruneDeadDeployables();
                _deployed.Add(new DeployedEntry
                {
                    Entity = entityValue,
                    ContentRaw = contentValue,
                    Instance = go
                });
                // The state schema's fixed capture capacity is the hard ceiling; a pack
                // definition may only tighten it.
                int cap = Mathf.Min(
                    Mathf.Max(1, def.maxDeployed),
                    PackControllerState.MaxDeployedEntities);
                while (_deployed.Count > cap)
                {
                    DeployedEntry oldest = _deployed[0];
                    _deployed.RemoveAt(0);
                    RemoveDeployedInstance(oldest);
                }
            }
        }

        /// <summary>
        /// Declares where the spawn this controller is about to request will land, when
        /// the bound backend supports it (<see cref="IAuthoritativeSpawnPlacement"/>).
        ///
        /// <para>The cast is the whole mechanism and it is deliberately soft: a
        /// composition whose resolver does not implement the seam — every EditMode
        /// fixture with a hand-built resolver, and any future backend that has no notion
        /// of a spawn position — keeps the pre-existing behaviour of spawning at the
        /// origin and being moved a statement later. Nothing here can fail a spawn.</para>
        /// </summary>
        void PlaceNextSpawn(Vector3 position, Quaternion rotation)
        {
            var placement = _instanceResolver as IAuthoritativeSpawnPlacement;
            if (placement != null) placement.SetNextSpawnPlacement(position, rotation);
        }

        /// <summary>
        /// Drops an unconsumed placement. Always called from a <c>finally</c>: a request
        /// the service refuses, swallows as a duplicate, or throws on must not leave a
        /// stale position for whatever spawns next.
        /// </summary>
        void ClearNextSpawnPlacement()
        {
            var placement = _instanceResolver as IAuthoritativeSpawnPlacement;
            if (placement != null) placement.ClearNextSpawnPlacement();
        }

        /// <summary>
        /// The one bound spawn: consumes the next number in THIS owner's deploy
        /// sequence, derives the entity and the request sequence from it, and asks the
        /// lifecycle service. Both callers — the pack path and the weapon seam below —
        /// go through here so a mine and a turret can never derive the same id and can
        /// never disagree about how one is derived.
        /// </summary>
        bool TrySpawnBound(
            uint contentValue,
            Vector3 pos,
            Quaternion rotation,
            out GameObject go,
            out ulong entityValue)
        {
            go = null;
            entityValue = 0UL;

            _deploySequence++;
            EntityId entity = SimulationSpawnedEntityIds.DeriveDeployable(
                _ownerEntity, _deploySequence);
            EntityLifecycleResult applied;
            PlaceNextSpawn(pos, rotation);
            try
            {
                applied = _entityLifecycle.Apply(
                    new EntityLifecycleRequest(
                        EntityLifecycleKind.Spawn,
                        entity,
                        null,
                        new StableContentId(contentValue),
                        new SimTick(_lastSimTick),
                        SimulationSpawnedEntityIds.DeriveRequestSequence(
                            _ownerEntity, _deploySequence, _lastSimTick)));
            }
            finally
            {
                ClearNextSpawnPlacement();
            }
            if (!applied.Applied && !applied.WasDuplicate)
            {
                Debug.LogWarning(
                    $"[PackController] Deployable spawn refused: {applied.RejectionCode}");
                return false;
            }

            if (!_instanceResolver.TryResolve(
                    entity, out IEntityLifecycleInstance instance) ||
                !(instance is Component component))
                throw new InvalidOperationException(
                    "A spawned deployable has no resolvable lifecycle instance; " +
                    "the session composition is broken.");

            go = component.gameObject;
            go.transform.SetPositionAndRotation(pos, rotation);

            // A DEPLOYED TURRET IS A SHOOTER, and it needs the same seam a scene-authored
            // one gets from SimulationHostBootstrap.BindSceneAuthoredTurrets. It cannot get
            // it there: it did not exist at scene load and it has no scene key. Its owner
            // id is the bit-50 entity this deploy just derived — the deployable's own
            // identity, which is exactly what it is. Without this line a placed clamp
            // turret would replicate as an object and still fire ghost rounds.
            var deployedTurret = go.GetComponent<BaseTurret>();
            if (deployedTurret != null)
                deployedTurret.BindEntityLifecycle(
                    _entityLifecycle, _instanceResolver, entity);

            entityValue = entity.Value;
            return true;
        }

        /// <summary>
        /// True once this controller carries durable deployable identity. A weapon that
        /// places a deployable asks this before it decides whether it may spawn one.
        /// </summary>
        public bool HasBoundDeployLifecycle => _entityLifecycle != null;

        /// <summary>
        /// R13/R14 — the narrow seam for a deployable placed by something that is not a
        /// pack (today: the mine, through <see cref="DeployableWeaponDef.TryPlace"/>).
        ///
        /// <para>It joins THIS owner's existing deploy sequence rather than introducing a
        /// second counter. Ammo counts are not monotonic, the weapon's next-fire tick is
        /// bypassed by the mine path, and a raw tick collides with itself inside one
        /// tick — any of those as a sequence source would let two spawns derive one
        /// entity id, or let a replay derive an id the original never used.</para>
        ///
        /// <para>The caller keeps ownership of the returned instance's lifetime, exactly
        /// as it did on the legacy path. This does not enrol the instance in pack state:
        /// <see cref="PackControllerState"/> is unchanged, and only the sequence — which
        /// it already carries — advances.</para>
        /// </summary>
        public bool TryDeployBoundContent(
            uint contentId,
            Vector3 position,
            Quaternion rotation,
            out GameObject instance)
        {
            instance = null;
            if (contentId == 0U)
                throw new ArgumentOutOfRangeException(nameof(contentId));
            if (_entityLifecycle == null)
                throw new InvalidOperationException(
                    "PackController.TryDeployBoundContent needs a bound entity lifecycle; " +
                    "check HasBoundDeployLifecycle before calling it.");

            if (!TrySpawnBound(contentId, position, rotation, out GameObject go, out ulong _))
                return false;
            instance = go;
            return true;
        }

        /// <summary>
        /// Despawns one tracked deployable through whichever path spawned it. A bound
        /// entry whose entity is already inactive is tolerated — a rollback may have
        /// despawned it first; any other refusal is a composition defect and throws.
        /// </summary>
        void RemoveDeployedInstance(in DeployedEntry entry)
        {
            if (entry.Entity != 0UL && _entityLifecycle != null && entry.ContentRaw != 0U)
            {
                _deploySequence++;
                EntityLifecycleResult result = _entityLifecycle.Apply(
                    new EntityLifecycleRequest(
                        EntityLifecycleKind.Despawn,
                        new EntityId(entry.Entity),
                        null,
                        new StableContentId(entry.ContentRaw),
                        new SimTick(_lastSimTick),
                        SimulationSpawnedEntityIds.DeriveRequestSequence(
                            _ownerEntity, _deploySequence, _lastSimTick)));
                if (!result.Applied && !result.WasDuplicate &&
                    result.RejectionCode != "lifecycle.entity_not_active")
                    throw new InvalidOperationException(
                        $"Deployable despawn refused: {result.RejectionCode}");
                return;
            }

            if (entry.Instance != null) Destroy(entry.Instance);
        }

        void PruneDeadDeployables()
        {
            _deployed.RemoveAll(entry => entry.Instance == null);
            if (_satchel == null && _satchelEntity != 0UL)
            {
                _satchelEntity = 0UL;
                _satchelContent = 0U;
            }
        }

        void DetonateSatchel()
        {
            if (_satchel == null && _satchelEntity == 0UL) return;

            if (_satchel != null)
            {
                Vector3 pos = _satchel.transform.position;
                Explosion.Apply(pos, SatchelDamage, SatchelRadius, SatchelImpulse,
                    DamageType.Explosive, MyTeam, gameObject);
                FxUtil.Spawn("FX_Explosion_L", pos, Quaternion.identity, 4f);
            }

            if (_satchelEntity != 0UL)
            {
                RemoveDeployedInstance(new DeployedEntry
                {
                    Entity = _satchelEntity,
                    ContentRaw = _satchelContent,
                    Instance = _satchel
                });
            }
            else if (_satchel != null)
            {
                Destroy(_satchel);
            }

            _satchel = null;
            _satchelEntity = 0UL;
            _satchelContent = 0U;
        }


        /// <summary>
        /// Rebuilds tracked deployables from restored durable identities: entries that
        /// still resolve adopt their live instances; unresolvable ids are dropped (the
        /// entity despawned between capture and restore); live bound entries absent
        /// from the restored set are despawned — a rollback across a spawn un-spawns it.
        /// </summary>
        void RestoreDeployables(in PackControllerState state)
        {
            // Reconcile BEFORE the counter resets: the despawn requests consume live
            // sequence numbers, so they can never re-derive a request the original
            // spawns already spent.
            for (int i = _deployed.Count - 1; i >= 0; i--)
            {
                DeployedEntry live = _deployed[i];
                if (live.Entity == 0UL) continue;
                bool retained = false;
                for (int j = 0; j < state.DeployedCount && !retained; j++)
                    retained = state.DeployedEntities[j] == live.Entity;
                if (retained) continue;
                _deployed.RemoveAt(i);
                RemoveDeployedInstance(live);
            }
            if (_satchelEntity != 0UL && _satchelEntity != state.SatchelEntity)
            {
                RemoveDeployedInstance(new DeployedEntry
                {
                    Entity = _satchelEntity,
                    ContentRaw = _satchelContent,
                    Instance = _satchel
                });
                _satchel = null;
                _satchelEntity = 0UL;
                _satchelContent = 0U;
            }

            _deploySequence = state.DeploySequence;

            _deployed.Clear();
            for (int i = 0; i < state.DeployedCount; i++)
            {
                ulong entity = state.DeployedEntities[i];
                if (!TryResolveDeployed(entity,
                        out GameObject instance, out uint content))
                    continue;
                _deployed.Add(new DeployedEntry
                {
                    Entity = entity,
                    ContentRaw = content,
                    Instance = instance
                });
            }

            if (state.SatchelEntity != 0UL &&
                TryResolveDeployed(state.SatchelEntity,
                    out GameObject satchel, out uint satchelContent))
            {
                _satchel = satchel;
                _satchelEntity = state.SatchelEntity;
                _satchelContent = satchelContent;
            }
            else if (_satchelEntity == 0UL)
            {
                _satchel = null;
                _satchelContent = 0U;
            }
        }

        bool TryResolveDeployed(ulong entity, out GameObject instance, out uint content)
        {
            instance = null;
            content = 0U;
            if (_instanceResolver == null ||
                !_instanceResolver.TryResolve(
                    new EntityId(entity), out IEntityLifecycleInstance resolved) ||
                !(resolved is Component component))
                return false;
            instance = component.gameObject;
            content = resolved.ContentId.Value;
            return true;
        }

        // ------------------------------------------------ Projectiles (C5 milestone 5)

        /// <summary>
        /// True once this controller can mint projectile identity. A projectile weapon
        /// asks this before it decides whether it may take the deterministic path; a false
        /// here is what keeps an unbound composition on the legacy MonoBehaviour driver.
        /// </summary>
        public bool HasBoundProjectileLifecycle => _entityLifecycle != null;

        /// <summary>
        /// The shooter's durable entity id, or default (Value 0) when unbound. Read by
        /// <c>WeaponController</c> to fill the <c>FireContext</c> bound seam — the id is
        /// installed here by <see cref="BindEntityLifecycle"/>, so there is one place it
        /// enters the avatar and one place it is read from.
        /// </summary>
        public EntityId OwnerEntity => _ownerEntity;

        /// <summary>
        /// The one bound projectile spawn. Consumes the next number in THIS shooter's
        /// launch sequence, derives the entity and the request sequence from it through
        /// <see cref="ProjectileEventIdentity"/> (salts 4 and 5, which exist precisely so
        /// a rocket and a mine from one owner on one tick cannot collide), and asks the
        /// lifecycle service.
        ///
        /// <para>Byte-for-byte the shape <see cref="TrySpawnBound"/> uses for deployables.
        /// C5 adds a caller, not a mechanism.</para>
        /// </summary>
        public bool TrySpawnBoundProjectile(
            uint contentValue,
            ushort pelletIndex,
            ulong tick,
            Vector3 position,
            Quaternion rotation,
            out GameObject instance,
            out EntityId entity,
            out ulong launchSequence)
        {
            instance = null;
            entity = default;
            launchSequence = 0UL;

            if (contentValue == 0U)
                throw new ArgumentOutOfRangeException(nameof(contentValue));
            if (_entityLifecycle == null)
                throw new InvalidOperationException(
                    "PackController.TrySpawnBoundProjectile needs a bound entity lifecycle; " +
                    "check HasBoundProjectileLifecycle before calling it.");

            if (_projectiles.Count >= PackControllerState.MaxProjectilesPerOwner)
            {
                // The capture capacity is a protocol constant, so exceeding it is not a
                // "drop the oldest" decision a shooter may make locally — the oldest
                // projectile is live on the other peer too. Refuse the SHOT by name and
                // let the diagnostic say so; a silently dropped rocket is a divergence.
                Debug.LogWarning(
                    "[PackController] Projectile refused: this shooter already holds " +
                    PackControllerState.MaxProjectilesPerOwner + " in flight.");
                return false;
            }

            _projectileSequence++;
            EntityId derived = ProjectileEventIdentity.DeriveProjectile(
                _ownerEntity, _projectileSequence, pelletIndex);
            EntityLifecycleResult applied;
            // The muzzle, declared BEFORE the spawn. A networked projectile's NGO spawn
            // message carries whatever transform the instance has at NetworkObject.Spawn(),
            // and that call happens inside Apply — so a placement made afterwards is a
            // replicated teleport from the world origin on every remote client.
            PlaceNextSpawn(position, rotation);
            try
            {
                applied = _entityLifecycle.Apply(
                    new EntityLifecycleRequest(
                        EntityLifecycleKind.Spawn,
                        derived,
                        null,
                        new StableContentId(contentValue),
                        new SimTick(tick),
                        ProjectileEventIdentity.DeriveRequestSequence(
                            _ownerEntity, _projectileSequence, pelletIndex, tick)));
            }
            finally
            {
                ClearNextSpawnPlacement();
            }
            if (!applied.Applied && !applied.WasDuplicate)
            {
                Debug.LogWarning(
                    $"[PackController] Projectile spawn refused: {applied.RejectionCode}");
                return false;
            }

            if (!_instanceResolver.TryResolve(
                    derived, out IEntityLifecycleInstance resolved) ||
                !(resolved is Component component))
            {
                // A DUPLICATE REQUEST WHOSE ENTITY IS GONE is a real, reachable state and
                // not a broken composition: the lifecycle service keys idempotence on the
                // request sequence alone, so once (owner, sequence, pellet, tick) has been
                // spent, re-issuing it after the entity was despawned is swallowed as a
                // duplicate and nothing is spawned. That is exactly what a rollback across
                // this shot then a replay of the same tick produces. Refuse by name — the
                // shot is lost, and a lost shot that says so is recoverable where a
                // thrown composition error is a latched fatal.
                if (applied.WasDuplicate)
                {
                    Debug.LogWarning(
                        "[PackController] Projectile refused: projectile.request_already_spent " +
                        $"(entity {derived.Value}, sequence {_projectileSequence}, tick {tick}).");
                    return false;
                }

                throw new InvalidOperationException(
                    "A spawned projectile has no resolvable lifecycle instance; " +
                    "the session composition is broken.");
            }

            GameObject go = component.gameObject;
            go.transform.SetPositionAndRotation(position, rotation);

            var projectile = go.GetComponent<Projectile>();
            if (projectile == null) projectile = go.AddComponent<Projectile>();

            TrackProjectile(derived.Value, contentValue, projectile);

            instance = go;
            entity = derived;
            launchSequence = _projectileSequence;
            return true;
        }

        /// <summary>Inserts at the EntityId-ascending position. Order is the capture contract.</summary>
        void TrackProjectile(ulong entity, uint content, Projectile instance)
        {
            var entry = new ProjectileEntry
            {
                Entity = entity,
                ContentRaw = content,
                Instance = instance
            };
            int at = _projectiles.Count;
            for (int i = 0; i < _projectiles.Count; i++)
            {
                if (_projectiles[i].Entity <= entity) continue;
                at = i;
                break;
            }
            _projectiles.Insert(at, entry);
        }

        /// <summary>
        /// Ends one projectile's life through the lifecycle service and drops it from the
        /// tracked set. Called by the projectile itself when it detonates or expires, and
        /// by <see cref="RestoreProjectiles"/> for a rollback across a spawn.
        /// </summary>
        public void ReleaseProjectile(ulong entity)
        {
            for (int i = 0; i < _projectiles.Count; i++)
            {
                if (_projectiles[i].Entity != entity) continue;
                ProjectileEntry entry = _projectiles[i];
                _projectiles.RemoveAt(i);
                DespawnProjectileInstance(entry);
                return;
            }
        }

        void DespawnProjectileInstance(in ProjectileEntry entry)
        {
            if (entry.Entity != 0UL && _entityLifecycle != null && entry.ContentRaw != 0U)
            {
                // Despawn consumes a FRESH sequence number, exactly as the deployable
                // despawn does: a request that reused the spawn's sequence would be
                // swallowed as a duplicate by the lifecycle service, which keys idempotence
                // on the sequence alone.
                _projectileSequence++;
                EntityLifecycleResult result = _entityLifecycle.Apply(
                    new EntityLifecycleRequest(
                        EntityLifecycleKind.Despawn,
                        new EntityId(entry.Entity),
                        null,
                        new StableContentId(entry.ContentRaw),
                        new SimTick(_lastSimTick),
                        ProjectileEventIdentity.DeriveRequestSequence(
                            _ownerEntity, _projectileSequence, 0, _lastSimTick)));
                if (!result.Applied && !result.WasDuplicate &&
                    result.RejectionCode != "lifecycle.entity_not_active")
                    throw new InvalidOperationException(
                        $"Projectile despawn refused: {result.RejectionCode}");
                return;
            }

            if (entry.Instance != null) ObjectPool.Return(entry.Instance.gameObject);
        }

        /// <summary>
        /// Steps every live projectile for one authoritative tick, EntityId ascending.
        /// Returns how many were stepped.
        ///
        /// <para>A DEAD SHOOTER'S ROCKETS KEEP FLYING. This is not gated on the avatar
        /// being active, unlike the weapons and packs one stage earlier: a rocket already
        /// in the air is not the shooter's to recall, and stopping it on their death would
        /// be a gameplay change wearing a lifecycle costume.</para>
        ///
        /// <para>The walk is BACKWARDS over a snapshot of the count because a projectile
        /// may remove itself mid-step (detonation despawns it) — and, through
        /// <c>Health.Died</c>, may remove OTHERS: a chain-reacting blast can despawn a
        /// second projectile inside the first's <c>StepBoundTick</c>. Re-reading the list
        /// each iteration and matching by entity id rather than by index is what makes
        /// that safe instead of an index that silently skips a rocket.</para>
        /// </summary>
        public int StepProjectiles(in SimTime time)
        {
            if (_projectiles.Count == 0) return 0;
            _lastSimTick = time.Tick.Value;

            // A stable copy of the identities to step, taken in the captured order. The
            // live list is what the step mutates.
            int count = _projectiles.Count;
            var pending = new ulong[count];
            for (int i = 0; i < count; i++) pending[i] = _projectiles[i].Entity;

            int stepped = 0;
            for (int i = 0; i < pending.Length; i++)
            {
                Projectile projectile = FindProjectile(pending[i]);
                if (projectile == null) continue;
                stepped++;
                if (!projectile.StepBoundTick(time)) ReleaseProjectile(pending[i]);
            }
            return stepped;
        }

        Projectile FindProjectile(ulong entity)
        {
            for (int i = 0; i < _projectiles.Count; i++)
                if (_projectiles[i].Entity == entity)
                    return _projectiles[i].Instance;
            return null;
        }

        void PruneDeadProjectiles()
        {
            for (int i = _projectiles.Count - 1; i >= 0; i--)
                if (_projectiles[i].Instance == null) _projectiles.RemoveAt(i);
        }

        /// <summary>
        /// Rebuilds the tracked projectile set from restored identities.
        ///
        /// <para><b>RECONCILE BEFORE THE COUNTER RESETS</b> — the landed
        /// <see cref="RestoreDeployables"/> rule, and the same trap: the despawn requests
        /// below consume LIVE sequence numbers, so they can never re-derive a request the
        /// original spawns already spent. Reset the counter first and a despawn request
        /// re-derives a sequence a spawn already used; the lifecycle service keys
        /// idempotence on the sequence alone and swallows it, leaving a projectile that is
        /// live in the world and absent from every snapshot.</para>
        ///
        /// <para>A ROLLED-BACK PROJECTILE UN-SPAWNS. It is cancelled rather than
        /// detonated: on the timeline being replayed it was never fired, so it must deal
        /// no damage and play no cue on its way out.</para>
        /// </summary>
        void RestoreProjectiles(in PackControllerState state)
        {
            for (int i = _projectiles.Count - 1; i >= 0; i--)
            {
                ProjectileEntry live = _projectiles[i];
                if (live.Entity == 0UL) continue;
                bool retained = false;
                for (int j = 0; j < state.ProjectileCount && !retained; j++)
                    retained = state.ProjectileEntities[j] == live.Entity;
                if (retained) continue;
                _projectiles.RemoveAt(i);
                if (live.Instance != null) live.Instance.CancelBound();
                DespawnProjectileInstance(live);
            }

            _projectileSequence = state.ProjectileSequence;

            _projectiles.Clear();
            for (int i = 0; i < state.ProjectileCount; i++)
            {
                ulong entity = state.ProjectileEntities[i];
                if (!TryResolveDeployed(entity,
                        out GameObject instance, out uint content))
                    continue;   // despawned between capture and restore — normal, not an error
                var projectile = instance.GetComponent<Projectile>();
                if (projectile == null) continue;
                _projectiles.Add(new ProjectileEntry
                {
                    Entity = entity,
                    ContentRaw = content,
                    Instance = projectile
                });
            }
        }

        /// <summary>
        /// The C3 gate, narrowed by C4 item 6: only a live deployable WITHOUT durable
        /// identity (a legacy unbound spawn) still refuses capture/restore.
        /// </summary>
        void RequireIdentityForLiveDeployables(string operation)
        {
            if (_satchel != null && _satchelEntity == 0UL)
                throw new InvalidOperationException(
                    $"Pack {operation} requires C4 lifecycle identity for the live satchel.");

            for (int i = 0; i < _deployed.Count; i++)
            {
                if (_deployed[i].Instance != null && _deployed[i].Entity == 0UL)
                    throw new InvalidOperationException(
                        $"Pack {operation} requires C4 lifecycle identity for deployed entity {i}.");
            }
        }
}
}
