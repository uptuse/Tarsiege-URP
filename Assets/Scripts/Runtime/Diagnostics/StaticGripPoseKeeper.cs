using System.Collections.Generic;
using UnityEngine;

namespace Tarsiege.Diagnostics
{
    /// <summary>
    /// Preserves the deliberately authored fixed finger pose after the Animator
    /// evaluates. The QA rig needs a static grip, not finger animation.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class StaticGripPoseKeeper : MonoBehaviour
    {
        readonly List<Transform> joints = new List<Transform>(30);
        readonly List<Quaternion> authoredRotations = new List<Quaternion>(30);

        static readonly HumanBodyBones[] FingerBones =
        {
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate,
            HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleProximal,
            HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate,
            HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleProximal,
            HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate,
            HumanBodyBones.RightThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate,
            HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleProximal,
            HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate,
            HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleProximal,
            HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate,
            HumanBodyBones.LeftThumbDistal,
        };

        void Awake()
        {
            Animator animator = GetComponent<Animator>();
            if (animator == null || !animator.isHuman)
            {
                enabled = false;
                return;
            }

            foreach (HumanBodyBones bone in FingerBones)
            {
                Transform joint = animator.GetBoneTransform(bone);
                if (joint == null) continue;
                joints.Add(joint);
                authoredRotations.Add(joint.localRotation);
            }
        }

void LateUpdate()
        {
            ApplyNow();
        }
    

public void ApplyNow()
        {
            for (int i = 0; i < joints.Count; i++)
                joints[i].localRotation = authoredRotations[i];
        }
}
}
