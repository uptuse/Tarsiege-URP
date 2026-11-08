using UnityEngine;

[DisallowMultipleComponent]
public sealed class StartupProceduralRigMotion : MonoBehaviour
{
    public StartupPresentationActor actor;
    [Range(0f, 1f)] public float phase;

    private Transform spine;
    private Transform head;
    private Transform shoulderLeft;
    private Transform shoulderRight;
    private Transform armLeft;
    private Transform armRight;
    private Quaternion spineRest;
    private Quaternion headRest;
    private Quaternion shoulderLeftRest;
    private Quaternion shoulderRightRest;
    private Quaternion armLeftRest;
    private Quaternion armRightRest;

    private void OnEnable()
    {
        spine = FindBone("spine_03.x");
        head = FindBone("head.x");
        shoulderLeft = FindBone("shoulder.l");
        shoulderRight = FindBone("shoulder.r");
        armLeft = FindBone("arm_stretch.l");
        armRight = FindBone("arm_stretch.r");
        spineRest = Rest(spine);
        headRest = Rest(head);
        shoulderLeftRest = Rest(shoulderLeft);
        shoulderRightRest = Rest(shoulderRight);
        armLeftRest = Rest(armLeft);
        armRightRest = Rest(armRight);
    }

    private void LateUpdate()
    {
        float t = Time.unscaledTime * 0.78f + phase * Mathf.PI * 2f;
        float selectedWeight = actor != null && actor.selected ? 1f : 0.34f;
        float breath = Mathf.Sin(t) * selectedWeight;
        float counter = Mathf.Sin(t * 0.57f + 0.8f) * selectedWeight;

        Apply(spine, spineRest, new Vector3(breath * 0.85f, counter * 1.25f, breath * 0.45f));
        Apply(head, headRest, new Vector3(-breath * 0.35f, -counter * 1.5f, counter * 0.25f));
        Apply(shoulderLeft, shoulderLeftRest, new Vector3(counter * 0.55f, breath * 0.35f, breath * 1.2f));
        Apply(shoulderRight, shoulderRightRest, new Vector3(-counter * 0.55f, -breath * 0.35f, -breath * 1.2f));
        Apply(armLeft, armLeftRest, new Vector3(counter * 1.6f, breath * 0.55f, breath * 0.8f));
        Apply(armRight, armRightRest, new Vector3(-counter * 1.6f, -breath * 0.55f, -breath * 0.8f));
    }

    private Transform FindBone(string boneName)
    {
        foreach (Transform candidate in GetComponentsInChildren<Transform>(true))
            if (candidate.name == boneName)
                return candidate;
        return null;
    }

    private static Quaternion Rest(Transform bone)
    {
        return bone != null ? bone.localRotation : Quaternion.identity;
    }

    private static void Apply(Transform bone, Quaternion rest, Vector3 euler)
    {
        if (bone != null)
            bone.localRotation = rest * Quaternion.Euler(euler);
    }
}
