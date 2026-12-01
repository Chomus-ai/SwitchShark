using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Brings three high-impact museum-exhibit atmosphere &amp; gameplay systems into SwitchShark / reSURFACE:
///   1. Overhead Cargo Ship Noise Pollution — periodically glides a massive dark cargo ship hull across
///      the sunlit ocean surface (0 m) with a churning wake and muffled underwater propeller rumble that
///      briefly ripples sonar readings and scatters nearby Twilight prey schools.
///   2. Subtle Underwater Camera Shake — tactile, motion-sickness-safe decaying camera impulses on
///      sea-mine blasts, predator bites, brine waterfall drag, and close shipping rumble (works for both
///      Arduino/Cinemachine and Mouse/DesktopSwimCamera).
///   3. Deep-Sea Vent &amp; Shipwreck Oasis Foraging — maintains edible deep-sea prey hovering just outside
///      Cold-Seep Chimneys and Sunken Shipwrecks, creating rewarding Midnight Zone foraging landmarks by day.
///
/// Automatically added by GameManager; requires no manual scene setup.
/// </summary>
[DefaultExecutionOrder(300)]
public class OceanAtmosphereEvents : MonoBehaviour
{
    [Header("Cargo Ship Noise Pollution")]
    [SerializeField] private float firstShipDelay = 28f;
    [SerializeField] private float minShipInterval = 58f;
    [SerializeField] private float maxShipInterval = 82f;
    [SerializeField] private float shipSpeed = 16.5f;

    [Header("Deep-Sea Oasis Foraging")]
    [SerializeField, Min(0)] private int maxOasisPrey = 14;
    [SerializeField] private float oasisRefillInterval = 7.5f;

    private GameManager gm;
    private SharkRise shark;
    private Transform sharkT;
    private DeepSeaHazards deepHazards;
    private OceanPollutionHazards pollutionHazards;
    private FishSpawner fishSpawner;

    // ---- Cargo Ship State ----
    private Transform shipRoot;
    private Material shipHullMat, shipStackMat, wakeParticleMat;
    private Texture2D softMistTex;
    private ParticleSystem wakeFx;
    private Vector3 shipStart, shipEnd, shipDir;
    private float shipTravelDist, shipProgress;
    private bool shipActive;
    private float nextShipTime = -1f;
    private float nextStartlePulse;

    /// <summary>0..1 acoustic noise interference from an overhead passing cargo ship (strongest in Twilight).</summary>
    public float NoiseInterference01 { get; private set; }

    /// <summary>0..1 raw underwater ship rumble loudness for GameAudioManager.</summary>
    public float ShipRumble01 { get; private set; }

    // ---- Camera Shake State ----
    private float shakeTrauma;
    private float shakeMaxAmp = 0.25f;
    private float shakeDecay = 3.2f;
    private float shakeSeed;

    // ---- Deep-Sea Oasis Prey State ----
    private readonly List<Vector3> oasisAnchors = new List<Vector3>();
    private readonly List<GameObject> oasisPrey = new List<GameObject>();
    private float nextOasisCheck;
    private bool anchorsCollected;

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }

        shark = gm.Shark;
        sharkT = shark.transform;
        deepHazards = FindAnyObjectByType<DeepSeaHazards>();
        pollutionHazards = FindAnyObjectByType<OceanPollutionHazards>();
        fishSpawner = FindAnyObjectByType<FishSpawner>();

        shark.Hurt += HandleSharkHurt;
        gm.StateChanged += HandleStateChanged;
        shakeSeed = Random.Range(10f, 900f);

        BuildCargoShip();
    }

    private void OnDestroy()
    {
        if (shark != null) shark.Hurt -= HandleSharkHurt;
        if (gm != null) gm.StateChanged -= HandleStateChanged;
        if (shipRoot != null) Destroy(shipRoot.gameObject);
        if (shipHullMat != null) Destroy(shipHullMat);
        if (shipStackMat != null) Destroy(shipStackMat);
        if (wakeParticleMat != null) Destroy(wakeParticleMat);
        if (softMistTex != null) Destroy(softMistTex);
    }

    private void HandleStateChanged(GameState previous, GameState next)
    {
        bool newGame = previous == GameState.Title || previous == GameState.Intro;
        if (newGame)
        {
            nextShipTime = Time.time + firstShipDelay;
            HideShip();
            shakeTrauma = 0f;
        }
        else if (next == GameState.Title || next == GameState.Surface)
        {
            HideShip();
            NoiseInterference01 = 0f;
            ShipRumble01 = 0f;
            shakeTrauma = 0f;
        }
    }

    private void HandleSharkHurt(string what, float damage)
    {
        switch (what)
        {
            case "mine":
                TriggerCameraShake(amplitude: 0.58f, trauma: 1.0f, decay: 2.1f);
                break;
            case "predator":
                TriggerCameraShake(amplitude: 0.34f, trauma: 0.85f, decay: 3.4f);
                break;
            case "brine":
            case "radiation":
            case "oil":
                TriggerCameraShake(amplitude: 0.20f, trauma: 0.65f, decay: 3.6f);
                break;
            default:
                TriggerCameraShake(amplitude: 0.16f, trauma: 0.55f, decay: 4.0f);
                break;
        }
    }

    /// <summary>Adds a controlled, motion-sickness-safe underwater camera impulse.</summary>
    public void TriggerCameraShake(float amplitude, float trauma, float decay = 3.2f)
    {
        if (amplitude * trauma >= shakeMaxAmp * shakeTrauma)
        {
            shakeMaxAmp = Mathf.Min(0.65f, amplitude);
            shakeDecay = Mathf.Max(1.5f, decay);
        }
        shakeTrauma = Mathf.Clamp01(Mathf.Max(shakeTrauma, trauma));
    }

    // ------------------------------------------------------------------ Cargo Ship Construction
    private void BuildCargoShip()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        shipHullMat = new Material(lit) { name = "CargoShipSilhouetteMat" };
        if (shipHullMat.HasProperty("_BaseColor")) shipHullMat.SetColor("_BaseColor", new Color(0.05f, 0.06f, 0.08f, 1f));
        if (shipHullMat.HasProperty("_Smoothness")) shipHullMat.SetFloat("_Smoothness", 0.15f);

        shipStackMat = new Material(lit) { name = "CargoShipContainerMat" };
        if (shipStackMat.HasProperty("_BaseColor")) shipStackMat.SetColor("_BaseColor", new Color(0.24f, 0.09f, 0.08f, 1f));
        if (shipStackMat.HasProperty("_Smoothness")) shipStackMat.SetFloat("_Smoothness", 0.20f);

        softMistTex = BuildSoftMistTexture(64);
        Shader pShader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
        wakeParticleMat = new Material(pShader) { name = "CargoWakeMat" };
        wakeParticleMat.mainTexture = softMistTex;
        if (wakeParticleMat.HasProperty("_BaseMap")) wakeParticleMat.SetTexture("_BaseMap", softMistTex);
        if (wakeParticleMat.HasProperty("_BaseColor")) wakeParticleMat.SetColor("_BaseColor", Color.white);
        wakeParticleMat.renderQueue = 3001;

        shipRoot = new GameObject("Overhead Cargo Ship (Noise Pollution)").transform;
        shipRoot.SetParent(transform, false);

        // 78 m long massive dark underside hull silhouette clearly visible from Twilight looking up!
        CreateShipPart(shipRoot, "Hull Underside", Vector3.zero, new Vector3(16f, 7f, 68f), shipHullMat);
        var bow = CreateShipPart(shipRoot, "Hull Bow", new Vector3(0f, 0.4f, 38f), new Vector3(11.5f, 6.8f, 11.5f), shipHullMat);
        bow.localRotation = Quaternion.Euler(0f, 45f, 0f);
        CreateShipPart(shipRoot, "Bridge Tower", new Vector3(0f, 8.5f, -20f), new Vector3(12f, 10f, 11f), shipHullMat);
        CreateShipPart(shipRoot, "Container Stack A", new Vector3(0f, 5.5f, 12f), new Vector3(13f, 5f, 26f), shipStackMat);
        CreateShipPart(shipRoot, "Container Stack B", new Vector3(0f, 5.2f, -6f), new Vector3(12.5f, 4.5f, 12f), shipHullMat);

        // Churning white propeller cavitation wake trailing behind stern
        var wakeGo = new GameObject("Propeller Wake");
        wakeGo.transform.SetParent(shipRoot, false);
        wakeGo.transform.localPosition = new Vector3(0f, -2.5f, -35f);
        wakeFx = wakeGo.AddComponent<ParticleSystem>();
        var main = wakeFx.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 7.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(7f, 15f);
        main.startColor = new Color(0.75f, 0.90f, 0.96f, 0.34f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 60;

        var em = wakeFx.emission;
        em.rateOverTime = 8f;

        var shape = wakeFx.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 4.5f;

        var colLife = wakeFx.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(new Color(0.85f, 0.95f, 1f), 0f), new GradientColorKey(new Color(0.45f, 0.72f, 0.85f), 1f) },
            new[] { new GradientAlphaKey(0.42f, 0f), new GradientAlphaKey(0.28f, 0.5f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var rend = wakeGo.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = wakeParticleMat;
        rend.renderMode = ParticleSystemRenderMode.Billboard;

        HideShip();
    }

    private static Transform CreateShipPart(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go.transform;
    }

    private void HideShip()
    {
        shipActive = false;
        if (shipRoot != null) shipRoot.gameObject.SetActive(false);
    }

    private void LaunchShipPass(Vector3 sharkPos)
    {
        float angle = Random.Range(0f, Mathf.PI * 2f);
        shipDir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        Vector3 perp = new Vector3(-shipDir.z, 0f, shipDir.x);

        // Pass cleanly overhead near the player's horizontal neighborhood at OceanZones.SurfaceY!
        Vector3 mid = new Vector3(sharkPos.x, OceanZones.SurfaceY + 1.2f, sharkPos.z) + perp * Random.Range(-22f, 22f);
        shipTravelDist = 420f;
        shipStart = mid - shipDir * (shipTravelDist * 0.5f);
        shipEnd = mid + shipDir * (shipTravelDist * 0.5f);
        shipProgress = 0f;
        shipActive = true;

        shipRoot.position = shipStart;
        shipRoot.rotation = Quaternion.LookRotation(shipDir, Vector3.up);
        shipRoot.gameObject.SetActive(true);
        if (wakeFx != null) wakeFx.Play();
    }

    // ------------------------------------------------------------------ Update & Runtime Simulation
    private void Update()
    {
        NoiseInterference01 = 0f;
        ShipRumble01 = 0f;

        if (gm == null || shark == null || sharkT == null) return;
        GameState state = gm.CurrentState;
        bool swimming = state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        if (!swimming || OceanEcosystem.WorldFrozen) return;

        float dt = Time.deltaTime;
        float now = Time.time;
        Vector3 sp = sharkT.position;

        UpdateCargoShip(sp, dt, now);
        UpdateDeepOases(now);
    }

    private void UpdateCargoShip(Vector3 sp, float dt, float now)
    {
        if (!shipActive)
        {
            if (nextShipTime < 0f) nextShipTime = now + firstShipDelay;
            if (now >= nextShipTime) LaunchShipPass(sp);
            return;
        }

        shipProgress += (shipSpeed * dt) / Mathf.Max(1f, shipTravelDist);
        if (shipProgress >= 1f)
        {
            HideShip();
            nextShipTime = now + Random.Range(minShipInterval, maxShipInterval);
            return;
        }

        Vector3 shipPos = Vector3.Lerp(shipStart, shipEnd, shipProgress);
        shipRoot.position = shipPos;

        float horizDist = Vector2.Distance(new Vector2(sp.x, sp.z), new Vector2(shipPos.x, shipPos.z));
        float horizFactor = Mathf.Clamp01(1f - horizDist / 145f);
        // Acoustic shipping noise hits hardest in Twilight (near the surface), softer deep in Midnight
        float depthFactor = Mathf.Lerp(0.32f, 1.0f, Mathf.InverseLerp(OceanZones.SeabedY, OceanZones.TwilightTopY, sp.y));

        ShipRumble01 = horizFactor * depthFactor;
        NoiseInterference01 = horizFactor * Mathf.InverseLerp(OceanZones.MidnightTopY - 8f, OceanZones.TwilightTopY - 6f, sp.y);

        // Scatter nearby Twilight prey schools when heavy propeller rumble passes directly overhead!
        if (NoiseInterference01 > 0.35f && now >= nextStartlePulse)
        {
            nextStartlePulse = now + 1.6f;
            StartleNearbyPrey(sp, 36f);
        }
    }

    private void StartleNearbyPrey(Vector3 around, float radius)
    {
        float r2 = radius * radius;
        var preyList = OceanEcosystem.Prey;
        int scattered = 0;
        for (int i = 0; i < preyList.Count && scattered < 10; i++)
        {
            Edible e = preyList[i];
            if (e == null || e.IsEaten || !e.gameObject.activeInHierarchy) continue;
            Vector3 p = e.transform.position;
            if (p.y < OceanZones.MidnightTopY) continue;
            if ((p - around).sqrMagnitude > r2) continue;

            // Gentle downward/outward dart mimicking fish scattering from shipping noise
            Vector3 away = (p - around);
            away.y = -0.35f;
            if (away.sqrMagnitude > 0.01f)
                e.transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
            scattered++;
        }
    }

    // ------------------------------------------------------------------ Deep-Sea Oasis Prey Maintenance
    private void UpdateDeepOases(float now)
    {
        if (fishSpawner == null) fishSpawner = FindAnyObjectByType<FishSpawner>();
        if (fishSpawner == null || maxOasisPrey <= 0) return;

        if (!anchorsCollected)
        {
            if (deepHazards == null) deepHazards = FindAnyObjectByType<DeepSeaHazards>();
            if (pollutionHazards == null) pollutionHazards = FindAnyObjectByType<OceanPollutionHazards>();
            oasisAnchors.Clear();
            if (deepHazards != null) deepHazards.GetOasisAnchors(oasisAnchors);
            if (pollutionHazards != null) pollutionHazards.GetOasisAnchors(oasisAnchors);
            if (oasisAnchors.Count > 0) anchorsCollected = true;
            else return;
        }

        if (now < nextOasisCheck) return;
        nextOasisCheck = now + oasisRefillInterval;

        // Clean up eaten or recycled oasis prey
        for (int i = oasisPrey.Count - 1; i >= 0; i--)
        {
            GameObject go = oasisPrey[i];
            if (go == null || !go.activeInHierarchy)
            {
                oasisPrey.RemoveAt(i);
                continue;
            }
            Edible ed = go.GetComponent<Edible>();
            if (ed == null || ed.IsEaten) oasisPrey.RemoveAt(i);
        }

        // Top up 2 oasis prey per tick near Cold-Seep Chimneys & Sunken Shipwrecks
        int toSpawn = Mathf.Min(2, maxOasisPrey - oasisPrey.Count);
        for (int s = 0; s < toSpawn; s++)
        {
            Vector3 anchor = oasisAnchors[Random.Range(0, oasisAnchors.Count)];
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float dist = Random.Range(6.5f, 11.5f);
            Vector3 candidate = anchor + new Vector3(Mathf.Cos(angle) * dist, Random.Range(1.5f, 5.5f), Mathf.Sin(angle) * dist);
            float floor = OceanHabitat.SeabedAt(candidate) + 2.2f;
            candidate.y = Mathf.Clamp(candidate.y, floor, OceanZones.MidnightTopY - 2f);

            GameObject spawned = fishSpawner.SpawnDeepOasisPrey(candidate);
            if (spawned != null) oasisPrey.Add(spawned);
        }
    }

    // ------------------------------------------------------------------ Underwater Camera Shake (LateUpdate @ order 300)
    private void LateUpdate()
    {
        if (gm == null) return;
        GameState state = gm.CurrentState;
        bool swimming = state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        if (!swimming || OceanEcosystem.WorldFrozen) return;

        float dt = Time.deltaTime;
        shakeTrauma = Mathf.MoveTowards(shakeTrauma, 0f, shakeDecay * dt);

        // Subtle continuous micro-tremor during brine waterfall drag or directly under cargo ship
        float ambientAmp = 0f;
        if (deepHazards != null && deepHazards.InBrineCurrent) ambientAmp = Mathf.Max(ambientAmp, 0.085f);
        if (ShipRumble01 > 0.52f) ambientAmp = Mathf.Max(ambientAmp, (ShipRumble01 - 0.52f) * 0.14f);

        float impulseAmp = shakeMaxAmp * shakeTrauma * shakeTrauma;
        float totalAmp = Mathf.Max(impulseAmp, ambientAmp);
        if (totalAmp <= 0.001f) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        float t = Time.time * 24f + shakeSeed;
        float ox = (Mathf.PerlinNoise(t, 0.37f) * 2f - 1f) * totalAmp;
        float oy = (Mathf.PerlinNoise(0.71f, t) * 2f - 1f) * totalAmp;
        float roll = (Mathf.PerlinNoise(t * 0.8f, t * 0.8f) * 2f - 1f) * totalAmp * 3.8f;

        Transform ct = cam.transform;
        ct.position += ct.right * ox + ct.up * oy;
        ct.rotation *= Quaternion.Euler(0f, 0f, roll);
    }

    private static Texture2D BuildSoftMistTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "ShipWakeMistTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        float half = size * 0.5f;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float dy = (y + 0.5f - half) / half;
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half;
                float r2 = dx * dx + dy * dy;
                float a = r2 >= 1f ? 0f : Mathf.Exp(-3.4f * r2) * Mathf.Clamp01(1f - Mathf.Sqrt(r2));
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }
}
