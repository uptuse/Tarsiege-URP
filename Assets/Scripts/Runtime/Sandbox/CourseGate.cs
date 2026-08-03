using UnityEngine;

namespace Tarsiege
{
    /// <summary>
    /// Per-gate trigger relay. The forge builds a trigger collider on each gate child
    /// and this component (added by the forge or by PracticeCourse.Start) reports
    /// player pass-throughs to the parent course.
    ///
    /// <para>Top-level and in its own file on purpose: Unity binds one MonoScript per
    /// file by filename, and a nested MonoBehaviour never gets one at all. Without a
    /// MonoScript this serializes into a scene or prefab as a field-less stub — the
    /// two fields below would be dropped — that loads in the editor and kills the
    /// player build.</para>
    /// </summary>
    public class CourseGate : MonoBehaviour
    {
        public int index;
        public PracticeCourse course;

        void OnTriggerEnter(Collider other)
        {
            if (course == null) return;
            if (other.GetComponentInParent<PlayerAvatar>() == null) return;
            course.OnGatePassed(index);
        }
    }
}
