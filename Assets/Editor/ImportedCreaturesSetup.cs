using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Turns the bought creature packs into game-ready prefabs and adds them to the game:
///   Krill (Antarctic Krill pack)          -> prey in the feeding zone (night migrant)
///   Hatchetfish (Monsters of the Deep)    -> prey in the feeding zone (night migrant)
///   Vampire Squid (Monsters of the Deep)  -> deep-sea life on the climb / in the day (not a migrant)
///   Anglerfish (Monsters of the Deep)     -> a second predator (GameManager > Extra Predators)
///   Bristlemouth, Firefly Squid, Glass Squid (made for this project by
///   Art/LanternShark/python/scripts/build_prey.py, in Assets/Creatures/GeneratedPrey) -> prey
///
/// For each one it: converts the materials to URP Lit (the packs use the Built-in pipeline, which
/// shows pink in URP), turns the model so its head faces +Z (the direction fish swim), sizes it
/// against the lantern shark, adds a collider + swim scripts copied from HDPrawn (prey), and saves
/// a prefab in Assets/Creatures/Imported. Then it adds them to the open scene's FishSpawner /
/// GameManager (save the scene afterwards).
///
/// Runs automatically once when the packs are present and the prefabs aren't; re-run any time from
/// SwitchShark > Set Up Imported Creatures. The packs' own files are not modified.
/// </summary>
[InitializeOnLoad]
public static class ImportedCreaturesSetup
{
    private const string OutDir = "Assets/Creatures/Imported";
    private const string MatDir = OutDir + "/Materials";
    private const string SwimTemplatePath = "Assets/Creatures/HDPrawn.prefab";
    private const string GeneratedDir = "Assets/Creatures/GeneratedPrey";

    private class Spec
    {
        public string name;
        public string source;
        public string controller;      // optional Animator controller to assign
        public float lengthVsShark;    // body length compared with the lantern shark
        public bool inFishSpawner;     // prey / sea life (else: predator)
        public bool nightMigrant;      // rises to the feeding zone at night (edible there)
        public Vector2 heightBand;      // where it lives otherwise (world Y)
        public float weight;
        public float predatorLengthVsShark = 1.2f;   // predators: in-game size (PredatorSize)
        public string materialOverride;              // use this (converted) material on every slot
        public bool generated;                       // our own Blender prey: PNGs named after each material, Swim clip
    }

    // Bump when the build steps change: every prefab is rebuilt once on the next editor load.
    private const int SetupVersion = 6;
    private const string VersionKey = "SwitchShark.CreaturesSetupVersion";

    private static readonly Spec[] Specs =
    {
        new Spec { name = "Krill", source = "Assets/variableFlux/Meshes/Euphasia_superba_low_poly4.fbx",
                   controller = "Assets/variableFlux/Animation/Euphasia_superba_low_poly4.controller",
                   materialOverride = "Assets/variableFlux/Materials/skin_low_poly3.mat",   // as in the pack's demo scene
                   lengthVsShark = 0.35f, inFishSpawner = true, nightMigrant = true, heightBand = new Vector2(0f, 75f), weight = 6f },
        new Spec { name = "Hatchetfish", source = "Assets/Monsters of the Deep/Prefabs/Hatchet_Fish.prefab",
                   lengthVsShark = 0.4f, inFishSpawner = true, nightMigrant = true, heightBand = new Vector2(10f, 60f), weight = 3f },
        new Spec { name = "Vampire Squid", source = "Assets/Monsters of the Deep/Prefabs/Vampire Squid .prefab",
                   lengthVsShark = 0.45f, inFishSpawner = true, nightMigrant = false, heightBand = new Vector2(0f, 45f), weight = 3f },
        new Spec { name = "Anglerfish", source = "Assets/Monsters of the Deep/Prefabs/Angler_Fish.prefab",
                   lengthVsShark = 1f, inFishSpawner = false },
        // Made for this project (build_prey.py). Sizes are for playability, like the other prey.
        new Spec { name = "Bristlemouth", source = GeneratedDir + "/bristlemouth.fbx", generated = true,
                   lengthVsShark = 0.35f, inFishSpawner = true, nightMigrant = true, heightBand = new Vector2(20f, 75f), weight = 5f },
        new Spec { name = "Firefly Squid", source = GeneratedDir + "/firefly_squid.fbx", generated = true,
                   lengthVsShark = 0.4f, inFishSpawner = true, nightMigrant = true, heightBand = new Vector2(30f, 75f), weight = 4f },
        new Spec { name = "Glass Squid", source = GeneratedDir + "/glass_squid.fbx", generated = true,
                   lengthVsShark = 0.5f, inFishSpawner = true, nightMigrant = false, heightBand = new Vector2(0f, 45f), weight = 2f },
    };

    static ImportedCreaturesSetup()
    {
        EditorApplication.delayCall += AutoRun;
    }

    private static void AutoRun()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (SessionState.GetBool("SwitchShark.ImportedCreaturesChecked.v6", false)) return;
        SessionState.SetBool("SwitchShark.ImportedCreaturesChecked.v6", true);

        // Build when a pack is present but its prefab isn't, or the prefabs were built by an older version.
        bool anyPack = Specs.Any(s => AssetDatabase.LoadAssetAtPath<GameObject>(s.source) != null);
        bool missing = Specs.Any(s => AssetDatabase.LoadAssetAtPath<GameObject>(s.source) != null &&
                                      AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath(s)) == null);
        bool outdated = EditorPrefs.GetInt(VersionKey, 0) < SetupVersion;
        if (anyPack && (missing || outdated)) Run();
    }

    private static string PrefabPath(Spec s) => $"{OutDir}/{s.name}.prefab";

    [MenuItem("SwitchShark/Set Up Imported Creatures (Krill, Monsters of the Deep, generated prey)")]
    public static void Run()
    {
        EnsureFolder(OutDir);
        EnsureFolder(MatDir);

        float sharkLength = MeasureSharkLength();
        GameObject swimTemplate = AssetDatabase.LoadAssetAtPath<GameObject>(SwimTemplatePath);
        var made = new Dictionary<Spec, GameObject>();

        foreach (Spec s in Specs)
        {
            if (s.generated) s.controller = EnsureLoopingController(s);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(s.source);
            if (source == null)
            {
                Debug.Log($"[Creatures] {s.name}: '{s.source}' not found - skipped (pack not imported?).");
                continue;
            }
            GameObject prefab = BuildPrefab(s, source, sharkLength, swimTemplate);
            if (prefab != null) made[s] = prefab;
        }

        WireScene(made);
        AssetDatabase.SaveAssets();
        EditorPrefs.SetInt(VersionKey, SetupVersion);
        Debug.Log($"[Creatures] Done: {string.Join(", ", made.Keys.Select(k => k.name))}. " +
                  "Prefabs in " + OutDir + ". Save the scene to keep the FishSpawner / GameManager changes.");
    }

    // ------------------------------------------------------------------
    private static GameObject BuildPrefab(Spec s, GameObject source, float sharkLength, GameObject swimTemplate)
    {
        var root = new GameObject(s.name);
        try
        {
            var model = PrefabUtility.InstantiatePrefab(source) as GameObject;
            if (model == null) model = Object.Instantiate(source);
            // Our own copy: unpack so parts can be removed and the pack's files stay untouched.
            if (PrefabUtility.IsPartOfPrefabInstance(model))
                PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.name = "Model";
            // Root -> Body (our turning + scale) -> Model (animated). The creature's animation may drive
            // the Model's own transform, which would undo a scale put there - so it goes on Body.
            var body = new GameObject("Body").transform;
            body.SetParent(root.transform, false);
            model.transform.SetParent(body, false);
            model.transform.localPosition = Vector3.zero;

            // The packs' example scripts / physics are not wanted - the game moves the creatures.
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            foreach (MonoBehaviour mb in model.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null) Object.DestroyImmediate(mb);
            foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (Rigidbody rb in model.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
            foreach (ParticleSystem ps in model.GetComponentsInChildren<ParticleSystem>(true)) Object.DestroyImmediate(ps.gameObject);

            // Animator + controller.
            Animator animator = model.GetComponentInChildren<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            if (!string.IsNullOrEmpty(s.controller))
            {
                var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(s.controller);
                if (controller != null) animator.runtimeAnimatorController = controller;
            }
            animator.applyRootMotion = false;

            ConvertMaterials(model);
            if (!string.IsNullOrEmpty(s.materialOverride))
            {
                var over = AssetDatabase.LoadAssetAtPath<Material>(s.materialOverride);
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (over != null && lit != null)
                {
                    Material urp = ToUrp(over, lit);
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                        r.sharedMaterials = Enumerable.Repeat(urp, r.sharedMaterials.Length).ToArray();
                }
            }
            if (s.generated) ApplyGeneratedMaterials(model, s.source.Substring(0, s.source.LastIndexOf('/')));
            // Measure in the pose the creature will actually swim in.
            SampleSwimPose(animator);

            OrientHeadForward(s, root.transform, body);

            // Size against the lantern shark, then centre on the root. Measured by skinning the mesh
            // on the CPU (MeshMeasure) - Renderer.bounds and BakeMesh were wrong for these models.
            Bounds b = VertexBounds(root.transform, model.transform);
            float length = b.size.z;
            if (length > 1e-4f && sharkLength > 1e-4f)
                body.localScale *= sharkLength * s.lengthVsShark / length;
            b = VertexBounds(root.transform, model.transform);
            body.localPosition -= b.center;
            b = VertexBounds(root.transform, model.transform);

            if (s.inFishSpawner)
            {
                // Solid capsule along Z, like the existing prey (HDPrawn) - the shark's mouth trigger eats it.
                var cap = root.AddComponent<CapsuleCollider>();
                cap.direction = 2;
                cap.center = Vector3.zero;
                cap.height = Mathf.Max(0.05f, b.size.z);
                cap.radius = Mathf.Max(0.03f, Mathf.Min(b.size.x, b.size.y) * 0.5f);

                CopyFromTemplate<SimpleFishSwim>(swimTemplate, root);
                CopyFromTemplate<STerrainGuard>(swimTemplate, root);
            }

            root.AddComponent<CreatureAnimator>();
            if (!s.inFishSpawner)
            {
                // Predators are built at their in-game size (length vs shark), used as is.
                body.localScale *= s.predatorLengthVsShark / Mathf.Max(0.01f, s.lengthVsShark);
                var ps = root.AddComponent<PredatorSize>();
                ps.lengthVsShark = s.predatorLengthVsShark;
                ps.sizedInPrefab = true;
                b = VertexBounds(root.transform, model.transform);
            }

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(s));
            Debug.Log($"[Creatures] {s.name}: saved {PrefabPath(s)} (length {b.size.z:0.00} = {b.size.z / Mathf.Max(0.01f, sharkLength):0.00} x shark {sharkLength:0.00}).");
            return saved;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Creatures] {s.name}: setup failed - {e.Message}\n{e.StackTrace}");
            return null;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Generated prey: makes the FBX's Swim clip loop and builds an Animator controller that plays it.
    /// Returns the controller's path (or null when the model has no clip).
    /// </summary>
    private static string EnsureLoopingController(Spec s)
    {
        if (AssetImporter.GetAtPath(s.source) is ModelImporter importer)
        {
            ModelImporterClipAnimation[] clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations
                                                                                  : importer.defaultClipAnimations;
            if (clips.Length > 0 && (importer.clipAnimations.Length == 0 || clips.Any(c => !c.loopTime)))
            {
                foreach (ModelImporterClipAnimation c in clips) c.loopTime = true;
                importer.clipAnimations = clips;
                importer.SaveAndReimport();
            }
        }
        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(s.source).OfType<AnimationClip>()
                                          .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        if (clip == null) { Debug.LogWarning($"[Creatures] {s.name}: no animation clip in {s.source}."); return null; }

        string path = $"{OutDir}/{Safe(s.name)}.controller";
        if (AssetDatabase.LoadAssetAtPath<AnimatorController>(path) == null)
            AnimatorController.CreateAnimatorControllerAtPathWithClip(path, clip);
        return path;
    }

    /// <summary>
    /// Generated prey: each material has PNGs of the same name next to the FBX - the colour map, and an
    /// _Emission map for the light organs (bristlemouth belly lights, firefly squid dots, glass squid glow).
    /// </summary>
    private static void ApplyGeneratedMaterials(GameObject model, string folder)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) return;
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                string name = Safe(mats[i].name);
                var colour = AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/{name}.png");
                if (colour == null) continue;
                string path = $"{MatDir}/{name}_Generated.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                {
                    m = new Material(lit);
                    AssetDatabase.CreateAsset(m, path);
                }
                m.SetTexture("_BaseMap", colour);
                m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_Smoothness", name.EndsWith("Eye") ? 0.85f : 0.45f);
                var glow = AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/{name}_Emission.png");
                if (glow != null)
                {
                    m.SetTexture("_EmissionMap", glow);
                    m.SetColor("_EmissionColor", Color.white * 1.5f);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                EditorUtility.SetDirty(m);
                mats[i] = m;
            }
            r.sharedMaterials = mats;
        }
    }

    /// <summary>Poses the model at the start of its swim clip (as it will look in game) before measuring.</summary>
    private static void SampleSwimPose(Animator animator)
    {
        RuntimeAnimatorController controller = animator != null ? animator.runtimeAnimatorController : null;
        if (controller == null) return;
        AnimationClip clip = controller.animationClips.FirstOrDefault(c => c != null && c.name.ToLowerInvariant().Contains("swim"))
                             ?? controller.animationClips.FirstOrDefault(c => c != null);
        if (clip != null) clip.SampleAnimation(animator.gameObject, 0f);
    }

    private static void CopyFromTemplate<T>(GameObject template, GameObject target) where T : Component
    {
        T src = template != null ? template.GetComponentInChildren<T>(true) : null;
        T dst = target.AddComponent<T>();
        if (src != null) EditorUtility.CopySerialized(src, dst);
    }

    // ---------- Materials: Built-in -> URP Lit ----------
    private static void ConvertMaterials(GameObject model)
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) { Debug.LogWarning("[Creatures] URP Lit shader not found - materials left as they are."); return; }

        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = ToUrp(mats[i], lit);
            r.sharedMaterials = mats;
        }
    }

    private static Material ToUrp(Material m, Shader lit)
    {
        if (m == null) return null;
        if (m.shader != null && m.shader.name.StartsWith("Universal Render Pipeline")) return m;

        string path = $"{MatDir}/{Safe(m.name)}_URP.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;

        Texture baseMap = null, normal = null;
        foreach (string prop in m.GetTexturePropertyNames())
        {
            Texture t = m.GetTexture(prop);
            if (t == null || t is Cubemap) continue;
            string p = prop.ToLowerInvariant();
            if (p.Contains("bump") || p.Contains("normal")) { if (normal == null) normal = t; }
            else if (baseMap == null || p == "_maintex") baseMap = t;
        }

        var u = new Material(lit) { name = m.name + "_URP" };
        if (baseMap != null) u.SetTexture("_BaseMap", baseMap);
        u.SetColor("_BaseColor", m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
        if (normal != null)
        {
            MakeNormalMap(normal);
            u.SetTexture("_BumpMap", normal);
            u.EnableKeyword("_NORMALMAP");
        }

        // Cut-out materials (e.g. the krill's feathery legs): alpha clipping, both faces visible.
        bool cutout = m.IsKeywordEnabled("_ALPHATEST_ON") || (m.HasProperty("_Mode") && Mathf.Approximately(m.GetFloat("_Mode"), 1f));
        if (cutout)
        {
            u.SetFloat("_AlphaClip", 1f);
            u.EnableKeyword("_ALPHATEST_ON");
            u.SetFloat("_Cutoff", m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff") : 0.5f);
            u.SetFloat("_Cull", 0f);
            u.doubleSidedGI = true;
            u.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }

        string n = m.name.ToLowerInvariant();
        bool eyes = n.Contains("eye");
        u.SetFloat("_Smoothness", eyes ? 0.9f : 0.45f);
        u.SetFloat("_Metallic", n.Contains("hatchet") && !eyes ? 0.55f : 0f);   // hatchetfish are silvery
        if (eyes)
        {
            // Deep-sea eyes catch the light - a faint glow keeps them visible in the dark.
            u.EnableKeyword("_EMISSION");
            u.SetColor("_EmissionColor", new Color(0.15f, 0.25f, 0.3f));
        }

        AssetDatabase.CreateAsset(u, path);
        return u;
    }

    private static void MakeNormalMap(Texture t)
    {
        string path = AssetDatabase.GetAssetPath(t);
        if (AssetImporter.GetAtPath(path) is TextureImporter ti && ti.textureType != TextureImporterType.NormalMap)
        {
            ti.textureType = TextureImporterType.NormalMap;
            ti.SaveAndReimport();
        }
    }

    // ---------- Orientation: head to +Z ----------
    private static void OrientHeadForward(Spec s, Transform root, Transform model)
    {
        var all = new List<Vector3>();
        var eyes = new List<Vector3>();
        CollectVertices(root, model, all, eyes);
        if (all.Count == 0) return;

        Vector3 min = all[0], max = all[0];
        foreach (Vector3 p in all) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        Vector3 size = max - min, centre = (min + max) / 2f;

        int axis = size.x >= size.z ? 0 : 2;              // body length: the longer horizontal axis
        int side = axis == 0 ? 2 : 0;
        float headSign;
        string how;
        if (eyes.Count > 0)
        {
            float e = eyes.Average(p => p[axis]);
            headSign = e >= centre[axis] ? 1f : -1f;
            how = "eyes";
        }
        else
        {
            // Wider end = head (tails taper).
            float lo = min[axis], hi = max[axis], L = size[axis];
            float wLow = Spread(all, axis, side, lo + 0.1f * L, lo + 0.3f * L);
            float wHigh = Spread(all, axis, side, hi - 0.3f * L, hi - 0.1f * L);
            headSign = wHigh >= wLow ? 1f : -1f;
            how = "shape";
        }

        float yaw = axis == 2 ? (headSign > 0 ? 0f : 180f) : (headSign > 0 ? -90f : 90f);
        model.localRotation = Quaternion.Euler(0f, yaw, 0f) * model.localRotation;
        Debug.Log($"[Creatures] {s.name}: long axis {(axis == 0 ? "X" : "Z")}, head {(headSign > 0 ? "+" : "-")} (by {how}) -> turned {yaw:0} deg so it swims head-first. " +
                  "If it swims backwards, rotate the prefab's Model child 180 deg.");
    }

    /// <summary>Bounds of the posed mesh vertices, in the root's space (correct for skinned, scaled models).</summary>
    private static Bounds VertexBounds(Transform root, Transform model)
    {
        var all = new List<Vector3>();
        CollectVertices(root, model, all, new List<Vector3>());
        if (all.Count == 0) return new Bounds(Vector3.zero, Vector3.zero);
        var b = new Bounds(all[0], Vector3.zero);
        foreach (Vector3 p in all) b.Encapsulate(p);
        return b;
    }

    private static float Spread(List<Vector3> pts, int axis, int side, float from, float to)
    {
        float a = float.MaxValue, b = float.MinValue, c = float.MaxValue, d = float.MinValue;
        foreach (Vector3 p in pts)
        {
            if (p[axis] < from || p[axis] > to) continue;
            a = Mathf.Min(a, p[side]); b = Mathf.Max(b, p[side]);
            c = Mathf.Min(c, p.y); d = Mathf.Max(d, p.y);
        }
        return b < a ? 0f : (b - a) + (d - c);
    }

    private static void CollectVertices(Transform root, Transform model, List<Vector3> all, List<Vector3> eyes)
    {
        // Posed vertices in world space (CPU skinning, see MeshMeasure), then into the root's space.
        Matrix4x4 toRoot = root.worldToLocalMatrix;
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
            Mesh mesh = r is SkinnedMeshRenderer sk ? sk.sharedMesh
                      : r.TryGetComponent(out MeshFilter mf) ? mf.sharedMesh : null;
            Vector3[] world = MeshMeasure.WorldVertices(r);
            if (mesh == null || world == null) continue;

            Material[] mats = r.sharedMaterials;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                bool eye = sub < mats.Length && mats[sub] != null && mats[sub].name.ToLowerInvariant().Contains("eye");
                foreach (int i in mesh.GetIndices(sub))
                {
                    Vector3 p = toRoot.MultiplyPoint3x4(world[i]);
                    all.Add(p);
                    if (eye) eyes.Add(p);
                }
            }
        }
    }

    // ---------- Scene wiring ----------
    private static void WireScene(Dictionary<Spec, GameObject> made)
    {
        var spawner = Object.FindAnyObjectByType<FishSpawner>(FindObjectsInactive.Include);
        if (spawner != null)
        {
            var so = new SerializedObject(spawner);
            SerializedProperty species = so.FindProperty("species");
            SerializedProperty migrants = so.FindProperty("nightMigrants");

            foreach (var kv in made)
            {
                Spec s = kv.Key;
                if (!s.inFishSpawner) continue;

                SerializedProperty el = null;
                for (int i = 0; i < species.arraySize; i++)
                    if (species.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == s.name)
                        el = species.GetArrayElementAtIndex(i);
                if (el == null)
                {
                    species.arraySize++;
                    el = species.GetArrayElementAtIndex(species.arraySize - 1);
                    el.FindPropertyRelative("name").stringValue = s.name;
                    el.FindPropertyRelative("spawnWeight").floatValue = s.weight;
                    el.FindPropertyRelative("scaleRange").vector2Value = new Vector2(1f, 1.3f);
                    el.FindPropertyRelative("heightRange").vector2Value = s.heightBand;
                    el.FindPropertyRelative("fadeMargin").floatValue = 5f;
                }
                el.FindPropertyRelative("prefab").objectReferenceValue = kv.Value;

                if (s.nightMigrant && migrants != null && !Contains(migrants, s.name))
                {
                    migrants.arraySize++;
                    migrants.GetArrayElementAtIndex(migrants.arraySize - 1).stringValue = s.name;
                }
            }

            // The prawn is prey, but at its original 1-3 scale it is up to ~2x the shark's length.
            // Shrink it to ~0.2-0.3x - only if nobody has changed the original range.
            // Prey sizes for playability (~0.3-0.6x the shark: big enough to catch, smaller than the shark).
            // Only changes a range still at its original or previous automatic value.
            for (int i = 0; i < species.arraySize; i++)
            {
                SerializedProperty el = species.GetArrayElementAtIndex(i);
                SerializedProperty range = el.FindPropertyRelative("scaleRange");
                string n = el.FindPropertyRelative("name").stringValue;
                Vector2 r = range.vector2Value;
                Vector2? to = null;
                if (n == "Prawn" && (r == new Vector2(1f, 3f) || r == new Vector2(0.3f, 0.5f))) to = new Vector2(0.6f, 0.9f);
                if (n == "Lanternfish" && r == new Vector2(1f, 3f)) to = new Vector2(4f, 6f);
                if (to.HasValue)
                {
                    range.vector2Value = to.Value;
                    Debug.Log($"[Creatures] {n}: Scale Range {r.x:0.#}-{r.y:0.#} -> {to.Value.x:0.#}-{to.Value.y:0.#} (easier to catch).");
                }
            }
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(spawner);
            EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
        }
        else Debug.LogWarning("[Creatures] No FishSpawner in the open scene - open SwitchShark.unity and run the menu again.");

        var gm = Object.FindAnyObjectByType<GameManager>(FindObjectsInactive.Include);
        GameObject angler = made.FirstOrDefault(kv => !kv.Key.inFishSpawner).Value;
        if (gm != null && angler != null)
        {
            var so = new SerializedObject(gm);
            SerializedProperty extra = so.FindProperty("extraPredators");
            bool has = false;
            for (int i = 0; i < extra.arraySize; i++) has |= extra.GetArrayElementAtIndex(i).objectReferenceValue == angler;
            if (!has)
            {
                extra.arraySize++;
                extra.GetArrayElementAtIndex(extra.arraySize - 1).objectReferenceValue = angler;
            }
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(gm);
            EditorSceneManager.MarkSceneDirty(gm.gameObject.scene);
        }
    }

    private static bool Contains(SerializedProperty list, string value)
    {
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).stringValue == value) return true;
        return false;
    }

    // ---------- Helpers ----------
    private static float MeasureSharkLength()
    {
        // World-space vertex measurement, so the shark's own scale is included.
        var shark = Object.FindAnyObjectByType<SharkRise>(FindObjectsInactive.Include);
        if (shark != null)
        {
            float len = MeshMeasure.Length(shark.gameObject);
            if (len > 0f) return len;
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Creatures/LanternShark.prefab");
        if (prefab != null)
        {
            var tmp = Object.Instantiate(prefab);
            try { return Mathf.Max(0.01f, MeshMeasure.Length(tmp)); }
            finally { Object.DestroyImmediate(tmp); }
        }
        return 1f;
    }

    private static Bounds WorldBounds(GameObject go)
    {
        bool any = false;
        Bounds b = new Bounds(go.transform.position, Vector3.zero);
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return b;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }

    private static string Safe(string s)
    {
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }
}
