using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Humanoid contact pass for JetpackThrowAction. Added to the active 3P Animator
    /// at runtime so all armor-tier avatars share the same world-space grip and slam
    /// targets without per-skeleton authored constraints.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class JetpackThrowIKDriver : MonoBehaviour
    {
        JetpackThrowAction _action;
        Animator _animator;

        public int EvaluationCount { get; private set; }
        public float LastWeight { get; private set; }
        public Vector3 LastLeftTarget { get; private set; }
        public Vector3 LastRightTarget { get; private set; }


        public void Configure(JetpackThrowAction action)
        {
            _action = action;
            if (_animator == null) _animator = GetComponent<Animator>();
        }

        void Awake() => _animator = GetComponent<Animator>();


#if UNITY_EDITOR
        float _editorFreezeAt = -1f;

        public void EditorFreezeAt(float phase)
        {
            _editorFreezeAt = Mathf.Clamp01(phase);
        }

        void Update()
        {
            if (_editorFreezeAt < 0f || _action == null || !_action.IsPlaying ||
                _action.Progress01 < _editorFreezeAt)
                return;
            _editorFreezeAt = -1f;
            Time.timeScale = 0f;
        }
#endif


        void OnAnimatorIK(int layerIndex)
        {
            if (_action == null || !_action.IsPlaying || _animator == null ||
                !_animator.isHuman)
                return;

            Transform character = _action.transform;
            Transform pack = _action.JetpackRoot;
            if (pack == null) return;

            float p = _action.Progress01;
            float contact = Smooth01(Mathf.InverseLerp(0.02f, 0.15f, p));
            float releaseFade = 1f - Smooth01(Mathf.InverseLerp(0.64f, 0.78f, p));
            float weight = contact * releaseFade;
            if (weight <= 0.001f) return;

            Vector3 up = character.up;
            Vector3 right = character.right;
            Vector3 forward = character.forward;

            Vector3 packCenter = pack.position - forward * 0.07f + up * 0.02f;
            Vector3 leftGrip = packCenter - right * 0.16f;
            Vector3 rightGrip = packCenter + right * 0.16f;

            float travel = Smooth01(Mathf.InverseLerp(0.26f, 0.58f, p));
            Vector3 slamCenter = character.position + forward * 0.58f + up * 0.62f;
            Vector3 leftSlam = slamCenter - right * 0.12f;
            Vector3 rightSlam = slamCenter + right * 0.12f;

            Vector3 leftTarget = Vector3.Lerp(leftGrip, leftSlam, travel);
            Vector3 rightTarget = Vector3.Lerp(rightGrip, rightSlam, travel);
            EvaluationCount++;
            LastWeight = weight;
            LastLeftTarget = leftTarget;
            LastRightTarget = rightTarget;

            Quaternion handRotation = Quaternion.LookRotation(-forward, up);

            SetHand(AvatarIKGoal.LeftHand, leftTarget, handRotation, weight);
            SetHand(AvatarIKGoal.RightHand, rightTarget, handRotation, weight);

            Vector3 shoulderHeight = character.position + up * 1.32f;
            SetElbow(
                AvatarIKHint.LeftElbow,
                shoulderHeight - right * 0.48f - forward * 0.05f,
                weight);
            SetElbow(
                AvatarIKHint.RightElbow,
                shoulderHeight + right * 0.48f - forward * 0.05f,
                weight);
        }

        void SetHand(
            AvatarIKGoal goal, Vector3 position, Quaternion rotation, float weight)
        {
            _animator.SetIKPositionWeight(goal, weight);
            _animator.SetIKRotationWeight(goal, weight);
            _animator.SetIKPosition(goal, position);
            _animator.SetIKRotation(goal, rotation);
        }

        void SetElbow(AvatarIKHint hint, Vector3 position, float weight)
        {
            _animator.SetIKHintPositionWeight(hint, weight);
            _animator.SetIKHintPosition(hint, position);
        }

        static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}