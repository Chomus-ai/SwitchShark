using UnityEngine;

/// <summary>World habitat coordinates shared by prey, predators and scenery. Never follows the player.</summary>
public static class OceanHabitat
{
    public static Rect BoundsFor(SharkRise shark)
    {
        SharkBoundary boundary = shark != null ? shark.GetComponent<SharkBoundary>() : null;
        Terrain terrain = Terrain.activeTerrain;
        Rect area = boundary != null ? boundary.PlayArea : terrain != null && terrain.terrainData != null
            ? Rect.MinMaxRect(terrain.transform.position.x, terrain.transform.position.z,
                terrain.transform.position.x + terrain.terrainData.size.x, terrain.transform.position.z + terrain.terrainData.size.z)
            : new Rect(0f, 0f, 1000f, 1000f);
        if (terrain != null && terrain.terrainData != null)
        {
            Vector3 p = terrain.transform.position, size = terrain.terrainData.size;
            float left = Mathf.Max(area.xMin, p.x), right = Mathf.Min(area.xMax, p.x + size.x);
            float bottom = Mathf.Max(area.yMin, p.z), top = Mathf.Min(area.yMax, p.z + size.z);
            if (right > left && top > bottom) area = Rect.MinMaxRect(left, bottom, right, top);
        }
        return area;
    }

    public static Vector3 Sample(Rect bounds) => new Vector3(
        Random.Range(bounds.xMin, bounds.xMax), 0f, Random.Range(bounds.yMin, bounds.yMax));

    /// <summary>Jittered cells cover the whole level; successive refills revisit them without following the shark.</summary>
    public static Vector3 SampleCell(Rect bounds, int slot, int population)
    {
        int columns = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(1, population) * bounds.width / Mathf.Max(1f, bounds.height))));
        int rows = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(1, population) / (float)columns));
        int cells = columns * rows;
        int index = ((slot % cells) + cells) % cells;
        return new Vector3(bounds.xMin + (index % columns + Random.Range(0.1f, 0.9f)) * bounds.width / columns,
            0f, bounds.yMin + (index / columns + Random.Range(0.1f, 0.9f)) * bounds.height / rows);
    }

    public static float SeabedAt(Vector3 position)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain != null ? terrain.SampleHeight(position) + terrain.transform.position.y : OceanZones.SeabedY;
    }

    public static Vector3 ClampToBounds(Rect bounds, Vector3 position)
    {
        position.x = Mathf.Clamp(position.x, bounds.xMin, bounds.xMax);
        position.z = Mathf.Clamp(position.z, bounds.yMin, bounds.yMax);
        return position;
    }
}
