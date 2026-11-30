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
    [SerializeField] private float followSmoothing = 0.12f;
    [SerializeField] private float cameraRadius = 0.1f;
    [SerializeField] private float floorClearance = 0.6f;
    [SerializeField] private LayerMask cameraCollision = 1 << 3;

    private SharkRise shark;
    private GameManager manager;
    private Camera view;
    private CinemachineBrain brain;
    private bool controlling, brainWasEnabled;
    private Vector3 bodyCentre, focus, focusVelocity;
    private float currentDistance;

    private void Start()
    {
        shark = GetComponent<SharkRise>();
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
    }

    private void Update()
    {
        bool wanted = view != null && shark != null && manager != null &&
            manager.InputProvider is PlayerInputProvider input && input.DesktopSwimming;
        if (wanted == controlling) return;
        if (!wanted) { RestoreCamera(); return; }
        controlling = true;
        brainWasEnabled = brain != null && brain.enabled;
        if (brain != null) brain.enabled = false;
        focus = transform.TransformPoint(bodyCentre) + Vector3.up * lookHeight;
        focusVelocity = Vector3.zero;
        currentDistance = distance;
    }

    private void LateUpdate()
    {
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
        view.transform.SetPositionAndRotation(position, Quaternion.LookRotation(focus - position));
    }

    private void RestoreCamera()
    {
        if (!controlling) return;
        if (brain != null) brain.enabled = brainWasEnabled;
        controlling = false;
    }

    private void OnDisable() => RestoreCamera();
}
