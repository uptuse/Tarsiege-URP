using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Authored presentation contract shared by first- and third-person weapon nodes.
    /// The node origin is the right-hand grip and its +Z axis points through the muzzle.
    /// </summary>
    public sealed class WeaponPresentation : MonoBehaviour
    {
        public enum AnimationPolicy
        {
            None,
            OneShot,
            ContinuousRotor,
        }

        [Header("Weapon-space anchors")]
        public Transform gripR;
        public Transform gripL;
        public Transform muzzleVisual;
        [HideInInspector] public Vector3 authoredGripLPosition;

        [Header("Physical contract")]
        [Min(0.01f)] public float canonicalLength = 0.75f;
        public Vector3 normalizedModelEuler;

        [Header("Complete first-person rig pose (75 degree FOV)")]
        [Tooltip("Camera-space position of Grip_R for this weapon. Per-weapon depth preserves apparent bulk without non-uniform scaling.")]
        public Vector3 firstPersonAnchorPosition = new Vector3(0.162f, -0.070f, 0.100f);
        [Tooltip("Camera-space rotation of Grip_R. Kept per weapon because model silhouettes need different pitch while sharing the same yaw contract.")]
        public Quaternion firstPersonAnchorRotation = Quaternion.Euler(-18f, -40f, 0f);
        public Vector3 firstPersonRigPosition = new Vector3(0.18f, -0.38f, 0.24f);
        public Vector3 firstPersonRigEuler;
        public Vector3 firstPersonRigScale = Vector3.one * 0.68f;

        [Header("Embedded animation")]
        public AnimationPolicy animationPolicy;
        [Min(0.01f)] public float rotorHoldSeconds = 0.16f;

        float _lastFireTime = float.NegativeInfinity;

        public void Configure(Transform right, Transform left, Transform muzzle,
            float length, Vector3 modelEuler, Vector3 rigPosition, Vector3 rigEuler,
            Vector3 rigScale, AnimationPolicy policy)
        {
            gripR = right;
            gripL = left;
            authoredGripLPosition = left != null ? left.localPosition : Vector3.zero;
            muzzleVisual = muzzle;
            canonicalLength = length;
            normalizedModelEuler = modelEuler;
            firstPersonRigPosition = rigPosition;
            firstPersonRigEuler = rigEuler;
            firstPersonRigScale = rigScale;
            animationPolicy = policy;
        }

        /// <summary>
        /// Preserve the authored foregrip direction, but pull it rearward along the
        /// weapon when the active armor rig physically cannot reach it.
        /// </summary>
        public void ResolveReachableGrip(Animator animator)
        {
            if (gripR == null || gripL == null || animator == null) return;
            gripL.localPosition = authoredGripLPosition;
            Transform upper = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            if (upper == null || lower == null || hand == null) return;
            float reach = (Vector3.Distance(upper.position, lower.position) +
                           Vector3.Distance(lower.position, hand.position)) * .94f;
            Vector3 right = gripR.position;
            Vector3 desired = gripL.position;
            if (Vector3.Distance(upper.position, desired) <= reach) return;
            Vector3 best = right;
            float bestT = -1f;
            for (int step = 0; step <= 64; step++)
            {
                float t = step / 64f;
                Vector3 candidate = Vector3.Lerp(right, desired, t);
                if (Vector3.Distance(upper.position, candidate) <= reach && t > bestT)
                { best = candidate; bestT = t; }
            }
            if (bestT >= 0f) gripL.position = best;
        }

        public void ApplyFirstPersonRigPose(Transform completeRig)
        {
            if (completeRig == null) return;
            completeRig.localPosition = firstPersonRigPosition;
            completeRig.localRotation = Quaternion.Euler(firstPersonRigEuler);
            completeRig.localScale = firstPersonRigScale;
        }

        public void NotifyFired()
        {
            _lastFireTime = Time.unscaledTime;
            foreach (Animation animation in GetComponentsInChildren<Animation>(true))
            {
                if (animationPolicy == AnimationPolicy.None) continue;
                if (animationPolicy == AnimationPolicy.ContinuousRotor && animation.isPlaying)
                    continue;
                animation.Stop();
                animation.Rewind();
                animation.Play();
            }
        }

        void Update()
        {
            if (animationPolicy != AnimationPolicy.ContinuousRotor ||
                Time.unscaledTime - _lastFireTime <= rotorHoldSeconds) return;

            foreach (Animation animation in GetComponentsInChildren<Animation>(true))
                if (animation.isPlaying) animation.Stop();
        }
    }
}
