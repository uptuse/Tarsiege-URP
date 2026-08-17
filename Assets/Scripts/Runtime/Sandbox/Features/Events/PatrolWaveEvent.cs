using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Patrol wave: two Beta-flagged Shrikes (Vehicle_Shrike prefab, team-flipped,
    /// FlyerAI-piloted with runtime VehicleBlaster weapons) patrol between the Beta
    /// base and mid-valley, attacking the player on sight. 75 XP per kill (via
    /// ProgressionHooks on ObjectDestroyed); the event ends when both are dead or
    /// they time out and despawn. Patrol route is forge-wired (patrolRoute), with a
    /// fallback route derived from the Beta base label and the player spawn.
    /// </summary>
    public class PatrolWaveEvent : MonoBehaviour, IWorldEvent
    {
        [Tooltip("Forge-wired patrol waypoints (SceneForge 'PatrolRoutes' group). Optional.")]
        public Transform[] patrolRoute;
        public float lifetime = 240f;

        public string DisplayName => "Beta Patrol";
        public bool Running { get; private set; }
        public bool PlayerParticipated { get; private set; }

        readonly List<GameObject> _shrikes = new List<GameObject>();
        float _elapsed;

        /// <summary>
        /// Spawns the patrol, or stands down on a dedicated server.
        ///
        /// <para><b>Why the server stands down.</b> The patrol is instantiated from the
        /// forge-baked <c>Vehicle_Shrike</c> Resources prefab, and <c>PrefabForge</c> attaches
        /// <c>SfxSourceTag</c> beside every AudioSource it bakes. <c>SfxSourceTag</c> lives in
        /// <c>Tarsiege.Presentation</c>, whose asmdef carries a <c>!UNITY_SERVER</c> define
        /// constraint, so the type does not exist in a server build and every instantiation
        /// logs "The referenced script (Tarsiege.SfxSourceTag) on this Behaviour is missing!"
        /// — the 2026-08-17 two-VM rehearsal's R4. <c>DedicatedServerSceneStripper</c> removes
        /// the component from SCENE content, but it is an <c>IProcessSceneWithReport</c> and
        /// never sees a Resources prefab, so this is the one server-side instantiation of one.</para>
        ///
        /// <para>Standing down loses nothing a client could observe: these Shrikes carry no
        /// NetworkObject, are never NGO-spawned, and hunt <c>LocalPlayerContext.Avatar</c>,
        /// which a dedicated server does not have. The scheduler already treats a Begin that
        /// leaves <see cref="Running"/> false as "finished" — the same path a missing prefab
        /// takes today — so no new state machine is introduced.</para>
        ///
        /// <para>Gated INTERNALLY, not whole-file: this component is serialized into
        /// <c>TarsiegeSandbox.unity</c>, and a type absent from the server build would turn a
        /// warning into a missing-script scene fatal.</para>
        /// </summary>
        public void Begin(System.Random rng)
        {
            _shrikes.Clear();
            Running = false;
            PlayerParticipated = false;
            _elapsed = 0f;

#if !UNITY_SERVER
            Vector3[] route = ResolveRoute();
            Vector3 spawnBase = route.Length > 0 ? route[0] : Vector3.zero;

            for (int i = 0; i < 2; i++)
            {
                var shrike = SpawnShrike(
                    spawnBase + new Vector3(i == 0 ? -30f : 30f, 80f, 0f), route, i);
                if (shrike != null) _shrikes.Add(shrike);
            }

            Running = _shrikes.Count > 0;
            if (Running) GameEvents.Notify("Hostile patrol inbound");
#endif
        }

        void OnEnable() => GameEvents.ObjectDestroyed += OnObjectDestroyed;
        void OnDisable() => GameEvents.ObjectDestroyed -= OnObjectDestroyed;

        void OnObjectDestroyed(Health victim, DamageInfo info)
        {
            if (!Running || victim == null) return;
            for (int i = _shrikes.Count - 1; i >= 0; i--)
            {
                if (_shrikes[i] != null && victim.gameObject == _shrikes[i])
                {
                    _shrikes.RemoveAt(i);
                    if (info.sourceTeam == Team.Alpha)
                        PlayerParticipated = true; // kill XP itself comes from ProgressionHooks
                    GameEvents.Notify("Patrol Shrike down");
                }
            }
        }

        void Update()
        {
            if (!Running) return;
            _elapsed += Time.deltaTime;

            for (int i = _shrikes.Count - 1; i >= 0; i--)
            {
                var s = _shrikes[i];
                if (s == null)
                {
                    _shrikes.RemoveAt(i);
                    continue;
                }
                var ai = s.GetComponent<FlyerAI>();
                if (_elapsed > lifetime || (ai != null && ai.ReadyToDespawn))
                {
                    Destroy(s);
                    _shrikes.RemoveAt(i);
                }
            }

            if (_shrikes.Count == 0)
                Running = false;
        }

        Vector3[] ResolveRoute()
        {
            if (patrolRoute != null && patrolRoute.Length > 0)
            {
                var pts = new List<Vector3>();
                foreach (var t in patrolRoute)
                    if (t != null) pts.Add(t.position);
                if (pts.Count > 0) return pts.ToArray();
            }

            // Fallback: Beta base ↔ mid-valley toward the Alpha base.
            Vector3 beta = Vector3.zero, alpha = Vector3.zero;
            bool haveBeta = false, haveAlpha = false;
            foreach (var label in FindObjectsByType<BaseLabel>())
            {
                if (label.team == Team.Beta) { beta = label.transform.position; haveBeta = true; }
                if (label.team == Team.Alpha) { alpha = label.transform.position; haveAlpha = true; }
            }
            if (!haveBeta) return new[] { Vector3.zero };
            Vector3 mid = haveAlpha ? Vector3.Lerp(beta, alpha, 0.45f) : beta + Vector3.forward * 400f;
            Vector3 side = Vector3.Cross((mid - beta).normalized, Vector3.up) * 150f;
            return new[] { beta, Vector3.Lerp(beta, mid, 0.5f) + side, mid, Vector3.Lerp(beta, mid, 0.5f) - side };
        }

        GameObject SpawnShrike(Vector3 pos, Vector3[] route, int index)
        {
            var prefab = Resources.Load<GameObject>(
                TarsiegePaths.VehiclePrefabDir + "Vehicle_Shrike");
            if (prefab == null)
            {
                Debug.LogWarning("[PatrolWaveEvent] Vehicle_Shrike prefab missing");
                return null;
            }

            var go = Instantiate(prefab, pos, Quaternion.identity);
            go.name = "PatrolShrike_" + index;

            // Flip allegiance.
            var health = go.GetComponent<Health>();
            if (health != null)
            {
                health.team = Team.Beta;
                health.displayName = "Beta Patrol Shrike";
            }
            var targetable = go.GetComponent<TargetableEntity>();
            if (targetable != null) targetable.team = Team.Beta;

            // Pilot seat stays but nobody can board a hostile craft mid-flight anyway;
            // remove the interactable seat to be safe.
            foreach (var seat in go.GetComponentsInChildren<VehicleSeat>())
                Destroy(seat);

            // Runtime weapons: own controller with the VehicleBlaster def.
            var motor = go.GetComponent<FlyerMotor>();
            var energy = go.GetComponent<EnergyPool>();
            var weapons = go.GetComponent<WeaponController>();
            if (weapons == null) weapons = go.AddComponent<WeaponController>();
            var muzzle = go.transform.Find("MuzzleL");
            if (muzzle != null) weapons.muzzle = muzzle;
            System.Func<Vector3> velocitySupplier = null;
            if (motor != null) velocitySupplier = () => motor.Velocity;
            weapons.Initialize(go, Team.Beta, velocitySupplier, energy, null);
            var blaster = Resources.Load<WeaponDefinition>(
                TarsiegePaths.WeaponDir + "VehicleBlaster");
            if (blaster != null)
                weapons.SetLoadout(new List<WeaponDefinition> { blaster });

            var ai = go.AddComponent<FlyerAI>();
            ai.patrolPoints = route;
            ai.despawnAfter = lifetime;
            // Stagger waypoints so the pair doesn't stack.
            if (route.Length > 1 && index == 1) ai.patrolPoints = Rotate(route, 2);
            return go;
        }

        static Vector3[] Rotate(Vector3[] route, int offset)
        {
            var r = new Vector3[route.Length];
            for (int i = 0; i < route.Length; i++)
                r[i] = route[(i + offset) % route.Length];
            return r;
        }
    }
}
