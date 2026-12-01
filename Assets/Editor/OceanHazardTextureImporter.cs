using UnityEditor;

/// <summary>
/// Automatically configures Poly Haven CC0 normal maps inside Assets/Resources/OceanHazards/
/// as URP NormalMap textures on import so corroded rust micro-detail renders cleanly.
/// </summary>
public class OceanHazardTextureImporter : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        string path = assetPath.Replace('\\', '/');
        if (!path.Contains("/Resources/OceanHazards/")) return;
        if (!path.EndsWith("_nor.jpg") && !path.EndsWith("_nor.png")) return;

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.NormalMap;
        importer.sRGBTexture = false;
        importer.anisoLevel = 4;
    }
}
