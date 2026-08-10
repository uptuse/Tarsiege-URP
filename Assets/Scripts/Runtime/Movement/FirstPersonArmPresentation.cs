using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Reproduces the Project Gun reviewer's first-person arm solve after Mecanim and
    /// Animation Rigging have evaluated.  The weapon anchor is camera-space authored;
    /// shoulders are kept below the frustum and both arms are solved back to the grips.
    /// </summary>
    [DefaultExecutionOrder(500)]
    public sealed class FirstPersonArmPresentation : MonoBehaviour
    {
        [Header("Reviewer camera-space contract")]
        public Vector3 anchorPosition = new Vector3(0.1620f, -0.0700f, 0.1000f);
        public Quaternion anchorRotation = new Quaternion(
            -0.03489418f, -0.01744177f, 0.00060908f, 0.99923861f);
        public Vector3 rightShoulderOffset = new Vector3(-0.02f, -0.33f, -0.15f);
        public Vector3 leftShoulderOffset = new Vector3(-0.44f, -0.33f, -0.17f);

        [Header("Pose")]
        [Range(1, 12)] public int ccdIterations = 5;
        [Range(0.5f, 0.95f)] public float shoulderReachRatio = 0.8f;
        public float rightElbowOut = 0.12f;
        public float leftElbowOut = -0.15f;
        public float elbowDrop = 0.35f;
        [Range(0f, 100f)] public float rightFingerCurl = 80f;
        [Range(0f, 100f)] public float leftFingerCurl = 55f;
        [Range(0f, 1f)] public float thumbCurlRatio = 0.45f;

        [Header("Review phase")]
        [Tooltip("Phase 1 presents the weapon alone. Arm meshes and the provisional IK pose stay disabled until weapon framing is approved.")]
        public bool weaponOnlyPhase = true;

        Animator _animator;
        Transform _completeRig;
        Transform _socket;
        Transform _rightUpper;
        Transform _rightLower;
        Transform _rightHand;
        Transform _leftUpper;
        Transform _leftLower;
        Transform _leftHand;
        int _lastAppliedFrame = -1;

        public void Configure(Vector3 position, Quaternion rotation)
        {
            anchorPosition = position;
            anchorRotation = rotation;
        }

        void Awake() => Resolve();

        void LateUpdate() => ApplyNow();

        /// <summary>Applies the reviewer pose immediately; force is for editor captures.</summary>
        public void ApplyNow(bool force = false)
        {
            if (!force && _lastAppliedFrame == Time.frameCount) return;
            _lastAppliedFrame = Time.frameCount;
            if (!Resolve()) return;

            SetArmRenderersVisible(!weaponOnlyPhase);

            WeaponPresentation presentation = ActivePresentation();
            if (presentation == null || presentation.gripL == null) return;

            Transform cameraSpace = _completeRig.parent;
            Vector3 activeAnchorPosition = presentation.firstPersonAnchorPosition;
            Vector3 anchorWorld = cameraSpace != null
                ? cameraSpace.TransformPoint(activeAnchorPosition)
                : activeAnchorPosition;
            Quaternion anchorWorldRotation = cameraSpace != null
                ? cameraSpace.rotation * presentation.firstPersonAnchorRotation
                : presentation.firstPersonAnchorRotation;

            // The web reviewer keeps the weapon independent from the animated skeleton.
            // Unity parents it to the hand socket, so first cancel the current animation
            // delta on the complete rig and put the socket back on the approved anchor.
            Quaternion rotationDelta = anchorWorldRotation * Quaternion.Inverse(_socket.rotation);
            _completeRig.rotation = rotationDelta * _completeRig.rotation;
            _completeRig.position += anchorWorld - _socket.position;

            // Targets must be captured before moving either arm because the weapon and
            // Grip_L are descendants of the right hand in the Unity hierarchy.
            Vector3 rightTarget = anchorWorld;
            Quaternion rightTargetRotation = anchorWorldRotation;
            Vector3 leftTarget = presentation.gripL.position;
            Quaternion leftTargetRotation = presentation.gripL.rotation;

            // Phase 1 deliberately stops after the rigid weapon/socket pin. The arm
            // solve is a separate approval step and must not obscure gun framing.
            if (weaponOnlyPhase) return;

            float rightReach = ArmLength(_rightUpper, _rightLower, _rightHand);
            float leftReach = ArmLength(_leftUpper, _leftLower, _leftHand);
            Vector3 rightShoulder = ReachableShoulder(
                CameraPoint(cameraSpace, activeAnchorPosition + rightShoulderOffset),
                rightTarget, rightReach);
            Vector3 leftShoulder = ReachableShoulder(
                CameraPoint(cameraSpace, activeAnchorPosition + leftShoulderOffset),
                rightTarget, leftReach);

            Vector3 rightPole = Vector3.Lerp(rightShoulder, rightTarget, 0.45f) +
                                CameraVector(cameraSpace, new Vector3(rightElbowOut, -elbowDrop, 0f));
            Vector3 leftPole = Vector3.Lerp(leftShoulder, rightTarget, 0.45f) +
                               CameraVector(cameraSpace, new Vector3(leftElbowOut, -elbowDrop, 0f));

            SolveArm(_rightUpper, _rightLower, _rightHand,
                rightShoulder, rightTarget, rightPole);
            // The socket's authored local rotation is the hand-to-weapon calibration.
            _rightHand.rotation = rightTargetRotation * Quaternion.Inverse(_socket.localRotation);

            SolveArm(_leftUpper, _leftLower, _leftHand,
                leftShoulder, leftTarget, leftPole);
            _leftHand.rotation = leftTargetRotation;

            CurlFingers(true, rightFingerCurl, rightTarget);
            CurlFingers(false, leftFingerCurl, leftTarget);
        }

        void SetArmRenderersVisible(bool visible)
        {
            foreach (SkinnedMeshRenderer renderer in
                     _animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                // A future animated weapon may also use a skinned renderer. Anything
                // under the viewmodel socket is weapon presentation, never an arm mesh.
                if (_socket != null && renderer.transform.IsChildOf(_socket)) continue;
                renderer.enabled = visible;
            }
        }

        bool Resolve()
        {
            if (_animator == null) _animator = GetComponent<Animator>();
            if (_animator == null || !_animator.isHuman) return false;

            if (_completeRig == null)
            {
                Transform t = transform;
                while (t.parent != null && t.name != "FirstPersonRig") t = t.parent;
                _completeRig = t;
            }
            if (_socket == null)
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                    if (t.name == "ViewmodelSocket") { _socket = t; break; }

            _rightUpper = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _rightLower = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
            _leftUpper = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _leftLower = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            _leftHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            return _completeRig != null && _socket != null &&
                   _rightUpper != null && _rightLower != null && _rightHand != null &&
                   _leftUpper != null && _leftLower != null && _leftHand != null;
        }

        WeaponPresentation ActivePresentation()
        {
            for (int i = 0; i < _socket.childCount; i++)
            {
                Transform child = _socket.GetChild(i);
                // Editor acceptance captures pose an inactive FirstPersonRig before
                // enabling it for the camera; activeSelf still identifies the weapon.
                if (!child.gameObject.activeSelf || !child.name.StartsWith("VM_"))
                    continue;
                WeaponPresentation result = child.GetComponent<WeaponPresentation>();
                if (result != null) return result;
            }
            return null;
        }

        Vector3 ReachableShoulder(Vector3 desired, Vector3 grip, float reach)
        {
            Vector3 offset = desired - grip;
            float distance = Mathf.Min(offset.magnitude, reach * shoulderReachRatio);
            return offset.sqrMagnitude > 1e-8f ? grip + offset.normalized * distance : grip;
        }

        void SolveArm(Transform upper, Transform lower, Transform hand,
            Vector3 shoulder, Vector3 target, Vector3 pole)
        {
            upper.position = shoulder;
            for (int i = 0; i < ccdIterations; i++)
            {
                RotateToward(lower, hand, target);
                RotateToward(upper, hand, target);
            }
            ApplyPole(upper, lower, hand, pole);
            RotateToward(lower, hand, target);
            RotateToward(upper, hand, target);
        }

        static void RotateToward(Transform joint, Transform effector, Vector3 target)
        {
            Vector3 origin = joint.position;
            Vector3 current = effector.position - origin;
            Vector3 desired = target - origin;
            if (current.sqrMagnitude < 1e-8f || desired.sqrMagnitude < 1e-8f) return;
            joint.rotation = Quaternion.FromToRotation(current, desired) * joint.rotation;
        }

        static void ApplyPole(Transform upper, Transform lower, Transform hand, Vector3 pole)
        {
            Vector3 shoulder = upper.position;
            Vector3 axis = hand.position - shoulder;
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();
            Vector3 current = Vector3.ProjectOnPlane(lower.position - shoulder, axis);
            Vector3 desired = Vector3.ProjectOnPlane(pole - shoulder, axis);
            if (current.sqrMagnitude < 1e-8f || desired.sqrMagnitude < 1e-8f) return;
            upper.rotation = Quaternion.AngleAxis(
                Vector3.SignedAngle(current, desired, axis), axis) * upper.rotation;
        }

        static float ArmLength(Transform upper, Transform lower, Transform hand) =>
            Vector3.Distance(upper.position, lower.position) +
            Vector3.Distance(lower.position, hand.position);

        static Vector3 CameraPoint(Transform cameraSpace, Vector3 point) =>
            cameraSpace != null ? cameraSpace.TransformPoint(point) : point;

        static Vector3 CameraVector(Transform cameraSpace, Vector3 vector) =>
            cameraSpace != null ? cameraSpace.TransformVector(vector) : vector;

        void CurlFingers(bool right, float degrees, Vector3 reference)
        {
            if (degrees <= 0f) return;
            var joints = new List<Transform>();
            var tips = new List<Transform>();
            HumanBodyBones[] bones = right ? RightFingerBones : LeftFingerBones;
            for (int i = 0; i < bones.Length; i++)
            {
                Transform joint = _animator.GetBoneTransform(bones[i]);
                if (joint == null) continue;
                joints.Add(joint);
                if (i % 3 == 2 && i < 12) tips.Add(joint);
            }
            if (joints.Count == 0) return;

            var baseline = new Quaternion[joints.Count];
            for (int i = 0; i < joints.Count; i++) baseline[i] = joints[i].localRotation;
            ApplyFingerCurl(joints, baseline, degrees, thumbCurlRatio, 1f);
            float positive = FingerScore(tips, reference);
            ApplyFingerCurl(joints, baseline, degrees, thumbCurlRatio, -1f);
            float negative = FingerScore(tips, reference);
            ApplyFingerCurl(joints, baseline, degrees, thumbCurlRatio,
                positive <= negative ? 1f : -1f);
        }

        static void ApplyFingerCurl(List<Transform> joints, Quaternion[] baseline,
            float degrees, float thumbRatio, float sign)
        {
            for (int i = 0; i < joints.Count; i++)
            {
                bool thumb = i >= 12;
                float amount = degrees * (thumb ? thumbRatio : 1f) * sign;
                joints[i].localRotation = baseline[i] *
                    Quaternion.AngleAxis(amount, Vector3.back);
            }
        }

        static float FingerScore(List<Transform> tips, Vector3 reference)
        {
            float score = 0f;
            foreach (Transform tip in tips) score += Vector3.Distance(tip.position, reference);
            return score;
        }

        static readonly HumanBodyBones[] RightFingerBones =
        {
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
        };

        static readonly HumanBodyBones[] LeftFingerBones =
        {
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
        };
    }
}
