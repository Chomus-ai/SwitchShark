using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Mesh-only terrain decorations use LOD groups instead of Unity's legacy tree billboards.</summary>
public static class TerrainDecorationRepair
{
    [MenuItem("SwitchShark/Repair terrain decoration LODs")]
    public static void Repair()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include)
            .Where(t => t.gameObject.scene == SceneManager.GetActiveScene()).ToArray();
        var paths = new HashSet<string>();
        foreach (var terrain in terrains)
            foreach (var prototype in terrain.terrainData.treePrototypes)
                if (prototype.prefab != null && prototype.prefab.GetComponent<LODGroup>() == null)
                {
                    string path = AssetDatabase.GetAssetPath(prototype.prefab);
                    if (path.EndsWith(".prefab")) paths.Add(path);
                }
        foreach (string path in paths)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var renderers = contents.GetComponentsInChildren<Renderer>(true)
                    .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToArray();
                if (renderers.Length == 0) continue;
                var group = contents.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.None;
                // Terrain.treeDistance still controls range. Keep the existing mesh and materials.
                group.SetLODs(new[] { new LOD(0.00001f, renderers) });
                group.RecalculateBounds();
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }
        AssetDatabase.SaveAssets();
        foreach (var terrain in terrains) terrain.terrainData.RefreshPrototypes();
        Debug.Log($"[TerrainDecorationRepair] Added mesh LOD setup to {paths.Count} terrain decoration prefabs; meshes, materials and terrain placements preserved.");
    }
}
