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

        static void PlayWeaponAudio(WeaponController controller, WeaponDefinition definition)
        {
            if (controller == null || !(definition?.fireSound is AudioClip clip)) return;
            controller.GetComponent<AudioSource>()?.PlayOneShot(clip);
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
