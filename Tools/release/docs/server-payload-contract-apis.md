# Dedicated-server presentation split: exact core contracts

This is the implementation contract for the seven compile retargets and eight
core-contract extractions. All declarations below are owned by `Tarsiege.Runtime`
unless explicitly stated otherwise. Presentation implementations live in
`Tarsiege.Presentation` (`!UNITY_SERVER`) and may reference Runtime; no API permits the
reverse assembly edge.

## Shared rules

- Event payloads are immutable value types. Unity object references appear only where
  the client must act on an already-created runtime object; no Cinemachine, URP, audio,
  renderer-feature, or Presentation type crosses a core signature.
- Every instance event subscriber pairs `OnEnable` with `OnDisable`. Every static hook
  or event has a `SubsystemRegistration` reset so disabled domain reload cannot retain a
  destroyed presenter.
- Interface discovery uses `GetComponentsInChildren<MonoBehaviour>(true)` plus an `is`
  check. Unity does not serialize interface fields, and a serialized `MonoBehaviour`
  proxy would allow an invalid component assignment.
- Presentation calls are optional and null-safe. Their absence on a dedicated server
  cannot change authoritative state, timing, damage, input admission, or lifecycle.

## Seven core retargets

### RETARGET-01 — PlayerAvatar camera-mode read model

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Movement/IAvatarViewModeState.cs`.

```csharp
namespace Tarsiege
{
    public interface IAvatarViewModeState
    {
        bool IsThirdPerson { get; }
    }
}
```

`CameraModeController` implements the interface after moving to Presentation.
`PlayerAvatar.Awake` discovers one implementation on its own hierarchy and stores only
`IAvatarViewModeState`; `PlayerAvatar.IsThirdPerson` becomes
`_viewMode != null && _viewMode.IsThirdPerson`. There is no subscription. A missing
presenter means first-person/false and cannot affect simulation.

### RETARGET-02 — persisted visual-quality value

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Presentation/VisualQualityTier.cs`.

```csharp
namespace Tarsiege
{
    public enum VisualQualityTier : byte
    {
        Performance = 0,
        High = 1,
        Showcase = 2,
    }
}
```

Move the existing enum out of `VisualQualityProfile.cs` without changing numeric values.
`SettingsData.visualQuality`, `SettingsStore.Clamp`, `SettingsScreen`,
`VisualQualityController`, and `AutoQualityProbe` keep the same value contract. There is
no lifecycle. Explicit values preserve existing JSON and serialized profile data.

### RETARGET-03 — DemoDirector sky pressure

Owner: existing `Tarsiege.Runtime` file
`Assets/Scripts/Runtime/Sandbox/Features/SkyHook.cs`.

```csharp
public interface ISkyDirector
{
    float StormWeight01 { get; set; }
    void SetTimeOfDaySpeed(float degreesPerMinute);
    void TriggerMeteorShower(float durationSeconds);
}
```

`DemoDirector` removes its concrete `SkyDirector` field. In `UpdatePressure`, it resolves
`ISkyDirector sky = SkyHook.Director` for that frame, captures/reads `StormWeight01`, and
writes the `Mathf.MoveTowards` result through the interface. Resolving per update is
intentional: `SkyDirector.OnEnable` may register after `DemoDirector.Start`, and scene
reload may replace it. `SkyDirector.OnEnable` assigns the hook; `OnDisable` clears it only
when `ReferenceEquals(SkyHook.Director, this)`.

### RETARGET-04 — DemoDirector combat-music request

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Presentation/MusicHook.cs`.

```csharp
namespace Tarsiege
{
    public interface IMusicPresentation
    {
        void HoldCombat(float seconds);
    }

    public static class MusicHook
    {
        public static IMusicPresentation Director { get; private set; }
        public static void Register(IMusicPresentation director);
        public static void Unregister(IMusicPresentation director);
    }
}
```

`Register` rejects null and replaces the current optional presenter; `Unregister` clears
only the same instance. A `SubsystemRegistration` method sets `Director = null`.
`MusicDirector` implements the interface by forwarding `HoldCombat(seconds)` to its
current `SetCombat(seconds)` behavior, registers in `OnEnable`, and unregisters in
`OnDisable`. `DemoDirector.UpdatePressure` replaces
`FindAnyObjectByType<MusicDirector>()?.SetCombat(4f)` with
`MusicHook.Director?.HoldCombat(4f)`.

### RETARGET-05 — photo-mode input suppression

No new type. `PingSystem.Update` replaces `PhotoMode.Active` with:

```csharp
if (MenuLayer.IsOpen(MenuLayerId.PhotoMode)) return;
```

`MenuLayer` and `MenuLayerId` remain Runtime-owned. `PhotoMode` continues to call
`MenuLayer.Set(MenuLayerId.PhotoMode, active)` on open/close and must clear the bit from
`OnDisable`/`OnDestroy`. This is a per-frame value query with no subscription.

### RETARGET-06 — meteor presentation feedback

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Presentation/PresentationFeedbackEvents.cs`.

```csharp
using System;
using UnityEngine;

namespace Tarsiege
{
    public readonly struct MeteorImpactPresentationCue
    {
        public readonly Vector3 Position;
        public readonly float Strength01;

        public MeteorImpactPresentationCue(Vector3 position, float strength01)
        {
            Position = position;
            Strength01 = Mathf.Clamp01(strength01);
        }
    }

    public static class PresentationFeedbackEvents
    {
        public static event Action<MeteorImpactPresentationCue> MeteorImpact;
        public static void RaiseMeteorImpact(MeteorImpactPresentationCue cue) =>
            MeteorImpact?.Invoke(cue);
    }
}
```

The declaring class resets `MeteorImpact = null` at `SubsystemRegistration`.
`MeteorShowerEvent.Impact` performs authoritative `Explosion.Apply` first, then raises a
cue with the impact point and `0.12f`. Direct `FxUtil.Spawn` and
`SkiFlowFeedback.Instance` calls leave Runtime; the Presentation subscriber spawns
`FX_Explosion_M` and calls `SkiFlowFeedback.Kick(cue.Strength01)`. It subscribes in
`OnEnable` and unsubscribes in `OnDisable`.

### RETARGET-07 — UI sound sink

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/UI/IUiSfxSink.cs` (the facade remains in `UiSfx.cs`).

```csharp
namespace Tarsiege
{
    public enum UiSfxCue : byte { Click = 0, Confirm = 1 }

    public interface IUiSfxSink
    {
        void Play(UiSfxCue cue);
    }
}
```

`UiSfx` stores `IUiSfxSink`, exposes `Bind(IUiSfxSink)` and
`Unbind(IUiSfxSink)`, and implements `Click`/`Confirm` by calling `Play` with the enum.
It resets the sink at `SubsystemRegistration`; `Unbind` clears only the same instance.
Moved `UiSfxSource` implements the sink, binds in `OnEnable`, unbinds and unregisters its
AudioSource in `OnDisable`, and switches the cue to the correct clip. No Runtime source
names `UiSfxSource` afterward.

## Eight core-contract extractions

### EXTRACT-01 — offline bot presentation sanitation

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/AI/IBotPresentationSanitizer.cs`.

```csharp
namespace Tarsiege
{
    public interface IBotPresentationSanitizer
    {
        void PrepareForOfflineBot();
    }
}
```

Immediately after `OfflineBotDirector.SpawnBot` instantiates the player prefab, it finds
all child MonoBehaviours implementing the interface and invokes each once. The moved
`OfflineBotPresentationSanitizer` disables/removes input, camera, viewmodel, listener,
and local-only renderer organs. Runtime deletes every concrete
`CameraDirector`/`CameraModeController`/`CinemachineCamera` reference. There is no
retained subscription; the operation is idempotent so multiple adapters are safe.

### EXTRACT-02 — powered-object presentation

Owner: existing `Tarsiege.Runtime` `PoweredObject` API.

```csharp
public bool IsPowered { get; private set; }
public event Action<bool> PowerStateChanged;
```

`PoweredObject` retains team resolution, `PowerNetwork` subscription, state computation,
and the event. It removes `Light`, `Renderer`, `MaterialPropertyBlock`, shader, emission,
and `AudioSource` fields/operations. `PoweredObjectPresentation` resolves its sibling in
`Awake`, subscribes in `OnEnable`, immediately applies `IsPowered`, and unsubscribes in
`OnDisable`. The immediate apply covers re-enable after the core event already fired.
Before removing `PoweredObject.hum`, a Unity Editor migration adds the sibling presenter
and copies the exact serialized AudioSource reference; it verifies equality on every
prefab/scene instance before clearing the core field.

### EXTRACT-03 — ground-pound cue

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Movement/GroundPoundPresentationCue.cs` and `PlayerMotor`.

```csharp
public readonly struct GroundPoundPresentationCue
{
    public readonly Vector3 Position;
    public readonly float Strength01;
    public readonly float EffectScale;
    public readonly Vector3 CameraImpulseVelocity;
}

public event Action<GroundPoundPresentationCue> GroundPoundPresented;
```

The constructor clamps `Strength01`, clamps `EffectScale` nonnegative, and copies the
values. In the existing heavy-impact branch, `PlayerMotor` completes
`Explosion.Apply`, computes the existing `t`, `fxScale`, and upward impulse, then raises
one cue. It removes `FxUtil.Spawn`, `CinemachineImpulseSource`, lookup, and generation.
`GroundPoundImpulsePresenter` resolves the parent motor in `Awake`, subscribes in
`OnEnable`, unsubscribes in `OnDisable`, spawns `FX_GroundPound`, applies scale, and
generates the Cinemachine impulse.

### EXTRACT-04 — companion-drone spawn/despawn cues

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Sandbox/Features/CompanionDronePresentationCue.cs` and
`CompanionDroneManager`.

```csharp
public readonly struct CompanionDronePresentationCue
{
    public readonly GameObject Body;
    public readonly bool IsFallbackBody;
    public readonly int SkinIndex;
}

public event Action<CompanionDronePresentationCue> DroneSpawned;
public event Action<GameObject> DroneDespawning;
```

After body creation, `CompanionDrone.Initialize`, and authoritative mode selection, the
manager raises `DroneSpawned` with the live body, whether the fallback was used, and the
unlocked skin index (zero means default). Before an explicit dismiss destroys the body,
it raises `DroneDespawning`. Natural destruction needs no manager event because a body
presenter unregisters/stops audio from its own `OnDisable`. The manager removes
`AudioClip`, `AudioSource`, `SoundMixer`, renderer skin mutation, and concrete
`PhotoMode` access; modal input suppression uses Runtime `MenuLayer` state.
`CompanionDronePresentation` subscribes to the manager in `OnEnable`, unsubscribes in
`OnDisable`, owns the hum clip, attaches/configures fallback audio, and applies the skin.
Before removing `CompanionDroneManager.humClip`, a Unity Editor migration copies that
serialized clip into the colocated presentation coordinator and verifies the scene
reference. This is a field migration, unlike the GUID-preserving script moves.

### EXTRACT-05 — base-alarm presentation state

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Sandbox/Features/Events/BaseAlarmPresentationState.cs` and
`BaseAlarmSystem`.

```csharp
public readonly struct BaseAlarmPresentationState
{
    public readonly bool Active;
    public readonly Vector3 WorldPosition;
    public readonly int EscalationLevel;
}

public BaseAlarmPresentationState CurrentPresentationState { get; }
public event Action<BaseAlarmPresentationState> PresentationStateChanged;
```

`CurrentPresentationState` derives from `AlarmActive`, the resolved/fallback Beta center
plus the existing eight-metre height, and `EscalationLevel`. `StartAlarm` raises active
state after buffs; `EndAlarm` raises inactive state after restoring multipliers;
`SetEscalation` raises again only while active. Runtime removes clip/source/mixer code.
`BaseAlarmPresentation` subscribes in `OnEnable`, immediately applies the current state,
unsubscribes and stops/destroys its owned source in `OnDisable`. Repeated identical state
is idempotent and never restarts an already-playing loop.
Before removing `BaseAlarmSystem.klaxonClip`, a Unity Editor migration copies the exact
serialized clip into `BaseAlarmPresentation` and verifies the reference in the sandbox
scene.

### EXTRACT-06 — vehicle-seat camera gate

Owner: `Tarsiege.Runtime`,
`Assets/Scripts/Runtime/Vehicles/IVehicleSeatPresentationGate.cs`.

```csharp
namespace Tarsiege
{
    public interface IVehicleSeatPresentationGate
    {
        void Enter(PlayerAvatar avatar, UnityEngine.Component seatCamera);
        void Exit(PlayerAvatar avatar);
    }
}
```

`VehicleSeat.seatCamera` keeps its serialized field name and widens from
`CinemachineCamera` to the built-in, server-safe `Component`. The existing serialized
component fileID therefore remains valid; PrefabForge continues assigning the exact same
Cinemachine component without a path or field migration. A
`VehicleSeatPresentationGate` component lives on the seat hierarchy and is
discovered through MonoBehaviours in `Awake` or first `Enter`. `VehicleSeat.Enter` calls
the gate after avatar attachment; `ExitInternal` calls `Exit(avatar)` before clearing the
cached gate. Runtime removes `CameraDirector` and Cinemachine types. Both methods are
idempotent. The presenter caches the selected `CameraDirector`, restores it from
`Exit`, and also restores from its own `OnDisable` so disabling/destroying a vehicle
cannot strand the client camera.

### EXTRACT-07 — weapon-shot presentation event

Owner: existing `Tarsiege.Runtime` `WeaponController` API.

```csharp
public event Action<WeaponDefinition> Fired;
```

Keep this existing event signature because Networking, accolades, animation, viewmodel,
disc mechanics, and presentation already subscribe to it. `WeaponController` removes
its `AudioSource` field/lookup and removes muzzle-flash/audio work from the firing tail.
It retains `_avatar.MarkFired()` and invokes `Fired(definition)` exactly once at the same
successful-shot boundary. `WeaponShotPresenter` and moved `WeaponFeelController`
subscribe in `OnEnable` and unsubscribe in `OnDisable`; the shot presenter resolves the
visible muzzle transform and presentation profile, then owns FX pooling and audio.

### EXTRACT-08 — weapon definition/profile data split

Owner core schema: existing `Tarsiege.Runtime` `WeaponDefinition`. Presentation schema:
moved `Tarsiege.Presentation` `WeaponPresentationProfile`.

```csharp
// WeaponDefinition retains deterministic/gameplay identity and tuning:
public string weaponId;
public string viewmodelId;
public float inheritFactor;

// WeaponPresentationProfile adds client-only authored references:
public string weaponId;
public GameObject muzzleFlashPrefab;
public AudioClip fireSound;
public string muzzleFx;
public string tracerFx;
public float cameraImpulse;
public float viewmodelRecoil;
public float nearMissRadius;
```

Before deleting `WeaponDefinition.muzzleFlashPrefab` and `fireSound`, an Editor migration
copies both references into the profile matched by stable `weaponId`, marks the profile
dirty, saves, and verifies every non-null old value has an equal destination reference.
Runtime never loads the presentation profile. `WeaponShotPresenter` and
`WeaponFeelController` cache profiles by `weaponId`; a missing profile is a silent/no-FX
presentation fallback and does not affect the shot. There is no subscription beyond the
`WeaponController.Fired` lifecycle specified in EXTRACT-07.

## Compile order

Implement RETARGET-01 through RETARGET-07 and the core halves of EXTRACT-01 through
EXTRACT-08 while presentation types still compile in Runtime. Add the Presentation
implementations next and prove a clean compile. Only then execute the GUID-preserving
move order, followed by core asmdef pruning. This order prevents any transient
Runtime-to-Presentation reference and keeps every scene/prefab MonoScript resolvable.
