using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Populates both the Twilight Zone (200-1,000 m) and Midnight Zone (1,000-1,800 m) with five
/// realistic human-impact ocean hazards that tell a marine conservation story while balancing
/// gameplay challenge across both depth layers:
///
///   TWILIGHT ZONE:
///     1. Drifting Ghost Fishing Nets — swaying torn gillnet curtains with weathered floats.
///        Entangles and slows the lantern shark (~40% speed) until you spend stamina to boost free.
///     2. Drifting Plastic Bags ("Fake Prey") — ghostly pale translucent bags near real prey
///        (no green Fresnel prey rim, invisible to sonar). Swallowing one fills 1 stomach slot
///        with zero nutrition, zero carbon credit, and mild toxic sickness.
///
///   MIDNIGHT ZONE:
///     3. Corroded Radioactive / Toxic Waste Drums — half-buried rusted barrel dumps oozing an
///        eerie neon-green glow &amp; mist. Emits a radiation halo with dynamic Geiger-counter clicks
///        that speed up as you approach, and burns health if you linger inside.
///     4. Sunken Shipwrecks (Leaking Cargo/Tanker Hulls) — dramatic tilted rusted ship hulls
///        with solid 3D collision (real stealth cover against deep predators!) plus a rising dark
///        bunker-oil plume that slows movement and drains stamina.
///     5. Sunken Unexploded Missiles &amp; Tethered Naval Sea Mines (UXO Field) — corroded seabed
///        missile casings and chained spiky floating mines with a pulsing red-amber warning glint.
///        Brushing too close triggers a heavy underwater shockwave blast.
///
/// Automatically added by GameManager; requires no manual scene setup.
/// </summary>
public class OceanPollutionHazards : MonoBehaviour
{
    [Header("Twilight Zone Pollution")]
    [SerializeField, Min(0)] private int ghostNetCount = 12;
    [SerializeField, Min(0)] private int plasticBagCount = 28;

    [Header("Midnight Zone Human Hazards")]
    [SerializeField, Min(0)] private int radioactiveSiteCount = 7;
    [SerializeField, Min(0)] private int shipwreckCount = 3;
    [SerializeField, Min(0)] private int sunkenMissileCount = 12;
    [SerializeField, Min(0)] private int tetheredMineCount = 16;

    [Header("Optional Custom 3D Prefab Overrides (leave empty to use built-in procedural models)")]
    [SerializeField] private GameObject shipwreckPrefab;
    [SerializeField] private GameObject wasteDrumPrefab;
    [SerializeField] private GameObject missilePrefab;
    [SerializeField] private GameObject seaMinePrefab;

    // ------------------------------------------------------------------ Hazard Data
    private class GhostNet
    {
        public Transform root;
        public Vector3 center;
        public Vector3 right;
        public float halfWidth;
        public float halfHeight;
        public float freeUntil;
        public float tangleTimer;
        public float driftPhase;
        public float baseY;
    }

    private class PlasticBag
    {
        public GameObject go;
        public Transform tr;
        public Vector3 anchor;
        public float phase;
        public float bobAmp;
        public float spinSpeed;
        public float respawnAt;
        public bool active = true;
    }

    private class RadioactiveSite
    {
        public Vector3 center;
        public float coreRadius;
        public float outerRadius;
        public Light glow;
        public float pulsePhase;
        public float doseTimer;
    }

    private class Shipwreck
    {
        public Vector3 hullCenter;
        public Vector3 oilOrigin;
        public float oilHeight;
        public float oilRadius;
        public float oilTimer;
    }

    private class ExplosiveOrdnance
    {
        public GameObject visual;
        public Transform tr;
        public Vector3 basePos;
        public float triggerRadius;
        public bool isFloatingMine;
        public float bobPhase;
        public Light glintLight;
        public Material glintMat;
        public bool armed = true;
        public float rearmAt;
    }

    private class ShockwaveFlash
    {
        public Light light;
        public float startTime;
        public float duration;
    }

    private GameManager gm;
    private SharkRise shark;
    private SharkEater eater;
    private Transform sharkT;
    private Transform root;
    private Rect bounds;

    private readonly List<GhostNet> ghostNets = new List<GhostNet>();
    private readonly List<PlasticBag> plasticBags = new List<PlasticBag>();
    private readonly List<RadioactiveSite> radSites = new List<RadioactiveSite>();
    private readonly List<Shipwreck> shipwrecks = new List<Shipwreck>();
    private readonly List<ExplosiveOrdnance> ordnance = new List<ExplosiveOrdnance>();
    private readonly List<Transform> solidColliders = new List<Transform>();
    private readonly List<ShockwaveFlash> activeFlashes = new List<ShockwaveFlash>();

    private Material ghostNetMat, plasticBagMat, buoyMat, rustMat, hullRedMat, drumYellowMat,
                     barrel01Mat, barrel03Mat, radPoolMat, mineMetalMat, oliveMetalMat, chainMat, particleMat;
    private GameObject cc0Barrel01, cc0Barrel03;
    private Texture2D mistTexture;
    private Mesh netMesh, plasticBagMesh, drumMesh, radDiscMesh, missileMesh, mineMesh;
    private bool built;

    private float nextGeigerTime;
    private ParticleSystem[] staticParticles;
    private Renderer[] staticParticleRenderers;
    private Light[] shipwreckLights;
    private float nextFxCullTime;

    /// <summary>True while the lantern shark is caught inside a drifting ghost fishing net.</summary>
    public bool IsEntangledInNet { get; private set; }

    /// <summary>0..1 intensity of nearby radioactive waste drums (drives Geiger clicks &amp; HUD warning).</summary>
    public float RadiationIntensity { get; private set; }

    /// <summary>True while swimming through a leaking shipwreck bunker-oil plume.</summary>
    public bool InOilPlume { get; private set; }

    /// <summary>
    /// Reports visible sonar hazards (Ghost Nets, Radioactive Dumps, Shipwreck Oil Plumes, Armed Mines &amp; Missiles)
    /// as purple hazard markers. Drifting Plastic Bags are intentionally omitted so players must visually
    /// tell them apart from green-rimmed prey!
    /// </summary>
    public void GetHazardPositions(List<Vector3> into)
    {
        for (int i = 0; i < ghostNets.Count; i++)
        {
            GhostNet n = ghostNets[i];
            into.Add(n.center);
            into.Add(n.center + n.right * (n.halfWidth * 0.65f));
            into.Add(n.center - n.right * (n.halfWidth * 0.65f));
        }

        for (int i = 0; i < radSites.Count; i++)
            into.Add(radSites[i].center + Vector3.up * 2f);

        for (int i = 0; i < shipwrecks.Count; i++)
            into.Add(shipwrecks[i].oilOrigin + Vector3.up * (shipwrecks[i].oilHeight * 0.45f));

        for (int i = 0; i < ordnance.Count; i++)
        {
            if (ordnance[i].armed && ordnance[i].tr != null)
                into.Add(ordnance[i].tr.position);
        }
    }

    /// <summary>Returns Sunken Shipwreck hull centers for risk-reward deep-sea oasis foraging.</summary>
    public void GetOasisAnchors(List<Vector3> into)
    {
        for (int i = 0; i < shipwrecks.Count; i++)
            into.Add(shipwrecks[i].hullCenter);
    }

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }

        shark = gm.Shark;
        eater = gm.Eater;
        sharkT = shark.transform;
        bounds = OceanHabitat.BoundsFor(shark);
        BuildAllHazards();
    }

    private void OnDestroy()
    {
        for (int i = 0; i < solidColliders.Count; i++)
            if (solidColliders[i] != null) OceanEcosystem.UnregisterSolidBody(solidColliders[i]);
        solidColliders.Clear();

        for (int i = 0; i < ordnance.Count; i++)
            if (ordnance[i].glintMat != null) Destroy(ordnance[i].glintMat);

        if (root != null) Destroy(root.gameObject);
        DestroyIfRuntime(netMesh);
        DestroyIfRuntime(plasticBagMesh);
        DestroyIfRuntime(drumMesh);
        DestroyIfRuntime(radDiscMesh);
        DestroyIfRuntime(missileMesh);
        DestroyIfRuntime(mineMesh);
        DestroyIfRuntime(buoyMat);
        DestroyIfRuntime(rustMat);
        DestroyIfRuntime(hullRedMat);
        DestroyIfRuntime(drumYellowMat);
        DestroyIfRuntime(barrel01Mat);
        DestroyIfRuntime(barrel03Mat);
        DestroyIfRuntime(radPoolMat);
        DestroyIfRuntime(mineMetalMat);
        DestroyIfRuntime(oliveMetalMat);
        DestroyIfRuntime(chainMat);
        DestroyIfRuntime(particleMat);
        DestroyIfRuntime(mistTexture);
    }

    private static void DestroyIfRuntime(Object obj)
    {
        if (obj != null) Destroy(obj);
    }

    private void BuildAllHazards()
    {
        if (built) return;
        built = true;

        root = new GameObject("Ocean Pollution & Human Hazards").transform;
        EnsureAssets();

        var rng = new System.Random(774219);
        Vector3 safeStart = sharkT != null ? sharkT.position : new Vector3(bounds.center.x, 28f, bounds.center.y);
        float midnightTop = OceanZones.MidnightTopY;
        float twilightTop = OceanZones.TwilightTopY;

        // Twilight Zone hazards
        BuildGhostNets(rng, safeStart, midnightTop, twilightTop);
        BuildPlasticBags(rng, safeStart, midnightTop, twilightTop);

        // Midnight Zone hazards
        BuildShipwrecks(rng, safeStart, midnightTop);
        BuildRadioactiveSites(rng, safeStart, midnightTop);
        BuildSunkenMissiles(rng, safeStart, midnightTop);
        BuildTetheredMines(rng, safeStart, midnightTop);

        staticParticles = root.GetComponentsInChildren<ParticleSystem>(true);
        staticParticleRenderers = new Renderer[staticParticles.Length];
        for (int i = 0; i < staticParticles.Length; i++)
            staticParticleRenderers[i] = staticParticles[i] != null ? staticParticles[i].GetComponent<Renderer>() : null;

        var wreckLightList = new List<Light>();
        foreach (Light l in root.GetComponentsInChildren<Light>(true))
        {
            if (l != null && l.name.Contains("Shipwreck"))
                wreckLightList.Add(l);
        }
        shipwreckLights = wreckLightList.ToArray();
    }

    // ================================================================== 1. TWILIGHT: GHOST FISHING NETS
    private void BuildGhostNets(System.Random rng, Vector3 safeStart, float midnightTop, float twilightTop)
    {
        int nearPlaced = 0;
        for (int attempt = 0; attempt < 320 && ghostNets.Count < ghostNetCount; attempt++)
        {
            float x, z;
            bool tryNear = nearPlaced < 2 && attempt < 60;
            if (tryNear)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = Mathf.Lerp(55f, 130f, (float)rng.NextDouble());
                x = Mathf.Clamp(safeStart.x + Mathf.Cos(a) * r, bounds.xMin + 45f, bounds.xMax - 45f);
                z = Mathf.Clamp(safeStart.z + Mathf.Sin(a) * r, bounds.yMin + 45f, bounds.yMax - 45f);
            }
            else
            {
                x = Mathf.Lerp(bounds.xMin + 45f, bounds.xMax - 45f, (float)rng.NextDouble());
                z = Mathf.Lerp(bounds.yMin + 45f, bounds.yMax - 45f, (float)rng.NextDouble());
            }

            float seabed = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            float minY = Mathf.Max(midnightTop + 9f, seabed + 12f);
            float maxY = twilightTop - 10f;
            if (minY >= maxY) continue;

            float y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
            Vector3 pos = new Vector3(x, y, z);

            bool tooClose = false;
            for (int i = 0; i < ghostNets.Count; i++)
                if ((ghostNets[i].center - pos).sqrMagnitude < 75f * 75f) { tooClose = true; break; }
            if (tooClose) continue;

            float width = Mathf.Lerp(13f, 20f, (float)rng.NextDouble());
            float height = Mathf.Lerp(8.5f, 13f, (float)rng.NextDouble());
            float yaw = (float)rng.NextDouble() * 360f;

            var holder = new GameObject($"Ghost Fishing Net ({ghostNets.Count + 1})").transform;
            holder.SetParent(root, false);
            holder.position = pos;
            holder.rotation = Quaternion.Euler(0f, yaw, 0f);

            var curtain = new GameObject("Net Curtain");
            curtain.transform.SetParent(holder, false);
            curtain.transform.localScale = new Vector3(width, height, 1f);
            curtain.AddComponent<MeshFilter>().sharedMesh = netMesh;
            var mr = curtain.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ghostNetMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // Weathered orange-yellow fishing buoys along the top headline
            int buoyCount = 5;
            for (int b = 0; b < buoyCount; b++)
            {
                float t = buoyCount > 1 ? b / (float)(buoyCount - 1) : 0.5f;
                var buoy = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                buoy.name = "Net Buoy";
                Destroy(buoy.GetComponent<Collider>());
                buoy.transform.SetParent(holder, false);
                buoy.transform.localPosition = new Vector3((t - 0.5f) * width * 0.94f, height * 0.5f + 0.12f, 0f);
                buoy.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                buoy.transform.localScale = new Vector3(0.42f, 0.58f, 0.42f);
                var bmr = buoy.GetComponent<MeshRenderer>();
                bmr.sharedMaterial = buoyMat;
                bmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            ghostNets.Add(new GhostNet
            {
                root = holder,
                center = pos,
                right = holder.right,
                halfWidth = width * 0.5f,
                halfHeight = height * 0.5f,
                driftPhase = (float)rng.NextDouble() * Mathf.PI * 2f,
                baseY = y
            });
            if (tryNear) nearPlaced++;
        }
    }

    // ================================================================== 2. TWILIGHT: DRIFTING PLASTIC BAGS
    private void BuildPlasticBags(System.Random rng, Vector3 safeStart, float midnightTop, float twilightTop)
    {
        for (int i = 0; i < plasticBagCount; i++)
        {
            Vector3 pos = PickTwilightBagPosition(rng, safeStart, midnightTop, twilightTop, preferNear: i < 5);

            var bagGo = new GameObject($"Drifting Plastic Bag ({i + 1})");
            bagGo.transform.SetParent(root, false);
            bagGo.transform.position = pos;
            float scale = Mathf.Lerp(0.85f, 1.35f, (float)rng.NextDouble());
            bagGo.transform.localScale = Vector3.one * scale;
            bagGo.transform.rotation = Quaternion.Euler(
                Mathf.Lerp(-28f, 28f, (float)rng.NextDouble()),
                (float)rng.NextDouble() * 360f,
                Mathf.Lerp(-28f, 28f, (float)rng.NextDouble()));

            bagGo.AddComponent<MeshFilter>().sharedMesh = plasticBagMesh;
            var mr = bagGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = plasticBagMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            plasticBags.Add(new PlasticBag
            {
                go = bagGo,
                tr = bagGo.transform,
                anchor = pos,
                phase = (float)rng.NextDouble() * Mathf.PI * 2f,
                bobAmp = Mathf.Lerp(0.45f, 1.15f, (float)rng.NextDouble()),
                spinSpeed = Mathf.Lerp(8f, 22f, (float)rng.NextDouble()) * (rng.Next(2) == 0 ? 1f : -1f)
            });
        }
    }

    private Vector3 PickTwilightBagPosition(System.Random rng, Vector3 safeStart, float midnightTop, float twilightTop, bool preferNear)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            float x, z;
            if (preferNear)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = Mathf.Lerp(32f, 120f, (float)rng.NextDouble());
                x = Mathf.Clamp(safeStart.x + Mathf.Cos(a) * r, bounds.xMin + 30f, bounds.xMax - 30f);
                z = Mathf.Clamp(safeStart.z + Mathf.Sin(a) * r, bounds.yMin + 30f, bounds.yMax - 30f);
            }
            else
            {
                x = Mathf.Lerp(bounds.xMin + 30f, bounds.xMax - 30f, (float)rng.NextDouble());
                z = Mathf.Lerp(bounds.yMin + 30f, bounds.yMax - 30f, (float)rng.NextDouble());
            }

            float seabed = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            // Cluster plastic bags mostly in the Upper & Mid Twilight where lantern sharks hunt prey!
            float minY = Mathf.Max(midnightTop + 12f, seabed + 7f);
            float maxY = twilightTop - 4.5f;
            if (minY >= maxY) continue;
            float y = Mathf.Lerp(minY, maxY, Mathf.Pow((float)rng.NextDouble(), 0.72f));
            return new Vector3(x, y, z);
        }
        return new Vector3(bounds.center.x, (midnightTop + twilightTop) * 0.58f, bounds.center.y);
    }

    // ================================================================== 3. MIDNIGHT: SUNKEN SHIPWRECKS + OIL LEAKS
    private void BuildShipwrecks(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        for (int attempt = 0; attempt < 360 && shipwrecks.Count < shipwreckCount; attempt++)
        {
            bool preferNear = shipwrecks.Count == 0 && attempt < 90;
            float x, z;
            if (preferNear)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = Mathf.Lerp(95f, 175f, (float)rng.NextDouble());
                x = Mathf.Clamp(safeStart.x + Mathf.Cos(a) * r, bounds.xMin + 65f, bounds.xMax - 65f);
                z = Mathf.Clamp(safeStart.z + Mathf.Sin(a) * r, bounds.yMin + 65f, bounds.yMax - 65f);
            }
            else
            {
                x = Mathf.Lerp(bounds.xMin + 65f, bounds.xMax - 65f, (float)rng.NextDouble());
                z = Mathf.Lerp(bounds.yMin + 65f, bounds.yMax - 65f, (float)rng.NextDouble());
            }

            float y = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            if (y > midnightTop - 13f) continue;
            if (Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z)) < 60f) continue;

            bool tooClose = false;
            for (int i = 0; i < shipwrecks.Count; i++)
                if (Vector2.Distance(new Vector2(shipwrecks[i].hullCenter.x, shipwrecks[i].hullCenter.z), new Vector2(x, z)) < 210f)
                { tooClose = true; break; }
            if (tooClose) continue;

            CreateShipwreck(new Vector3(x, y, z), rng);
        }
    }

    private void CreateShipwreck(Vector3 seabedPos, System.Random rng)
    {
        float length = Mathf.Lerp(26f, 33f, (float)rng.NextDouble());
        float beam = length * 0.27f;
        float height = length * 0.22f;
        float yaw = (float)rng.NextDouble() * 360f;
        float listRoll = Mathf.Lerp(16f, 28f, (float)rng.NextDouble()) * (rng.Next(2) == 0 ? 1f : -1f);
        float pitch = Mathf.Lerp(-12f, 12f, (float)rng.NextDouble());

        var holder = new GameObject($"Sunken Shipwreck ({shipwrecks.Count + 1})").transform;
        holder.SetParent(root, false);
        holder.position = seabedPos + Vector3.up * (height * 0.28f);
        holder.rotation = Quaternion.Euler(pitch, yaw, listRoll);

        if (shipwreckPrefab != null)
        {
            var customWreck = Instantiate(shipwreckPrefab, holder, false);
            customWreck.name = "Custom Shipwreck";
            foreach (var col in customWreck.GetComponentsInChildren<Collider>(true)) Destroy(col);
            OceanEcosystem.RegisterSolidBox(holder, new Vector3(beam * 0.55f, height * 0.55f, length * 0.52f));
            solidColliders.Add(holder);
        }
        else
        {
            // Main steel hull body (weathered rust) — every structural piece gets exact oriented 3D collision!
            RegisterSolidBoxPart(CreateBoxPart(holder, "Hull Main", Vector3.zero, new Vector3(beam, height * 0.72f, length * 0.68f), rustMat));
            // Dark red lower hull antifouling stripe
            RegisterSolidBoxPart(CreateBoxPart(holder, "Hull Keel", new Vector3(0f, -height * 0.24f, 0f), new Vector3(beam * 0.92f, height * 0.42f, length * 0.64f), hullRedMat));
            // Tapered pointed bow section
            var bow = CreateBoxPart(holder, "Hull Bow", new Vector3(0f, height * 0.04f, length * 0.43f),
                                    new Vector3(beam * 0.68f, height * 0.68f, beam * 0.68f), rustMat);
            bow.localRotation = Quaternion.Euler(0f, 45f, 0f);
            RegisterSolidBoxPart(bow);
            // Stern block
            RegisterSolidBoxPart(CreateBoxPart(holder, "Hull Stern", new Vector3(0f, height * 0.05f, -length * 0.38f),
                                               new Vector3(beam * 0.86f, height * 0.65f, length * 0.16f), rustMat));

            // Superstructure / wheelhouse bridge
            RegisterSolidBoxPart(CreateBoxPart(holder, "Bridge Deck", new Vector3(0f, height * 0.68f, -length * 0.18f),
                                               new Vector3(beam * 0.72f, height * 0.56f, length * 0.22f), rustMat));
            RegisterSolidBoxPart(CreateBoxPart(holder, "Bridge Cabin", new Vector3(0f, height * 1.05f, -length * 0.16f),
                                               new Vector3(beam * 0.54f, height * 0.34f, length * 0.14f), hullRedMat));

            // Tilted rusted smokestack funnel
            var stack = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stack.name = "Smokestack";
            Destroy(stack.GetComponent<Collider>());
            stack.transform.SetParent(holder, false);
            stack.transform.localPosition = new Vector3(0f, height * 1.28f, -length * 0.24f);
            stack.transform.localRotation = Quaternion.Euler(-14f, 0f, 8f);
            stack.transform.localScale = new Vector3(beam * 0.24f, height * 0.42f, beam * 0.28f);
            stack.GetComponent<MeshRenderer>().sharedMaterial = rustMat;
            stack.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OceanEcosystem.RegisterSolidVerticalCapsule(stack.transform, -height * 0.42f, height * 0.42f, beam * 0.15f, beam * 0.15f);
            solidColliders.Add(stack.transform);

            // Snapped forward crane mast
            var mast = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mast.name = "Broken Mast";
            Destroy(mast.GetComponent<Collider>());
            mast.transform.SetParent(holder, false);
            mast.transform.localPosition = new Vector3(0f, height * 0.95f, length * 0.18f);
            mast.transform.localRotation = Quaternion.Euler(22f, 0f, -18f);
            mast.transform.localScale = new Vector3(0.45f, height * 0.78f, 0.45f);
            mast.GetComponent<MeshRenderer>().sharedMaterial = mineMetalMat;
            mast.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OceanEcosystem.RegisterSolidVerticalCapsule(mast.transform, -height * 0.78f, height * 0.78f, 0.32f, 0.32f);
            solidColliders.Add(mast.transform);

            // Cargo hatch rims on foredeck
            RegisterSolidBoxPart(CreateBoxPart(holder, "Cargo Hatch", new Vector3(0f, height * 0.42f, length * 0.08f),
                                               new Vector3(beam * 0.52f, height * 0.18f, length * 0.18f), mineMetalMat));
        }

        // Subtle eerie warm-amber bridge lantern glow so the giant silhouette is readable in the dark abyss
        var lightGo = new GameObject("Wreck Eerie Light");
        lightGo.transform.SetParent(holder, false);
        lightGo.transform.localPosition = new Vector3(0f, height * 1.15f, -length * 0.10f);
        Light glow = lightGo.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = new Color(0.88f, 0.54f, 0.24f);
        glow.range = 24f;
        glow.intensity = 1.6f;
        glow.shadows = LightShadows.None;

        // Rising dark bunker-oil leak plume from cracked midship hull
        Vector3 oilWorldPos = holder.TransformPoint(new Vector3(beam * 0.2f, height * 0.38f, length * 0.06f));
        float oilH = Mathf.Clamp(OceanZones.MidnightTopY - oilWorldPos.y + 4f, 14f, 24f);
        var oilAnchor = new GameObject("Oil Leak Origin").transform;
        oilAnchor.SetParent(root, false);
        oilAnchor.position = oilWorldPos;

        CreateMistEmitter(oilAnchor, "Bunker Oil Plume", Vector3.zero, 1.35f,
                          new Color(0.11f, 0.08f, 0.15f, 0.56f), rate: 16f, speedY: 3.1f, life: oilH / 3.1f, size: 3.2f);
        CreateMistEmitter(oilAnchor, "Oil Sheen Bubbles", Vector3.zero, 0.9f,
                          new Color(0.32f, 0.22f, 0.44f, 0.32f), rate: 6f, speedY: 3.5f, life: oilH / 3.5f, size: 1.9f);

        shipwrecks.Add(new Shipwreck
        {
            hullCenter = holder.position,
            oilOrigin = oilWorldPos,
            oilHeight = oilH,
            oilRadius = 3.8f
        });
    }

    private void RegisterSolidBoxPart(Transform part)
    {
        if (part == null) return;
        OceanEcosystem.RegisterSolidBox(part, part.localScale * 0.5f);
        solidColliders.Add(part);
    }

    private static Transform CreateBoxPart(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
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

    // ================================================================== 4. MIDNIGHT: RADIOACTIVE WASTE DRUMS
    private void BuildRadioactiveSites(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        int nearPlaced = 0;
        for (int attempt = 0; attempt < 340 && radSites.Count < radioactiveSiteCount; attempt++)
        {
            bool preferNear = nearPlaced < 2 && attempt < 80;
            float x, z;
            if (preferNear)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = Mathf.Lerp(75f, 165f, (float)rng.NextDouble());
                x = Mathf.Clamp(safeStart.x + Mathf.Cos(a) * r, bounds.xMin + 40f, bounds.xMax - 40f);
                z = Mathf.Clamp(safeStart.z + Mathf.Sin(a) * r, bounds.yMin + 40f, bounds.yMax - 40f);
            }
            else
            {
                x = Mathf.Lerp(bounds.xMin + 40f, bounds.xMax - 40f, (float)rng.NextDouble());
                z = Mathf.Lerp(bounds.yMin + 40f, bounds.yMax - 40f, (float)rng.NextDouble());
            }

            float y = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            if (y > midnightTop - 10f) continue;
            if (Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z)) < 50f) continue;

            bool tooClose = false;
            for (int i = 0; i < radSites.Count; i++)
                if (Vector2.Distance(new Vector2(radSites[i].center.x, radSites[i].center.z), new Vector2(x, z)) < 115f)
                { tooClose = true; break; }
            for (int i = 0; i < shipwrecks.Count && !tooClose; i++)
                if (Vector2.Distance(new Vector2(shipwrecks[i].hullCenter.x, shipwrecks[i].hullCenter.z), new Vector2(x, z)) < 55f)
                { tooClose = true; break; }
            if (tooClose) continue;

            CreateRadioactiveSite(new Vector3(x, y, z), rng);
            if (preferNear) nearPlaced++;
        }
    }

    private void CreateRadioactiveSite(Vector3 center, System.Random rng)
    {
        var holder = new GameObject($"Radioactive Waste Dump ({radSites.Count + 1})").transform;
        holder.SetParent(root, false);
        holder.position = center;

        // Glowing neon-green seepage disc on the seabed
        var pool = new GameObject("Toxic Leak Pool");
        pool.transform.SetParent(holder, false);
        pool.transform.localPosition = Vector3.up * 0.35f;
        pool.transform.localScale = new Vector3(7.5f, 1f, 7.5f);
        pool.AddComponent<MeshFilter>().sharedMesh = radDiscMesh;
        var pmr = pool.AddComponent<MeshRenderer>();
        pmr.sharedMaterial = radPoolMat;
        pmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pmr.receiveShadows = false;

        // Cluster of 5 tilted corroded steel waste drums
        int drumCount = 5;
        for (int d = 0; d < drumCount; d++)
        {
            float a = (d / (float)drumCount) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.5f;
            float dist = d == 0 ? 0.5f : Mathf.Lerp(1.8f, 4.2f, (float)rng.NextDouble());
            float dx = Mathf.Cos(a) * dist;
            float dz = Mathf.Sin(a) * dist;
            float dy = OceanHabitat.SeabedAt(new Vector3(center.x + dx, 0f, center.z + dz)) - center.y;

            GameObject drum;
            GameObject chosenPrefab = wasteDrumPrefab != null ? wasteDrumPrefab
                                    : (d % 2 == 0 ? cc0Barrel01 : cc0Barrel03) ?? cc0Barrel01 ?? cc0Barrel03;
            float capBotY = -0.85f, capTopY = 0.85f, capRadius = 0.62f;
            if (chosenPrefab != null)
            {
                drum = Instantiate(chosenPrefab, holder, false);
                drum.name = "Waste Drum";
                foreach (var col in drum.GetComponentsInChildren<Collider>(true)) Destroy(col);
                Material drumMat = wasteDrumPrefab != null ? null : (chosenPrefab == cc0Barrel01 ? barrel01Mat : barrel03Mat);
                NormalizeAndShadeModel(drum, targetHeight: 1.75f, overrideMat: drumMat, out capBotY, out capTopY, out capRadius);
            }
            else
            {
                drum = new GameObject("Waste Drum");
                drum.transform.SetParent(holder, false);
                drum.transform.localScale = new Vector3(1.15f, 1.75f, 1.15f);
                drum.AddComponent<MeshFilter>().sharedMesh = drumMesh;
                var dmr = drum.AddComponent<MeshRenderer>();
                dmr.sharedMaterial = d % 2 == 0 ? drumYellowMat : rustMat;
                dmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            drum.transform.localPosition = new Vector3(dx, dy + (chosenPrefab != null ? Mathf.Max(0.10f, -capBotY) : 0.85f), dz);
            bool fallen = d % 2 == 1;
            drum.transform.localRotation = fallen
                ? Quaternion.Euler(Mathf.Lerp(72f, 102f, (float)rng.NextDouble()), (float)rng.NextDouble() * 360f, 0f)
                : Quaternion.Euler(Mathf.Lerp(-16f, 16f, (float)rng.NextDouble()), (float)rng.NextDouble() * 360f, Mathf.Lerp(-16f, 16f, (float)rng.NextDouble()));

            // Exact solid vertical capsule on EVERY individual drum (upright or fallen sideways) so the shark never clips inside!
            OceanEcosystem.RegisterSolidVerticalCapsule(drum.transform, capBotY, capTopY, capRadius, capRadius);
            solidColliders.Add(drum.transform);
        }

        // Eerie neon-green radiation point light
        var lightGo = new GameObject("Radiation Glow");
        lightGo.transform.SetParent(holder, false);
        lightGo.transform.localPosition = Vector3.up * 2.6f;
        Light glow = lightGo.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = new Color(0.36f, 1.0f, 0.22f);
        glow.range = 24f;
        glow.intensity = 3.0f;
        glow.shadows = LightShadows.None;

        // Soft neon-green toxic shimmer rising from corroded barrels (Gaussian radial texture -> zero squares)
        CreateMistEmitter(holder, "Radiation Mist", Vector3.up * 0.7f, 4.2f,
                          new Color(0.42f, 1.0f, 0.26f, 0.36f), rate: 11f, speedY: 1.55f, life: 4.8f, size: 2.3f);

        radSites.Add(new RadioactiveSite
        {
            center = center,
            coreRadius = 15f,
            outerRadius = 27f,
            glow = glow,
            pulsePhase = (float)rng.NextDouble() * Mathf.PI * 2f
        });
    }

    // ================================================================== 5A. MIDNIGHT: SUNKEN UNEXPLODED MISSILES
    private void BuildSunkenMissiles(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        int placed = 0;
        for (int attempt = 0; attempt < 300 && placed < sunkenMissileCount; attempt++)
        {
            float x = Mathf.Lerp(bounds.xMin + 35f, bounds.xMax - 35f, (float)rng.NextDouble());
            float z = Mathf.Lerp(bounds.yMin + 35f, bounds.yMax - 35f, (float)rng.NextDouble());
            float y = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            if (y > midnightTop - 8f) continue;
            if (Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z)) < 48f) continue;

            Vector3 pos = new Vector3(x, y + 0.9f, z);
            if (!ClearOfOrdnance(pos, 55f)) continue;

            var holder = new GameObject($"Sunken Unexploded Missile ({placed + 1})").transform;
            holder.SetParent(root, false);
            holder.position = pos;
            holder.rotation = Quaternion.Euler(
                Mathf.Lerp(-28f, -10f, (float)rng.NextDouble()),
                (float)rng.NextDouble() * 360f,
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()));

            if (missilePrefab != null)
            {
                var body = Instantiate(missilePrefab, holder, false);
                body.name = "Missile Casing";
                foreach (var col in body.GetComponentsInChildren<Collider>(true)) Destroy(col);
            }
            else
            {
                var body = new GameObject("Missile Casing");
                body.transform.SetParent(holder, false);
                body.transform.localScale = new Vector3(1.1f, 1.1f, 4.8f);
                body.AddComponent<MeshFilter>().sharedMesh = missileMesh;
                var mmr = body.AddComponent<MeshRenderer>();
                mmr.sharedMaterial = oliveMetalMat;
                mmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // Subtle pulsing hazard glint on warhead collar
            CreateOrdnanceGlint(holder, new Vector3(0f, 0.45f, 1.4f), out Light glint, out Material glintMat);

            ordnance.Add(new ExplosiveOrdnance
            {
                visual = holder.gameObject,
                tr = holder,
                basePos = pos,
                triggerRadius = 3.1f,
                isFloatingMine = false,
                bobPhase = (float)rng.NextDouble() * Mathf.PI * 2f,
                glintLight = glint,
                glintMat = glintMat
            });
            placed++;
        }
    }

    // ================================================================== 5B. MIDNIGHT: TETHERED NAVAL SEA MINES
    private void BuildTetheredMines(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        int placed = 0;
        int nearPlaced = 0;
        for (int attempt = 0; attempt < 360 && placed < tetheredMineCount; attempt++)
        {
            bool preferNear = nearPlaced < 2 && attempt < 70;
            float x, z;
            if (preferNear)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                float r = Mathf.Lerp(55f, 130f, (float)rng.NextDouble());
                x = Mathf.Clamp(safeStart.x + Mathf.Cos(a) * r, bounds.xMin + 35f, bounds.xMax - 35f);
                z = Mathf.Clamp(safeStart.z + Mathf.Sin(a) * r, bounds.yMin + 35f, bounds.yMax - 35f);
            }
            else
            {
                x = Mathf.Lerp(bounds.xMin + 35f, bounds.xMax - 35f, (float)rng.NextDouble());
                z = Mathf.Lerp(bounds.yMin + 35f, bounds.yMax - 35f, (float)rng.NextDouble());
            }

            float seabed = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            float minY = seabed + 8.5f;
            float maxY = midnightTop - 3.5f;
            if (minY >= maxY) continue;
            float y = Mathf.Lerp(minY, maxY, (float)rng.NextDouble());
            Vector3 pos = new Vector3(x, y, z);

            if (Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z)) < 42f) continue;
            if (!ClearOfOrdnance(pos, 52f)) continue;

            var site = new GameObject($"Tethered Sea Mine ({placed + 1})").transform;
            site.SetParent(root, false);
            site.position = new Vector3(x, seabed, z);

            // Concrete seabed anchor block (solid OBB collision so the shark slides around it)
            RegisterSolidBoxPart(CreateBoxPart(site, "Mine Sinker", new Vector3(0f, 0.55f, 0f), new Vector3(2.2f, 1.2f, 2.2f), rustMat));

            // Taut vertical mooring chain/cable from sinker up to floating mine sphere
            float cableLen = y - seabed;
            var cable = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cable.name = "Mooring Chain";
            Destroy(cable.GetComponent<Collider>());
            cable.transform.SetParent(site, false);
            cable.transform.localPosition = new Vector3(0f, cableLen * 0.5f, 0f);
            cable.transform.localScale = new Vector3(0.14f, cableLen * 0.5f, 0.14f);
            cable.GetComponent<MeshRenderer>().sharedMaterial = chainMat;
            cable.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Floating horned naval mine sphere
            GameObject mineGo;
            if (seaMinePrefab != null)
            {
                mineGo = Instantiate(seaMinePrefab, site, false);
                mineGo.name = "Mine Sphere";
                foreach (var col in mineGo.GetComponentsInChildren<Collider>(true)) Destroy(col);
            }
            else
            {
                mineGo = new GameObject("Mine Sphere");
                mineGo.transform.SetParent(site, false);
                mineGo.transform.localScale = Vector3.one * 1.55f;
                mineGo.AddComponent<MeshFilter>().sharedMesh = mineMesh;
                var mmr = mineGo.AddComponent<MeshRenderer>();
                mmr.sharedMaterial = mineMetalMat;
                mmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            mineGo.transform.position = pos;

            CreateOrdnanceGlint(mineGo.transform, Vector3.up * 0.85f, out Light glint, out Material glintMat);

            ordnance.Add(new ExplosiveOrdnance
            {
                visual = mineGo,
                tr = mineGo.transform,
                basePos = pos,
                triggerRadius = 3.4f,
                isFloatingMine = true,
                bobPhase = (float)rng.NextDouble() * Mathf.PI * 2f,
                glintLight = glint,
                glintMat = glintMat
            });
            placed++;
            if (preferNear) nearPlaced++;
        }
    }

    private bool ClearOfOrdnance(Vector3 pos, float minDist)
    {
        float d2 = minDist * minDist;
        for (int i = 0; i < ordnance.Count; i++)
            if ((ordnance[i].basePos - pos).sqrMagnitude < d2) return false;
        return true;
    }

    private static void CreateOrdnanceGlint(Transform parent, Vector3 localPos, out Light glint, out Material glintMat)
    {
        var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bulb.name = "Warning Glint";
        Destroy(bulb.GetComponent<Collider>());
        bulb.transform.SetParent(parent, false);
        bulb.transform.localPosition = localPos;
        bulb.transform.localScale = Vector3.one * 0.28f;

        // A Resources material keeps the shader and its used variants in standalone
        // builds. Shader.Find alone does not make the shader a build dependency.
        Material glintTemplate = Resources.Load<Material>("OrdnanceGlint");
        if (glintTemplate == null)
            throw new System.InvalidOperationException("Missing Resources/OrdnanceGlint material.");
        glintMat = new Material(glintTemplate) { name = "OrdnanceGlintMat" };
        Color redAmber = new Color(1.0f, 0.28f, 0.14f, 1f);
        if (glintMat.HasProperty("_BaseColor")) glintMat.SetColor("_BaseColor", redAmber);
        if (glintMat.HasProperty("_Color")) glintMat.SetColor("_Color", redAmber);
        var bmr = bulb.GetComponent<MeshRenderer>();
        bmr.sharedMaterial = glintMat;
        bmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var lightGo = new GameObject("Warning Light");
        lightGo.transform.SetParent(parent, false);
        lightGo.transform.localPosition = localPos + Vector3.up * 0.25f;
        glint = lightGo.AddComponent<Light>();
        glint.type = LightType.Point;
        glint.color = new Color(1.0f, 0.30f, 0.14f);
        glint.range = 13f;
        glint.intensity = 1.6f;
        glint.shadows = LightShadows.None;
    }

    // ================================================================== RUNTIME HAZARD SIMULATION
    private void Update()
    {
        IsEntangledInNet = false;
        RadiationIntensity = 0f;
        InOilPlume = false;

        UpdateShockwaveFlashes();

        if (gm == null || shark == null || sharkT == null) return;
        GameState state = gm.CurrentState;
        bool swimming = state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        if (!swimming || OceanEcosystem.WorldFrozen) return;

        Vector3 sp = sharkT.position;
        float dt = Time.deltaTime;
        float now = Time.time;

        UpdateGhostNets(sp, dt, now);
        UpdatePlasticBags(sp, dt, now);
        UpdateRadioactiveSites(sp, dt, now);
        UpdateShipwreckOil(sp, dt);
        UpdateOrdnance(sp, now);
    }

    private void UpdateGhostNets(Vector3 sp, float dt, float now)
    {
        for (int i = 0; i < ghostNets.Count; i++)
        {
            GhostNet net = ghostNets[i];
            if (net.root == null) continue;

            // Gentle ocean-current bobbing
            float bobY = net.baseY + Mathf.Sin(now * 0.7f + net.driftPhase) * 0.55f;
            net.center.y = bobY;
            net.root.position = net.center;

            if (now < net.freeUntil) { net.tangleTimer = 0f; continue; }

            // Check oriented slab around the net curtain
            Vector3 rel = sp - net.center;
            float alongW = Vector3.Dot(rel, net.right);
            float alongD = Vector3.Dot(rel, net.root.forward);
            float alongH = rel.y;

            if (Mathf.Abs(alongW) <= net.halfWidth + 0.6f &&
                Mathf.Abs(alongH) <= net.halfHeight + 0.6f &&
                Mathf.Abs(alongD) <= 2.3f)
            {
                IsEntangledInNet = true;

                // Boosting lets the player rip free of the ghost net cleanly!
                if (shark.IsBoosting)
                {
                    net.freeUntil = now + 1.8f;
                    net.tangleTimer = 0f;
                    shark.DrainStamina(12f);
                    GameAudioManager.Instance?.PlayNetTangle();
                    continue;
                }

                shark.ApplyExternalDrag(0.38f, 0.35f);
                if (net.tangleTimer <= 0.01f)
                    GameAudioManager.Instance?.PlayNetTangle();

                net.tangleTimer += dt;
                if (net.tangleTimer >= 1.45f)
                {
                    net.tangleTimer = 0f;
                    net.freeUntil = now + 2.2f;
                    Vector3 closest = net.center + net.right * Mathf.Clamp(alongW, -net.halfWidth, net.halfWidth);
                    shark.Hit(closest, "net");
                }
            }
            else
            {
                net.tangleTimer = Mathf.MoveTowards(net.tangleTimer, 0f, dt * 2f);
            }
        }
    }

    private void UpdatePlasticBags(Vector3 sp, float dt, float now)
    {
        Vector3 mouth = sp + sharkT.forward * 0.8f;
        for (int i = 0; i < plasticBags.Count; i++)
        {
            PlasticBag bag = plasticBags[i];
            if (bag.go == null) continue;

            if (!bag.active)
            {
                if (now >= bag.respawnAt)
                {
                    bag.active = true;
                    bag.go.SetActive(true);
                }
                continue;
            }

            // Gentle drifting & spinning like translucent pelagic prey
            Vector3 p = bag.anchor + new Vector3(
                Mathf.Sin(now * 0.42f + bag.phase) * 1.4f,
                Mathf.Sin(now * 0.85f + bag.phase * 1.3f) * bag.bobAmp,
                Mathf.Cos(now * 0.37f + bag.phase) * 1.4f);
            bag.tr.position = p;
            bag.tr.Rotate(Vector3.up, bag.spinSpeed * dt, Space.World);

            if ((p - mouth).sqrMagnitude <= 2.15f * 2.15f || (p - sp).sqrMagnitude <= 1.85f * 1.85f)
            {
                // Swallowed plastic! Fills stomach with indigestible zero-carbon waste + mild toxic hit.
                bag.active = false;
                bag.go.SetActive(false);
                bag.respawnAt = now + 32f;

                if (eater != null) eater.SwallowPlastic();
                shark.Hit(p, "plastic");
            }
        }
    }

    private void UpdateRadioactiveSites(Vector3 sp, float dt, float now)
    {
        float maxIntensity = 0f;
        const float lightCullDistSq = 68f * 68f;
        for (int i = 0; i < radSites.Count; i++)
        {
            RadioactiveSite site = radSites[i];
            Vector3 sitePos = site.center + Vector3.up * 2.5f;
            float distSq = (sp - sitePos).sqrMagnitude;
            if (site.glow != null)
            {
                bool lightOn = distSq <= lightCullDistSq;
                if (site.glow.enabled != lightOn) site.glow.enabled = lightOn;
                if (lightOn) site.glow.intensity = 2.6f + 0.85f * Mathf.Sin(now * 3.8f + site.pulsePhase);
            }

            if (distSq >= site.outerRadius * site.outerRadius)
            {
                site.doseTimer = Mathf.MoveTowards(site.doseTimer, 0f, dt * 1.5f);
                continue;
            }
            float dist = Mathf.Sqrt(distSq);
            if (dist < site.outerRadius)
            {
                float intensity = Mathf.Clamp01(1f - (dist - 3.5f) / (site.outerRadius - 3.5f));
                if (intensity > maxIntensity) maxIntensity = intensity;
            }

            if (dist <= site.coreRadius)
            {
                site.doseTimer += dt;
                if (site.doseTimer >= 1.55f)
                {
                    site.doseTimer = 0f;
                    shark.Hit(site.center, "radiation");
                }
            }
            else
            {
                site.doseTimer = Mathf.MoveTowards(site.doseTimer, 0f, dt * 1.5f);
            }
        }

        RadiationIntensity = maxIntensity;
        if (RadiationIntensity > 0.04f && now >= nextGeigerTime)
        {
            GameAudioManager.Instance?.PlayGeigerTick(RadiationIntensity);
            // Clicks speed up dramatically from ~2.5/s at edge to ~16/s right beside leaking drums
            float clicksPerSec = Mathf.Lerp(2.4f, 16.5f, RadiationIntensity * RadiationIntensity);
            nextGeigerTime = now + (1f / clicksPerSec) * Random.Range(0.72f, 1.28f);
        }
    }

    private void UpdateShipwreckOil(Vector3 sp, float dt)
    {
        if (Time.time >= nextFxCullTime)
        {
            nextFxCullTime = Time.time + 0.25f;
            const float fxDistSq = 74f * 74f;
            if (staticParticles != null)
            {
                for (int i = 0; i < staticParticles.Length; i++)
                {
                    ParticleSystem ps = staticParticles[i];
                    if (ps == null) continue;
                    bool on = (ps.transform.position - sp).sqrMagnitude <= fxDistSq;
                    if (staticParticleRenderers[i] != null && staticParticleRenderers[i].enabled != on)
                        staticParticleRenderers[i].enabled = on;
                    if (on) { if (!ps.isPlaying) ps.Play(true); }
                    else { if (ps.isPlaying) ps.Pause(true); }
                }
            }
            if (shipwreckLights != null)
            {
                for (int i = 0; i < shipwreckLights.Length; i++)
                {
                    Light l = shipwreckLights[i];
                    if (l == null) continue;
                    bool on = (l.transform.position - sp).sqrMagnitude <= fxDistSq;
                    if (l.enabled != on) l.enabled = on;
                }
            }
        }

        for (int i = 0; i < shipwrecks.Count; i++)
        {
            Shipwreck wreck = shipwrecks[i];
            float dy = sp.y - wreck.oilOrigin.y;
            if (dy >= -1f && dy <= wreck.oilHeight)
            {
                float dx = sp.x - wreck.oilOrigin.x;
                float dz = sp.z - wreck.oilOrigin.z;
                float r = wreck.oilRadius * Mathf.Lerp(0.85f, 1.45f, Mathf.Clamp01(dy / wreck.oilHeight));
                if (dx * dx + dz * dz <= r * r)
                {
                    InOilPlume = true;
                    shark.ApplyExternalDrag(0.68f, 0.3f);
                    shark.DrainStamina(18f * dt);
                    wreck.oilTimer += dt;
                    if (wreck.oilTimer >= 1.85f)
                    {
                        wreck.oilTimer = 0f;
                        shark.Hit(new Vector3(wreck.oilOrigin.x, sp.y, wreck.oilOrigin.z), "oil");
                    }
                    continue;
                }
            }
            wreck.oilTimer = Mathf.MoveTowards(wreck.oilTimer, 0f, dt * 1.5f);
        }
    }

    private void UpdateOrdnance(Vector3 sp, float now)
    {
        for (int i = 0; i < ordnance.Count; i++)
        {
            ExplosiveOrdnance o = ordnance[i];
            if (o.visual == null) continue;

            if (!o.armed)
            {
                if (now >= o.rearmAt && (sp - o.basePos).sqrMagnitude > 55f * 55f)
                {
                    o.armed = true;
                    o.visual.SetActive(true);
                }
                continue;
            }

            // Cull distant mine/missile beacon lights & bobbing beyond underwater fog (58m) for 120 FPS
            float baseDistSq = (sp - o.basePos).sqrMagnitude;
            bool nearShark = baseDistSq <= 58f * 58f;
            if (o.glintLight != null && o.glintLight.enabled != nearShark)
                o.glintLight.enabled = nearShark;
            if (!nearShark) continue;

            // Floating sea mines gently bob on their chains
            if (o.isFloatingMine)
            {
                Vector3 pos = o.basePos + new Vector3(
                    Mathf.Sin(now * 0.65f + o.bobPhase) * 0.45f,
                    Mathf.Sin(now * 1.05f + o.bobPhase * 1.4f) * 0.55f,
                    Mathf.Cos(now * 0.55f + o.bobPhase) * 0.45f);
                o.tr.position = pos;
            }

            // Rhythmic warning beacon blink so attentive swimmers can spot mines & missiles in the dark
            float blink = Mathf.Pow(0.5f + 0.5f * Mathf.Sin(now * 3.6f + o.bobPhase), 3f);
            if (o.glintLight != null) o.glintLight.intensity = 0.25f + blink * 2.4f;
            if (o.glintMat != null)
            {
                Color c = Color.Lerp(new Color(0.32f, 0.06f, 0.04f, 1f), new Color(1.0f, 0.36f, 0.12f, 1f), blink);
                if (o.glintMat.HasProperty("_BaseColor")) o.glintMat.SetColor("_BaseColor", c);
                if (o.glintMat.HasProperty("_Color")) o.glintMat.SetColor("_Color", c);
            }

            Vector3 op = o.tr.position;
            bool hit;
            if (o.isFloatingMine)
            {
                hit = (sp - op).sqrMagnitude <= o.triggerRadius * o.triggerRadius;
            }
            else
            {
                // Full-length shaft check along the 4.8 m sunken missile so touching nose, body, or fins detonates before clipping!
                Vector3 fwd = o.tr.forward;
                float proj = Mathf.Clamp(Vector3.Dot(sp - op, fwd), -2.4f, 2.4f);
                Vector3 closest = op + fwd * proj;
                hit = (sp - closest).sqrMagnitude <= 1.75f * 1.75f;
            }
            if (hit)
            {
                DetonateOrdnance(o, op, now);
            }
        }
    }

    private void DetonateOrdnance(ExplosiveOrdnance o, Vector3 blastPos, float now)
    {
        o.armed = false;
        o.visual.SetActive(false);
        o.rearmAt = now + 55f;

        SpawnBlastEffect(blastPos);
        shark.Hit(blastPos, "mine");
    }

    private void SpawnBlastEffect(Vector3 pos)
    {
        var blastGo = new GameObject("Underwater Blast");
        blastGo.transform.SetParent(root, false);
        blastGo.transform.position = pos;

        // Momentary bright underwater shockwave flash light
        Light flash = blastGo.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = new Color(1.0f, 0.68f, 0.32f);
        flash.range = 38f;
        flash.intensity = 16f;
        flash.shadows = LightShadows.None;
        activeFlashes.Add(new ShockwaveFlash { light = flash, startTime = Time.time, duration = 0.55f });

        // Expanding soft Gaussian shockwave bubble & silt cloud
        var ps = blastGo.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 2.0f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 6.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(2.0f, 4.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1.0f, 0.78f, 0.45f, 0.62f),
            new Color(0.55f, 0.75f, 0.85f, 0.42f));
        main.maxParticles = 40;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 28) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.9f;

        var sizeLife = ps.sizeOverLifetime;
        sizeLife.enabled = true;
        sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.45f),
            new Keyframe(0.35f, 1.15f),
            new Keyframe(1f, 1.75f)));

        var rotLife = ps.rotationOverLifetime;
        rotLife.enabled = true;
        rotLife.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.85f, 0.55f), 0f), new GradientColorKey(new Color(0.45f, 0.65f, 0.72f), 1f) },
            new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.42f, 0.4f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var rend = blastGo.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = particleMat;
        rend.renderMode = ParticleSystemRenderMode.Billboard;

        ps.Play();
        Destroy(blastGo, 2.5f);
    }

    private void UpdateShockwaveFlashes()
    {
        float now = Time.time;
        for (int i = activeFlashes.Count - 1; i >= 0; i--)
        {
            ShockwaveFlash f = activeFlashes[i];
            if (f.light == null) { activeFlashes.RemoveAt(i); continue; }
            float t = (now - f.startTime) / f.duration;
            if (t >= 1f)
            {
                f.light.intensity = 0f;
                activeFlashes.RemoveAt(i);
            }
            else
            {
                f.light.intensity = 16f * (1f - t) * (1f - t);
            }
        }
    }

    // ================================================================== PROCEDURAL ASSETS & MESHES
    private void EnsureAssets()
    {
        ghostNetMat = Resources.Load<Material>("GhostNet");
        if (ghostNetMat == null)
        {
            Shader s = Shader.Find("SwitchShark/Ocean Debris") ?? Shader.Find("Universal Render Pipeline/Unlit");
            ghostNetMat = new Material(s) { name = "GhostNetRuntime" };
        }

        plasticBagMat = Resources.Load<Material>("PlasticBag");
        if (plasticBagMat == null)
        {
            Shader s = Shader.Find("SwitchShark/Ocean Debris") ?? Shader.Find("Universal Render Pipeline/Unlit");
            plasticBagMat = new Material(s) { name = "PlasticBagRuntime" };
            if (plasticBagMat.HasProperty("_Mode")) plasticBagMat.SetFloat("_Mode", 1f);
        }

        Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        // Load bundled CC0 1.0 Poly Haven rusted steel drums & weathered PBR textures (optional seamless fallback if missing)
        cc0Barrel01 = Resources.Load<GameObject>("OceanHazards/barrel_01");
        cc0Barrel03 = Resources.Load<GameObject>("OceanHazards/barrel_03");

        buoyMat = MakeLitMat(lit, "NetBuoyMat", new Color(0.82f, 0.42f, 0.14f, 1f), 0.35f);
        rustMat = MakePbrMat(lit, "WeatheredRustMat", "OceanHazards/rust_coarse_01", new Color(0.68f, 0.56f, 0.50f, 1f), 0.22f, new Vector2(2.5f, 1.6f));
        hullRedMat = MakePbrMat(lit, "ShipHullRedMat", "OceanHazards/rust_coarse_01", new Color(0.62f, 0.22f, 0.18f, 1f), 0.24f, new Vector2(2.5f, 1.4f));
        drumYellowMat = MakePbrMat(lit, "HazardDrumMat", "OceanHazards/rusty_metal_02", new Color(0.72f, 0.64f, 0.22f, 1f), 0.28f, Vector2.one);
        barrel01Mat = MakePbrMat(lit, "CC0Barrel01Mat", "OceanHazards/barrel_01", Color.white, 0.32f, Vector2.one);
        barrel03Mat = MakePbrMat(lit, "CC0Barrel03Mat", "OceanHazards/barrel_03", Color.white, 0.30f, Vector2.one);
        mineMetalMat = MakePbrMat(lit, "NavalMineIronMat", "OceanHazards/rusty_metal_02", new Color(0.56f, 0.60f, 0.65f, 1f), 0.38f, new Vector2(2f, 2f));
        oliveMetalMat = MakePbrMat(lit, "MissileOliveMat", "OceanHazards/green_metal_rust", new Color(0.78f, 0.82f, 0.74f, 1f), 0.34f, new Vector2(2f, 1f));
        chainMat = MakePbrMat(lit, "AnchorChainMat", "OceanHazards/rust_coarse_01", new Color(0.42f, 0.38f, 0.36f, 1f), 0.28f, new Vector2(1f, 6f));

        // Glowing neon-green seepage disc for radioactive waste sites
        Shader unlit = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
        mistTexture = BuildSoftMistTexture(64);

        radPoolMat = new Material(unlit) { name = "RadiationLeakMat" };
        radPoolMat.mainTexture = mistTexture;
        if (radPoolMat.HasProperty("_BaseMap")) radPoolMat.SetTexture("_BaseMap", mistTexture);
        Color radCol = new Color(0.38f, 1.0f, 0.22f, 0.58f);
        if (radPoolMat.HasProperty("_BaseColor")) radPoolMat.SetColor("_BaseColor", radCol);
        if (radPoolMat.HasProperty("_Color")) radPoolMat.SetColor("_Color", radCol);
        radPoolMat.renderQueue = 3001;

        particleMat = UnderwaterSmokeUtils.CreateVolumetricSmokeMaterial(
            "PollutionVolumetricSmokeMat", softFadeDist: 2.4f, turbulence: 0.68f, topLightBoost: 0.64f, rimScatter: 0.38f);

        netMesh = BuildNetCurtainMesh(14, 10);
        plasticBagMesh = BuildPlasticBagMesh();
        drumMesh = BuildDrumMesh(14);
        radDiscMesh = BuildQuadDiscMesh();
        missileMesh = BuildMissileMesh();
        mineMesh = BuildNavalMineMesh();
    }

    private static Material MakeLitMat(Shader lit, string name, Color col, float smoothness)
    {
        var m = new Material(lit) { name = name };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
        if (m.HasProperty("_Color")) m.SetColor("_Color", col);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        return m;
    }

    private static Material MakePbrMat(Shader lit, string name, string resourcePrefix, Color tint, float smoothness, Vector2 tiling)
    {
        var m = MakeLitMat(lit, name, tint, smoothness);
        Texture2D diff = Resources.Load<Texture2D>(resourcePrefix + "_diff");
        Texture2D nor = Resources.Load<Texture2D>(resourcePrefix + "_nor");
        if (diff != null)
        {
            if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", diff); m.SetTextureScale("_BaseMap", tiling); }
            m.mainTexture = diff;
            m.mainTextureScale = tiling;
        }
        if (nor != null && m.HasProperty("_BumpMap"))
        {
            m.SetTexture("_BumpMap", nor);
            m.SetTextureScale("_BumpMap", tiling);
            m.EnableKeyword("_NORMALMAP");
            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 0.85f);
        }
        return m;
    }

    private static void NormalizeAndShadeModel(GameObject model, float targetHeight, Material overrideMat,
                                               out float localMinY, out float localMaxY, out float radius)
    {
        localMinY = 0f;
        localMaxY = targetHeight;
        radius = targetHeight * 0.35f;

        var renderers = model.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return;

        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        float maxDim = Mathf.Max(b.size.y, Mathf.Max(b.size.x, b.size.z));
        float scale = maxDim > 0.001f ? targetHeight / maxDim : 1f;
        model.transform.localScale *= scale;

        Vector3 pivot = model.transform.position;
        localMinY = (b.min.y - pivot.y) * scale;
        localMaxY = (b.max.y - pivot.y) * scale;
        radius = Mathf.Max(b.extents.x, b.extents.z) * scale;
        if (radius < 0.25f) radius = targetHeight * 0.34f;

        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (overrideMat != null) renderers[i].sharedMaterial = overrideMat;
        }
    }

    private ParticleSystem CreateMistEmitter(Transform parent, string name, Vector3 localPos, float radius,
                                             Color color, float rate, float speedY, float life, float size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var ps = go.AddComponent<ParticleSystem>();

        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.78f, life * 1.25f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedY * 0.72f, speedY * 1.22f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.62f, size * 1.38f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = color;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 85;

        var em = ps.emission;
        em.rateOverTime = rate;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 13f;
        shape.radius = radius * 0.85f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.speedModifier = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1.24f),
            new Keyframe(0.45f, 0.80f),
            new Keyframe(1f, 0.48f)));

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        Color disperseCol = Color.Lerp(color, new Color(0.12f, 0.22f, 0.36f, 1f), 0.35f);
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 0.45f), new GradientColorKey(disperseCol, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.18f), new GradientAlphaKey(color.a * 0.68f, 0.68f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var sizeLife = ps.sizeOverLifetime;
        sizeLife.enabled = true;
        sizeLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.42f),
            new Keyframe(0.45f, 1.08f),
            new Keyframe(1f, 1.85f)));

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.55f, 0.55f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.68f;
        noise.frequency = 0.30f;
        noise.scrollSpeed = 0.28f;
        noise.octaveCount = 2;
        noise.damping = true;

        var rend = go.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = particleMat;
        rend.renderMode = ParticleSystemRenderMode.Billboard;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        rend.receiveShadows = false;

        return ps;
    }

    private static Texture2D BuildSoftMistTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "PollutionSoftMistTex",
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

    private static Mesh BuildNetCurtainMesh(int cols, int rows)
    {
        var mesh = new Mesh { name = "GhostNetCurtain" };
        var verts = new Vector3[(cols + 1) * (rows + 1)];
        var norms = new Vector3[(cols + 1) * (rows + 1)];
        var uvs = new Vector2[(cols + 1) * (rows + 1)];
        var tris = new int[cols * rows * 6];

        for (int r = 0; r <= rows; r++)
        {
            float v = r / (float)rows;
            for (int c = 0; c <= cols; c++)
            {
                float u = c / (float)cols;
                int idx = r * (cols + 1) + c;
                // Slight natural horizontal drape curve
                float curveZ = Mathf.Sin(u * Mathf.PI) * 0.35f;
                verts[idx] = new Vector3(u - 0.5f, v - 0.5f, curveZ);
                norms[idx] = Vector3.forward;
                uvs[idx] = new Vector2(u, v);
            }
        }

        int ti = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int a = r * (cols + 1) + c;
                int b = a + 1;
                int d = a + (cols + 1);
                int e = d + 1;
                tris[ti++] = a; tris[ti++] = d; tris[ti++] = b;
                tris[ti++] = b; tris[ti++] = d; tris[ti++] = e;
            }

        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Billowing translucent shopping-bag bell with two trailing loop handles (resembles a drifting squid/jelly).</summary>
    private static Mesh BuildPlasticBagMesh()
    {
        var mesh = new Mesh { name = "DriftingPlasticBag" };
        const int slices = 14;
        const int stacks = 10;
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int j = 0; j <= stacks; j++)
        {
            float v = j / (float)stacks; // 0 = trailing handles, 1 = rounded billowing dome top
            float y = (v - 0.45f) * 1.65f;
            float baseRadius = v > 0.65f
                ? Mathf.Cos((v - 0.65f) / 0.35f * Mathf.PI * 0.5f) * 0.68f
                : Mathf.Lerp(0.46f, 0.68f, v / 0.65f);

            for (int i = 0; i <= slices; i++)
            {
                float u = i / (float)slices;
                float a = u * Mathf.PI * 2f;
                // Two side loop handles extend downward at bottom while front/back edges dip inward
                float handlePull = v < 0.35f ? (1f - v / 0.35f) * (0.42f * Mathf.Cos(a * 2f)) : 0f;
                float pinch = 1f + 0.14f * Mathf.Cos(a * 2f) + 0.08f * Mathf.Sin(a * 5f + v * 4f);
                float r = baseRadius * pinch;
                verts.Add(new Vector3(Mathf.Cos(a) * r, y - handlePull, Mathf.Sin(a) * r * 0.72f));
                uvs.Add(new Vector2(u, v));
            }
        }

        int stride = slices + 1;
        for (int j = 0; j < stacks; j++)
            for (int i = 0; i < slices; i++)
            {
                int a = j * stride + i;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }

        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Ribbed 55-gallon corroded steel drum with raised rolling hoops.</summary>
    private static Mesh BuildDrumMesh(int sides)
    {
        var mesh = new Mesh { name = "SteelWasteDrum" };
        float[] ringY = { -0.50f, -0.46f, -0.22f, -0.18f, -0.14f, 0.14f, 0.18f, 0.22f, 0.46f, 0.50f };
        float[] ringR = { 0.48f, 0.52f, 0.48f, 0.53f, 0.48f, 0.48f, 0.53f, 0.48f, 0.52f, 0.48f };

        var verts = new List<Vector3>();
        var tris = new List<int>();

        for (int r = 0; r < ringY.Length; r++)
        {
            for (int s = 0; s <= sides; s++)
            {
                float a = s / (float)sides * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * ringR[r], ringY[r], Mathf.Sin(a) * ringR[r]));
            }
        }

        int stride = sides + 1;
        for (int r = 0; r < ringY.Length - 1; r++)
            for (int s = 0; s < sides; s++)
            {
                int a = r * stride + s;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }

        // Top & bottom caps
        int topCenter = verts.Count;
        verts.Add(new Vector3(0f, 0.50f, 0f));
        int topStart = (ringY.Length - 1) * stride;
        for (int s = 0; s < sides; s++)
        {
            tris.Add(topCenter); tris.Add(topStart + s + 1); tris.Add(topStart + s);
        }

        int botCenter = verts.Count;
        verts.Add(new Vector3(0f, -0.50f, 0f));
        for (int s = 0; s < sides; s++)
        {
            tris.Add(botCenter); tris.Add(s); tris.Add(s + 1);
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildQuadDiscMesh()
    {
        var mesh = new Mesh { name = "RadiationLeakQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-1f, 0f, -1f),
            new Vector3( 1f, 0f, -1f),
            new Vector3( 1f, 0f,  1f),
            new Vector3(-1f, 0f,  1f),
        };
        mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Sunken military torpedo / missile casing: ogive nosecone, cylinder body, and 4 tail fins.</summary>
    private static Mesh BuildMissileMesh()
    {
        var mesh = new Mesh { name = "SunkenMissile" };
        const int sides = 12;
        float[] zRing = { -0.50f, -0.35f, 0.25f, 0.40f, 0.50f };
        float[] rRing = { 0.24f, 0.34f, 0.34f, 0.22f, 0.02f };

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int r = 0; r < zRing.Length; r++)
            for (int s = 0; s <= sides; s++)
            {
                float u = s / (float)sides;
                float a = u * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * rRing[r], Mathf.Sin(a) * rRing[r], zRing[r]));
                uvs.Add(new Vector2(zRing[r] + 0.5f, u));
            }

        int stride = sides + 1;
        for (int r = 0; r < zRing.Length - 1; r++)
            for (int s = 0; s < sides; s++)
            {
                int a = r * stride + s;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(b); tris.Add(d); tris.Add(c);
            }

        // 4 stabilizer tail fins
        for (int f = 0; f < 4; f++)
        {
            float a = f * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
            Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            Vector3 perp = new Vector3(-radial.y, radial.x, 0f) * 0.03f;
            int idx = verts.Count;
            verts.Add(radial * 0.26f + perp + new Vector3(0f, 0f, -0.49f));
            verts.Add(radial * 0.68f + perp + new Vector3(0f, 0f, -0.48f));
            verts.Add(radial * 0.62f + perp + new Vector3(0f, 0f, -0.26f));
            verts.Add(radial * 0.32f + perp + new Vector3(0f, 0f, -0.20f));
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0.3f, 0f));
            uvs.Add(new Vector2(0.3f, 0.3f)); uvs.Add(new Vector2(0f, 0.3f));
            // Front & back faces of fin
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
            tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
        }

        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Classic horned naval contact sea mine: iron sphere studded with 10 projecting Hertz horns.</summary>
    private static Mesh BuildNavalMineMesh()
    {
        var mesh = new Mesh { name = "TetheredNavalMine" };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        // Core sphere
        const int slices = 14;
        const int stacks = 10;
        for (int j = 0; j <= stacks; j++)
        {
            float v = j / (float)stacks;
            float phi = v * Mathf.PI;
            float sinP = Mathf.Sin(phi);
            float cosP = Mathf.Cos(phi);
            for (int i = 0; i <= slices; i++)
            {
                float u = i / (float)slices;
                float theta = u * Mathf.PI * 2f;
                verts.Add(new Vector3(sinP * Mathf.Cos(theta), cosP, sinP * Mathf.Sin(theta)) * 0.78f);
                uvs.Add(new Vector2(u, v));
            }
        }
        int stride = slices + 1;
        for (int j = 0; j < stacks; j++)
            for (int i = 0; i < slices; i++)
            {
                int a = j * stride + i;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }

        // 10 radial contact horns around equator & upper/lower rings
        var hornDirs = new List<Vector3>
        {
            new Vector3(1, 0, 0), new Vector3(-1, 0, 0),
            new Vector3(0, 0, 1), new Vector3(0, 0, -1),
            new Vector3(0.7f, 0.7f, 0.2f).normalized,
            new Vector3(-0.7f, 0.7f, -0.2f).normalized,
            new Vector3(0.2f, 0.7f, -0.7f).normalized,
            new Vector3(-0.2f, 0.7f, 0.7f).normalized,
            new Vector3(0.6f, -0.6f, 0.5f).normalized,
            new Vector3(-0.6f, -0.6f, -0.5f).normalized
        };

        const int hSides = 6;
        foreach (Vector3 dir in hornDirs)
        {
            Vector3 up = Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 uAxis = Vector3.Cross(dir, up).normalized;
            Vector3 vAxis = Vector3.Cross(dir, uAxis).normalized;

            int baseStart = verts.Count;
            Vector3 baseCenter = dir * 0.70f;
            Vector3 tip = dir * 1.18f;
            for (int s = 0; s < hSides; s++)
            {
                float a = s / (float)hSides * Mathf.PI * 2f;
                Vector3 offset = (uAxis * Mathf.Cos(a) + vAxis * Mathf.Sin(a)) * 0.14f;
                verts.Add(baseCenter + offset);
                uvs.Add(new Vector2(s / (float)hSides, 0f));
            }
            int tipIdx = verts.Count;
            verts.Add(tip);
            uvs.Add(new Vector2(0.5f, 0.35f));

            for (int s = 0; s < hSides; s++)
            {
                int next = (s + 1) % hSides;
                tris.Add(baseStart + s);
                tris.Add(baseStart + next);
                tris.Add(tipIdx);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
