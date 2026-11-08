using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>Resolved geometry for one position beyond the square world boundary.</summary>
    public readonly struct WorldBoundaryContact
    {
        public readonly Vector3 CorrectedPosition;
        public readonly Vector3 HitPosition;
        public readonly Vector3 InwardNormal;
        public readonly float Penetration;

        public WorldBoundaryContact(
            Vector3 correctedPosition,
            Vector3 hitPosition,
            Vector3 inwardNormal,
            float penetration)
        {
            CorrectedPosition = correctedPosition;
            HitPosition = hitPosition;
            InwardNormal = inwardNormal;
            Penetration = penetration;
        }
    }

    /// <summary>
    /// A tunnel-proof world boundary with a short, controlled elastic penetration.
    /// Authoritative/predicted motors are allowed to press into the field before being
    /// reflected; disabled remote proxies are observed presentation-only so every client
    /// can reconstruct the same impact cue from movement snapshots without protocol bytes.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WorldBoundaryForceField : MonoBehaviour
    {
        static readonly int HitPositionId = Shader.PropertyToID("_HitPosition");
        static readonly int HitNormalId = Shader.PropertyToID("_HitNormal");
        static readonly int HitTimeId = Shader.PropertyToID("_HitTime");
        static readonly int HitDurationId = Shader.PropertyToID("_HitDuration");
        static readonly int ImpactStrengthId = Shader.PropertyToID("_ImpactStrength");
        static readonly int PatchModeId = Shader.PropertyToID("_PatchMode");
        static readonly int IdleAlphaId = Shader.PropertyToID("_IdleAlpha");

        [Header("Playable bounds")]
        public Vector2 center = new Vector2(2048f, 2048f);
        public float minimumCoordinate = 596f;
        public float maximumCoordinate = 3500f;
        [Min(0.05f)] public float correctionSkin = 1f;

        [Header("Rubber-band rebound")]
        [Tooltip("Maximum distance a player may press through the plane before it snaps back.")]
        [Min(0.25f)] public float maximumPenetration = 9f;
        [Tooltip("Time fail-safe for low-speed contacts that never reach maximum penetration.")]
        [Min(0.02f)] public float maximumStretchSeconds = 0.14f;
        [Range(0f, 1.5f)] public float restitution = 0.82f;
        [Min(0f)] public float minimumReturnSpeed = 32f;

        [Header("Hit feedback")]
        [Min(0.05f)] public float hitDuration = 1.1f;
        [Min(0f)] public float impactLightIntensity = 7.5f;
        [Min(1f)] public float remoteCueProximity = 20f;
        public Renderer fieldRenderer;
        public Renderer[] impactPatchRenderers = Array.Empty<Renderer>();
        public Light impactLight;

        sealed class EntryState
        {
            public float EnteredAt;
        }

        sealed class ProxyState
        {
            public bool Initialized;
            public bool WasOutside;
            public Vector3 LastVelocity;
            public float LastCueAt = -1000f;
        }

        struct PatchState
        {
            public Renderer Renderer;
            public float EndsAt;
        }

        readonly Dictionary<PlayerMotor, EntryState> _entries =
            new Dictionary<PlayerMotor, EntryState>();
        readonly Dictionary<PlayerMotor, ProxyState> _proxyStates =
            new Dictionary<PlayerMotor, ProxyState>();
        readonly List<PlayerMotor> _staleMotors = new List<PlayerMotor>();

        PlayerMotor[] _motors = Array.Empty<PlayerMotor>();
        PatchState[] _patches = Array.Empty<PatchState>();
        MaterialPropertyBlock _fieldBlock;
        float _nextMotorRefresh;
        float _lastHitTime = -1000f;

        void Awake()
        {
            if (fieldRenderer == null)
            {
                foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
                    if (candidate.name == "ForceFieldSurface")
                    {
                        fieldRenderer = candidate;
                        break;
                    }
            }

            if (impactPatchRenderers == null || impactPatchRenderers.Length == 0)
            {
                var found = new List<Renderer>();
                foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
                    if (candidate.name.StartsWith("RubberNetPatch_", StringComparison.Ordinal))
                        found.Add(candidate);
                found.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                impactPatchRenderers = found.ToArray();
            }

            if (impactLight == null)
                impactLight = GetComponentInChildren<Light>(true);

            _fieldBlock = new MaterialPropertyBlock();
            _patches = new PatchState[impactPatchRenderers.Length];
            for (int i = 0; i < impactPatchRenderers.Length; i++)
            {
                Renderer patch = impactPatchRenderers[i];
                _patches[i] = new PatchState { Renderer = patch, EndsAt = -1000f };
                if (patch != null) patch.enabled = false;
            }

            ApplyImpactProperties(
                fieldRenderer,
                new Vector3(center.x, 0f, center.y),
                Vector3.forward,
                -1000f,
                0f,
                patchMode: false,
                _fieldBlock);
            RefreshMotors();
        }

        void OnEnable() => _nextMotorRefresh = 0f;

        void LateUpdate()
        {
            if (Time.unscaledTime >= _nextMotorRefresh)
                RefreshMotors();

            for (int i = 0; i < _motors.Length; i++)
            {
                PlayerMotor motor = _motors[i];
                if (motor == null) continue;

                if (motor.isActiveAndEnabled)
                    ResolveSimulatedMotor(motor);
                else if (motor.gameObject.activeInHierarchy)
                    ObserveRemoteProxy(motor);
            }

            UpdateFeedback();
        }

        void RefreshMotors()
        {
            _motors = FindObjectsByType<PlayerMotor>(FindObjectsInactive.Exclude);
            PruneDestroyedMotorState();
            _nextMotorRefresh = Time.unscaledTime + 0.5f;
        }

        void PruneDestroyedMotorState()
        {
            _staleMotors.Clear();
            foreach (KeyValuePair<PlayerMotor, EntryState> pair in _entries)
                if (pair.Key == null) _staleMotors.Add(pair.Key);
            for (int i = 0; i < _staleMotors.Count; i++)
                _entries.Remove(_staleMotors[i]);

            _staleMotors.Clear();
            foreach (KeyValuePair<PlayerMotor, ProxyState> pair in _proxyStates)
                if (pair.Key == null) _staleMotors.Add(pair.Key);
            for (int i = 0; i < _staleMotors.Count; i++)
                _proxyStates.Remove(_staleMotors[i]);
            _staleMotors.Clear();
        }

        void ResolveSimulatedMotor(PlayerMotor motor)
        {
            Vector3 position = motor.transform.position;
            if (!TryGetContact(
                    position,
                    minimumCoordinate,
                    maximumCoordinate,
                    correctionSkin,
                    out WorldBoundaryContact contact))
            {
                _entries.Remove(motor);
                return;
            }

            if (!_entries.TryGetValue(motor, out EntryState entry))
            {
                entry = new EntryState { EnteredAt = Time.time };
                _entries.Add(motor, entry);

                Vector3 outward = -contact.InwardNormal;
                float outwardSpeed = Mathf.Max(0f, Vector3.Dot(motor.Velocity, outward));
                float strength = ImpactStrength(outwardSpeed);
                TriggerImpact(contact.HitPosition, outward, strength);
            }

            float elapsed = Time.time - entry.EnteredAt;
            if (!ShouldBounce(
                    contact.Penetration,
                    elapsed,
                    maximumPenetration,
                    maximumStretchSeconds))
                return;

            Vector3 velocity = ReflectVelocity(
                motor.Velocity,
                contact.InwardNormal,
                restitution,
                minimumReturnSpeed);
            motor.Teleport(contact.CorrectedPosition, velocity, true);
            _entries.Remove(motor);
        }

        void ObserveRemoteProxy(PlayerMotor motor)
        {
            if (!_proxyStates.TryGetValue(motor, out ProxyState state))
            {
                state = new ProxyState();
                _proxyStates.Add(motor, state);
            }

            Vector3 position = motor.transform.position;
            Vector3 velocity = motor.Velocity;
            bool outside = TryGetContact(
                position,
                minimumCoordinate,
                maximumCoordinate,
                correctionSkin,
                out WorldBoundaryContact contact);

            if (outside)
            {
                Vector3 outward = -contact.InwardNormal;
                float outwardSpeed = Mathf.Max(
                    Vector3.Dot(velocity, outward),
                    Vector3.Dot(state.LastVelocity, outward));
                if (!state.WasOutside &&
                    outwardSpeed > 8f &&
                    Time.time - state.LastCueAt > 0.35f)
                {
                    TriggerImpact(contact.HitPosition, outward, ImpactStrength(outwardSpeed));
                    state.LastCueAt = Time.time;
                }
            }
            else if (state.Initialized &&
                     TryGetNearestBoundary(
                         position,
                         minimumCoordinate,
                         maximumCoordinate,
                         out Vector3 hitPosition,
                         out Vector3 outwardNormal,
                         out float distanceInside) &&
                     distanceInside <= remoteCueProximity)
            {
                float before = Vector3.Dot(state.LastVelocity, outwardNormal);
                float after = Vector3.Dot(velocity, outwardNormal);
                if (before > 12f &&
                    after < -12f &&
                    Time.time - state.LastCueAt > 0.35f)
                {
                    TriggerImpact(
                        hitPosition,
                        outwardNormal,
                        ImpactStrength(Mathf.Max(before, -after)));
                    state.LastCueAt = Time.time;
                }
            }

            state.WasOutside = outside;
            state.LastVelocity = velocity;
            state.Initialized = true;
        }

        void TriggerImpact(Vector3 worldPosition, Vector3 outwardNormal, float strength)
        {
#if !UNITY_SERVER
            _lastHitTime = Time.time;
            ApplyImpactProperties(
                fieldRenderer,
                worldPosition,
                outwardNormal,
                _lastHitTime,
                strength,
                patchMode: false,
                _fieldBlock);

            int patchIndex = SelectPatch();
            if (patchIndex >= 0)
            {
                PatchState patchState = _patches[patchIndex];
                Renderer patch = patchState.Renderer;
                Transform patchTransform = patch.transform;
                patchTransform.SetPositionAndRotation(
                    worldPosition + outwardNormal * 0.04f,
                    Quaternion.LookRotation(outwardNormal, Vector3.up));

                var block = new MaterialPropertyBlock();
                ApplyImpactProperties(
                    patch,
                    worldPosition,
                    outwardNormal,
                    _lastHitTime,
                    strength,
                    patchMode: true,
                    block);
                patch.enabled = true;
                patchState.EndsAt = _lastHitTime + hitDuration;
                _patches[patchIndex] = patchState;
            }

            if (impactLight != null)
            {
                impactLight.transform.position = worldPosition + outwardNormal * 1.5f;
                impactLight.enabled = true;
                impactLight.intensity = impactLightIntensity * Mathf.Lerp(0.65f, 1f, strength);
            }
#endif
        }

        int SelectPatch()
        {
            int oldestIndex = -1;
            float oldestEnd = float.PositiveInfinity;
            for (int i = 0; i < _patches.Length; i++)
            {
                Renderer renderer = _patches[i].Renderer;
                if (renderer == null) continue;
                if (!renderer.enabled) return i;
                if (_patches[i].EndsAt < oldestEnd)
                {
                    oldestEnd = _patches[i].EndsAt;
                    oldestIndex = i;
                }
            }
            return oldestIndex;
        }

        void UpdateFeedback()
        {
#if !UNITY_SERVER
            float now = Time.time;
            for (int i = 0; i < _patches.Length; i++)
            {
                PatchState state = _patches[i];
                if (state.Renderer != null && state.Renderer.enabled && now >= state.EndsAt)
                    state.Renderer.enabled = false;
            }

            if (impactLight != null)
            {
                float age = now - _lastHitTime;
                float fade = age >= 0f
                    ? 1f - Mathf.Clamp01(age / Mathf.Max(hitDuration, 0.05f))
                    : 0f;
                impactLight.intensity = impactLightIntensity * fade * fade;
                impactLight.enabled = fade > 0.001f;
            }
#endif
        }

        void ApplyImpactProperties(
            Renderer renderer,
            Vector3 position,
            Vector3 outwardNormal,
            float hitTime,
            float strength,
            bool patchMode,
            MaterialPropertyBlock block)
        {
            if (renderer == null) return;
            renderer.GetPropertyBlock(block);
            block.SetVector(HitPositionId, position);
            block.SetVector(HitNormalId, outwardNormal);
            block.SetFloat(HitTimeId, hitTime);
            block.SetFloat(HitDurationId, hitDuration);
            block.SetFloat(ImpactStrengthId, strength);
            block.SetFloat(PatchModeId, patchMode ? 1f : 0f);
            if (patchMode) block.SetFloat(IdleAlphaId, 0f);
            renderer.SetPropertyBlock(block);
        }

        static float ImpactStrength(float outwardSpeed) =>
            Mathf.Lerp(0.38f, 1f, Mathf.InverseLerp(12f, 125f, outwardSpeed));

        public static bool ShouldBounce(
            float penetration,
            float elapsed,
            float maximumPenetration,
            float maximumStretchSeconds) =>
            penetration >= Mathf.Max(0.01f, maximumPenetration) ||
            elapsed >= Mathf.Max(0.01f, maximumStretchSeconds);

        public static Vector3 ReflectVelocity(
            Vector3 velocity,
            Vector3 inwardNormal,
            float restitution,
            float minimumReturnSpeed)
        {
            Vector3 inward = inwardNormal.normalized;
            Vector3 outward = -inward;
            float outwardSpeed = Vector3.Dot(velocity, outward);
            if (outwardSpeed > 0f)
                velocity -= outward * ((1f + Mathf.Max(0f, restitution)) * outwardSpeed);

            float returnSpeed = Vector3.Dot(velocity, inward);
            if (returnSpeed < minimumReturnSpeed)
                velocity += inward * (minimumReturnSpeed - returnSpeed);
            return velocity;
        }

        public static bool TryGetContact(
            Vector3 position,
            float minimum,
            float maximum,
            float skin,
            out WorldBoundaryContact contact)
        {
            float overMinX = Mathf.Max(0f, minimum - position.x);
            float overMaxX = Mathf.Max(0f, position.x - maximum);
            float overMinZ = Mathf.Max(0f, minimum - position.z);
            float overMaxZ = Mathf.Max(0f, position.z - maximum);
            if (overMinX <= 0f && overMaxX <= 0f && overMinZ <= 0f && overMaxZ <= 0f)
            {
                contact = default;
                return false;
            }

            Vector3 corrected = position;
            Vector3 inward = Vector3.zero;
            float overX = Mathf.Max(overMinX, overMaxX);
            float overZ = Mathf.Max(overMinZ, overMaxZ);

            if (overMinX > 0f)
            {
                corrected.x = minimum + skin;
                inward.x = 1f;
            }
            else if (overMaxX > 0f)
            {
                corrected.x = maximum - skin;
                inward.x = -1f;
            }

            if (overMinZ > 0f)
            {
                corrected.z = minimum + skin;
                inward.z = 1f;
            }
            else if (overMaxZ > 0f)
            {
                corrected.z = maximum - skin;
                inward.z = -1f;
            }

            inward.Normalize();
            Vector3 hit = position;
            hit.x = Mathf.Clamp(position.x, minimum, maximum);
            hit.z = Mathf.Clamp(position.z, minimum, maximum);
            contact = new WorldBoundaryContact(
                corrected,
                hit,
                inward,
                Mathf.Sqrt(overX * overX + overZ * overZ));
            return true;
        }

        public static bool TryGetNearestBoundary(
            Vector3 position,
            float minimum,
            float maximum,
            out Vector3 hitPosition,
            out Vector3 outwardNormal,
            out float distanceInside)
        {
            if (position.x < minimum || position.x > maximum ||
                position.z < minimum || position.z > maximum)
            {
                hitPosition = default;
                outwardNormal = default;
                distanceInside = 0f;
                return false;
            }

            float left = position.x - minimum;
            float right = maximum - position.x;
            float south = position.z - minimum;
            float north = maximum - position.z;
            distanceInside = Mathf.Min(Mathf.Min(left, right), Mathf.Min(south, north));
            hitPosition = position;

            if (distanceInside == left)
            {
                hitPosition.x = minimum;
                outwardNormal = Vector3.left;
            }
            else if (distanceInside == right)
            {
                hitPosition.x = maximum;
                outwardNormal = Vector3.right;
            }
            else if (distanceInside == south)
            {
                hitPosition.z = minimum;
                outwardNormal = Vector3.back;
            }
            else
            {
                hitPosition.z = maximum;
                outwardNormal = Vector3.forward;
            }
            return true;
        }

        void OnDrawGizmosSelected()
        {
            float size = maximumCoordinate - minimumCoordinate;
            float middle = (maximumCoordinate + minimumCoordinate) * 0.5f;
            Gizmos.color = new Color(0.12f, 0.8f, 1f, 0.7f);
            Gizmos.DrawWireCube(
                new Vector3(middle, 300f, middle),
                new Vector3(size, 800f, size));
        }
    }
}
