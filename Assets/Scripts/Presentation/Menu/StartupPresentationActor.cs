using UnityEngine;

[DisallowMultipleComponent]
public sealed class StartupPresentationActor : MonoBehaviour
{
    [Range(0f, 1f)] public float phase;
    [Range(0, 9)] public int clipIndex = 9;
    [Range(0, 9)] public int selectedClipIndex = 5;
    [Min(2f)] public float selectedRepeatSeconds = 8f;
    public bool selected;
    [Min(0f)] public float idleBob = 0.025f;
    [Min(0f)] public float idleTurn = 0.7f;
    [Min(0f)] public float selectedBob = 0.045f;
    [Min(0f)] public float selectedTurn = 1.2f;
    [Min(0f)] public float selectedForward = 0.16f;
    [Min(0f)] public float selectedScale = 0.025f;
    [Min(0.1f)] public float idleAnimatorSettleSeconds = 3f;

    private Vector3 restLocalPosition;
    private Quaternion restLocalRotation;
    private Vector3 restLocalScale;
    private float nextSelectedReplay;
    private float idleAnimatorFreezeAt;
    private float selectionBlend;
    private Renderer selectionIndicator;
    private Vector3 selectionIndicatorScale;
    private Animator[] animators;

    private void OnEnable()
    {
        restLocalPosition = transform.localPosition;
        restLocalRotation = transform.localRotation;
        restLocalScale = transform.localScale;
        animators = GetComponentsInChildren<Animator>(true);
        selectionBlend = selected ? 1f : 0f;
        Transform indicator = transform.Find("Selection Halo");
        selectionIndicator = indicator != null ? indicator.GetComponent<Renderer>() : null;
        selectionIndicatorScale = indicator != null ? indicator.localScale : Vector3.one;

        PlayClip(selected ? selectedClipIndex : clipIndex, selected ? 0f : phase);
        UpdateIndicator();
    }

    private void LateUpdate()
    {
        if (selected && Time.unscaledTime >= nextSelectedReplay)
            PlayClip(selectedClipIndex, 0f);

        if (!selected && Time.unscaledTime >= idleAnimatorFreezeAt)
            SetAnimatorsEnabled(false);

        selectionBlend = Mathf.MoveTowards(selectionBlend, selected ? 1f : 0f, Time.unscaledDeltaTime * 3.2f);

        float t = Time.unscaledTime * 0.72f + phase * Mathf.PI * 2f;
        float bob = selected ? selectedBob : idleBob;
        float turn = selected ? selectedTurn : idleTurn;
        float breathing = Mathf.Sin(t) * bob;
        float yaw = Mathf.Sin(t * 0.53f) * turn;
        float roll = Mathf.Sin(t * 0.37f + 1.1f) * turn * 0.16f;

        transform.localPosition = restLocalPosition + Vector3.back * (selectedForward * selectionBlend) + Vector3.up * breathing;
        transform.localRotation = restLocalRotation * Quaternion.Euler(0f, yaw, roll);
        transform.localScale = restLocalScale * (1f + selectedScale * selectionBlend);

        if (selectionIndicator != null && selected)
            selectionIndicator.transform.localScale = selectionIndicatorScale * (1f + Mathf.Sin(t * 1.9f) * 0.045f);
    }

    public void SetSelected(bool value)
    {
        if (selected == value)
            return;

        selected = value;
        PlayClip(value ? selectedClipIndex : clipIndex, value ? 0f : phase);
        UpdateIndicator();
    }

    private void PlayClip(int index, float normalizedTime)
    {
        if (animators == null || animators.Length == 0)
            animators = GetComponentsInChildren<Animator>(true);

        foreach (Animator animator in animators)
        {
            animator.enabled = true;
            animator.SetInteger("ClipIndex", index);
            animator.Play(0, 0, normalizedTime);
        }

        if (index == selectedClipIndex)
            nextSelectedReplay = Time.unscaledTime + selectedRepeatSeconds;
        else
            idleAnimatorFreezeAt = Time.unscaledTime + idleAnimatorSettleSeconds;
    }

    private void SetAnimatorsEnabled(bool value)
    {
        if (animators == null)
            return;

        foreach (Animator animator in animators)
            if (animator != null && animator.enabled != value)
                animator.enabled = value;
    }

    private void UpdateIndicator()
    {
        if (selectionIndicator != null)
        {
            selectionIndicator.enabled = selected;
            selectionIndicator.transform.localScale = selectionIndicatorScale;
        }
    }
}
