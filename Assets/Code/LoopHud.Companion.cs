using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class LoopHud
{
    [SerializeField, HideInInspector] private CanvasGroup companionGroup, companionStats;
    [SerializeField, HideInInspector] private CompanionFaceGraphic companionFace;
    [SerializeField, HideInInspector] private ThoughtBubbleGraphic thoughtBubble;
    [SerializeField, HideInInspector] private TMP_Text companionRadarLegend;
    [SerializeField, HideInInspector] private Material companionStatMaterial;
    [SerializeField, HideInInspector] private Sprite companionBarSprite;
    [SerializeField, HideInInspector] private TMP_Text healthFilledLabel, staminaFilledLabel, stomachFilledLabel;
    private float companionEatUntil, companionHurtUntil;
    private bool ownsCompanionMaterial;
    private Transform companionTitleBranding;
    private const float CompanionBarWidth = 196f;
    private const float CompanionScale = 0.68f;
    private const float CompanionTopMargin = 20f;
    public bool UsesCompanionHud => companionGroup != null;

    private void ComposeCompanion()
    {
        if (root == null || statusGroup == null || bannerGroup == null) return;
        if (companionTitleBranding == null && root.transform.parent != null)
            companionTitleBranding = root.transform.parent.Find("Title Branding");
        if (companionGroup == null)
        {
            var existing = root.transform.Find("Lantern shark HUD");
            companionGroup = existing != null ? existing.GetComponent<CanvasGroup>() : null;
            if (companionGroup == null)
                Empty(root.transform, "Lantern shark HUD", new Vector2(.5f,1f), new Vector2(.5f,1f),
                      new Vector2(0f,-CompanionTopMargin), new Vector2(1612f,342f), out companionGroup);
        }
        var cluster = (RectTransform)companionGroup.transform;
        Box(cluster, root.transform, new Vector2(.5f,1f), new Vector2(.5f,1f), new Vector2(0f,-CompanionTopMargin), new Vector2(1612f,342f));
        cluster.localScale = Vector3.one * CompanionScale;
        companionGroup.interactable = companionGroup.blocksRaycasts = false;

        var avatar = (RectTransform)statusGroup.transform;
        avatar.name = "Lantern shark";
        Box(avatar, cluster, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(760f,342f));
        var artwork = avatar.GetComponent<RawImage>();
        if (artwork == null) artwork = avatar.gameObject.AddComponent<RawImage>();
        artwork.texture = Resources.Load<Texture2D>("UI/LanternSharkCompanion");
        artwork.uvRect = new Rect(0f,0f,1f,1f); artwork.color = Color.white; artwork.raycastTarget = false;
        if (companionFace == null)
        {
            var face = avatar.Find("Expression");
            if (face == null) face = Rect("Expression", avatar, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(760f,342f));
            companionFace = face.GetComponent<CompanionFaceGraphic>();
            if (companionFace == null) companionFace = face.gameObject.AddComponent<CompanionFaceGraphic>();
        }
        Box(companionFace.rectTransform, avatar, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(760f,342f));
        companionFace.raycastTarget = false;

        Transform vitals = companionStats != null ? companionStats.transform : avatar.Find("Vitals");
        if (vitals == null) vitals = Rect("Vitals", cluster, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(744f,172f));
        companionStats = vitals.GetComponent<CanvasGroup>();
        if (companionStats == null) companionStats = vitals.gameObject.AddComponent<CanvasGroup>();
        // The body tapers at the tail: keep content in the broad navy interior, clear of fins and belly lights.
        Box((RectTransform)vitals, avatar, Vector2.zero, Vector2.zero, new Vector2(238f,108f), new Vector2(CompanionBarWidth,112f));
        ApplyStatusPalette();
        companionBarSprite = MakeCompanionBarSprite();
        if (companionStatMaterial == null)
        {
            companionStatMaterial = new Material(healthLabel.fontSharedMaterial) { name = "Companion stat text" };
            companionStatMaterial.SetFloat("_OutlineWidth", .2f);
            companionStatMaterial.SetColor("_OutlineColor", new Color(.005f,.02f,.035f,1f));
            companionStatMaterial.EnableKeyword("OUTLINE_ON");
            ownsCompanionMaterial = true;
        }
        companionStatMaterial.SetFloat("_OutlineWidth", 0f);
        healthFilledLabel = CompanionStat(healthBar, healthLabel, vitals, 74f);
        staminaFilledLabel = CompanionStat(staminaBar, staminaLabel, vitals, 46f);
        stomachFilledLabel = CompanionStat(stomachBar, stomachLabel, vitals, 18f);
        UpdateCompanionBarLabels();
        Box(carbonLabel.rectTransform, vitals, Vector2.zero, Vector2.zero, new Vector2(10f,-2f), new Vector2(188f,16f));
        carbonLabel.fontSize = 11.5f; carbonLabel.alignment = TextAlignmentOptions.Left;
        carbonLabel.color = new Color(0.55f, 0.98f, 0.76f);
        foreach (var marker in new[] { recoverMarker, surviveMarker })
            if (marker != null)
            {
                marker.anchorMin = new Vector2(marker.anchorMin.x, 0f);
                marker.anchorMax = new Vector2(marker.anchorMax.x, 0f);
                marker.offsetMin = new Vector2(-1f,2f); marker.offsetMax = new Vector2(1f,7f);
            }

        if (companionRadarLegend == null)
            companionRadarLegend = radarGroup.transform.Find("Legend")?.GetComponent<TMP_Text>();
        Box((RectTransform)radarGroup.transform, avatar, Vector2.zero, new Vector2(.5f,.5f), new Vector2(514f,166f), new Vector2(250f,250f));
        radarGroup.transform.localScale = Vector3.one * .52f;
        Box(radarArea, radarGroup.transform, new Vector2(.5f,.5f), new Vector2(.5f,.5f), Vector2.zero, new Vector2(250f,250f));
        StyleSonar();
        var oldHeading = radarGroup.transform.Find("Radar heading");
        if (oldHeading != null) oldHeading.gameObject.SetActive(false);
        if (companionRadarLegend != null)
        {
            RemoveCompanionWidget(companionRadarLegend.transform);
            companionRadarLegend = null;
        }
        companionFace.transform.SetAsLastSibling();

        var bubble = (RectTransform)bannerGroup.transform;
        bubble.name = "Thought bubble";
        Box(bubble, cluster, Vector2.zero, Vector2.zero, new Vector2(752f,41f), new Vector2(860f,260f));
        if (bubble.TryGetComponent<Image>(out var oldBackground)) oldBackground.enabled = false;
        if (thoughtBubble == null)
        {
            var outline = bubble.Find("Bubble outline") as RectTransform;
            if (outline == null) outline = Rect("Bubble outline",bubble,Vector2.zero,Vector2.zero,Vector2.zero,new Vector2(860f,260f));
            thoughtBubble = outline.GetComponent<ThoughtBubbleGraphic>();
            if (thoughtBubble == null) thoughtBubble = outline.gameObject.AddComponent<ThoughtBubbleGraphic>();
        }
        Box(thoughtBubble.rectTransform,bubble,Vector2.zero,Vector2.zero,Vector2.zero,new Vector2(860f,260f));
        thoughtBubble.transform.SetAsFirstSibling();
        thoughtBubble.raycastTarget = false;
        foreach (string old in new[] { "Seabed", "Time divider", "Tip divider", "Ocean rim" })
        { var child = bubble.Find(old); if (child != null) child.gameObject.SetActive(false); }

        Box((RectTransform)clockGroup.transform, bubble, Vector2.zero, Vector2.zero, new Vector2(256f,204f), new Vector2(560f,34f));
        if (clockGroup.TryGetComponent<Image>(out var clockBackground)) clockBackground.color = Color.clear;
        BubbleText(clockTime, clockGroup.transform, new Vector2(0f,0f), new Vector2(104f,34f), 27f, 24f);
        clockTime.color = new Color(0.86f, 0.98f, 1f);
        BubbleText(clockLabel, clockGroup.transform, new Vector2(114f,5f), new Vector2(380f,24f), 14f, 12f);
        clockLabel.characterSpacing = 1.5f;
        BubbleText(bannerTitle, bubble, new Vector2(256f,156f), new Vector2(560f,34f), 22f, 18f);
        bannerTitle.characterSpacing = 1.2f;
        BubbleText(bannerObjective, bubble, new Vector2(256f,102f), new Vector2(560f,52f), 17.5f, 14.5f);
        Box((RectTransform)factGroup.transform, bubble, Vector2.zero, Vector2.zero, new Vector2(262f,26f), new Vector2(550f,66f));
        BubbleText(factText, factGroup.transform, Vector2.zero, new Vector2(550f,66f), 15f, 12.5f);
        Box((RectTransform)dangerGroup.transform, bubble, Vector2.zero, Vector2.zero, new Vector2(262f,26f), new Vector2(550f,66f));
        dangerGroup.GetComponent<Image>().color = Color.clear;
        BubbleText(dangerText, dangerGroup.transform, new Vector2(6f,2f), new Vector2(538f,62f), 16f, 13f);
        if (navigationHud != null) navigationHud.AttachToThoughtBubble(bubble);
        StyleGameOverPanel();
        UpdateCompanion(false);
    }

    private void StyleGameOverPanel()
    {
        if (endGroup == null) return;
        var endRect = (RectTransform)endGroup.transform;
        endRect.sizeDelta = new Vector2(820f, 600f);
        if (endRect.TryGetComponent<Image>(out var oldBg))
        {
            oldBg.color = Color.clear;
            oldBg.enabled = false;
            oldBg.raycastTarget = false;
        }
        var backdrop = endRect.Find("OceanCard") as RectTransform;
        if (backdrop == null)
        {
            backdrop = new GameObject("OceanCard", typeof(RectTransform)).GetComponent<RectTransform>();
            backdrop.SetParent(endRect, false);
        }
        backdrop.anchorMin = Vector2.zero; backdrop.anchorMax = Vector2.one;
        backdrop.offsetMin = Vector2.zero; backdrop.offsetMax = Vector2.zero;
        backdrop.localScale = Vector3.one; backdrop.localRotation = Quaternion.identity;
        backdrop.SetAsFirstSibling();
        var gfx = backdrop.GetComponent<OceanPanelGraphic>();
        if (gfx == null) gfx = backdrop.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(OceanPanelGraphic.PanelStyle.Card, new Color(1f, 0.48f, 0.44f, 1f),
                      new Color(0.035f, 0.12f, 0.21f, 0.96f), new Color(0.01f, 0.036f, 0.082f, 0.98f),
                      pearls: true, phase: 0.9f);
        gfx.raycastTarget = false;

        var div = endRect.Find("Header divider") as RectTransform;
        if (div == null)
            div = Rect("Header divider", endRect, new Vector2(.5f,.5f), new Vector2(.5f,.5f), new Vector2(0f,172f), new Vector2(500f,16f));
        div.anchoredPosition = new Vector2(0f, 172f);
        div.sizeDelta = new Vector2(500f, 16f);
        var divGfx = div.GetComponent<OceanPanelGraphic>();
        if (divGfx == null) divGfx = div.gameObject.AddComponent<OceanPanelGraphic>();
        divGfx.Configure(OceanPanelGraphic.PanelStyle.WaveDivider, new Color(1f, 0.52f, 0.46f, 1f),
                         new Color(0.035f, 0.12f, 0.21f, 0.96f), new Color(0.01f, 0.036f, 0.082f, 0.98f),
                         pearls: true, phase: 0.4f);
        divGfx.raycastTarget = false;

        if (endTitle != null)
        {
            endTitle.rectTransform.anchoredPosition = new Vector2(0f, 224f);
            endTitle.rectTransform.sizeDelta = new Vector2(720f, 64f);
            endTitle.characterSpacing = 4f;
            endTitle.alignment = TextAlignmentOptions.Center;
            endTitle.enableAutoSizing = true;
            endTitle.fontSizeMin = 30f;
            endTitle.fontSizeMax = 46f;
        }
        if (endBody != null)
        {
            endBody.rectTransform.anchoredPosition = new Vector2(0f, -14f);
            endBody.rectTransform.sizeDelta = new Vector2(720f, 320f);
            endBody.alignment = TextAlignmentOptions.Top;
            endBody.textWrappingMode = TextWrappingModes.Normal;
            endBody.enableAutoSizing = true;
            endBody.fontSizeMin = 15f;
            endBody.fontSizeMax = 24f;
        }
        if (endFact != null)
        {
            endFact.rectTransform.anchoredPosition = new Vector2(0f, -226f);
            endFact.rectTransform.sizeDelta = new Vector2(720f, 84f);
            endFact.alignment = TextAlignmentOptions.Center;
            endFact.textWrappingMode = TextWrappingModes.Normal;
            endFact.enableAutoSizing = true;
            endFact.fontSizeMin = 13f;
            endFact.fontSizeMax = 18f;
        }
    }

    private TMP_Text CompanionStat(RectTransform bar, TMP_Text label, Transform parent, float y)
    {
        Box(bar,parent,Vector2.zero,Vector2.zero,new Vector2(0f,y),new Vector2(CompanionBarWidth,24f));
        var background = bar.GetComponent<Image>(); background.sprite = companionBarSprite; background.type = Image.Type.Sliced;
        var fill = bar.Find("Fill")?.GetComponent<Image>();
        if (fill != null) { fill.sprite = companionBarSprite; fill.type = Image.Type.Sliced; }
        RemoveCompanionWidget(fill.transform.Find("Colour accent"));
        var emptyClip = BarTextClip(bar, "Empty text clip");
        var filledClip = BarTextClip(bar, "Filled text clip");
        var filledLabel = filledClip.GetComponentInChildren<TMP_Text>(true);
        if (filledLabel == null)
            filledLabel = Label(filledClip,"Filled value",13f,FontStyles.Bold,TextAlignmentOptions.MidlineLeft,Vector2.zero,Vector2.zero);
        filledLabel.font = label.font;
        foreach (var text in new[] { label, filledLabel })
        {
            Box(text.rectTransform,text==label?emptyClip:filledClip,new Vector2(0f,.5f),new Vector2(0f,.5f),new Vector2(12f,0f),new Vector2(CompanionBarWidth-24f,20f));
            text.fontSharedMaterial = companionStatMaterial;
            text.color = text==label ? Ink : new Color(.015f,.035f,.05f);
            text.fontSize = 13f; text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.MidlineLeft; text.enableAutoSizing = false;
            text.fontSizeMin = text.fontSizeMax = 13f;
            text.margin = Vector4.zero; text.textWrappingMode = TextWrappingModes.NoWrap;
            text.UpdateMeshPadding();
        }
        return filledLabel;
    }

    private static RectTransform BarTextClip(RectTransform bar, string name)
    {
        var clip = bar.Find(name) as RectTransform;
        if (clip == null) clip = Rect(name,bar,Vector2.zero,Vector2.zero,Vector2.zero,Vector2.zero);
        clip.anchorMin = Vector2.zero; clip.anchorMax = Vector2.one;
        clip.offsetMin = clip.offsetMax = Vector2.zero;
        if (clip.GetComponent<RectMask2D>() == null) clip.gameObject.AddComponent<RectMask2D>();
        return clip;
    }

    // The two clipped text layers keep contrast across the exact fill boundary, including partially filled letters.
    private void UpdateCompanionBarLabels()
    {
        UpdateBarLabel(healthFill, healthLabel, healthFilledLabel);
        UpdateBarLabel(staminaFill, staminaLabel, staminaFilledLabel);
        UpdateBarLabel(stomachFill, stomachLabel, stomachFilledLabel);
    }

    private static void UpdateBarLabel(RectTransform fill, TMP_Text emptyText, TMP_Text filledText)
    {
        if (fill == null || filledText == null) return;
        float fraction = fill.anchorMax.x;
        var emptyClip = (RectTransform)emptyText.transform.parent;
        var filledClip = (RectTransform)filledText.transform.parent;
        emptyClip.anchorMin = new Vector2(fraction,0f);
        filledClip.anchorMax = new Vector2(fraction,1f);
        emptyText.rectTransform.anchoredPosition = new Vector2(12f-fraction*CompanionBarWidth,0f);
        filledText.text = emptyText.text;
    }

    private static void RemoveCompanionWidget(Transform widget)
    {
        if (widget == null) return;
        if (Application.isPlaying) Destroy(widget.gameObject);
        else DestroyImmediate(widget.gameObject);
    }

    private static Sprite MakeCompanionBarSprite()
    {
        var texture = new Texture2D(128,40,TextureFormat.RGBA32,false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for(int y=0;y<40;y++) for(int x=0;x<128;x++)
        {
            Vector2 q = new Vector2(Mathf.Max(Mathf.Abs(x+.5f-64f)-45f,0f),Mathf.Max(Mathf.Abs(y+.5f-20f)-1f,0f));
            float dist = q.magnitude - 19f;
            float alpha = Mathf.Clamp01(.5f - dist);
            // Subtle bioluminescent glass sheen (brighter along upper edge, slightly deeper below).
            float v = (y + .5f) / 40f;
            float shade = Mathf.Lerp(0.84f, 1.0f, Mathf.SmoothStep(0f, 1f, v));
            float rim = Mathf.Clamp01(1f - Mathf.Abs(dist + 1.4f) / 1.8f) * 0.14f;
            float c = Mathf.Min(1f, shade + rim);
            texture.SetPixel(x,y,new Color(c,c,c,alpha));
        }
        texture.Apply();
        return Sprite.Create(texture,new Rect(0,0,128,40),new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect,new Vector4(20f,20f,20f,20f));
    }

    private static void BubbleText(TMP_Text text, Transform parent, Vector2 position, Vector2 size, float maximum, float minimum)
    {
        Box(text.rectTransform,parent,Vector2.zero,Vector2.zero,position,size);
        text.margin = Vector4.zero; text.alignment = TextAlignmentOptions.MidlineLeft;
        text.fontSize = maximum; text.enableAutoSizing = true; text.fontSizeMin = minimum; text.fontSizeMax = maximum;
        text.textWrappingMode = TextWrappingModes.Normal; text.lineSpacing = 0f;
    }

    private static void Box(RectTransform rect, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        rect.SetParent(parent,false); rect.anchorMin = rect.anchorMax = anchor; rect.pivot = pivot;
        rect.localScale = Vector3.one; rect.localRotation = Quaternion.identity;
        rect.anchoredPosition = position; rect.sizeDelta = size;
    }

    private void UpdateCompanion(bool alarm, bool chasing = false, bool searching = false)
    {
        if (companionFace == null) return;
        float now = Time.unscaledTime;
        var mood = now < companionHurtUntil ? CompanionFaceGraphic.Expression.Hurt
            : chasing || alarm || (shark != null && shark.Health01 < .2f) ? CompanionFaceGraphic.Expression.Panic
            : searching ? CompanionFaceGraphic.Expression.Alert
            : now < companionEatUntil ? CompanionFaceGraphic.Expression.Eating
            : CompanionFaceGraphic.Expression.Calm;
        companionFace.Mood = mood;
        Color accent = mood == CompanionFaceGraphic.Expression.Hurt || chasing ? Danger
            : mood == CompanionFaceGraphic.Expression.Alert ? PredatorSightSearch
            : mood == CompanionFaceGraphic.Expression.Panic ? Warm
            : mood == CompanionFaceGraphic.Expression.Eating ? Good : Glow;
        thoughtBubble.Accent = accent;
        var avatar = (RectTransform)statusGroup.transform;
        bool hurt = mood == CompanionFaceGraphic.Expression.Hurt;
        float shake = hurt ? Mathf.Sin(now * 58f) * 3f
                    : chasing ? Mathf.Sin(now * 24f) * 2.2f
                    : mood == CompanionFaceGraphic.Expression.Panic ? Mathf.Sin(now * 13f) : 0f;
        float bobRate = mood == CompanionFaceGraphic.Expression.Eating ? 10f
                      : chasing ? 7f
                      : mood == CompanionFaceGraphic.Expression.Alert ? 2.6f : 1.5f;
        avatar.anchoredPosition = Application.isPlaying ? new Vector2(shake, Mathf.Sin(now * bobRate) * 2f) : Vector2.zero;
        avatar.localRotation = Quaternion.Euler(0f, 0f, Application.isPlaying ? Mathf.Sin(now * (chasing ? 8f : 1.5f)) * (chasing ? .9f : .25f) : 0f);
        Color tint = hurt ? Color.Lerp(Color.white, new Color(1f, .48f, .52f), .25f + .15f * Mathf.Sin(now * 20f))
                   : chasing ? Color.Lerp(Color.white, new Color(1f, .62f, .58f), .18f + .14f * Mathf.Sin(now * 12f))
                   : searching ? Color.Lerp(Color.white, new Color(1f, .92f, .72f), .10f + .08f * Mathf.Sin(now * 4f))
                   : Color.white;
        avatar.GetComponent<RawImage>().color = tint;
    }
}
