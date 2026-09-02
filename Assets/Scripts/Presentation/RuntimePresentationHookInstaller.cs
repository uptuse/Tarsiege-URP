using Unity.Cinemachine;
using UnityEngine;
using System.Collections.Generic;

namespace Tarsiege
{
    static class RuntimePresentationHookInstaller
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            RuntimePresentationHooks.SanitizeOfflineBot = SanitizeOfflineBot;
            RuntimePresentationHooks.GroundPoundImpulse = GroundPoundImpulse;
            RuntimePresentationHooks.VehicleSeatCamera = SetVehicleSeatCamera;
            RuntimePresentationHooks.PoweredObjectAudio = SetPoweredObjectAudio;
            RuntimePresentationHooks.BaseAlarmAudio = SetBaseAlarmAudio;
            RuntimePresentationHooks.CombatMusic = SetCombatMusic;
            RuntimePresentationHooks.WeaponAudio = PlayWeaponAudio;
            RuntimePresentationHooks.WeaponFireFeedback = PlayWeaponFireFeedback;
        }

        static void SanitizeOfflineBot(GameObject bot)
        {
            DestroyAll<CameraDirector>(bot);
            DestroyAll<CameraModeController>(bot);
            DestroyAll<CinemachineCamera>(bot);

            // A bot never looks through its own eyes. Its first-person rig — arms,
            // viewmodels, weapon light rig, both animation-rigging solvers — otherwise
            // renders and evaluates for every bot on the field: 72 renderers / 1.1M
            // vertices each, measured 2026-09-02 as a third of the sandbox frame.
            foreach (Transform t in bot.GetComponentsInChildren<Transform>(true))
                if (t.name == "FirstPersonRig")
                {
                    t.gameObject.SetActive(false);
                    break;
                }

            // The visible body still costs ~170 renderers with LODs only on the armor
            // skin. Small greebles' shadows are sub-pixel at any range a shadow map
            // resolves, and a body past half a kilometre is a couple of pixels.
            Transform body = bot.transform.Find("ThirdPersonBody");
            if (body != null)
            {
                foreach (Renderer r in body.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is SkinnedMeshRenderer) continue; // armor keeps its silhouette shadow
                    if (r.bounds.size.sqrMagnitude < 0.25f)
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                DistantAvatarBodyCuller culler = bot.GetComponent<DistantAvatarBodyCuller>();
                if (culler == null) culler = bot.AddComponent<DistantAvatarBodyCuller>();
                culler.Bind(body.gameObject);
            }
        }

        static void GroundPoundImpulse(PlayerMotor motor, Vector3 velocity)
        {
            if (motor == null) return;
            CinemachineImpulseSource source =
                motor.GetComponentInChildren<CinemachineImpulseSource>(true);
            source?.GenerateImpulseWithVelocity(velocity);
        }

        static void SetVehicleSeatCamera(VehicleSeat seat, PlayerAvatar avatar, bool entering)
        {
            CameraDirector director = avatar != null
                ? avatar.GetComponentInChildren<CameraDirector>(true)
                : Object.FindAnyObjectByType<CameraDirector>();
            if (director == null) return;
            if (!entering)
            {
                director.ExitVehicleCamera();
                return;
            }
            CinemachineCamera camera = seat != null
                ? seat.seatCamera as CinemachineCamera
                : null;
            if (camera == null && seat != null)
                camera = seat.GetComponentInChildren<CinemachineCamera>(true);
            if (camera != null) director.EnterVehicleCamera(camera);
        }

        static readonly Dictionary<BaseAlarmSystem, AudioSource> AlarmSources =
            new Dictionary<BaseAlarmSystem, AudioSource>();

        static void SetPoweredObjectAudio(PoweredObject powered, bool enabled)
        {
            AudioSource hum = powered != null ? powered.hum as AudioSource : null;
            if (hum == null) return;
            if (enabled && !hum.isPlaying) hum.Play();
            else if (!enabled && hum.isPlaying) hum.Stop();
        }

        static void SetBaseAlarmAudio(BaseAlarmSystem alarm, bool enabled)
        {
            if (alarm == null) return;
            if (!AlarmSources.TryGetValue(alarm, out AudioSource source) || source == null)
            {
                if (!enabled || !(alarm.klaxonClip is AudioClip clip)) return;
                var go = new GameObject("BetaKlaxon");
                go.transform.position = alarm.PresentationAudioPosition;
                source = go.AddComponent<AudioSource>();
                source.clip = clip;
                source.loop = true;
                source.spatialBlend = 1f;
                source.maxDistance = 600f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.volume = 0.9f;
                SoundMixer.Register(source, SoundBucket.Sfx);
                AlarmSources[alarm] = source;
            }
            if (enabled) source.Play(); else source.Stop();
        }

        static void SetCombatMusic(float seconds) =>
            Object.FindAnyObjectByType<MusicDirector>()?.SetCombat(seconds);

        // Presentation-only randomness; never touches sim state.
        static readonly System.Random ShotRng = new System.Random(9241);

        static void PlayWeaponAudio(WeaponController controller, WeaponDefinition definition)
        {
            if (controller == null || definition == null) return;
            AudioClip clip = definition.fireSound as AudioClip;
            var variants = definition.fireSoundVariants;
            if (variants != null && variants.Length > 0)
                clip = variants[ShotRng.Next(variants.Length)] as AudioClip ?? clip;
            if (clip == null) return;
            var source = controller.GetComponent<AudioSource>();
            if (source == null) return;
            // ±4% pitch per shot: the cheap half of what stops rapid fire reading as
            // one looped sample (the other half is the variant pool above). The pitch
            // rides the shared source, shifting any still-ringing tail with it —
            // acceptable, and it reads as mechanical character rather than a bug.
            source.pitch = 1f + ((float)ShotRng.NextDouble() * 2f - 1f) * 0.04f;
            source.PlayOneShot(clip);
        }

        static void PlayWeaponFireFeedback(
            WeaponController controller, WeaponDefinition definition)
        {
            if (controller == null || definition == null) return;
            WeaponShotFeedback feedback = controller.GetComponent<WeaponShotFeedback>();
            if (feedback == null) feedback = controller.gameObject.AddComponent<WeaponShotFeedback>();
            feedback.Play(definition);
        }

        static void DestroyAll<T>(GameObject root) where T : Component
        {
            if (root == null) return;
            foreach (T component in root.GetComponentsInChildren<T>(true))
                if (component != null) Object.Destroy(component);
        }
    }
}
