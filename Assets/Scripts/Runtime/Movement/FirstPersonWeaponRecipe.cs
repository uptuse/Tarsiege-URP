using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One source of truth for a weapon's first-person framing, hands, fingers, and
    /// motion recipe. Every armor tier points at the same asset.
    /// </summary>
    [CreateAssetMenu(menuName = "Let Gravity Wait/First Person/Weapon Recipe")]
    public sealed class FirstPersonWeaponRecipe : ScriptableObject
    {
        public const float MaxElbowHintOffset = 0.5f;

        public string viewmodelId;

        [Header("Framing at 75 degree FOV")]
        public Vector3 anchorPosition;
        public Quaternion anchorRotation = Quaternion.identity;

        [Header("Hands")]
        public bool handsEnabled;
        public bool customLeftGrip;
        public Vector3 leftGripPosition;
        public Vector3 leftGripEuler;
        public Vector3 rightPosition;
        public Vector3 rightEuler;
        public Vector3 rightElbow;
        public Vector3 leftPosition;
        public Vector3 leftEuler;
        public Vector3 leftElbow;

        [Header("Joint overrides")]
        public List<FirstPersonJointOverride> jointOverrides =
            new List<FirstPersonJointOverride>();

        [Header("Fingers")]
        public bool fingerGripEnabled;
        [Range(0f, 100f)] public float rightFingerCurl = 80f;
        [Range(0f, 100f)] public float leftFingerCurl = 55f;
        [Range(0f, 1f)] public float rightIndexCurlRatio = .35f;
        [Range(0f, 1f)] public float thumbCurlRatio = .45f;

        [Header("Animation")]
        public bool animationEnabled;
        [Range(0f, 1f)] public float authoredPositionWeight = .6f;
        [Range(0f, 1f)] public float authoredRotationWeight = .7f;
        public FirstPersonAnimationRecipe animationRecipe;

        public void ApplyTo(WeaponPresentation presentation)
        {
            if (presentation == null) return;
            ApplyFramingTo(presentation);
            ApplyHandsTo(presentation);
            ApplyAnimationTo(presentation);
        }

        public void ApplyFramingTo(WeaponPresentation presentation)
        {
            if (presentation == null) return;
            presentation.firstPersonAnchorPosition = anchorPosition;
            presentation.firstPersonAnchorRotation = anchorRotation;
        }

        public void ApplyHandsTo(WeaponPresentation presentation)
        {
            if (presentation == null) return;
            if (customLeftGrip && presentation.gripL != null)
            {
                presentation.gripL.localPosition = leftGripPosition;
                presentation.gripL.localRotation = Quaternion.Euler(leftGripEuler);
            }
            presentation.firstPersonHandsEnabled = handsEnabled;
            presentation.firstPersonRightHandPositionOffset = rightPosition;
            presentation.firstPersonRightHandEulerOffset = rightEuler;
            presentation.firstPersonRightElbowHintOffset = ClampElbowHint(rightElbow);
            presentation.firstPersonLeftHandPositionOffset = leftPosition;
            presentation.firstPersonLeftHandEulerOffset = leftEuler;
            presentation.firstPersonLeftElbowHintOffset = ClampElbowHint(leftElbow);
            presentation.firstPersonFingerGripEnabled = fingerGripEnabled;
            presentation.firstPersonRightFingerCurl = rightFingerCurl;
            presentation.firstPersonLeftFingerCurl = leftFingerCurl;
            presentation.firstPersonRightIndexCurlRatio = rightIndexCurlRatio;
            presentation.firstPersonThumbCurlRatio = thumbCurlRatio;
            presentation.firstPersonJointOverrides =
                new List<FirstPersonJointOverride>(jointOverrides);
        }

        public void ApplyAnimationTo(WeaponPresentation presentation)
        {
            if (presentation == null) return;
            presentation.firstPersonAnimationEnabled = animationEnabled;
            presentation.firstPersonAnimationPositionWeight = authoredPositionWeight;
            presentation.firstPersonAnimationRotationWeight = authoredRotationWeight;
        }

        public void CaptureFramingFrom(WeaponPresentation presentation)
        {
            anchorPosition = presentation.firstPersonAnchorPosition;
            anchorRotation = presentation.firstPersonAnchorRotation;
        }

        public void CaptureHandsFrom(WeaponPresentation presentation)
        {
            handsEnabled = presentation.firstPersonHandsEnabled;
            if (presentation.gripL != null)
            {
                customLeftGrip = true;
                leftGripPosition = presentation.gripL.localPosition;
                leftGripEuler = presentation.gripL.localEulerAngles;
            }
            rightPosition = presentation.firstPersonRightHandPositionOffset;
            rightEuler = presentation.firstPersonRightHandEulerOffset;
            rightElbow = ClampElbowHint(
                presentation.firstPersonRightElbowHintOffset);
            leftPosition = presentation.firstPersonLeftHandPositionOffset;
            leftEuler = presentation.firstPersonLeftHandEulerOffset;
            leftElbow = ClampElbowHint(
                presentation.firstPersonLeftElbowHintOffset);
            fingerGripEnabled = presentation.firstPersonFingerGripEnabled;
            rightFingerCurl = presentation.firstPersonRightFingerCurl;
            leftFingerCurl = presentation.firstPersonLeftFingerCurl;
            rightIndexCurlRatio = presentation.firstPersonRightIndexCurlRatio;
            thumbCurlRatio = presentation.firstPersonThumbCurlRatio;
            jointOverrides = presentation.firstPersonJointOverrides != null
                ? new List<FirstPersonJointOverride>(
                    presentation.firstPersonJointOverrides)
                : new List<FirstPersonJointOverride>();
        }

        public void CaptureAnimationFrom(WeaponPresentation presentation)
        {
            animationEnabled = presentation.firstPersonAnimationEnabled;
            authoredPositionWeight =
                presentation.firstPersonAnimationPositionWeight;
            authoredRotationWeight =
                presentation.firstPersonAnimationRotationWeight;
        }

        public static Vector3 ClampElbowHint(Vector3 value) => new Vector3(
            Mathf.Clamp(value.x, -MaxElbowHintOffset, MaxElbowHintOffset),
            Mathf.Clamp(value.y, -MaxElbowHintOffset, MaxElbowHintOffset),
            Mathf.Clamp(value.z, -MaxElbowHintOffset, MaxElbowHintOffset));
    }
}
