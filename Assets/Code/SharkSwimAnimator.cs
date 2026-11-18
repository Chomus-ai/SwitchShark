using UnityEngine;

/// <summary>
/// Connects SwitchShark movement and eating to the six in-place shark animations.
/// Serialized timing values remain compatible with the existing scene.
/// </summary>
public class SharkSwimAnimator : MonoBehaviour
{
    [SerializeField] private SharkRise shark;
    [SerializeField] private Animator animator;

    [Header("Animation speed (1 = the clip's own speed, 0.75 tail beats per second)")]
    [Tooltip("While the shark is resting (Intro).")]
    [SerializeField] private float restingAnimSpeed = 0.4f;
    [Tooltip("Animation speed when the shark moves at 'Reference Speed'.")]
    [SerializeField] private float cruiseAnimSpeed = 1.2f;
    [Tooltip("The swimming speed (game units per second) that should give 'Cruise Anim Speed'. " +
             "Use SharkRise's Forward Speed.")]
    [SerializeField] private float referenceSpeed = 5f;
    [SerializeField] private float maxAnimSpeed = 2.5f;
    [Tooltip("Seconds of smoothing so the tail doesn't jerk when the speed changes.")]
    [SerializeField] private float smoothing = 0.2f;

    private float current;
    private float previousYaw;
    private SharkAnimationController animationDriver;
    private SharkEater eater;

    private void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (shark == null) shark = GetComponentInParent<SharkRise>();

        if (animator == null)
            Debug.LogError("SharkSwimAnimator: no Animator found. Assign one.", this);
        if (shark == null)
            Debug.LogError("SharkSwimAnimator: no SharkRise found. Assign one.", this);

        current = restingAnimSpeed;
        if (animator != null)
        {
            animationDriver = animator.GetComponent<SharkAnimationController>();
            if (animationDriver == null)
                animationDriver = animator.gameObject.AddComponent<SharkAnimationController>();
            animator.speed = 1f;
        }
        if (shark != null) eater = shark.GetComponent<SharkEater>();
    }

    private void OnEnable()
    {
        previousYaw = shark != null ? shark.transform.eulerAngles.y : 0f;
        current = restingAnimSpeed;
        if (eater != null) eater.FishEaten += OnFishEaten;
    }

    private void OnDisable()
    {
        if (eater != null) eater.FishEaten -= OnFishEaten;
    }

    private void OnFishEaten(string species, int points)
    {
        if (animationDriver != null) animationDriver.Feed();
    }

    private void Update()
    {
        if (animator == null || shark == null || animationDriver == null) return;

        float speed = shark.CurrentSpeed;
        float target = speed <= 0.01f
            ? restingAnimSpeed
            : Mathf.Min(maxAnimSpeed, cruiseAnimSpeed * speed / Mathf.Max(0.01f, referenceSpeed));

        float k = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, smoothing));
        current = Mathf.Lerp(current, target, k);
        float yaw = shark.transform.eulerAngles.y;
        float yawRate = Time.deltaTime > 0f ? Mathf.DeltaAngle(previousYaw, yaw) / Time.deltaTime : 0f;
        previousYaw = yaw;
        animationDriver.cruiseSpeed = referenceSpeed;
        animationDriver.SetLocomotion(speed, yawRate, speed <= 0.01f);
        // Scale locomotion only, so a stationary shark can finish its bite.
        animator.SetFloat("SwimRate", current);
    }
}
