using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Logs how big every creature appears in game compared with the lantern shark:
/// FishSpawner species (prefab length x Scale Range), the predators and the stinging jellyfish
/// (DangerSpawner scales those relative to the shark). Also checks each species' materials
/// (URP or not) and Animator controller.
/// SwitchShark > Report Creature Sizes. Runs once automatically per editor session.
/// </summary>
[InitializeOnLoad]
public static class CreatureSizeReport
{
    static CreatureSizeReport()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (SessionState.GetBool("SwitchShark.SizeReportDone.v4", false)) return;
            SessionState.SetBool("SwitchShark.SizeReportDone.v4", true);
            // After the creature setup (also a delayCall), so the report sees the rebuilt prefabs.
            EditorApplication.delayCall += Report;
        };
    }

    [MenuItem("SwitchShark/Report Creature Sizes")]
    public static void Report()
    {
        var shark = Object.FindAnyObjectByType<SharkRise>(FindObjectsInactive.Include);
        float sharkLen = shark != null ? Length(shark.gameObject, false) : 0f;
        var sb = new StringBuilder();
        sb.AppendLine($"[Sizes] Lantern shark length: {sharkLen:0.00} units");

        var spawner = Object.FindAnyObjectByType<FishSpawner>(FindObjectsInactive.Include);
        if (spawner != null)
        {
            var so = new SerializedObject(spawner);
            SerializedProperty species = so.FindProperty("species");
            for (int i = 0; i < species.arraySize; i++)
            {
                SerializedProperty el = species.GetArrayElementAtIndex(i);
                string name = el.FindPropertyRelative("name").stringValue;
                var prefab = el.FindPropertyRelative("prefab").objectReferenceValue as GameObject;
                Vector2 range = el.FindPropertyRelative("scaleRange").vector2Value;
                if (prefab == null) { sb.AppendLine($"[Sizes] {name}: no prefab"); continue; }

                float len = Length(prefab, true);
                string vs = sharkLen > 0f ? $"{len * range.x / sharkLen:0.00}-{len * range.y / sharkLen:0.00} x shark" : "";
                sb.AppendLine($"[Sizes] {name}: prefab {len:0.00} x scale {range.x:0.#}-{range.y:0.#} = {len * range.x:0.00}-{len * range.y:0.00} units ({vs}) | {Check(prefab)}");
            }
        }

        var gm = Object.FindAnyObjectByType<GameManager>(FindObjectsInactive.Include);
        if (gm != null)
        {
            foreach (GameObject p in gm.PredatorPrefabs)
            {
                PredatorSize own = p.GetComponentInChildren<PredatorSize>(true);
                string size = own != null ? $"{own.lengthVsShark:0.0#} x shark (Predator Size)" : "DangerSpawner 'Size Vs Shark' (default 2.2 x shark)";
                sb.AppendLine($"[Sizes] Predator {p.name}: scaled to {size} | {Check(p)}");
            }
            if (gm.JellyfishPrefab != null)
                sb.AppendLine($"[Sizes] Stinging jellyfish {gm.JellyfishPrefab.name}: scaled to 'Jelly Size Vs Shark' (default 0.6 x shark)");
        }
        Debug.Log(sb.ToString());
    }

    private static string Check(GameObject prefab)
    {
        int urp = 0, other = 0;
        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            foreach (Material m in r.sharedMaterials)
                if (m != null && m.shader != null && m.shader.name.StartsWith("Universal Render Pipeline")) urp++; else other++;
        Animator a = prefab.GetComponentInChildren<Animator>(true);
        string anim = a == null ? "no Animator" : a.runtimeAnimatorController == null ? "Animator without controller" : $"controller {a.runtimeAnimatorController.name}";
        return $"materials URP {urp}/{urp + other} | {anim}";
    }

    /// <summary>
    /// Longest side of the posed mesh, from the actual vertices (Renderer.bounds is wrong for skinned,
    /// scaled models outside Play mode). Prefabs are measured from a temporary instance at their own scale.
    /// </summary>
    private static float Length(GameObject go, bool instantiate)
    {
        GameObject target = instantiate ? Object.Instantiate(go) : go;
        try
        {
            return MeshMeasure.Length(target);
        }
        finally
        {
            if (instantiate) Object.DestroyImmediate(target);
        }
    }
}
