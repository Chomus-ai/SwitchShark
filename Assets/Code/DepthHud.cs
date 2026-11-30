using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Top-right HUD: a minimap of the seabed with the shark's position and heading, and a
/// depth gauge showing the current ocean zone and the real ocean depth it stands for.
/// The gauge is coloured by the game's layers (where the food is):
///   sunlit (dim, no entry - too bright for a lantern shark) | upper twilight = FEEDING ZONE (most food) |
///   lower twilight = MIDDLE WATER (some food) | midnight = HOME, with a white line at the 200 m limit.
/// The zone line names the layer and its role, e.g. "TWILIGHT · FEEDING ZONE".
/// The scene supplies the minimap and gauge. LoopHud reuses this canvas and controls visibility.
/// </summary>
public class DepthHud : MonoBehaviour
{
    [SerializeField] private Transform shark;
    [Tooltip("World X/Z area the minimap shows (the play area).")]
    [SerializeField] private Rect mapArea = new Rect(0f, 0f, 120f, 120f);

    [Header("Minimap")]
    [SerializeField] private RectTransform map;
    [SerializeField] private RectTransform sharkMarker;

    [Header("Depth gauge")]
    [SerializeField] private RectTransform gauge;
    [SerializeField] private RectTransform depthMarker;
    [SerializeField] private TMP_Text depthText;
    [SerializeField] private TMP_Text zoneText;

    [Header("Zone label colours")]
    [SerializeField] private Color sunlightColor = new Color(0.65f, 0.91f, 0.98f);
    [SerializeField] private Color twilightColor = new Color(0.35f, 0.73f, 0.92f);
    [SerializeField] private Color midnightColor = new Color(0.45f, 0.65f, 0.85f);

    [Header("Game layers on the gauge (where the food is)")]
    [SerializeField] private bool showGameLayers = true;
    [SerializeField] private Color sunlitBand = new Color(0.42f, 0.82f, 0.92f, 1f);
    [SerializeField] private Color feedingBand = new Color(0.12f, 0.56f, 0.76f, 1f);
    [SerializeField] private Color middleBand = new Color(0.06f, 0.26f, 0.50f, 1f);
    [SerializeField] private Color homeBand = new Color(0.02f, 0.08f, 0.20f, 1f);

    private static readonly string[] PanelNames = { "depth", "minimap", "topright" };

    private GameManager gm;
    private bool layersBuilt;

    /// <summary>Only the fully wired navigation view can supply the shared gameplay canvas.</summary>
    public bool IsConfigured => map != null && sharkMarker != null && gauge != null &&
        depthMarker != null && depthText != null && zoneText != null && FindNavigationPanels().Count > 0;

    /// <summary>Connect the scene navigation view to the same state and fades as the rest of the HUD.</summary>
    public CanvasGroup Configure(GameManager manager)
    {
        CanvasGroup[] groups = ConfigurePanels(manager);
        return groups.Length > 0 ? groups[0] : null;
    }

    /// <summary>Connect all scene navigation panels (Depth, MiniMap, or legacy TopRight) to the HUD fades.</summary>
    public CanvasGroup[] ConfigurePanels(GameManager manager)
    {
        gm = manager;
        if (gm != null && gm.Shark != null) shark = gm.Shark.transform;
        enabled = true;
        if (zoneText != null) zoneText.characterSpacing = 0f;

        List<Transform> panels = FindNavigationPanels();
        var groups = new CanvasGroup[panels.Count];
        for (int i = 0; i < panels.Count; i++)
        {
            Transform panel = panels[i];
            panel.gameObject.SetActive(true);
            panel.localScale = Vector3.one;
            CanvasGroup group = panel.GetComponent<CanvasGroup>();
            if (group == null) group = panel.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.interactable = group.blocksRaycasts = false;
            groups[i] = group;
        }
        return groups;
    }

    private List<Transform> FindNavigationPanels()
    {
        var panels = new List<Transform>();
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            string lower = child.name.ToLowerInvariant();
            if (System.Array.IndexOf(PanelNames, lower) >= 0)
                panels.Add(child);
        }
        return panels;
    }

    /// <summary>The minimap's rectangle. Nearby food and threats use LoopHud's separate radar.</summary>
    public RectTransform Map => map;
    public RectTransform SharkMarker => sharkMarker;

    /// <summary>
    /// Where a world position falls on the minimap (anchored position, same mapping as the shark marker).
    /// Returns false if it is outside the mapped area.
    /// </summary>
    public bool WorldToMap(Vector3 p, out Vector2 anchored)
    {
        anchored = Vector2.zero;
        if (map == null || mapArea.width <= 0f || mapArea.height <= 0f) return false;
        float u = (p.x - mapArea.x) / mapArea.width;
        float v = (p.z - mapArea.y) / mapArea.height;
        anchored = new Vector2((u - 0.5f) * map.rect.width, (v - 0.5f) * map.rect.height);
        return u >= 0f && u <= 1f && v >= 0f && v <= 1f;
    }

    private void LateUpdate()
    {
        if (shark == null) return;
        Vector3 p = shark.position;

        if (map != null && sharkMarker != null && mapArea.width > 0f && mapArea.height > 0f)
        {
            float u = Mathf.Clamp01((p.x - mapArea.x) / mapArea.width);
            float v = Mathf.Clamp01((p.z - mapArea.y) / mapArea.height);
            sharkMarker.anchoredPosition = new Vector2((u - 0.5f) * map.rect.width, (v - 0.5f) * map.rect.height);
            sharkMarker.localEulerAngles = new Vector3(0f, 0f, -shark.eulerAngles.y);
        }

        float fraction = OceanZones.DepthFraction(p.y);
        if (gauge != null && depthMarker != null)
            depthMarker.anchoredPosition = new Vector2(depthMarker.anchoredPosition.x, -fraction * gauge.rect.height);

        if (showGameLayers && !layersBuilt) BuildLayers();

        OceanZones.Zone zone = OceanZones.ZoneAt(p.y);
        if (depthText != null)
            depthText.text = $"{OceanZones.OceanDepth(p.y):N0} m";
        if (zoneText != null)
        {
            zoneText.text = OceanZones.Name(zone);
            zoneText.color = zone == OceanZones.Zone.Sunlight ? sunlightColor
                           : zone == OceanZones.Zone.Twilight ? twilightColor : midnightColor;
            if (layersBuilt) NameLayer(p.y);
        }
    }

    // ---------- Game layers ----------
    private float HomeY => gm != null && gm.Shark != null ? gm.Shark.HomeY : OceanZones.MidnightTopY;
    private float FeedingBottomY => gm.MaxHeight - GameManager.FeedingZoneDepth;

    /// <summary>The zone line names the game layer and what it means for food.</summary>
    private void NameLayer(float y)
    {
        if (y >= gm.CeilingY - 0.3f)
        { zoneText.text = "TWILIGHT LIMIT  ·  200 m"; zoneText.color = sunlightColor; }
        else if (y >= FeedingBottomY)
        { zoneText.text = "TWILIGHT  ·  FEEDING ZONE"; zoneText.color = twilightColor; }
        else if (y > HomeY + 1f)
        { zoneText.text = "TWILIGHT  ·  MIDDLE WATER"; zoneText.color = twilightColor; }
        else
        { zoneText.text = "MIDNIGHT  ·  HOME"; zoneText.color = midnightColor; }
    }

    /// <summary>Coloured bands on the gauge's bar (same mapping as the depth marker), and a line at the 200 m limit.</summary>
    private void BuildLayers()
    {
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        RectTransform bar = depthMarker != null ? depthMarker.parent as RectTransform : null;
        if (gm == null || gauge == null || bar == null) return;

        Band(bar, "Layer: sunlit (no entry)", OceanZones.SurfaceY, gm.CeilingY, sunlitBand);
        Band(bar, "Layer: feeding zone", gm.CeilingY, FeedingBottomY, feedingBand);
        Band(bar, "Layer: middle water", FeedingBottomY, HomeY, middleBand);
        Band(bar, "Layer: home", HomeY, OceanZones.SeabedY, homeBand);
        RectTransform limit = Band(bar, "Limit (200 m)", gm.CeilingY, gm.CeilingY, Color.white);
        limit.sizeDelta = new Vector2(8f, 2f);   // a bit wider than the bar
        depthMarker.SetAsLastSibling();

        if (zoneText != null)
        {
            zoneText.enableAutoSizing = true;
            zoneText.fontSizeMax = zoneText.fontSize;
            zoneText.fontSizeMin = 11f;
        }
        layersBuilt = true;
    }

    private RectTransform Band(RectTransform bar, string name, float topY, float bottomY, Color color)
    {
        float h = gauge.rect.height;
        float a = OceanZones.DepthFraction(topY), b = OceanZones.DepthFraction(bottomY);
        var rect = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        rect.SetParent(bar, false);
        rect.SetSiblingIndex(0);   // behind the marker
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -a * h);
        rect.sizeDelta = new Vector2(0f, Mathf.Max(1f, (b - a) * h));
        Image image = rect.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }
}
