using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Top-right minimap of the seabed with the shark's position and heading, plus a bottom-right
/// depth gauge beside the radar showing the current ocean zone and the real ocean depth.
/// The gauge is coloured by the game's layers (where the food is):
///   sunlit (dim, no entry - too bright for a lantern shark) | upper twilight = FEEDING ZONE (most food) |
///   lower twilight = MIDDLE WATER (some food) | midnight = HOME, with a white line at the 200 m limit.
/// Labels beside the bar show each zone and its depth range; the current row is highlighted.
/// The scene supplies the minimap and gauge. LoopHud reuses this canvas and controls visibility.
/// </summary>
public class DepthHud : MonoBehaviour
{
    [SerializeField] private Transform shark;
    [Tooltip("World X/Z area the minimap shows (the play area).")]
    [SerializeField] private Rect mapArea = new Rect(0f, 0f, 120f, 120f);

    [Header("Minimap")]
    [SerializeField, Tooltip("Show the optional navigation map. The current game uses the radar and objective instead.")]
    private bool showMinimap;
    [SerializeField] private RectTransform map;
    [SerializeField] private RectTransform sharkMarker;

    [Header("Depth gauge")]
    [SerializeField] private RectTransform gauge;
    [SerializeField] private RectTransform depthMarker;
    [SerializeField] private TMP_Text depthText;
    [SerializeField] private TMP_Text zoneText;
    [SerializeField, HideInInspector] private TMP_Text[] layerLabels = new TMP_Text[4];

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
        HideDuplicateReadouts();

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
        ApplyMinimapVisibility();
        return groups;
    }

    public void SetMinimapVisible(bool visible)
    {
        showMinimap = visible;
        ApplyMinimapVisibility();
    }

    private void ApplyMinimapVisibility()
    {
        // The reference may be the outer MiniMap panel or its inner Map image.
        // Never toggle their shared HUD canvas, or a container that also holds the depth gauge.
        if (map != null && map != transform && map.IsChildOf(transform))
        {
            Transform mapVisual = map;
            if (map.parent != transform && map.parent != null &&
                map.parent.name.Equals("MiniMap", System.StringComparison.OrdinalIgnoreCase))
                mapVisual = map.parent;
            if (gauge == null || !gauge.IsChildOf(mapVisual))
                mapVisual.gameObject.SetActive(showMinimap);
        }
        foreach (Transform panel in FindNavigationPanels())
            if (panel.name.Equals("MiniMap", System.StringComparison.OrdinalIgnoreCase))
                panel.gameObject.SetActive(showMinimap);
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

    public void ApplyMuseumLayout()
    {
        HideDuplicateReadouts();
        foreach (Transform panel in FindNavigationPanels())
        {
            RectTransform rect = panel as RectTransform;
            if (rect == null) continue;
            bool separateDepth = panel.name.ToLowerInvariant() == "depth";
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, separateDepth ? 0f : 1f);
            rect.anchoredPosition = separateDepth ? new Vector2(-48f, 48f) : new Vector2(-48f, -48f);
            if (separateDepth)
            {
                // Keep the same bottom safe margin as the other museum HUD panels.
                rect.anchoredPosition = new Vector2(-48f, 48f);
                rect.sizeDelta = new Vector2(152f, 288f);
                RectTransform gaugePanel = gauge.parent as RectTransform;
                LayoutRect(gaugePanel, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(152f, 288f));
                LayoutRect(gauge, new Vector2(0f, 1f), new Vector2(8f, -12f), new Vector2(14f, 264f));
                string[] ticks = { "Tick 0 m", "Tick 200 m", "Tick 1000 m", "Tick 1800 m" };
                for (int i = 0; i < ticks.Length; i++)
                {
                    RectTransform tick = gauge.Find(ticks[i]) as RectTransform;
                    if (tick != null) tick.gameObject.SetActive(false);
                }
                BuildLayers();
                if (depthMarker != null)
                {
                    depthMarker.sizeDelta = new Vector2(22f, 3f);
                    depthMarker.SetAsLastSibling();
                }
                if (gm != null) RefreshDepth(shark != null ? shark.position.y : FeedingBottomY + 4f);
            }
            else if (panel.name.ToLowerInvariant() == "minimap")
                rect.sizeDelta = new Vector2(236f, 236f);
        }
    }

    private void HideDuplicateReadouts()
    {
        if (zoneText != null) zoneText.gameObject.SetActive(false);
        if (depthText != null) depthText.gameObject.SetActive(false);
    }

    private static void LayoutRect(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        if (rect == null) return;
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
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

        RefreshDepth(p.y);
    }

    private void RefreshDepth(float worldY)
    {
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        float fraction = MeterFraction(worldY);
        if (gauge != null && depthMarker != null)
            depthMarker.anchoredPosition = new Vector2(depthMarker.anchoredPosition.x, -fraction * gauge.rect.height);

        if (showGameLayers && !layersBuilt) BuildLayers();

        OceanZones.Zone zone = OceanZones.ZoneAt(worldY);
        if (depthText != null)
            depthText.text = $"{OceanZones.OceanDepth(worldY):N0} m";
        if (zoneText != null)
        {
            zoneText.text = OceanZones.Name(zone);
            zoneText.color = zone == OceanZones.Zone.Sunlight ? sunlightColor
                           : zone == OceanZones.Zone.Twilight ? twilightColor : midnightColor;
            if (layersBuilt) NameLayer(worldY);
        }
        if (gm == null) return;
        int activeLayer = worldY >= OceanZones.TwilightTopY ? 0 : worldY >= FeedingBottomY ? 1 : worldY > HomeY ? 2 : 3;
        for (int i = 0; i < layerLabels.Length; i++)
            if (layerLabels[i] != null)
                layerLabels[i].color = i == activeLayer ? new Color(0.65f, 0.95f, 1f) : new Color(0.57f, 0.72f, 0.80f);
    }

    // ---------- Game layers ----------
    private float HomeY => gm != null && gm.Shark != null ? gm.Shark.HomeY : OceanZones.MidnightTopY;
    private float FeedingBottomY => gm.MaxHeight - GameManager.FeedingZoneDepth;

    // The level compresses ocean layers into equal world heights. The UI uses actual metres.
    private static float MeterFraction(float worldY) =>
        OceanZones.OceanDepth(worldY) / OceanZones.OceanDepth(OceanZones.SeabedY);

    private void BuildLayerLabels(RectTransform panel)
    {
        if (gm == null || panel == null) return;
        if (layerLabels == null || layerLabels.Length != 4) layerLabels = new TMP_Text[4];
        float[] boundaries = { OceanZones.SurfaceY, OceanZones.TwilightTopY, FeedingBottomY, HomeY, OceanZones.SeabedY };
        string[] names = { "SUNLIGHT", "UPPER TWILIGHT", "LOWER TWILIGHT", "MIDNIGHT" };
        for (int i = 0; i < names.Length; i++)
        {
            string objectName = "Zone label " + i;
            TMP_Text label = panel.Find(objectName)?.GetComponent<TMP_Text>();
            if (label == null)
            {
                var go = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
                go.transform.SetParent(panel, false);
                label = go.GetComponent<TMP_Text>();
            }
            label.font = zoneText.font;
            label.fontSize = 12f;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.raycastTarget = false;
            label.richText = true;
            string range = $"{OceanZones.OceanDepth(boundaries[i]):N0}\u2013{OceanZones.OceanDepth(boundaries[i + 1]):N0} m";
            label.text = $"<b>{names[i]}</b>\n<size=11>{range}</size>";
            float middle = (MeterFraction(boundaries[i]) + MeterFraction(boundaries[i + 1])) * 0.5f;
            LayoutRect(label.rectTransform, new Vector2(0f, 1f), new Vector2(30f, -12f - middle * gauge.rect.height + 16f), new Vector2(114f, 32f));
            layerLabels[i] = label;
        }
    }

    /// <summary>The zone line names the game layer and what it means for food.</summary>
    private void NameLayer(float y)
    {
        if (y >= gm.CeilingY - 0.3f)
        { zoneText.text = "TWILIGHT LIMIT  ·  200 m"; zoneText.color = sunlightColor; }
        else if (y >= FeedingBottomY)
        { zoneText.text = "UPPER TWILIGHT\nFEEDING ZONE"; zoneText.color = twilightColor; }
        else if (y > HomeY)
        { zoneText.text = "LOWER TWILIGHT\nMIDDLE WATER"; zoneText.color = midnightColor; }
        else
        { zoneText.text = "MIDNIGHT  ·  HOME"; zoneText.color = midnightColor; }
    }

    /// <summary>Coloured bands on the gauge's bar (same mapping as the depth marker), and a line at the 200 m limit.</summary>
    private void BuildLayers()
    {
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        RectTransform bar = depthMarker != null ? depthMarker.parent as RectTransform : null;
        if (gm == null || gauge == null || bar == null) return;

        Band(bar, "Layer: sunlit (no entry)", OceanZones.SurfaceY, OceanZones.TwilightTopY, sunlitBand);
        Band(bar, "Layer: upper twilight (feeding)", OceanZones.TwilightTopY, FeedingBottomY, feedingBand);
        Band(bar, "Layer: lower twilight (middle water)", FeedingBottomY, HomeY, middleBand);
        Band(bar, "Layer: home", HomeY, OceanZones.SeabedY, homeBand);
        RectTransform twilightSplit = Band(bar, "Upper-lower twilight boundary", FeedingBottomY, FeedingBottomY,
                                          new Color(0.4f, 0.82f, 0.96f, 0.8f));
        twilightSplit.sizeDelta = new Vector2(8f, 1.5f);
        RectTransform limit = Band(bar, "Limit (200 m)", OceanZones.TwilightTopY, OceanZones.TwilightTopY, Color.white);
        limit.sizeDelta = new Vector2(8f, 2f);   // a bit wider than the bar
        BuildMeterTicks(bar);
        depthMarker.SetAsLastSibling();

        if (zoneText != null)
        {
            zoneText.enableAutoSizing = true;
            zoneText.fontSizeMax = 15f;
            zoneText.fontSizeMin = 13f;
            zoneText.textWrappingMode = TextWrappingModes.Normal;
        }
        layersBuilt = true;
        BuildLayerLabels(gauge.parent as RectTransform);
    }

    private void BuildMeterTicks(RectTransform bar)
    {
        float maximum = OceanZones.OceanDepth(OceanZones.SeabedY);
        for (int metres = 0; metres <= maximum; metres += 100)
        {
            string name = "Meter tick " + metres;
            var tick = bar.Find(name) as RectTransform;
            if (tick == null)
            {
                tick = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
                tick.SetParent(bar, false);
            }
            bool major = metres % 200 == 0;
            tick.anchorMin = tick.anchorMax = new Vector2(1f, 1f);
            tick.pivot = new Vector2(0f, 0.5f);
            tick.anchoredPosition = new Vector2(1f, -metres / maximum * gauge.rect.height);
            tick.sizeDelta = new Vector2(major ? 4f : 2f, 1f);
            var image = tick.GetComponent<Image>();
            image.color = new Color(0.48f, 0.75f, 0.86f, major ? 0.8f : 0.4f);
            image.raycastTarget = false;
            tick.SetAsLastSibling();
        }
    }

    private RectTransform Band(RectTransform bar, string name, float topY, float bottomY, Color color)
    {
        float h = gauge.rect.height;
        float a = MeterFraction(topY), b = MeterFraction(bottomY);
        var rect = bar.Find(name) as RectTransform;
        if (rect == null)
        {
            rect = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            rect.SetParent(bar, false);
        }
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
