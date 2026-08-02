using System;
using System.Collections.Generic;
using UnityEngine;
using Tarsiege.Simulation;


namespace Tarsiege
{
    /// <summary>
    /// Owns the equipped pack: applies passive effects (energy boost / shield / ammo),
    /// runs active toggles (repair / jammer / cloak) on the shared energy pool with
    /// auto-off at empty, and handles deployable packs including the two-press satchel.
    /// </summary>
    public class PackController : MonoBehaviour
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

        [SimField(SimFieldClass.SimState)]
        float _energyCapBonus;
        [SimField(SimFieldClass.SimState)]
        uint _equippedPackId;

        [SimField(SimFieldClass.SimState)]
        ulong _cloakBreakUntilTick;

        [SimField(SimFieldClass.SimState)]
        bool _shieldInstalled;
        [SimField(SimFieldClass.SimState)]
        readonly List<GameObject> _deployed = new List<GameObject>();
        [SimField(SimFieldClass.SimState)]
        GameObject _satchel;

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
                        if (_satchel == null) Deploy(Current, true);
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
            {
                if (_cloak == null)
                {
                    _cloak = GetComponent<CloakState>();
                    if (_cloak == null) _cloak = gameObject.AddComponent<CloakState>();
                }
                _cloak.enabled = on;
            }

            if (HasBehaviour(Current, PackBehaviour.Jammer))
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
                    _jammer.radius = Current.param1 > 0f ? Current.param1 : 40f;
                    _jammer.team = MyTeam;
                }
                _jammer.gameObject.SetActive(on);
            }

            ApplySimulationTargetability();

            PackChanged?.Invoke(Current, IsActive);
        }

        public void StepPack(in SimTime time)
        {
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
            RequireNoLiveDeployables("capture");
            return new PackControllerState
            {
                EquippedPack = _equippedPackId,
                IsActive = IsActive,
                EnergyCapBonus = _energyCapBonus,
                ShieldInstalled = _shieldInstalled,
                CloakBreakUntilTick = _cloakBreakUntilTick,
                TableVersion = PackTypeIds.TableVersion
            };
        }


public void RestoreSimulationState(in PackControllerState state)
        {
            RequireNoLiveDeployables("restore");
            StateValidationResult validation = state.Validate();
            if (!validation.IsValid)
                throw new ArgumentException(
                    $"Invalid pack state: {validation.Code}", nameof(state));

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

            if (_cloak == null)
                _cloak = GetComponent<CloakState>();
            if (_cloak != null)
                _cloak.enabled =
                    IsActive &&
                    (behaviour & PackBehaviour.Cloak) != 0;

            ApplySimulationTargetability();

            if (_jammer == null)
                _jammer = GetComponentInChildren<JammerField>(true);
            if (_jammer != null)
                _jammer.gameObject.SetActive(
                    IsActive &&
                    (behaviour & PackBehaviour.Jammer) != 0);
        }




        // --- Deployables ---

        void Deploy(PackDefinition def, bool isSatchel)
        {
            if (string.IsNullOrEmpty(def.deployPrefabName)) return;

            Vector3 probe = transform.position + Vector3.up * 1.2f + transform.forward * 1.5f;
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 4f,
                    GameLayers.GroundMask, QueryTriggerInteraction.Ignore)) return;
            if (Vector3.Angle(hit.normal, Vector3.up) > 40f) return;

            Vector3 pos = hit.point + hit.normal * 0.02f;
            Collider[] blockers = Physics.OverlapSphere(pos + hit.normal * 0.5f, 0.5f,
                GameLayers.DamageableMask, QueryTriggerInteraction.Ignore);
            foreach (var col in blockers)
            {
                if (col == null) continue;
                if (col.transform.root == transform.root) continue;
                return;
            }

            var prefab = Resources.Load<GameObject>(TarsiegePaths.DeployablePrefabDir + def.deployPrefabName);
            if (prefab == null)
            {
                Debug.LogWarning($"[PackController] Missing deployable prefab " +
                    $"'{TarsiegePaths.DeployablePrefabDir}{def.deployPrefabName}'");
                return;
            }

            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, hit.normal);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(Vector3.forward, hit.normal);
            GameObject go = Instantiate(prefab, pos, Quaternion.LookRotation(fwd.normalized, hit.normal));

            foreach (var h in go.GetComponentsInChildren<Health>(true)) h.team = MyTeam;
            foreach (var t in go.GetComponentsInChildren<TargetableEntity>(true)) t.team = MyTeam;

            if (isSatchel)
            {
                _satchel = go;
            }
            else
            {
                _deployed.RemoveAll(g => g == null);
                _deployed.Add(go);
                int cap = Mathf.Max(1, def.maxDeployed);
                while (_deployed.Count > cap)
                {
                    GameObject oldest = _deployed[0];
                    _deployed.RemoveAt(0);
                    if (oldest != null) Destroy(oldest);
                }
            }
        }

        void DetonateSatchel()
        {
            if (_satchel == null) return;
            Vector3 pos = _satchel.transform.position;
            Explosion.Apply(pos, SatchelDamage, SatchelRadius, SatchelImpulse,
                DamageType.Explosive, MyTeam, gameObject);
            FxUtil.Spawn("FX_Explosion_L", pos, Quaternion.identity, 4f);
            Destroy(_satchel);
            _satchel = null;
        }


void RequireNoLiveDeployables(string operation)
        {
            if (_satchel != null)
                throw new InvalidOperationException(
                    $"Pack {operation} requires C4 lifecycle identity for the live satchel.");

            for (int i = 0; i < _deployed.Count; i++)
            {
                if (_deployed[i] != null)
                    throw new InvalidOperationException(
                        $"Pack {operation} requires C4 lifecycle identity for deployed entity {i}.");
            }
        }
}
}
