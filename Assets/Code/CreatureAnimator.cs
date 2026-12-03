using UnityEngine;

/// <summary>
/// Plays an imported creature's own animations across all packs (HD models, Monsters of the Deep,
/// Saltwater Fish, Antarctic Krill): starts swimming, accelerates / switches to fast/flee clips
/// during chases or escapes, and plays Eat / Bite / Attack / Feed clips (with a subtle chomp surge
/// fallback for fish without a dedicated bite clip).
/// </summary>
public class CreatureAnimator : MonoBehaviour
{
    [Tooltip("State to play while swimming. The first one the controller has is used.")]
    [SerializeField] private string[] swimStates =
    {
        "Swim", "swim", "Swimming", "swimming", "Swim Forward", "swim slow",
        "BristlemouthRig|Swim", "FireflySquidRig|Swim", "GlassSquidRig|Swim",
        "Angler_Fish_Swim", "Gilda_Swim", "Vampire_Squid_Fin_Flap", "Vampire_Squid_Idle", "Pulse"
    };
    [Tooltip("Looping state to play while fleeing or chasing fast (optional).")]
    [SerializeField] private string[] fastSwimStates = { "SwimFast", "swim fast", "Swim Fast", "Fast Swim", "Flee", "Run" };
    [Tooltip("One-shot escape burst clip (e.g. prawn TailFlip) that plays briefly then returns to fast swim.")]
    [SerializeField] private string[] escapeBurstStates = { "TailFlip" };
    [Tooltip("State to play for eating / biting / attacking.")]
    [SerializeField] private string[] biteStates =
    {
        "Eat", "Bite", "bite", "Angler_Fish_Bite", "attack", "attack 1", "attack 2", "Attack", "Attack 1", "Attack 2", "Feed"
    };
    [SerializeField, Range(0.5f, 2f)] private float speedVariation = 1.15f;

    private Animator animator;
    private int swimHash, fastSwimHash, escapeBurstHash, biteHash, speedParamHash;
    private bool hasSpeedParam, playingFast, biting;
    private float baseSpeed = 1f;
    private float urgency;
    private float nextEscapeBurstTime;
    private float biteFallbackTimer;
    private Vector3 restScale;
    private bool hasRestScale;

    private void Awake()
    {
        animator = GetComponentInChildren<Animator>();
        // Keep Update() disabled unless the brief procedural bite-pulse fallback is actively running.
        enabled = false;
    }

    private void OnEnable()
    {
        playingFast = false;
        biting = false;
        urgency = 0f;
        nextEscapeBurstTime = 0f;
        biteFallbackTimer = 0f;

        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        animator.cullingMode = AnimatorCullingMode.CullCompletely;

        swimHash = FirstState(swimStates);
        fastSwimHash = FirstState(fastSwimStates);
        escapeBurstHash = FirstState(escapeBurstStates);
        biteHash = FirstState(biteStates);
        hasSpeedParam = false;
        speedParamHash = 0;

        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            string n = p.name.ToLowerInvariant();
            if (p.type == AnimatorControllerParameterType.Bool && n.Contains("swim")) animator.SetBool(p.nameHash, true);
            if (p.type == AnimatorControllerParameterType.Float && (n == "speed" || n.Contains("swimspeed")))
            {
                hasSpeedParam = true;
                speedParamHash = p.nameHash;
                animator.SetFloat(speedParamHash, 1f);
            }
        }

        baseSpeed = Random.Range(1f / speedVariation, speedVariation);
        animator.speed = baseSpeed;
        if (swimHash != 0) animator.Play(swimHash, 0, Random.value);
    }

    private void OnDisable()
    {
        CancelInvoke(nameof(BackToSwim));
        if (hasRestScale && biteFallbackTimer > 0f)
        {
            transform.localScale = restScale;
            biteFallbackTimer = 0f;
        }
    }

    /// <summary>0 = calm cruising, 1 = sprinting (fleeing a predator or chasing prey).</summary>
    public void SetUrgency(float level)
    {
        level = Mathf.Clamp01(level);
        if (Mathf.Abs(level - urgency) < 0.04f) return;
        urgency = level;
        if (animator == null || animator.runtimeAnimatorController == null) return;

        animator.speed = baseSpeed * Mathf.Lerp(1f, 2.6f, urgency);
        if (hasSpeedParam) animator.SetFloat(speedParamHash, Mathf.Lerp(1f, 1.5f, urgency));

        if (!biting && fastSwimHash != 0)
        {
            if (urgency > 0.45f && !playingFast)
            {
                playingFast = true;
                animator.CrossFadeInFixedTime(fastSwimHash, 0.1f, 0);
            }
            else if (urgency < 0.25f && playingFast && swimHash != 0)
            {
                playingFast = false;
                animator.CrossFadeInFixedTime(swimHash, 0.2f, 0);
            }
        }
        else if (!biting && escapeBurstHash != 0 && urgency > 0.55f && Time.time >= nextEscapeBurstTime)
        {
            // One-shot escape flip (e.g. prawn TailFlip): play briskly then return immediately to rapid Swim.
            nextEscapeBurstTime = Time.time + 1.4f;
            animator.CrossFadeInFixedTime(escapeBurstHash, 0.04f, 0);
            CancelInvoke(nameof(BackToSwim));
            Invoke(nameof(BackToSwim), 0.48f);
        }
    }

    /// <summary>Plays the bite / attack / eat clip (or a quick chomp surge if the rig has no bite clip).</summary>
    public void Bite()
    {
        if (animator != null && biteHash != 0)
        {
            biting = true;
            playingFast = false;
            animator.speed = Mathf.Max(baseSpeed * 1.25f, 1.15f);
            animator.CrossFadeInFixedTime(biteHash, 0.06f, 0);
            CancelInvoke(nameof(BackToSwim));
            Invoke(nameof(BackToSwim), 0.85f);
            return;
        }

        // Procedural chomp surge fallback so creatures without a dedicated bite clip still visibly lunge/snap.
        if (biteFallbackTimer <= 0f)
        {
            restScale = transform.localScale;
            hasRestScale = true;
        }
        biteFallbackTimer = 0.28f;
        enabled = true;
    }

    private void Update()
    {
        if (biteFallbackTimer <= 0f || !hasRestScale)
        {
            enabled = false;
            return;
        }
        biteFallbackTimer -= Time.deltaTime;
        if (biteFallbackTimer <= 0f)
        {
            transform.localScale = restScale;
            enabled = false;
            return;
        }
        float t = 1f - biteFallbackTimer / 0.28f;
        float pulse = Mathf.Sin(t * Mathf.PI);
        transform.localScale = new Vector3(
            restScale.x * (1f + 0.08f * pulse),
            restScale.y * (1f + 0.12f * pulse),
            restScale.z * (1f + 0.14f * pulse));
    }

    private void BackToSwim()
    {
        biting = false;
        if (animator == null) return;
        animator.speed = baseSpeed * Mathf.Lerp(1f, 2.6f, urgency);
        int resume = (urgency > 0.45f && fastSwimHash != 0) ? fastSwimHash : swimHash;
        playingFast = resume == fastSwimHash && fastSwimHash != 0;
        if (resume != 0) animator.CrossFadeInFixedTime(resume, 0.16f, 0);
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
