using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Reproduces the Project Gun reviewer's first-person arm solve after Mecanim and
    /// Animation Rigging have evaluated.  The weapon anchor is camera-space authored;
    /// shoulders are kept attached to the rig and both arms are solved back to the grips.
    /// </summary>
    [DefaultExecutionOrder(500)]
    public sealed class FirstPersonArmPresentation : MonoBehaviour
    {
        struct FingerPoseState
        {
            public Quaternion baseline;
            public Quaternion applied;
        }

        struct ArmFrame
        {
            public bool captured;
            public Vector3 upperForwardLocal;
            public Vector3 upperUpLocal;
            public Vector3 lowerForwardLocal;
            public Vector3 lowerUpLocal;
        }

        struct ClavicleFrame
        {
            public bool valid;
            public Vector3 baselineLocal;
            public Vector3 appliedLocal;
        }

        [Header("Reviewer camera-space contract")]
        public Vector3 anchorPosition = new Vector3(0.1620f, -0.0700f, 0.1000f);
        public Quaternion anchorRotation = new Quaternion(
            -0.03489418f, -0.01744177f, 0.00060908f, 0.99923861f);
        public Vector3 rightShoulderOffset = new Vector3(-0.02f, -0.33f, -0.15f);
        public Vector3 leftShoulderOffset = new Vector3(-0.44f, -0.33f, -0.17f);

        [Header("Pose")]
        [Range(0.75f, 0.98f)] public float shoulderReachRatio = 0.94f;
        public float rightElbowOut = 0.12f;
        public float leftElbowOut = -0.15f;
        public float elbowDrop = 0.35f;
        [Range(0f, 1f)] public float forearmTwistWeight = 0.65f;
        [Range(0f, 100f)] public float rightFingerCurl = 80f;
        [Range(0f, 100f)] public float leftFingerCurl = 55f;

        [Tooltip("Finger posing stays deferred until palm, wrist, and forearm placement is approved.")]
        public bool enableFingerCurl;

        [Range(0f, 1f)] public float thumbCurlRatio = 0.45f;

        [Header("Review phase")]
        [Tooltip("Phase 1 presents the weapon alone. Arm meshes and the provisional IK pose stay disabled until weapon framing is approved.")]
        public bool weaponOnlyPhase = true;

        [Header("Authoring — bob scrubber")]
        [Tooltip("Pose Studio drives the idle/movement sway to an explicit phase " +
                 "so the whole bob envelope can be inspected while frozen.")]
        public bool overrideMotionPhase;
        [Range(0f, 1f)] public float motionPhase01;
        [Range(0f, 1f)] public float motionSpeed01;

        [Header("Arm rig placement")]
        [Tooltip("Camera-space position for the whole arms rig, shared by every weapon. Shoulders must sit behind and below the eye; a rig placed in front of the camera folds elbows around the near plane no matter where the hands go.")]
        public bool overrideRigPlacement = true;
        public Vector3 rigLocalPosition = new Vector3(0f, -0.17f, 0.04f);

        Animator _animator;
        Transform _completeRig;
        Transform _socket;
        Transform _socketMotionProxy;
        Transform _rightUpper;
        Transform _rightClavicle;
        Transform _rightLower;
        Transform _rightHand;
        Transform _leftUpper;
        Transform _leftClavicle;
        Transform _leftLower;
        Transform _leftHand;
        Quaternion _socketAuthoredLocalRotation;
        bool _socketCalibrationCaptured;
        bool _socketDecoupled;
        bool _motionReferenceCaptured;
        Vector3 _motionReferencePosition;
        Quaternion _motionReferenceRotation;
        Vector3 _currentAnimationPositionDelta;
        Quaternion _currentAnimationRotationDelta = Quaternion.identity;
        float _currentLeftHandGripWeight = 1f;
        int _motionSampleFrame = -1;
        Vector3 _motionSamplePosition;
        Quaternion _motionSampleRotation;
        bool _hasPostSolveProxyPose;
        Vector3 _postSolveProxyPosition;
        Quaternion _postSolveProxyRotation;
        int _lastAppliedFrame = -1;
        readonly Dictionary<Transform, FingerPoseState> _fingerPoseStates =
            new Dictionary<Transform, FingerPoseState>();
        ArmFrame _rightArmFrame;
        ArmFrame _leftArmFrame;
        ClavicleFrame _rightClavicleFrame;
        ClavicleFrame _leftClavicleFrame;

        public bool WeaponSocketDecoupled => _socketDecoupled;
        public bool AnimationReferenceReady => _motionReferenceCaptured;
        public Vector3 CurrentAnimationPositionDelta =>
            _currentAnimationPositionDelta;
        public Quaternion CurrentAnimationRotationDelta =>
            _currentAnimationRotationDelta;
        public float CurrentLeftHandGripWeight => _currentLeftHandGripWeight;
        public Quaternion SocketAuthoredLocalRotation =>
            _socketCalibrationCaptured ? _socketAuthoredLocalRotation : Quaternion.identity;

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

            if (overrideRigPlacement && _completeRig.parent != null)
                _completeRig.localPosition = rigLocalPosition;

            WeaponPresentation presentation = ActivePresentation();
            bool solveHands = presentation != null &&
                              (!weaponOnlyPhase || presentation.firstPersonHandsEnabled);
            SetArmRenderersVisible(solveHands);
            if (presentation == null || presentation.gripL == null) return;

            Transform cameraSpace = _completeRig.parent;
            Vector3 activeAnchorPosition = presentation.firstPersonAnchorPosition;
            Vector3 anchorWorld = cameraSpace != null
                ? cameraSpace.TransformPoint(activeAnchorPosition)
                : activeAnchorPosition;
            Quaternion anchorWorldRotation = cameraSpace != null
                ? cameraSpace.rotation * presentation.firstPersonAnchorRotation
                : presentation.firstPersonAnchorRotation;

            Vector3 animatedSocketWorld;
            Quaternion animatedSocketWorldRotation;
            ResolveAnimatedSocketPose(presentation, anchorWorld, anchorWorldRotation,
                out animatedSocketWorld, out animatedSocketWorldRotation);
            _socket.SetPositionAndRotation(
                animatedSocketWorld, animatedSocketWorldRotation);

            // Both panels author offsets in weapon/grip space. The real socket is now
            // independent of the hand hierarchy, so the authored animation proxy can
            // move gun + targets together without creating an IK feedback loop.
            Vector3 rightTarget = animatedSocketWorld +
                                  animatedSocketWorldRotation *
                                  presentation.firstPersonRightHandPositionOffset;
            Quaternion rightHandRotation = animatedSocketWorldRotation *
                                           Quaternion.Euler(
                                               presentation.firstPersonRightHandEulerOffset) *
                                           Quaternion.Inverse(_socketAuthoredLocalRotation);
            Vector3 authoredLeftPosition = _leftHand.position;
            Quaternion authoredLeftRotation = _leftHand.rotation;
            // Grip_L inherits each donor model's import scale, so TransformPoint made
            // authored offsets mean metres on one gun and millimetres on another. The
            // offset is world metres in grip orientation, independent of model scale.
            Vector3 leftGripTarget = presentation.gripL.position +
                                     presentation.gripL.rotation *
                                     presentation.firstPersonLeftHandPositionOffset;
            Quaternion leftGripRotation = presentation.gripL.rotation *
                                          Quaternion.Euler(
                                              presentation.firstPersonLeftHandEulerOffset);
            Vector3 leftTarget = Vector3.Lerp(authoredLeftPosition,
                leftGripTarget, _currentLeftHandGripWeight);
            Quaternion leftTargetRotation = Quaternion.Slerp(
                authoredLeftRotation, leftGripRotation,
                _currentLeftHandGripWeight);

            // FitShoulder used to shift the clavicle from wherever last frame left it,
            // so frames where the Animator did not rewrite the bone accumulated drift.
            // Re-anchoring to the animated baseline keeps the 6 cm clamp absolute.
            RestoreClavicleBaseline(ref _rightClavicleFrame, _rightClavicle);
            RestoreClavicleBaseline(ref _leftClavicleFrame, _leftClavicle);

            if (!solveHands) return;

            float rightReach = ArmLength(_rightUpper, _rightLower, _rightHand);
            float leftReach = ArmLength(_leftUpper, _leftLower, _leftHand);

            // Bring an out-of-reach grip closer at the clavicle, so the shoulder armor
            // and upper arm move together. The old CCD pass assigned upper.position
            // directly, visually tearing the arm away from its shoulder. Moving the
            // complete rig is also wrong here because it pulls the torso into view.
            FitShoulder(_rightClavicle, _rightUpper, rightTarget,
                rightReach * shoulderReachRatio, cameraSpace);
            FitShoulder(_leftClavicle, _leftUpper, leftTarget,
                leftReach * shoulderReachRatio, cameraSpace);
            _rightClavicleFrame.appliedLocal = _rightClavicle.localPosition;
            _leftClavicleFrame.appliedLocal = _leftClavicle.localPosition;

            Vector3 rightShoulder = _rightUpper.position;
            Vector3 leftShoulder = _leftUpper.position;

            Vector3 rightPole = Vector3.Lerp(rightShoulder, rightTarget, 0.45f) +
                                CameraVector(cameraSpace,
                                    new Vector3(rightElbowOut, -elbowDrop, 0f) +
                                    presentation.firstPersonRightElbowHintOffset);
            Vector3 leftPole = Vector3.Lerp(leftShoulder, leftTarget, 0.45f) +
                               CameraVector(cameraSpace,
                                   new Vector3(leftElbowOut, -elbowDrop, 0f) +
                                   presentation.firstPersonLeftElbowHintOffset);

            bool rightElbowPinned = TryGetPinnedWorld(presentation, cameraSpace,
                HumanBodyBones.RightLowerArm, out Vector3 rightPinnedElbow);
            bool leftElbowPinned = TryGetPinnedWorld(presentation, cameraSpace,
                HumanBodyBones.LeftLowerArm, out Vector3 leftPinnedElbow);

            SolveArm(ref _rightArmFrame, _rightUpper, _rightLower, _rightHand,
                rightShoulder, rightTarget, rightPole,
                rightElbowPinned, rightPinnedElbow);
            ApplyHandRotation(_rightLower, _rightHand, rightHandRotation,
                forearmTwistWeight);

            // Keep the independently parented weapon on the animated anchor even when
            // the arm solver rotates the right-hand chain.
            _socket.SetPositionAndRotation(
                animatedSocketWorld, animatedSocketWorldRotation);

            SolveArm(ref _leftArmFrame, _leftUpper, _leftLower, _leftHand,
                leftShoulder, leftTarget, leftPole,
                leftElbowPinned, leftPinnedElbow);
            ApplyHandRotation(_leftLower, _leftHand, leftTargetRotation,
                forearmTwistWeight);

            bool applyFingerGrip = presentation.firstPersonFingerGripEnabled ||
                                   enableFingerCurl;
            if (applyFingerGrip)
            {
                float rightCurl = presentation.firstPersonFingerGripEnabled
                    ? presentation.firstPersonRightFingerCurl
                    : rightFingerCurl;
                float leftCurl = presentation.firstPersonFingerGripEnabled
                    ? presentation.firstPersonLeftFingerCurl
                    : leftFingerCurl;
                float rightIndexRatio = presentation.firstPersonFingerGripEnabled
                    ? presentation.firstPersonRightIndexCurlRatio
                    : 1f;
                float activeThumbRatio = presentation.firstPersonFingerGripEnabled
                    ? presentation.firstPersonThumbCurlRatio
                    : thumbCurlRatio;
                CurlFingers(true, rightCurl, rightTarget,
                    rightIndexRatio, activeThumbRatio);
                CurlFingers(false, leftCurl, leftTarget,
                    1f, activeThumbRatio, _currentLeftHandGripWeight);
            }
            else RestoreFingerPose();

            // Authored joint corrections land last so they can trim anything the
            // solver or the finger pass produced, on any bone in the hierarchy.
            ApplyJointOverrides(presentation);
            CapturePostSolveProxyPose();
        }

        void ApplyJointOverrides(WeaponPresentation presentation)
        {
            List<FirstPersonJointOverride> overrides =
                presentation.firstPersonJointOverrides;
            if (overrides == null) return;
            for (int i = 0; i < overrides.Count; i++)
            {
                FirstPersonJointOverride entry = overrides[i];
                if (entry.localEuler == Vector3.zero) continue;
                Transform joint = _animator.GetBoneTransform(entry.bone);
                if (joint == null) continue;
                joint.localRotation *= Quaternion.Euler(entry.localEuler);
            }
        }

        static bool TryGetPinnedWorld(WeaponPresentation presentation,
            Transform cameraSpace, HumanBodyBones bone, out Vector3 world)
        {
            world = default;
            List<FirstPersonJointOverride> overrides =
                presentation.firstPersonJointOverrides;
            if (overrides == null) return false;
            for (int i = 0; i < overrides.Count; i++)
            {
                FirstPersonJointOverride entry = overrides[i];
                if (entry.bone != bone || !entry.pinned) continue;
                world = cameraSpace != null
                    ? cameraSpace.TransformPoint(entry.pinCameraPosition)
                    : entry.pinCameraPosition;
                return true;
            }
            return false;
        }

        void SetArmRenderersVisible(bool visible)
        {
            foreach (SkinnedMeshRenderer renderer in
                     _animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                // A future animated weapon may also use a skinned renderer. Anything
                // under the viewmodel socket is weapon presentation, never an arm mesh.
                if (_socket != null && renderer.transform.IsChildOf(_socket)) continue;
                // The rig also carries legacy skinned Terraformer weapon geometry
                // (Geom_Terraformer_*). Only meshes authored as arms may ever show;
                // everything else outside the socket stays permanently hidden.
                bool isArmMesh = renderer.sharedMesh != null &&
                                 renderer.sharedMesh.name.StartsWith("arms_");
                renderer.enabled = visible && isArmMesh;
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
            if (_socket != null && _socketMotionProxy == null)
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                    if (t.name == "ViewmodelMotionProxy")
                    {
                        _socketMotionProxy = t;
                        break;
                    }
            if (_socketMotionProxy != null && !_socketCalibrationCaptured)
            {
                _socketAuthoredLocalRotation = _socketMotionProxy.localRotation;
                _socketCalibrationCaptured = true;
            }

            _rightUpper = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _rightClavicle = _rightUpper != null ? _rightUpper.parent : null;
            _rightLower = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
            _leftUpper = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _leftClavicle = _leftUpper != null ? _leftUpper.parent : null;
            _leftLower = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            _leftHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            EnsureWeaponSocketDecoupled();
            return _completeRig != null && _socket != null &&
                   _socketMotionProxy != null &&
                   _rightClavicle != null && _rightUpper != null &&
                   _rightLower != null && _rightHand != null &&
                   _leftClavicle != null && _leftUpper != null &&
                   _leftLower != null && _leftHand != null;
        }

        void EnsureWeaponSocketDecoupled()
        {
            if (_socketDecoupled || _socket == null || _animator == null) return;
            if (_socketMotionProxy == null)
                foreach (Transform t in GetComponentsInChildren<Transform>(true))
                    if (t.name == "ViewmodelMotionProxy")
                    {
                        _socketMotionProxy = t;
                        break;
                    }
            if (_socketMotionProxy == null) return;

            // The proxy and independent socket are authored in the prefab. Changing
            // an Animator hierarchy after it has initialized invalidates Humanoid /
            // Animation Rigging stream handles, so this method deliberately performs
            // no runtime reparenting.
            _socketDecoupled = !_socket.IsChildOf(_socketMotionProxy) &&
                               !_socket.IsChildOf(_rightHand);
            if (_socketDecoupled) _motionReferenceCaptured = false;
        }

        void ResolveAnimatedSocketPose(WeaponPresentation presentation,
            Vector3 anchorWorld, Quaternion anchorWorldRotation,
            out Vector3 socketWorld, out Quaternion socketWorldRotation)
        {
            socketWorld = anchorWorld;
            socketWorldRotation = anchorWorldRotation;
            _currentAnimationPositionDelta = Vector3.zero;
            _currentAnimationRotationDelta = Quaternion.identity;
            _currentLeftHandGripWeight = 1f;
            if (_socketMotionProxy == null || _completeRig == null) return;

            SampleAnimatorSocketPose(out Vector3 currentPosition,
                out Quaternion currentRotation);
            TryCaptureMotionReference(currentPosition, currentRotation);
            if (!_motionReferenceCaptured ||
                !presentation.firstPersonAnimationEnabled) return;

            Quaternion referenceInverse =
                Quaternion.Inverse(_motionReferenceRotation);
            FirstPersonAnimationRecipe recipe =
                presentation.FirstPersonAnimationRecipe;
            Vector3 positionDelta = referenceInverse *
                                    (currentPosition - _motionReferencePosition);
            Quaternion rotationDelta = referenceInverse * currentRotation;
            bool authoredPosition = recipe == null || recipe.useAuthoredPosition;
            bool authoredRotation = recipe != null && recipe.useAuthoredRotation;
            positionDelta = authoredPosition
                ? positionDelta * presentation.firstPersonAnimationPositionWeight
                : Vector3.zero;
            rotationDelta = authoredRotation
                ? Quaternion.Slerp(Quaternion.identity, rotationDelta,
                    presentation.firstPersonAnimationRotationWeight)
                : Quaternion.identity;

            AnimatorStateInfo motionState = ActiveMotionState();
            Vector3 proceduralPosition;
            Quaternion proceduralRotation;
            ResolveProceduralMotion(recipe, motionState, out proceduralPosition,
                out proceduralRotation, out _currentLeftHandGripWeight);
            positionDelta += proceduralPosition;
            rotationDelta *= proceduralRotation;

            _currentAnimationPositionDelta = positionDelta;
            _currentAnimationRotationDelta = rotationDelta;
            socketWorld = anchorWorld + anchorWorldRotation * positionDelta;
            socketWorldRotation = anchorWorldRotation * rotationDelta;
        }

        AnimatorStateInfo ActiveMotionState()
        {
            if (_animator.IsInTransition(0))
            {
                AnimatorStateInfo next = _animator.GetNextAnimatorStateInfo(0);
                if (next.IsName("Shoot") || next.IsName("Reload") ||
                    next.IsName("Equip")) return next;
            }
            return _animator.GetCurrentAnimatorStateInfo(0);
        }

        void ResolveProceduralMotion(FirstPersonAnimationRecipe recipe,
            AnimatorStateInfo state,
            out Vector3 position, out Quaternion rotation,
            out float leftGripWeight)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            leftGripWeight = 1f;
            float t = Mathf.Clamp01(state.normalizedTime);

            if (state.IsName("Shoot"))
            {
                float frequency = recipe != null ? recipe.fireKickFrequency : 1.35f;
                float tail = recipe != null ? recipe.fireTailReduction : .25f;
                Vector3 firePosition = recipe != null
                    ? recipe.firePosition : new Vector3(0f, .006f, -.035f);
                Vector3 fireEuler = recipe != null
                    ? recipe.fireEuler : new Vector3(-4.5f, 0f, 1.2f);
                float kick = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t * frequency)) *
                             (1f - tail * t);
                position = firePosition * kick;
                rotation = Quaternion.Euler(fireEuler * kick);
                return;
            }

            if (state.IsName("Reload"))
            {
                float arc = Mathf.Sin(Mathf.PI * t);
                float side = arc * arc;
                Vector3 reloadPosition = recipe != null
                    ? recipe.reloadPosition : new Vector3(-.045f, -.04f, -.025f);
                Vector3 reloadEuler = recipe != null
                    ? recipe.reloadEuler : new Vector3(7f, -12f, -10f);
                position = new Vector3(reloadPosition.x * side,
                    reloadPosition.y * arc, reloadPosition.z * arc);
                rotation = Quaternion.Euler(reloadEuler.x * arc,
                    reloadEuler.y * side, reloadEuler.z * arc);

                // Grip rotation stays authoritative unless a weapon-specific recipe
                // explicitly certifies that its imported support-hand pose matches.
                if (recipe != null && recipe.releaseSupportHandDuringReload)
                {
                    float release = Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(recipe.reloadReleaseRange.x,
                            recipe.reloadReleaseRange.y, t));
                    float regrip = Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(recipe.reloadRegripRange.x,
                            recipe.reloadRegripRange.y, t));
                    leftGripWeight = Mathf.Clamp01(
                        Mathf.Lerp(1f, 0f, release) + regrip);
                }
                return;
            }

            if (state.IsName("Equip"))
            {
                Vector3 equipPosition = recipe != null
                    ? recipe.equipPosition : new Vector3(.025f, -.08f, -.06f);
                Vector3 equipEuler = recipe != null
                    ? recipe.equipEuler : new Vector3(11f, -4f, -12f);
                float settle = 1f - Mathf.SmoothStep(0f, 1f, t);
                position = equipPosition * settle;
                rotation = Quaternion.Euler(equipEuler * settle);
                if (recipe != null && recipe.releaseSupportHandDuringEquip)
                    leftGripWeight = Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(recipe.equipRegripRange.x,
                            recipe.equipRegripRange.y, t));
                return;
            }

            float fullSpeed = recipe != null ? recipe.fullMovementSpeed : 8f;
            float speed01 = overrideMotionPhase
                ? motionSpeed01
                : Mathf.Clamp01(_animator.GetFloat("Speed") / fullSpeed);
            float idleFrequency = recipe != null ? recipe.idleFrequency : 1.35f;
            float movementFrequency = recipe != null ? recipe.movementFrequency : 7f;
            Vector3 idlePosition = recipe != null
                ? recipe.idlePositionAmplitude : new Vector3(.0012f, .00066f, 0f);
            Vector3 movementPosition = recipe != null
                ? recipe.movementPositionAmplitude : new Vector3(.006f, .0033f, 0f);
            Vector3 idleRotation = recipe != null
                ? recipe.idleRotationAmplitude : new Vector3(.18f, .12f, .2f);
            Vector3 movementRotation = recipe != null
                ? recipe.movementRotationAmplitude : new Vector3(1.1f, .7f, 1.25f);
            float cycle = overrideMotionPhase
                ? motionPhase01 * Mathf.PI * 2f
                : Time.time * Mathf.Lerp(
                    idleFrequency, movementFrequency, speed01);
            Vector3 positionAmplitude = Vector3.Lerp(
                idlePosition, movementPosition, speed01);
            Vector3 rotationAmplitude = Vector3.Lerp(
                idleRotation, movementRotation, speed01);
            position = new Vector3(Mathf.Sin(cycle) * positionAmplitude.x,
                Mathf.Cos(cycle * 2f) * positionAmplitude.y,
                Mathf.Sin(cycle) * positionAmplitude.z);
            rotation = Quaternion.Euler(
                Mathf.Cos(cycle * 2f) * rotationAmplitude.x,
                Mathf.Sin(cycle) * rotationAmplitude.y,
                Mathf.Sin(cycle) * rotationAmplitude.z);
        }

        void SampleAnimatorSocketPose(
            out Vector3 currentPosition, out Quaternion currentRotation)
        {
            if (_motionSampleFrame == Time.frameCount)
            {
                currentPosition = _motionSamplePosition;
                currentRotation = _motionSampleRotation;
                return;
            }

            Vector3 rawPosition =
                _completeRig.InverseTransformPoint(_socketMotionProxy.position);
            Quaternion rawRotation = Quaternion.Inverse(_completeRig.rotation) *
                                     _socketMotionProxy.rotation;
            bool animatorDidNotAdvance = _hasPostSolveProxyPose &&
                Vector3.Distance(rawPosition, _postSolveProxyPosition) < 1e-5f &&
                Quaternion.Angle(rawRotation, _postSolveProxyRotation) < .01f;
            currentPosition = animatorDidNotAdvance
                ? _motionSamplePosition
                : rawPosition;
            currentRotation = animatorDidNotAdvance
                ? _motionSampleRotation
                : rawRotation;
            _motionSamplePosition = currentPosition;
            _motionSampleRotation = currentRotation;
            _motionSampleFrame = Time.frameCount;
        }

        void CapturePostSolveProxyPose()
        {
            if (_socketMotionProxy == null || _completeRig == null) return;
            _postSolveProxyPosition =
                _completeRig.InverseTransformPoint(_socketMotionProxy.position);
            _postSolveProxyRotation = Quaternion.Inverse(_completeRig.rotation) *
                                      _socketMotionProxy.rotation;
            _hasPostSolveProxyPose = true;
        }

        void TryCaptureMotionReference(
            Vector3 currentPosition, Quaternion currentRotation)
        {
            if (_motionReferenceCaptured || _animator == null ||
                !_animator.isActiveAndEnabled || !_animator.isInitialized) return;
            AnimatorStateInfo state = _animator.GetCurrentAnimatorStateInfo(0);
            if (!state.IsName("Locomotion") || _animator.IsInTransition(0)) return;
            _motionReferencePosition = currentPosition;
            _motionReferenceRotation = currentRotation;
            _motionReferenceCaptured = true;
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

        static void ApplyHandRotation(Transform lower, Transform hand,
            Quaternion targetRotation, float twistWeight)
        {
            // A direct hand-only rotation produces a visible kink at the wrist when
            // an authored grip carries substantial roll. Share only that roll with
            // the forearm: rotating around the lower-arm-to-hand axis preserves the
            // solved palm position, while the final assignment keeps the saved wrist
            // rotation authoritative.
            Vector3 axis = hand.position - lower.position;
            if (axis.sqrMagnitude > 1e-8f && twistWeight > 0f)
            {
                axis.Normalize();
                Quaternion delta = targetRotation * Quaternion.Inverse(hand.rotation);
                Vector3 vector = new Vector3(delta.x, delta.y, delta.z);
                Vector3 projected = Vector3.Project(vector, axis);
                Quaternion twist = new Quaternion(
                    projected.x, projected.y, projected.z, delta.w);
                float magnitude = Mathf.Sqrt(
                    twist.x * twist.x + twist.y * twist.y +
                    twist.z * twist.z + twist.w * twist.w);
                if (magnitude > 1e-6f)
                {
                    twist.x /= magnitude;
                    twist.y /= magnitude;
                    twist.z /= magnitude;
                    twist.w /= magnitude;
                    lower.rotation = Quaternion.Slerp(
                        Quaternion.identity, twist,
                        Mathf.Clamp01(twistWeight)) * lower.rotation;
                }
            }
            hand.rotation = targetRotation;
        }

        static void RestoreClavicleBaseline(ref ClavicleFrame frame,
            Transform clavicle)
        {
            if (clavicle == null) return;
            if (frame.valid &&
                (clavicle.localPosition - frame.appliedLocal).sqrMagnitude < 1e-10f)
                clavicle.localPosition = frame.baselineLocal;
            frame.baselineLocal = clavicle.localPosition;
            frame.appliedLocal = clavicle.localPosition;
            frame.valid = true;
        }

        static void FitShoulder(
            Transform clavicle, Transform upper, Vector3 target, float reach,
            Transform cameraSpace)
        {
            Vector3 toTarget = target - upper.position;
            float distance = toTarget.magnitude;
            if (distance <= reach || distance < 1e-6f) return;
            Vector3 shift = toTarget * ((distance - reach) / distance);
            if (cameraSpace != null)
            {
                Vector3 local = cameraSpace.InverseTransformVector(shift);
                local.z = Mathf.Clamp(local.z, -.02f, .015f);
                shift = cameraSpace.TransformVector(local);
            }
            clavicle.position += Vector3.ClampMagnitude(shift, .06f);
        }

        static void SolveArm(ref ArmFrame frame, Transform upper, Transform lower,
            Transform hand, Vector3 shoulder, Vector3 target, Vector3 pole,
            bool elbowPinned = false, Vector3 pinnedElbow = default)
        {
            float upperLength = Vector3.Distance(shoulder, lower.position);
            float lowerLength = Vector3.Distance(lower.position, hand.position);
            if (upperLength < 1e-5f || lowerLength < 1e-5f) return;
            CaptureArmFrame(ref frame, upper, lower, hand);

            Vector3 shoulderToTarget = target - shoulder;
            float rawDistance = shoulderToTarget.magnitude;
            if (rawDistance < 1e-5f) return;

            Vector3 axis = shoulderToTarget / rawDistance;
            float minimum = Mathf.Abs(upperLength - lowerLength) + 1e-4f;
            float maximum = upperLength + lowerLength - 1e-4f;
            float distance = Mathf.Clamp(rawDistance, minimum, maximum);
            Vector3 solvedTarget = shoulder + axis * distance;

            Vector3 bend = Vector3.ProjectOnPlane(pole - shoulder, axis);
            if (bend.sqrMagnitude < 1e-8f)
                bend = Vector3.ProjectOnPlane(lower.position - shoulder, axis);
            if (bend.sqrMagnitude < 1e-8f)
                bend = Vector3.Cross(axis, Vector3.up);
            if (bend.sqrMagnitude < 1e-8f)
                bend = Vector3.Cross(axis, Vector3.right);
            bend.Normalize();

            float along = (upperLength * upperLength - lowerLength * lowerLength +
                           distance * distance) / (2f * distance);
            float height = Mathf.Sqrt(Mathf.Max(
                0f, upperLength * upperLength - along * along));
            // A pinned elbow replaces the pole solution outright. The upper arm
            // cannot stretch, so the pin is PROJECTED onto the sphere of radius
            // upperLength around the shoulder: the pin authors the elbow's
            // direction (its swing), which is the part that reads on screen, and
            // the hand target keeps whatever accuracy the pin leaves it.
            Vector3 solvedElbow;
            if (elbowPinned)
            {
                Vector3 toPin = pinnedElbow - shoulder;
                solvedElbow = toPin.sqrMagnitude > 1e-8f
                    ? shoulder + toPin.normalized * upperLength
                    : shoulder + axis * along + bend * height;
            }
            else solvedElbow = shoulder + axis * along + bend * height;

            Vector3 desiredUpper = solvedElbow - shoulder;
            Vector3 desiredLower = solvedTarget - solvedElbow;
            Vector3 planeNormal = Vector3.Cross(desiredUpper, desiredLower);
            if (planeNormal.sqrMagnitude < 1e-8f)
                planeNormal = Vector3.Cross(axis, bend);
            planeNormal.Normalize();

            // FromToRotation aligns positions but preserves whatever roll/twist the
            // imported clip wrote into the arm that frame. Near a 180-degree wrist
            // offset that roll visibly flips. Reconstructing both bone rotations from
            // a captured local frame makes the bend plane and forearm roll absolute,
            // deterministic, and independent of the underlying animation.
            if (frame.captured)
            {
                upper.rotation = RotationFromFrame(frame.upperForwardLocal,
                    frame.upperUpLocal, desiredUpper, planeNormal);
                lower.rotation = RotationFromFrame(frame.lowerForwardLocal,
                    frame.lowerUpLocal, desiredLower, planeNormal);
            }
        }

        static void CaptureArmFrame(ref ArmFrame frame, Transform upper,
            Transform lower, Transform hand)
        {
            if (frame.captured) return;
            Vector3 upperForward = lower.position - upper.position;
            Vector3 lowerForward = hand.position - lower.position;
            if (upperForward.sqrMagnitude < 1e-8f ||
                lowerForward.sqrMagnitude < 1e-8f) return;
            upperForward.Normalize();
            lowerForward.Normalize();
            Vector3 planeNormal = Vector3.Cross(upperForward, lowerForward);
            if (planeNormal.sqrMagnitude < 1e-8f)
                planeNormal = Vector3.ProjectOnPlane(upper.up, upperForward);
            if (planeNormal.sqrMagnitude < 1e-8f)
                planeNormal = Vector3.ProjectOnPlane(upper.right, upperForward);
            if (planeNormal.sqrMagnitude < 1e-8f) return;
            planeNormal.Normalize();

            frame.upperForwardLocal =
                upper.InverseTransformDirection(upperForward);
            frame.upperUpLocal = upper.InverseTransformDirection(planeNormal);
            frame.lowerForwardLocal =
                lower.InverseTransformDirection(lowerForward);
            frame.lowerUpLocal = lower.InverseTransformDirection(planeNormal);
            frame.captured = true;
        }

        static Quaternion RotationFromFrame(Vector3 localForward,
            Vector3 localUp, Vector3 worldForward, Vector3 worldUp)
        {
            if (worldForward.sqrMagnitude < 1e-8f || worldUp.sqrMagnitude < 1e-8f)
                return Quaternion.identity;
            Quaternion localFrame = Quaternion.LookRotation(
                localForward.normalized, localUp.normalized);
            Quaternion worldFrame = Quaternion.LookRotation(
                worldForward.normalized, worldUp.normalized);
            return worldFrame * Quaternion.Inverse(localFrame);
        }

        static void RotateToward(Transform joint, Transform effector, Vector3 target)
        {
            Vector3 origin = joint.position;
            Vector3 current = effector.position - origin;
            Vector3 desired = target - origin;
            if (current.sqrMagnitude < 1e-8f || desired.sqrMagnitude < 1e-8f) return;
            joint.rotation = Quaternion.FromToRotation(current, desired) * joint.rotation;
        }

        static float ArmLength(Transform upper, Transform lower, Transform hand) =>
            Vector3.Distance(upper.position, lower.position) +
            Vector3.Distance(lower.position, hand.position);

        static Vector3 CameraPoint(Transform cameraSpace, Vector3 point) =>
            cameraSpace != null ? cameraSpace.TransformPoint(point) : point;

        static Vector3 CameraVector(Transform cameraSpace, Vector3 vector) =>
            cameraSpace != null ? cameraSpace.TransformVector(vector) : vector;

        void CurlFingers(bool right, float degrees, Vector3 reference,
            float indexRatio, float activeThumbRatio, float weight = 1f)
        {
            degrees *= Mathf.Clamp01(weight);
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
            if (degrees <= 0f)
            {
                foreach (Transform joint in joints)
                {
                    FingerPoseState previous;
                    if (!_fingerPoseStates.TryGetValue(joint, out previous)) continue;
                    if (Quaternion.Angle(joint.localRotation, previous.applied) < .01f)
                        joint.localRotation = previous.baseline;
                    _fingerPoseStates.Remove(joint);
                }
                return;
            }

            var baseline = new Quaternion[joints.Count];
            for (int i = 0; i < joints.Count; i++)
            {
                Transform joint = joints[i];
                FingerPoseState previous;
                bool unchangedSinceLastSolve =
                    _fingerPoseStates.TryGetValue(joint, out previous) &&
                    Quaternion.Angle(joint.localRotation, previous.applied) < .01f;
                baseline[i] = unchangedSinceLastSolve
                    ? previous.baseline
                    : joint.localRotation;
            }
            ApplyFingerCurl(joints, baseline, degrees, indexRatio,
                activeThumbRatio, 1f, 0f);
            float positive = FingerScore(tips, reference);
            ApplyFingerCurl(joints, baseline, degrees, indexRatio,
                activeThumbRatio, -1f, 0f);
            float negative = FingerScore(tips, reference);
            float fingerSign = positive <= negative ? 1f : -1f;

            Transform thumbTip = joints.Count >= 15 ? joints[14] : null;
            ApplyFingerCurl(joints, baseline, degrees, indexRatio,
                activeThumbRatio, fingerSign, 1f);
            float positiveThumb = thumbTip != null
                ? Vector3.Distance(thumbTip.position, reference)
                : 0f;
            ApplyFingerCurl(joints, baseline, degrees, indexRatio,
                activeThumbRatio, fingerSign, -1f);
            float negativeThumb = thumbTip != null
                ? Vector3.Distance(thumbTip.position, reference)
                : 0f;
            float thumbSign = positiveThumb <= negativeThumb ? 1f : -1f;

            ApplyFingerCurl(joints, baseline, degrees, indexRatio,
                activeThumbRatio, fingerSign, thumbSign);
            for (int i = 0; i < joints.Count; i++)
                _fingerPoseStates[joints[i]] = new FingerPoseState
                {
                    baseline = baseline[i],
                    applied = joints[i].localRotation,
                };
        }

        void RestoreFingerPose()
        {
            foreach (KeyValuePair<Transform, FingerPoseState> entry in _fingerPoseStates)
            {
                if (entry.Key == null) continue;
                if (Quaternion.Angle(entry.Key.localRotation, entry.Value.applied) < .01f)
                    entry.Key.localRotation = entry.Value.baseline;
            }
            _fingerPoseStates.Clear();
        }

        static void ApplyFingerCurl(List<Transform> joints, Quaternion[] baseline,
            float degrees, float indexRatio, float activeThumbRatio,
            float fingerSign, float thumbSign)
        {
            for (int i = 0; i < joints.Count; i++)
            {
                bool thumb = i >= 12;
                bool index = i < 3;
                float ratio = thumb ? activeThumbRatio : index ? indexRatio : 1f;
                float sign = thumb ? thumbSign : fingerSign;
                float amount = degrees * ratio * sign;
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
