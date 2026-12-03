using UnityEngine;

/// <summary>
/// Makes the shark's swimming feel physical, on top of its animation:
///   Sediment   : silt clouds kicked up from the seabed when swimming close to it (bigger when faster)
///   Tail wake  : specks stirred up behind the tail. Deeper down they glow blue-green, like real
///                bioluminescent plankton that lights up when disturbed
///   Water push : the drifting marine snow is pushed aside and swirls around the body
///   Speed rush : a burst of stirred water and a small camera FOV kick when swimming fast or boosting
/// All effect objects are created at runtime under "Shark Swim Effects" and follow the shark.
/// Put this on the shark root (the object with SharkRise). Set up by SwitchShark > Build Underwater Scene.
/// </summary>
public class SharkSwimEffects : MonoBehaviour
{
    [SerializeField] private SharkRise shark;
    [Tooltip("Tail bone the wake is emitted from (follows the swim animation). Leave empty to use the back of the body.")]
    [SerializeField] private Transform tail;
    [SerializeField] private LayerMask seabedMask = 1 << 3;

    [Header("Materials")]
    [Tooltip("Soft alpha-blended particle material, for silt.")]
    [SerializeField] private Material dustMaterial;
    [Tooltip("Soft additive particle material, for the glowing wake.")]
    [SerializeField] private Material glowMaterial;
    [Tooltip("The marine snow around the camera, pushed aside by the shark. Found automatically if empty.")]
    [SerializeField] private ParticleSystem marineSnow;

    [Header("Speed")]
    [Tooltip("Normal swimming speed (m/s). Effects scale with speed relative to this.")]
    [SerializeField] private float cruiseSpeed = 3f;

    [Header("Sediment")]
    [Tooltip("Silt is kicked up when the belly is closer than this to the seabed.")]
    [SerializeField] private float sedimentHeight = 2.2f;
    [SerializeField] private float sedimentRate = 22f;
    [SerializeField] private Color shallowSilt = new Color(0.76f, 0.72f, 0.62f, 0.28f);
    [SerializeField] private Color deepSilt = new Color(0.28f, 0.34f, 0.42f, 0.28f);

    [Header("Ocean dust & slipstream")]
    [SerializeField] private float oceanDustRate = 34f;
    [SerializeField] private Color shallowOceanDust = new Color(0.76f, 0.86f, 0.94f, 0.28f);
    [SerializeField] private Color deepOceanDust = new Color(0.45f, 0.62f, 0.78f, 0.32f);

    [Header("Lanternshark belly photophores (blue-green counter-illumination)")]
    [SerializeField] private float photophoreRate = 18f;
    [ColorUsage(true, true)]
    [SerializeField] private Color photophoreGlow = new Color(0.20f, 0.92f, 0.96f, 0.80f);

    [Header("Water push")]
    [SerializeField] private float pushRadius = 1.4f;
    [SerializeField] private float pushStrength = 0.8f;

    [Header("Speed rush")]
    [SerializeField] private float fovKick = 6f;

    private ParticleSystem silt, wake, photophores;
    private Material siltSmokeMat;
    private ParticleSystemForceField push;
    private Transform root;
    private Vector3 lastPosition, velocity;
    private float siltBudget, wakeBudget, photophoreBudget, rush, baseFov;
    private bool wasFast;
    private Camera cam;
    private Behaviour brain;
    private DesktopSwimCamera desktopCamera;

    /// <summary>Extra camera FOV degrees added during fast swimming / boost.</summary>
    public float FovKickOffset => fovKick * Mathf.SmoothStep(0f, 1f, rush);

    private void Start()
    {
        if (shark == null) shark = GetComponent<SharkRise>();
        desktopCamera = GetComponent<DesktopSwimCamera>();
        if (tail == null) tail = FindDeep(transform, "spine_11");
        if (sedimentHeight <= 0.1f) sedimentHeight = 2.2f;
        cam = Camera.main;
        if (cam != null)
        {
            baseFov = cam.fieldOfView;
            brain = cam.GetComponent("CinemachineBrain") as Behaviour;
            if (marineSnow == null)
            {
                Transform snow = cam.transform.Find("Marine Snow");
                if (snow != null) marineSnow = snow.GetComponent<ParticleSystem>();
            }
        }

        // Effects live outside the shark so its tiny root scale doesn't shrink them.
        root = new GameObject("Shark Swim Effects").transform;
        siltSmokeMat = UnderwaterSmokeUtils.CreateVolumetricSmokeMaterial(
            "SeabedSiltSmokeMat", softFadeDist: 1.4f, turbulence: 0.55f, topLightBoost: 0.65f, rimScatter: 0.40f);
        silt = MakeSystem("Sediment", siltSmokeMat != null ? siltSmokeMat : dustMaterial, 1200,
                          lifetime: new Vector2(3.5f, 6.5f), growTo: 3.1f, noise: 0.28f, gravity: 0.004f, isCloud: true);
        // Realistic misty ocean dust & tiny buoyant slipstream micro-bubbles behind the tail.
        wake = MakeSystem("Ocean Dust Wake", dustMaterial != null ? dustMaterial : glowMaterial, 1200,
                          lifetime: new Vector2(1.4f, 2.8f), growTo: 1.35f, noise: 0.28f, gravity: -0.012f);
        // Subtle ice-blue bioluminescent specks trailing from the lanternshark's ventral photophores.
        photophores = MakeSystem("Lanternshark Photophores", glowMaterial != null ? glowMaterial : dustMaterial, 600,
                                 lifetime: new Vector2(0.75f, 1.55f), growTo: 0.45f, noise: 0.22f, gravity: -0.004f);

        var pushGo = new GameObject("Water Push");
        pushGo.transform.SetParent(root, false);
        push = pushGo.AddComponent<ParticleSystemForceField>();
        push.shape = ParticleSystemForceFieldShape.Sphere;
        push.endRange = pushRadius;

        foreach (ParticleSystem ps in new[] { marineSnow, wake, photophores })
        {
            if (ps == null) continue;
            var forces = ps.externalForces;
            forces.enabled = true;
            forces.multiplier = 1f;
        }

        lastPosition = transform.position;
    }

    private void OnDestroy()
    {
        if (siltSmokeMat != null) Destroy(siltSmokeMat);
        if (root != null) Destroy(root.gameObject);
        if (cam != null && brain != null && !brain.enabled) cam.fieldOfView = baseFov;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 position = transform.position;
        velocity = Vector3.Lerp(velocity, (position - lastPosition) / dt, 1f - Mathf.Exp(-dt * 8f));
        lastPosition = position;

        float speed = shark != null ? Mathf.Max(shark.CurrentSpeed, velocity.magnitude) : velocity.magnitude;
        float effort = Mathf.Clamp01(speed / Mathf.Max(0.1f, cruiseSpeed));          // 0 resting .. 1 cruising
        float fast = Mathf.Clamp01((speed / Mathf.Max(0.1f, cruiseSpeed) - 1.2f) / 0.6f); // 0 .. 1 at ~1.8x cruise
        float deep = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.75f, OceanZones.DepthFraction(position.y)));

        root.SetPositionAndRotation(position, transform.rotation);

        UpdateSediment(position, effort, deep, dt);
        UpdateWake(effort, fast, deep, dt);
        UpdatePhotophores(effort, fast, deep, dt);
        UpdatePush(effort);
        UpdateRush(fast, deep, dt);
    }

    private void UpdateSediment(Vector3 position, float effort, float deep, float dt)
    {
        if (effort < 0.05f) return;
        if (!Physics.Raycast(position + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground, sedimentHeight + 0.5f,
                             seabedMask, QueryTriggerInteraction.Ignore)) return;

        float closeness = 1f - Mathf.Clamp01((ground.distance - 0.5f) / sedimentHeight);
        siltBudget += sedimentRate * effort * closeness * closeness * dt;
        Color color = Color.Lerp(shallowSilt, deepSilt, deep);

        while (siltBudget >= 1f)
        {
            siltBudget -= 1f;
            // Along the underside of the body, spreading out and up from the seabed.
            Vector3 along = transform.forward * Random.Range(-0.8f, 0.4f);
            Vector3 side = Vector3.Cross(Vector3.up, transform.forward).normalized * Random.Range(-0.4f, 0.4f);
            Vector3 spread = (side * 2f + Vector3.up * Random.Range(0.4f, 1f)) * Random.Range(0.15f, 0.45f);
            silt.Emit(new ParticleSystem.EmitParams
            {
                position = ground.point + along + side + Vector3.up * 0.05f,
                velocity = spread + velocity * 0.15f,
                startSize = Random.Range(0.25f, 0.6f),
                startColor = color,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void UpdateWake(float effort, float fast, float deep, float dt)
    {
        wakeBudget += oceanDustRate * (effort * effort + fast * 1.4f) * dt;
        Vector3 origin = tail != null ? tail.position : transform.position - transform.forward * 0.7f;
        Color color = Color.Lerp(shallowOceanDust, deepOceanDust, deep);

        while (wakeBudget >= 1f)
        {
            wakeBudget -= 1f;
            bool bubble = Random.value < 0.25f;
            Color tint = bubble
                ? new Color(Mathf.Min(1f, color.r + 0.18f), Mathf.Min(1f, color.g + 0.14f), Mathf.Min(1f, color.b + 0.12f), color.a * 1.25f)
                : color;
            wake.Emit(new ParticleSystem.EmitParams
            {
                position = origin + Random.insideUnitSphere * 0.28f,
                velocity = -transform.forward * Random.Range(0.06f, 0.28f) + Vector3.up * (bubble ? 0.14f : 0.02f) + Random.insideUnitSphere * 0.22f,
                startSize = bubble ? Random.Range(0.01f, 0.022f) : Random.Range(0.022f, 0.055f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void UpdatePhotophores(float effort, float fast, float deep, float dt)
    {
        if (photophores == null) return;
        float glowFactor = Mathf.Lerp(0.2f, 1f, deep) * (0.35f + 0.65f * effort + fast * 0.9f);
        photophoreBudget += photophoreRate * glowFactor * dt;

        while (photophoreBudget >= 1f)
        {
            photophoreBudget -= 1f;
            // Ventral underside & flank photophore trail unique to a lanternshark.
            Vector3 offset = transform.forward * Random.Range(-0.45f, 0.25f)
                           + transform.right * Random.Range(-0.18f, 0.18f)
                           - transform.up * Random.Range(0.04f, 0.14f);
            Color tint = photophoreGlow;
            tint.a *= Random.Range(0.55f, 1f) * Mathf.Lerp(0.45f, 1f, deep);
            photophores.Emit(new ParticleSystem.EmitParams
            {
                position = transform.position + offset,
                velocity = -transform.forward * Random.Range(0.05f, 0.2f) + Random.insideUnitSphere * 0.14f,
                startSize = Random.Range(0.008f, 0.017f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void UpdatePush(float effort)
    {
        // Pushes particles backward along the body and outward from it, with a little swirl.
        push.directionZ = -pushStrength * effort;
        push.gravity = -pushStrength * 0.6f * effort;
        push.rotationSpeed = 0.6f * effort;
    }

    private void UpdateRush(float fast, float deep, float dt)
    {
        bool isFast = fast > 0.5f;
        if (isFast && !wasFast)
        {
            Color dustTint = Color.Lerp(shallowOceanDust, deepOceanDust, deep);
            dustTint.a = Mathf.Min(0.48f, dustTint.a * 1.4f);
            // A burst of stirred ocean dust & fine micro-bubbles as the shark kicks off.
            for (int i = 0; i < 24; i++)
                wake.Emit(new ParticleSystem.EmitParams
                {
                    position = transform.position + Random.insideUnitSphere * 0.38f - transform.forward * 0.35f,
                    velocity = Random.insideUnitSphere * 0.65f - transform.forward * 0.55f + Vector3.up * 0.08f,
                    startSize = Random.Range(0.018f, 0.048f),
                    startColor = dustTint,
                    applyShapeToPosition = false,
                }, 1);
            if (photophores != null)
            {
                for (int i = 0; i < 12; i++)
                    photophores.Emit(new ParticleSystem.EmitParams
                    {
                        position = transform.position + Random.insideUnitSphere * 0.3f - transform.up * 0.08f,
                        velocity = Random.insideUnitSphere * 0.45f - transform.forward * 0.4f,
                        startSize = Random.Range(0.01f, 0.02f),
                        startColor = photophoreGlow,
                        applyShapeToPosition = false,
                    }, 1);
            }
        }
        wasFast = isFast;

        rush = Mathf.MoveTowards(rush, fast, dt * 2f);
        // Only when the camera isn't driven by Cinemachine or DesktopSwimCamera (which blends its own lens).
        if (cam != null && (brain == null || !brain.enabled) && (desktopCamera == null || !desktopCamera.IsControlling))
            cam.fieldOfView = baseFov + FovKickOffset;
    }

    private ParticleSystem MakeSystem(string name, Material material, int max, Vector2 lifetime, float growTo, float noise, float gravity, bool isCloud = false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
        main.startSpeed = 0f;
        main.maxParticles = max;
        main.playOnAwake = false;
        main.gravityModifier = gravity;
        if (isCloud)
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        var shape = ps.shape;
        shape.enabled = false;

        var drag = ps.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.limit = 0f;
        drag.dampen = 0.05f; // water slows everything down
        drag.drag = 0.6f;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, growTo));

        if (isCloud)
        {
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.48f, 0.48f);
        }

        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        var n = ps.noise;
        n.enabled = true;
        n.strength = noise;
        n.frequency = isCloud ? 0.32f : 0.4f;
        n.scrollSpeed = isCloud ? 0.28f : 0.2f;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.sortingFudge = 1f;
        renderer.maxParticleSize = isCloud ? 0.28f : 0.03f; // silt billows naturally; specks stay crisp & delicate

        ps.Play();
        return ps;
    }

    private static Transform FindDeep(Transform parent, string name)
    {
        foreach (Transform t in parent.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }
}
