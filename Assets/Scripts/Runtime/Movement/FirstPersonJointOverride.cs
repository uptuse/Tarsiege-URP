using System;
using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// One authored correction on top of the solved first-person arm pose.
    ///
    /// Rotation deltas apply to ANY humanoid bone after the IK solve and finger
    /// curl, so clavicles, forearm twist, and individual finger joints are all
    /// reachable. A pin additionally freezes that joint's camera-space position:
    /// the solver routes the chain THROUGH the pinned point instead of deriving
    /// it from the elbow pole, which is what makes "nail this elbow where I put
    /// it" hold while everything else keeps solving.
    /// </summary>
    [Serializable]
    public struct FirstPersonJointOverride
    {
        public HumanBodyBones bone;

        [Tooltip("Local-space rotation delta applied after the solve.")]
        public Vector3 localEuler;

        [Tooltip("Freeze this joint at pinCameraPosition. Only the elbow bones " +
                 "(LeftLowerArm / RightLowerArm) change the solve; every other " +
                 "bone treats a pin as 'do not auto-clear my rotation'.")]
        public bool pinned;

        [Tooltip("Camera-space position the pin holds, so the pin survives the " +
                 "player turning around.")]
        public Vector3 pinCameraPosition;

        public bool IsIdentity => localEuler == Vector3.zero && !pinned;
    }
}
