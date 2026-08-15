using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Character-side presentation for the jetpack ground throw.
    ///
    /// The Animator action lives on a masked top layer, so locomotion, skiing,
    /// jetting and diving continue to own the root and legs. This component
    /// synchronizes that gesture with JetpackVisualController's procedural
    /// launch sequence and temporarily releases the weapon-hand IK.
    /// </summary>
    [DefaultExecutionOrder(160)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(JetpackVisualController))]
    public sealed class JetpackThrowAction : MonoBehaviour
    {
        public const string TriggerName = "JetpackThrow";
        public const float AuthoredDuration = 0.86f;

        [Header("Timing")]
        [SerializeField, Min(0.1f)] float duration = AuthoredDuration;
        [SerializeField, Range(0f, 1f)] float gripPhase = 0.24f;
        [SerializeField, Range(0f, 1f)] float releasePhase = 0.53f;
        [SerializeField, Range(0f, 1f)] float recoilPhase = 0.72f;

        JetpackVisualController _jetpack;
        PlayerAnimationDriver _animation;
        ViewmodelController _viewmodels;
        Coroutine _routine;
        JetpackThrowIKDriver _ikDriver;

        bool _subscribed;
        // Whether the in-flight gesture owns the first-person arms. False on the
        // ski-launch path so the player's own viewmodel is never hidden.
        bool _firstPersonGesture = true;
        readonly List<GameObject> _suppressedIk = new List<GameObject>();

        static readonly int TriggerHash = Animator.StringToHash(TriggerName);

        public bool IsPlaying { get; private set; }
        public float Progress01 { get; private set; }
        public float Duration => duration;
        public Transform JetpackRoot => _jetpack != null ? _jetpack.ThirdPersonJetpackRoot : null;


        public event Action Started;
        public event Action GripReached;
        public event Action ThrowReleased;
        public event Action RecoilStarted;
        public event Action Completed;

        void Awake()
        {
            _jetpack = GetComponent<JetpackVisualController>();
            _animation = GetComponent<PlayerAnimationDriver>();
            _viewmodels = GetComponent<ViewmodelController>();
        }

        void OnEnable()
        {
            ResolveDependencies();
            Subscribe();
        }

        void Start()
        {
            ResolveDependencies();
            Subscribe();
        }

        void OnDisable()
        {
            Unsubscribe();
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }
            Finish(false);
        }

        void ResolveDependencies()
        {
            if (_jetpack == null) _jetpack = GetComponent<JetpackVisualController>();
            if (_animation == null) _animation = GetComponent<PlayerAnimationDriver>();
            if (_viewmodels == null) _viewmodels = GetComponent<ViewmodelController>();
        }

        void Subscribe()
        {
            if (_subscribed || _jetpack == null) return;
            _jetpack.SkiLaunchStarted += OnJetpackLaunchStarted;
            _subscribed = true;
        }

        void Unsubscribe()
        {
            if (!_subscribed || _jetpack == null) return;
            _jetpack.SkiLaunchStarted -= OnJetpackLaunchStarted;
            _subscribed = false;
        }

        /// <summary>
        /// Ski launch plays the gesture as a THIRD-PERSON-ONLY body throw.
        /// </summary>
        /// <remarks>
        /// This used to call the full <see cref="Play()"/>, and the full gesture
        /// deactivates the held weapon node on BOTH sockets so the hands are free
        /// (<see cref="SuppressHeldWeaponsAndIk"/>). Since every grounded Shift press
        /// raises SkiLaunchStarted, the reported bug — "pressing shift in 1P, the gun
        /// disappears and then reappears" — was that suppression firing on the player's
        /// own viewmodel once per ski entry. In first person you are sighted down the
        /// weapon; the board throw is a body gesture and has no business taking the gun
        /// out of your hands.
        /// </remarks>
        void OnJetpackLaunchStarted() => Play(firstPersonGesture: false);

        /// <summary>
        /// Plays the gesture in any movement state. The normal runtime path is the
        /// SkiLaunchStarted event, but gameplay and preview tools can call this
        /// directly while stationary, running, jetting or diving.
        /// </summary>
        [ContextMenu("Preview Jetpack Throw")]
        public void Play() => Play(firstPersonGesture: true);

        /// <param name="firstPersonGesture">
        /// When false the first-person animator is not triggered and the first-person
        /// viewmodel is left alone. The third-person body still performs the full throw,
        /// so other players see the gesture exactly as before.
        /// </param>
        public void Play(bool firstPersonGesture)
        {
            _firstPersonGesture = firstPersonGesture;
            if (!isActiveAndEnabled || IsPlaying) return;
            ResolveDependencies();
            if (_animation != null) _animation.ResolveAnimators();
            Animator bodyAnimator = _animation != null
                ? _animation.thirdPersonAnimator : null;
            if (bodyAnimator != null)
            {
                _ikDriver = bodyAnimator.GetComponent<JetpackThrowIKDriver>();
                if (_ikDriver == null)
                    _ikDriver = bodyAnimator.gameObject.AddComponent<JetpackThrowIKDriver>();
                _ikDriver.Configure(this);
            }


            bool triggered = false;
            if (_animation != null)
            {
                triggered |= Trigger(_animation.thirdPersonAnimator);
                if (_firstPersonGesture)
                    triggered |= Trigger(_animation.firstPersonAnimator);
            }
            if (!triggered) return;

            SuppressHeldWeaponsAndIk();
            _routine = StartCoroutine(DriveTimeline());
        }

        IEnumerator DriveTimeline()
        {
            IsPlaying = true;
            Progress01 = 0f;
            Started?.Invoke();

            bool gripSent = false;
            bool releaseSent = false;
            bool recoilSent = false;
            float elapsed = 0f;
            float safeDuration = Mathf.Max(0.1f, duration);

            while (elapsed < safeDuration)
            {
                elapsed += Time.deltaTime;
                Progress01 = Mathf.Clamp01(elapsed / safeDuration);

                if (!gripSent && Progress01 >= gripPhase)
                {
                    gripSent = true;
                    GripReached?.Invoke();
                }
                if (!releaseSent && Progress01 >= releasePhase)
                {
                    releaseSent = true;
                    ThrowReleased?.Invoke();
                }
                if (!recoilSent && Progress01 >= recoilPhase)
                {
                    recoilSent = true;
                    RecoilStarted?.Invoke();
                }

                yield return null;
            }

            _routine = null;
            Finish(true);
        }

        void Finish(bool notify)
        {
            if (!IsPlaying && _suppressedIk.Count == 0) return;
            IsPlaying = false;
            Progress01 = 0f;
            RestoreHeldWeaponsAndIk();
            if (notify) Completed?.Invoke();
        }

        static bool Trigger(Animator animator)
        {
            if (animator == null || !animator.isActiveAndEnabled) return false;
            bool found = false;
            foreach (AnimatorControllerParameter parameter in animator.parameters)
            {
                if (parameter.nameHash != TriggerHash) continue;
                found = parameter.type == AnimatorControllerParameterType.Trigger;
                break;
            }
            if (!found) return false;
            animator.ResetTrigger(TriggerHash);
            animator.SetTrigger(TriggerHash);
            return true;
        }

        void SuppressHeldWeaponsAndIk()
        {
            if (_viewmodels != null)
            {
                _viewmodels.Resolve();
                // The 1P viewmodel is only taken out of the player's hands for a
                // deliberate first-person gesture. On the ski-launch path this stays
                // active — see OnJetpackLaunchStarted.
                if (_firstPersonGesture)
                    SetCurrentWeaponActive(_viewmodels.viewmodelSocket, "VM_", false);
                SetCurrentWeaponActive(_viewmodels.weaponSocket3P, "W3P_", false);
            }

            _suppressedIk.Clear();
            if (_firstPersonGesture)
                SuppressNamedIk(_animation != null ? _animation.firstPersonAnimator : null);
            SuppressNamedIk(_animation != null ? _animation.thirdPersonAnimator : null);
        }

        void SuppressNamedIk(Animator animator)
        {
            if (animator == null) return;
            foreach (Transform child in animator.GetComponentsInChildren<Transform>(true))
            {
                if (child.name != "LeftHandIK" || !child.gameObject.activeSelf) continue;
                child.gameObject.SetActive(false);
                _suppressedIk.Add(child.gameObject);
            }
        }

        void RestoreHeldWeaponsAndIk()
        {
            for (int i = 0; i < _suppressedIk.Count; i++)
                if (_suppressedIk[i] != null) _suppressedIk[i].SetActive(true);
            _suppressedIk.Clear();
            if (_viewmodels != null) _viewmodels.RefreshViewmodel();
        }

        void SetCurrentWeaponActive(Transform socket, string prefix, bool active)
        {
            if (socket == null || _viewmodels == null) return;
            string id = _viewmodels.CurrentViewmodelId;
            if (string.IsNullOrEmpty(id)) return;
            Transform weapon = socket.Find(prefix + id);
            if (weapon != null) weapon.gameObject.SetActive(active);
        }
    }
}