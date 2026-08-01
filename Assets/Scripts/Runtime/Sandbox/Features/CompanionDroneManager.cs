using UnityEngine;
using UnityEngine.InputSystem;

namespace Tarsiege
{
    /// <summary>
    /// Owns the companion drone lifecycle: T summons/dismisses, Y cycles Scout →
    /// Repair → Decoy. Uses the forge-wired Drone prefab (Health 60, TargetableEntity
    /// Deployable/Alpha, hum audio) or a procedural fallback body; death imposes a
    /// 30 s respawn cooldown. Status is mirrored to the HUD drone readout.
    /// </summary>
    public class CompanionDroneManager : MonoBehaviour
    {
        [Tooltip("Forge-wired Drone prefab (PrefabForge 'Drone'). Optional.")]
        public GameObject dronePrefab;
        [Tooltip("Forge-wired hover hum loop (AudioForge 'drone_hum'). Optional.")]
        public AudioClip humClip;
        public float respawnCooldown = 30f;

        CompanionDrone _drone;
        float _cooldownLeft;

        void Awake()
        {
            // Self-heal a lost scene wiring: if the forge left the prefab reference
            // null (or a degraded scene dropped it), load it from Resources so T
            // still summons the real drone; BuildFallbackBody covers a total miss.
            if (dronePrefab == null)
                dronePrefab = Resources.Load<GameObject>(
                    TarsiegePaths.SandboxPrefabDir + "Drone");
        }

        void Update()
        {
            _cooldownLeft = Mathf.Max(0f, _cooldownLeft - Time.deltaTime);

            var kb = Keyboard.current;
            if (kb == null) return;
            if (PhotoMode.Active) return;
            if (UIRouter.Instance != null && UIRouter.Instance.AnyModalOpen) return;
            if (SettingsScreen.Instance != null && SettingsScreen.Instance.IsOpen) return;
            if (CommandMapScreen.Instance != null && CommandMapScreen.Instance.IsOpen) return;

            if (kb.tKey.wasPressedThisFrame) ToggleSummon();
            if (kb.yKey.wasPressedThisFrame && _drone != null) _drone.CycleMode();

            // Rebind after a player respawn so the drone follows the new avatar.
            if (_drone != null && _drone.Owner == null)
            {
                var current = RegistryOf<PlayerAvatar>.Items.Count > 0
                    ? RegistryOf<PlayerAvatar>.Items[0] : null;
                if (current != null)
                    _drone.Initialize(current, FindFirstObjectByType<PingSystem>());
            }

            // Detect death (Health destroyOnDeath destroys the body).
            if (_drone == null && _summoned)
            {
                _summoned = false;
                _cooldownLeft = respawnCooldown;
                GameEvents.Notify("DRONE: destroyed — rebuild in " +
                                  Mathf.RoundToInt(respawnCooldown) + "s");
                UIRouter.Instance?.Hud?.SetDroneStatus(null);
            }
        }

        bool _summoned;

        void ToggleSummon()
        {
            if (_drone != null)
            {
                Destroy(_drone.gameObject);
                _drone = null;
                _summoned = false;
                GameEvents.Notify("DRONE: dismissed");
                UIRouter.Instance?.Hud?.SetDroneStatus(null);
                return;
            }

            if (_cooldownLeft > 0f)
            {
                GameEvents.Notify("DRONE: rebuilding — " +
                                  Mathf.CeilToInt(_cooldownLeft) + "s");
                return;
            }

            var avatar = RegistryOf<PlayerAvatar>.Items.Count > 0
                ? RegistryOf<PlayerAvatar>.Items[0] : null;
            if (avatar == null || avatar.InVehicle) return;

            Vector3 spawn = avatar.transform.position +
                            avatar.transform.rotation * new Vector3(0.8f, 1.9f, -0.9f);
            GameObject body = dronePrefab != null
                ? Instantiate(dronePrefab, spawn, avatar.transform.rotation)
                : BuildFallbackBody(spawn, avatar.transform.rotation);

            _drone = body.GetComponent<CompanionDrone>();
            if (_drone == null) _drone = body.AddComponent<CompanionDrone>();
            _drone.Initialize(avatar, FindFirstObjectByType<PingSystem>());
            _summoned = true;

            ApplyDroneSkin(body);
            GameEvents.Notify("DRONE: online");
            _drone.SetMode(DroneMode.Scout);
        }

        GameObject BuildFallbackBody(Vector3 pos, Quaternion rot)
        {
            var body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "CompanionDrone";
            body.layer = GameLayers.Deployable;
            body.transform.SetPositionAndRotation(pos, rot);
            body.transform.localScale = Vector3.one * 0.5f;

            var health = body.AddComponent<Health>();
            health.maxHealth = 60f;
            health.team = Team.Alpha;
            health.category = HealthCategory.Deployable;
            health.displayName = "Companion Drone";
            health.destroyOnDeath = true;

            var targetable = body.AddComponent<TargetableEntity>();
            targetable.team = Team.Alpha;
            targetable.kind = TargetKind.Deployable;
            targetable.aimOffset = Vector3.zero;

            if (humClip != null)
            {
                var hum = body.AddComponent<AudioSource>();
                hum.clip = humClip;
                hum.loop = true;
                hum.spatialBlend = 1f;
                hum.maxDistance = 40f;
                hum.volume = 0.5f;
                hum.Play();
                SoundMixer.Register(hum, SoundBucket.Sfx);
            }
            return body;
        }

        static void ApplyDroneSkin(GameObject body)
        {
            // L6 unlock: emissive tint via MPB from the persisted profile choice.
            if (!Progression.IsUnlocked(UnlockId.DroneSkins,
                    Progression.Level(ProfileStore.Current.xp))) return;
            int skin = ProfileStore.Current.droneSkinIndex;
            if (skin <= 0) return;

            Color tint = skin == 1 ? new Color(1f, 0.5f, 0.1f) : new Color(0.7f, 0.3f, 1f);
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_EmissionColor", tint * 3f);
            mpb.SetColor("_BaseColor", tint);
            foreach (var r in body.GetComponentsInChildren<Renderer>())
                if (!(r is LineRenderer)) r.SetPropertyBlock(mpb);
        }
    }
}
