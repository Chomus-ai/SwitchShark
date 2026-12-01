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
    private Vector3 baseLocalPosition;
    private Quaternion baseLocalRotation;
    private bool capturedBasePose;
    private float sharkLength = 1f;
    private float biteVisualTimer;
    private int biteShakeSign = 1;
    private const float BiteVisualDuration = 0.38f;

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
            if (animator.transform != transform.root)
            {
                baseLocalPosition = animator.transform.localPosition;
                baseLocalRotation = animator.transform.localRotation;
                capturedBasePose = true;
            }
        }
        if (shark != null)
        {
            sharkLength = Mathf.Max(0.25f, MeshMeasure.Length(shark.gameObject));
            eater = shark.GetComponent<SharkEater>();
            if (eater == null) eater = shark.GetComponentInChildren<SharkEater>();
            if (eater == null) eater = shark.GetComponentInParent<SharkEater>();
        }
    }

    private void OnEnable()
    {
        previousYaw = shark != null ? shark.transform.eulerAngles.y : 0f;
        current = restingAnimSpeed;
        biteVisualTimer = 0f;
        if (eater != null) eater.FishEaten += OnFishEaten;
    }

    private void OnDisable()
    {
        if (eater != null) eater.FishEaten -= OnFishEaten;
        if (capturedBasePose && animator != null)
        {
            animator.transform.localPosition = baseLocalPosition;
            animator.transform.localRotation = baseLocalRotation;
        }
    }

    private void OnFishEaten(string species, int points)
    {
        if (animationDriver != null) animationDriver.ForceFeed();
        biteVisualTimer = BiteVisualDuration;
        biteShakeSign = -biteShakeSign;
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

    private void LateUpdate()
    {
        if (!capturedBasePose || animator == null || shark == null) return;
        if (biteVisualTimer <= 0f) return;

        biteVisualTimer = Mathf.Max(0f, biteVisualTimer - Time.deltaTime);
        float t = 1f - biteVisualTimer / BiteVisualDuration; // 0 -> 1 over the bite
        if (biteVisualTimer <= 0f)
        {
            animator.transform.localPosition = baseLocalPosition;
            animator.transform.localRotation = baseLocalRotation;
            return;
        }

        // Crisp lunge + upward snout-open + chomp shake visible from behind without moving the gameplay root.
        float envelope = Mathf.Sin(t * Mathf.PI);
        float worldLunge = Mathf.Sin(Mathf.Min(1f, t * 1.4f) * Mathf.PI) * sharkLength * 0.14f;
        float pitch = (t < 0.45f ? -Mathf.Sin(t / 0.45f * Mathf.PI) * 8.5f : Mathf.Sin((t - 0.45f) / 0.55f * Mathf.PI) * 4.5f);
        float shakeYaw = Mathf.Sin(t * Mathf.PI * 3f) * envelope * 6.5f * biteShakeSign;

        Transform parent = animator.transform.parent;
        Vector3 lungeOffset = parent != null
            ? parent.InverseTransformVector(shark.transform.forward * worldLunge)
            : shark.transform.forward * worldLunge;
        Vector3 rightInParent = parent != null ? parent.InverseTransformDirection(shark.transform.right) : Vector3.right;
        Vector3 upInParent = parent != null ? parent.InverseTransformDirection(shark.transform.up) : Vector3.up;

        animator.transform.localPosition = baseLocalPosition + lungeOffset;
        Quaternion accent = Quaternion.AngleAxis(shakeYaw, upInParent) * Quaternion.AngleAxis(pitch, rightInParent);
        animator.transform.localRotation = accent * baseLocalRotation;
    }
}
