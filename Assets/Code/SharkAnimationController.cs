using UnityEngine;

/// Drives the in-place shark clips independently of the game's movement code.
[RequireComponent(typeof(Animator))]
public class SharkAnimationController : MonoBehaviour
{
    [Min(0.01f)] public float cruiseSpeed = 0.22f;
    [Tooltip("Yaw rate in degrees/second that produces a full body bend.")]
    [Min(1f)] public float fullTurnRate = 24f;

    static readonly int Speed = Animator.StringToHash("Speed");
    static readonly int Turn = Animator.StringToHash("Turn");
    static readonly int SwimRate = Animator.StringToHash("SwimRate");
    static readonly int Eat = Animator.StringToHash("Eat");
    Animator animator;
    bool feedingRequested;

    public bool IsFeeding => feedingRequested || (animator != null &&
        (animator.GetCurrentAnimatorStateInfo(0).IsName("Eat") ||
         (animator.IsInTransition(0) && animator.GetNextAnimatorStateInfo(0).IsName("Eat"))));

    void Awake()
    {
        animator = GetComponent<Animator>();
        animator.applyRootMotion = false;
    }

    void Update()
    {
        if (feedingRequested && animator.GetCurrentAnimatorStateInfo(0).IsName("Eat"))
            feedingRequested = false;
    }

    /// Call from movement code each frame. Positive yaw turns right, negative turns left.
    public void SetLocomotion(float metresPerSecond, float yawDegreesPerSecond, bool gliding = false)
    {
        float ratio = Mathf.Max(0f, metresPerSecond) / Mathf.Max(0.01f, cruiseSpeed);
        animator.SetFloat(Speed, gliding ? 0f : Mathf.Clamp01(ratio * 0.5f), 0.18f, Time.deltaTime);
        animator.SetFloat(Turn, Mathf.Clamp(yawDegreesPerSecond / Mathf.Max(1f, fullTurnRate), -1f, 1f),
            0.18f, Time.deltaTime);
        // Only Locomotion uses this multiplier: a stationary shark can still eat.
        animator.SetFloat(SwimRate, Mathf.Clamp(Mathf.Sqrt(ratio), 0.4f, 1.4f));
    }

    /// Returns false while a bite is already queued or playing.
    public bool Feed()
    {
        if (IsFeeding || !isActiveAndEnabled || animator.runtimeAnimatorController == null) return false;
        feedingRequested = true;
        animator.SetTrigger(Eat);
        return true;
    }

    /// Starts (or cleanly restarts) the bite clip immediately, e.g. when eating several prey in quick succession.
    public void ForceFeed()
    {
        if (!isActiveAndEnabled || animator == null || animator.runtimeAnimatorController == null) return;
        if (Feed()) return;
        feedingRequested = false;
        animator.ResetTrigger(Eat);
        animator.CrossFadeInFixedTime("Eat", 0.04f, 0, 0f);
    }

    void OnDisable()
    {
        feedingRequested = false;
        if (animator != null) animator.ResetTrigger(Eat);
    }
}
