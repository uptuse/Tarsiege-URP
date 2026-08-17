using UnityEngine;

namespace Tarsiege
{
    public enum DroneMode
    {
        Scout,
        Repair,
        Decoy
    }

    /// <summary>
    /// The drone unit itself (component on the Drone prefab / runtime fallback body).
    /// Spring-damper follow to a shoulder offset in the player's yaw frame with an
    /// idle bob; three modes: Scout (auto-pings hidden hostiles every 10 s), Repair
    /// (8 hp/s beam to the nearest damaged friendly within 20 m), Decoy (runs at the
    /// Beta base for 15 s while TurretBrain.PreferredTarget baits turrets, then
    /// returns). Summoning/respawn is owned by CompanionDroneManager.
    /// </summary>
    public class CompanionDrone : MonoBehaviour
    {
        public Vector3 shoulderOffset = new Vector3(0.8f, 1.9f, -0.9f);
        public float springOmega = 6f;
        public float springZeta = 0.9f;
        public float repairPerSecond = 8f;
        public float repairRange = 20f;
        public float scoutRange = 250f;
        public float scoutInterval = 10f;
        public float decoySpeed = 25f;
        public float decoyDuration = 15f;

        public DroneMode Mode { get; private set; } = DroneMode.Scout;
        public PlayerAvatar Owner => _owner;

        PlayerAvatar _owner;
        PingSystem _pings;
        Vector3 _velocity;
        float _scoutTimer;
        float _decoyLeft;
        bool _decoyRunning;
        Vector3 _decoyTarget;
        LineRenderer _beam;
        Health _health;
        TargetableEntity _targetable;

        public void Initialize(PlayerAvatar owner, PingSystem pings)
        {
            _owner = owner;
            _pings = pings;
        }

        void Awake()
        {
            _health = GetComponent<Health>();
            _targetable = GetComponent<TargetableEntity>();
            CreateBeam();
        }

        void OnDisable()
        {
            if (TurretBrain.PreferredTarget == _targetable)
                TurretBrain.PreferredTarget = null;
        }

        public void CycleMode()
        {
            SetMode((DroneMode)(((int)Mode + 1) % 3));
        }

        public void SetMode(DroneMode mode)
        {
            if (Mode == DroneMode.Decoy && mode != DroneMode.Decoy)
                StopDecoy();
            Mode = mode;
            _scoutTimer = 2f; // quick first scout after switching
            if (mode == DroneMode.Decoy) StartDecoy();
            GameEvents.Notify("DRONE: " + mode + " mode");
            UIRouter.Instance?.Hud?.SetDroneStatus("DRONE — " + mode.ToString().ToUpperInvariant());
        }

        void Update()
        {
            if (_owner == null) return;
            float dt = Time.deltaTime;

            if (_decoyRunning) UpdateDecoy(dt);
            else UpdateFollow(dt);

            switch (Mode)
            {
                case DroneMode.Scout: UpdateScout(dt); break;
                case DroneMode.Repair: UpdateRepair(dt); break;
            }
        }

        // ---------------------------------------------------------------- movement

        void UpdateFollow(float dt)
        {
            Transform anchor = _owner.transform;
            Vector3 target = anchor.position + anchor.rotation * shoulderOffset;
            target.y += Mathf.Sin(Time.time * 2.1f) * 0.08f; // idle bob

            // x'' = ω²(target − x) − 2ζωx'
            Vector3 accel = springOmega * springOmega * (target - transform.position)
                            - 2f * springZeta * springOmega * _velocity;
            _velocity += accel * dt;
            transform.position += _velocity * dt;

            // Face where the player looks.
            Vector3 fwd = _owner.cameraRig != null ? _owner.cameraRig.forward : anchor.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.Slerp(transform.rotation,
                    Quaternion.LookRotation(fwd), MathsUtil.ExpDamp(8f, dt));
        }

        // ------------------------------------------------------------------- scout

        void UpdateScout(float dt)
        {
            SetBeam(false);
            _scoutTimer -= dt;
            if (_scoutTimer > 0f) return;
            _scoutTimer = scoutInterval;

            TargetableEntity best = null;
            float bestDist = scoutRange;
            var items = RegistryOf<TargetableEntity>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var t = items[i];
                if (t == null || !t.IsAlive) continue;
                if (!TeamUtil.IsHostile(Team.Alpha, t.team)) continue;
                if (SensorNetwork.Detects(Team.Alpha, t)) continue; // only hidden hostiles
                float d = Vector3.Distance(transform.position, t.AimPoint);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = t;
                }
            }
            if (best == null || _pings == null) return;

            var health = best.GetComponent<Health>();
            string name = health != null && !string.IsNullOrEmpty(health.displayName)
                ? health.displayName : best.name;
            if (_pings.CreateEnemyPing(best.transform, name.ToUpperInvariant()) != null)
                GameEvents.Notify("DRONE: contact — " + name);
        }

        // ------------------------------------------------------------------ repair

        void UpdateRepair(float dt)
        {
            Health best = null;
            float bestDist = repairRange;
            var items = RegistryOf<Health>.Items;
            for (int i = 0; i < items.Count; i++)
            {
                var h = items[i];
                if (h == null || h == _health || h.team != Team.Alpha) continue;
                if (!h.IsAlive || h.Fraction >= 1f) continue;
                float d = Vector3.Distance(transform.position, h.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = h;
                }
            }

            if (best == null)
            {
                SetBeam(false);
                return;
            }
            best.Repair(repairPerSecond * dt);
            SetBeam(true, best.transform.position + Vector3.up);
        }

        // ------------------------------------------------------------------- decoy

        void StartDecoy()
        {
            _decoyTarget = FindBetaCenter() + Vector3.up * 20f;
            _decoyLeft = decoyDuration;
            _decoyRunning = true;
            if (_targetable != null) TurretBrain.PreferredTarget = _targetable;
        }

        void StopDecoy()
        {
            _decoyRunning = false;
            if (TurretBrain.PreferredTarget == _targetable)
                TurretBrain.PreferredTarget = null;
        }

        void UpdateDecoy(float dt)
        {
            SetBeam(false);
            _decoyLeft -= dt;
            if (_decoyLeft <= 0f)
            {
                StopDecoy();
                if (Mode == DroneMode.Decoy)
                    ProgressionHooks.Award(15, "Drone decoy survived");
                SetMode(DroneMode.Scout);
                return;
            }

            Vector3 to = _decoyTarget - transform.position;
            if (to.magnitude < 30f) return; // hold position near the base, soaking aggro
            transform.position += to.normalized * (decoySpeed * dt);
            transform.rotation = Quaternion.LookRotation(to.normalized);
        }

        static Vector3 FindBetaCenter()
        {
            foreach (var label in FindObjectsByType<BaseLabel>())
                if (label.team == Team.Beta) return label.transform.position;
            return Vector3.zero;
        }

        // -------------------------------------------------------------------- beam

        void CreateBeam()
        {
            var go = new GameObject("RepairBeam");
            go.transform.SetParent(transform, false);
            _beam = go.AddComponent<LineRenderer>();
            _beam.positionCount = 2;
            _beam.startWidth = 0.06f;
            _beam.endWidth = 0.03f;
            _beam.useWorldSpace = true;
            _beam.enabled = false;

            // Already null-safe; routed through FindUnlitOrNull so a headless process stops
            // logging "[UrpShaders] shader not found" (rehearsal R3's prelude).
            Shader shader = UrpShaders.FindUnlitOrNull();
            if (shader != null)
            {
                var mat = new Material(shader);
                var cyan = new Color(0.3f, 0.95f, 1f);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", cyan);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", cyan);
                _beam.material = mat;
            }
        }

        void SetBeam(bool on, Vector3 end = default)
        {
            if (_beam == null) return;
            _beam.enabled = on;
            if (!on) return;
            _beam.SetPosition(0, transform.position);
            _beam.SetPosition(1, end);
        }
    }
}
