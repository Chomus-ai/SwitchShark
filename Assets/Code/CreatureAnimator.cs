using UnityEngine;

/// <summary>
/// Plays an imported creature's own animations (Monsters of the Deep, Antarctic Krill, ...):
/// starts its swim state, flips any "swimming" bools on, and can play a bite.
/// Added by SwitchShark > Set Up Imported Creatures; works with any Animator controller,
/// silently skipping states or parameters the controller doesn't have.
/// </summary>
public class CreatureAnimator : MonoBehaviour
{
    [Tooltip("State to play while swimming. The first one the controller has is used.")]
    [SerializeField] private string[] swimStates = { "Swim", "swim", "Swimming", "swimming", "Swim Forward" };
    [Tooltip("State to play for a bite (predators).")]
    [SerializeField] private string[] biteStates = { "Bite", "bite", "Attack" };
    [SerializeField, Range(0.5f, 2f)] private float speedVariation = 1.15f;

    private Animator animator;
    private int swimHash, biteHash;

    private void Awake()
    {
        animator = GetComponentInChildren<Animator>();
    }

    private void OnEnable()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;

        swimHash = FirstState(swimStates);
        biteHash = FirstState(biteStates);

        // Controllers that switch states with bools / floats: say "we're swimming".
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            string n = p.name.ToLowerInvariant();
            if (p.type == AnimatorControllerParameterType.Bool && n.Contains("swim")) animator.SetBool(p.nameHash, true);
            if (p.type == AnimatorControllerParameterType.Float && (n == "speed" || n.Contains("swimspeed"))) animator.SetFloat(p.nameHash, 1f);
        }

        // Pooled fish are re-enabled, so restart the swim each time, at a slightly random speed/phase.
        animator.speed = Random.Range(1f / speedVariation, speedVariation);
        if (swimHash != 0) animator.Play(swimHash, 0, Random.value);
    }

    /// <summary>Plays the bite (if the controller has one), then goes back to swimming.</summary>
    public void Bite()
    {
        if (animator == null || biteHash == 0) return;
        animator.CrossFadeInFixedTime(biteHash, 0.08f, 0);
        CancelInvoke(nameof(BackToSwim));
        Invoke(nameof(BackToSwim), 0.9f);
    }

    private void BackToSwim()
    {
        if (animator != null && swimHash != 0) animator.CrossFadeInFixedTime(swimHash, 0.2f, 0);
    }

    private int FirstState(string[] names)
    {
        foreach (string n in names)
        {
            int hash = Animator.StringToHash(n);
            if (animator.HasState(0, hash)) return hash;
        }
        return 0;
    }
}
