using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Student 2 style third-person view for desktop gameplay. SharkRise still owns swimming.</summary>
[DefaultExecutionOrder(250)]
public class DesktopSwimCamera : MonoBehaviour
{
    [SerializeField] private float distance = 2f;
    [SerializeField] private Vector2 zoomRange = new Vector2(0.8f, 8f);
    [Tooltip("Offset from the shark's body centre. Zero keeps the shark centred on the museum screen.")]
    [SerializeField] private float lookHeight;
    [SerializeField, Range(0.2f, 0.6f)] private float framingY = 0.28f;
    [Tooltip("Field of view during desktop swimming (matches 3DBack's 45 deg lens).")]
    [SerializeField] private float gameplayFov = 45f;
    [Tooltip("Seconds to glide smoothly from the opening cutscene camera into the gameplay camera.")]
    [SerializeField, Min(0f)] private float transitionDuration = 1.4f;
    [SerializeField] private float followSmoothing = 0.12f;
    [SerializeField] private float cameraRadius = 0.1f;
    [SerializeField] private float floorClearance = 0.6f;
    [SerializeField] private LayerMask cameraCollision = 1 << 3;

    private SharkRise shark;
    private SharkSwimEffects swimEffects;
    private GameManager manager;
    private Camera view;
    private CinemachineBrain brain;
    private bool controlling, brainWasEnabled;
    private Vector3 bodyCentre, focus, focusVelocity;
    private float currentDistance;
    private Vector3 blendStartOffset;
    private Quaternion blendStartRotation;
    private float blendStartFov, blendElapsed;

    /// <summary>True while this camera owns the main camera (read by SharkSwimEffects so it doesn't overwrite FOV).</summary>
    public bool IsControlling => controlling;

    private void Start()
    {
        shark = GetComponent<SharkRise>();
        swimEffects = GetComponent<SharkSwimEffects>();
        manager = FindAnyObjectByType<GameManager>();
        view = Camera.main;
        if (view != null) brain = view.GetComponent<CinemachineBrain>();
        Bounds? bounds = null;
        foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
        {
            if (renderer is ParticleSystemRenderer) continue;
            if (!bounds.HasValue) bounds = renderer.bounds;
            else { Bounds combined = bounds.Value; combined.Encapsulate(renderer.bounds); bounds = combined; }
        }
        bodyCentre = bounds.HasValue ? transform.InverseTransformPoint(bounds.Value.center) : Vector3.zero;
        if (manager != null) manager.StateChanged += HandleStateChanged;
    }

    private void OnDestroy()
    {
        if (manager != null) manager.StateChanged -= HandleStateChanged;
    }

    private void HandleStateChanged(GameState previous, GameState next) => SyncControlState();

    private void Update() => SyncControlState();

    private void SyncControlState()
    {
        bool wanted = view != null && shark != null && manager != null &&
            manager.InputProvider is PlayerInputProvider input && input.DesktopSwimming;
        if (wanted == controlling) return;
        if (!wanted) { RestoreCamera(); return; }

        // Capture the live cutscene/Cinemachine camera pose BEFORE disabling the brain so there is zero jump.
        controlling = true;
        blendStartOffset = view.transform.position - transform.position;
        blendStartRotation = view.transform.rotation;
        blendStartFov = view.fieldOfView > 1f ? view.fieldOfView : gameplayFov;
        blendElapsed = 0f;

        brainWasEnabled = brain != null && brain.enabled;
        if (brain != null) brain.enabled = false;
        focus = transform.TransformPoint(bodyCentre) + Vector3.up * lookHeight;
        focusVelocity = Vector3.zero;
        currentDistance = distance;
    }

    private void LateUpdate()
    {
        SyncControlState();
        if (!controlling || view == null) return;
        if (manager.InputProvider is PlayerInputProvider input && input.DesktopControlActive && Mouse.current != null)
        {
            float scroll = Mouse.current.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f) distance *= 1f - Mathf.Sign(scroll) * 0.1f;
            distance = Mathf.Clamp(distance, zoomRange.x, zoomRange.y);
        }
        Vector3 target = transform.TransformPoint(bodyCentre) + Vector3.up * lookHeight;
        focus = Vector3.SmoothDamp(focus, target, ref focusVelocity, followSmoothing);
        Vector3 backward = -(Quaternion.Euler(-shark.DesktopPitch, transform.eulerAngles.y, 0f) * Vector3.forward);
        float wanted = distance;
        if (Physics.SphereCast(focus, cameraRadius, backward, out RaycastHit hit, distance,
                              cameraCollision, QueryTriggerInteraction.Ignore))
            wanted = Mathf.Max(0.3f, hit.distance - cameraRadius);
        currentDistance = wanted < currentDistance ? wanted : Mathf.MoveTowards(currentDistance, wanted, 4f * Time.deltaTime);
        Vector3 position = focus + backward * currentDistance;
        if (Physics.Raycast(position + Vector3.up * 30f, Vector3.down, out RaycastHit ground, 60f,
                            cameraCollision, QueryTriggerInteraction.Ignore))
            position.y = Mathf.Max(position.y, ground.point.y + floorClearance);
        position.y = Mathf.Min(position.y, OceanZones.SurfaceY - 0.2f);
        Vector3 forward = (focus - position).normalized;
        Vector3 up = Quaternion.LookRotation(forward) * Vector3.up;
        float targetFov = gameplayFov + (swimEffects != null ? swimEffects.FovKickOffset : 0f);
        float aimOffset = (0.5f - framingY) * 2f * Vector3.Distance(focus, position) * Mathf.Tan(targetFov * .5f * Mathf.Deg2Rad);
        // Translate the camera and its aim together so the body sits below centre at every zoom.
        position += up * aimOffset;
        Vector3 framedFocus = focus + up * aimOffset;
        Quaternion targetRot = Quaternion.LookRotation(framedFocus - position);

        if (transitionDuration > 0.01f && blendElapsed < transitionDuration)
        {
            blendElapsed = Mathf.Min(transitionDuration, blendElapsed + Time.deltaTime);
            float s = Mathf.SmoothStep(0f, 1f, blendElapsed / transitionDuration);
            Vector3 blendedPos = Vector3.Lerp(transform.position + blendStartOffset, position, s);
            Quaternion blendedRot = Quaternion.Slerp(blendStartRotation, targetRot, s);
            view.transform.SetPositionAndRotation(blendedPos, blendedRot);
            view.fieldOfView = Mathf.Lerp(blendStartFov, targetFov, s);
        }
        else
        {
            view.transform.SetPositionAndRotation(position, targetRot);
            view.fieldOfView = targetFov;
        }
    }

    private void RestoreCamera()
    {
        if (!controlling) return;
        if (brain != null) brain.enabled = brainWasEnabled;
        controlling = false;
    }

    private void OnDisable() => RestoreCamera();
}
