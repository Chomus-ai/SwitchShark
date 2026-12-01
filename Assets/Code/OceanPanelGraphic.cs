using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Resolution-independent ocean-themed vector UI graphic (wave-sculpted silhouettes, deep-sea
/// vertical gradients, translucent current ribbons, bioluminescent glow borders, and pearls).
/// Works in both Edit mode and Play mode and integrates cleanly with CanvasGroup fades and Buttons.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class OceanPanelGraphic : MaskableGraphic
{
    public enum PanelStyle { Card, Banner, Button, Well, WaveDivider }

    [SerializeField] private PanelStyle style = PanelStyle.Card;
    [SerializeField] private Color accent = new Color(0.28f, 0.88f, 0.98f, 1f);
    [SerializeField] private Color topFill = new Color(0.03f, 0.145f, 0.23f, 0.94f);
    [SerializeField] private Color bottomFill = new Color(0.008f, 0.042f, 0.088f, 0.96f);
    [SerializeField] private bool highlighted;
    [SerializeField] private bool showPearls = true;
    [SerializeField] private float wavePhase;

    private readonly List<Vector2> contour = new List<Vector2>(256);
    private readonly List<Vector2> normals = new List<Vector2>(256);

    public PanelStyle Style
    {
        get => style;
        set { if (style == value) return; style = value; SetVerticesDirty(); }
    }

    public Color Accent
    {
        get => accent;
        set { if (accent == value) return; accent = value; SetVerticesDirty(); }
    }

    public Color TopFill
    {
        get => topFill;
        set { if (topFill == value) return; topFill = value; SetVerticesDirty(); }
    }

    public Color BottomFill
    {
        get => bottomFill;
        set { if (bottomFill == value) return; bottomFill = value; SetVerticesDirty(); }
    }

    public bool Highlighted
    {
        get => highlighted;
        set { if (highlighted == value) return; highlighted = value; SetVerticesDirty(); }
    }

    public bool ShowPearls
    {
        get => showPearls;
        set { if (showPearls == value) return; showPearls = value; SetVerticesDirty(); }
    }

    public float WavePhase
    {
        get => wavePhase;
        set { if (Mathf.Approximately(wavePhase, value)) return; wavePhase = value; SetVerticesDirty(); }
    }

    public void Configure(PanelStyle panelStyle, Color accentColor, Color topColor, Color bottomColor,
                          bool pearls = true, float phase = 0f)
    {
        style = panelStyle;
        accent = accentColor;
        topFill = topColor;
        bottomFill = bottomColor;
        showPearls = pearls;
        wavePhase = phase;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        if (rect.width <= 1f || rect.height <= 1f) return;

        if (style == PanelStyle.WaveDivider)
        {
            DrawWaveDivider(mesh, rect);
            return;
        }

        float minDim = Mathf.Min(rect.width, rect.height);
        float radius = style switch
        {
            PanelStyle.Button => Mathf.Min(rect.height * 0.46f, 28f),
            PanelStyle.Well => Mathf.Min(minDim * 0.18f, 20f),
            PanelStyle.Banner => Mathf.Min(minDim * 0.16f, 52f),
            _ => Mathf.Min(minDim * 0.11f, 38f),
        };

        float waveAmp = style switch
        {
            PanelStyle.Banner => Mathf.Min(rect.height * 0.032f, 12f),
            PanelStyle.Card => Mathf.Min(rect.height * 0.016f, 7.5f),
            PanelStyle.Button => Mathf.Min(rect.height * 0.025f, 1.8f),
            _ => 0f,
        };
        float waveCycles = style == PanelStyle.Banner ? 2.5f : style == PanelStyle.Card ? 1.75f : 1.0f;

        BuildContour(rect, radius, waveAmp, waveCycles);
        ComputeNormals();

        Color fillTop = topFill;
        Color fillBot = bottomFill;
        if (style == PanelStyle.Button && highlighted)
        {
            fillTop = Color.Lerp(topFill, accent, 0.36f);
            fillTop.a = Mathf.Clamp01(topFill.a + 0.04f);
            fillBot = Color.Lerp(bottomFill, accent, 0.22f);
            fillBot.a = Mathf.Clamp01(bottomFill.a + 0.04f);
        }

        float glowScale = highlighted ? 1.55f : 1f;
        // Soft bioluminescent outer halo (drawn before interior fill so inside stays crisp).
        if (style != PanelStyle.Well)
        {
            float outerW = (style == PanelStyle.Button ? 10f : 16f) * glowScale;
            float midW = (style == PanelStyle.Button ? 5.5f : 8.5f) * glowScale;
            Stroke(mesh, outerW, outerW * 0.28f, Tint(highlighted ? 0.11f : 0.055f));
            Stroke(mesh, midW, midW * 0.22f, Tint(highlighted ? 0.22f : 0.11f));
        }

        // Deep-sea vertical gradient fill.
        FillGradient(mesh, rect, fillTop, fillBot);

        // Translucent underwater current ribbons & top caustic sheen inside larger panels.
        if (style == PanelStyle.Card || style == PanelStyle.Banner)
        {
            DrawCurrentRibbon(mesh, rect, radius, 0.19f, style == PanelStyle.Banner ? 0.065f : 0.048f,
                              waveAmp * 1.15f + 5f, 1.5f, wavePhase, Tint(0.085f));
            DrawCurrentRibbon(mesh, rect, radius, 0.10f, style == PanelStyle.Banner ? 0.045f : 0.035f,
                              waveAmp * 0.9f + 4f, 2.0f, wavePhase + 1.8f, Tint(0.06f));
            DrawTopSheen(mesh, rect, radius, Tint(0.065f));
        }
        else if (style == PanelStyle.Button)
        {
            DrawTopSheen(mesh, rect, radius, Tint(highlighted ? 0.16f : 0.07f));
            if (highlighted)
                DrawCurrentRibbon(mesh, rect, radius, 0.24f, 0.16f, 2.2f, 1.5f, wavePhase, Tint(0.11f));
        }

        // Crisp luminous border and delicate inner rim.
        float borderW = style switch
        {
            PanelStyle.Banner => 2.6f,
            PanelStyle.Card => 2.2f,
            PanelStyle.Button => highlighted ? 2.6f : 1.5f,
            _ => 1.3f,
        };
        float borderAlpha = style switch
        {
            PanelStyle.Well => 0.34f,
            PanelStyle.Button => highlighted ? 0.95f : 0.44f,
            _ => 0.78f,
        };
        Stroke(mesh, borderW, 0f, Tint(borderAlpha));
        Stroke(mesh, 1.1f, -(borderW + 2.4f), Tint(highlighted ? 0.28f : 0.14f));

        // Decorative bioluminescent pearls / bubbles.
        if (showPearls)
            DrawPearls(mesh, rect, radius);
    }

    private void BuildContour(Rect rect, float radius, float waveAmp, float waveCycles)
    {
        contour.Clear();
        float pad = waveAmp + 1f;
        float left = rect.xMin + pad;
        float right = rect.xMax - pad;
        float bottom = rect.yMin + pad;
        float top = rect.yMax - pad;
        float r = Mathf.Min(radius, (right - left) * 0.45f, (top - bottom) * 0.45f);

        const int cornerSteps = 10;
        int edgeSteps = style == PanelStyle.Button ? 16 : 28;

        // Top edge (left -> right) with smooth ocean swell fading to 0 at corners.
        for (int i = 0; i <= edgeSteps; i++)
        {
            float t = i / (float)edgeSteps;
            float x = Mathf.Lerp(left + r, right - r, t);
            float env = Mathf.Sin(t * Mathf.PI);
            float y = top + Mathf.Sin(t * Mathf.PI * 2f * waveCycles + wavePhase) * waveAmp * env;
            contour.Add(new Vector2(x, y));
        }

        // Top-right corner (90 -> 0 deg).
        AddArc(new Vector2(right - r, top - r), r, Mathf.PI * 0.5f, 0f, cornerSteps);

        // Right edge subtle swell (for Card / Banner).
        if (style == PanelStyle.Card || style == PanelStyle.Banner)
        {
            const int sideSteps = 12;
            float sideAmp = waveAmp * 0.35f;
            for (int i = 1; i < sideSteps; i++)
            {
                float t = i / (float)sideSteps;
                float y = Mathf.Lerp(top - r, bottom + r, t);
                float env = Mathf.Sin(t * Mathf.PI);
                float x = right + Mathf.Sin(t * Mathf.PI * 2f + wavePhase + 0.7f) * sideAmp * env;
                contour.Add(new Vector2(x, y));
            }
        }

        // Bottom-right corner (0 -> -90 deg).
        AddArc(new Vector2(right - r, bottom + r), r, 0f, -Mathf.PI * 0.5f, cornerSteps);

        // Bottom edge (right -> left) with opposing ocean swell.
        for (int i = 1; i < edgeSteps; i++)
        {
            float t = i / (float)edgeSteps;
            float x = Mathf.Lerp(right - r, left + r, t);
            float env = Mathf.Sin(t * Mathf.PI);
            float y = bottom - Mathf.Sin(t * Mathf.PI * 2f * waveCycles + wavePhase + 1.1f) * waveAmp * env;
            contour.Add(new Vector2(x, y));
        }

        // Bottom-left corner (-90 -> -180 deg).
        AddArc(new Vector2(left + r, bottom + r), r, -Mathf.PI * 0.5f, -Mathf.PI, cornerSteps);

        // Left edge subtle swell (for Card / Banner).
        if (style == PanelStyle.Card || style == PanelStyle.Banner)
        {
            const int sideSteps = 12;
            float sideAmp = waveAmp * 0.35f;
            for (int i = 1; i < sideSteps; i++)
            {
                float t = i / (float)sideSteps;
                float y = Mathf.Lerp(bottom + r, top - r, t);
                float env = Mathf.Sin(t * Mathf.PI);
                float x = left - Mathf.Sin(t * Mathf.PI * 2f + wavePhase + 2.1f) * sideAmp * env;
                contour.Add(new Vector2(x, y));
            }
        }

        // Top-left corner (180 -> 90 deg, stop before duplicating start vertex).
        AddArc(new Vector2(left + r, top - r), r, Mathf.PI, Mathf.PI * 0.5f, cornerSteps, skipLast: true);
    }

    private void AddArc(Vector2 center, float radius, float startAngle, float endAngle, int steps, bool skipLast = false)
    {
        int last = skipLast ? steps - 1 : steps;
        for (int i = 1; i <= last; i++)
        {
            float a = Mathf.Lerp(startAngle, endAngle, i / (float)steps);
            contour.Add(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
        }
    }

    private void ComputeNormals()
    {
        normals.Clear();
        int n = contour.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 prev = contour[(i - 1 + n) % n];
            Vector2 next = contour[(i + 1) % n];
            Vector2 tangent = next - prev;
            // Contour is clockwise: outward normal is (-tangent.y, tangent.x).
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            normals.Add(normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector2.up);
        }
    }

    private void FillGradient(VertexHelper mesh, Rect rect, Color topColor, Color botColor)
    {
        Vector2 center = rect.center;
        Color centerColor = ApplyGraphicAlpha(Color.Lerp(botColor, topColor, 0.5f));
        int first = mesh.currentVertCount;
        mesh.AddVert(center, centerColor, Vector2.zero);
        float invH = 1f / Mathf.Max(1f, rect.height);
        for (int i = 0; i < contour.Count; i++)
        {
            Vector2 p = contour[i];
            float t = Mathf.Clamp01((p.y - rect.yMin) * invH);
            Color c = ApplyGraphicAlpha(Color.Lerp(botColor, topColor, t));
            mesh.AddVert(p, c, Vector2.zero);
        }
        int count = contour.Count;
        for (int i = 0; i < count; i++)
            mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % count);
    }

    private void Stroke(VertexHelper mesh, float width, float offset, Color color)
    {
        Color c = ApplyGraphicAlpha(color);
        int n = contour.Count;
        float half = width * 0.5f;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            int first = mesh.currentVertCount;
            mesh.AddVert(contour[i] + normals[i] * (offset - half), c, Vector2.zero);
            mesh.AddVert(contour[i] + normals[i] * (offset + half), c, Vector2.zero);
            mesh.AddVert(contour[j] + normals[j] * (offset + half), c, Vector2.zero);
            mesh.AddVert(contour[j] + normals[j] * (offset - half), c, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }

    private void DrawCurrentRibbon(VertexHelper mesh, Rect rect, float radius, float heightFraction,
                                   float thicknessFraction, float amp, float cycles, float phase, Color color)
    {
        float inset = Mathf.Max(radius * 0.72f, 16f);
        float x0 = rect.xMin + inset;
        float x1 = rect.xMax - inset;
        if (x1 <= x0 + 10f) return;

        float baseY = rect.yMin + rect.height * heightFraction;
        float maxHalf = Mathf.Max(2f, rect.height * thicknessFraction * 0.5f);
        const int segs = 32;
        int first = mesh.currentVertCount;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float env = Mathf.Sin(t * Mathf.PI);
            float x = Mathf.Lerp(x0, x1, t);
            float y = baseY + Mathf.Sin(t * Mathf.PI * 2f * cycles + phase) * amp * env;
            float half = maxHalf * env;
            Color c = ApplyGraphicAlpha(new Color(color.r, color.g, color.b, color.a * env));
            mesh.AddVert(new Vector2(x, y - half), c, Vector2.zero);
            mesh.AddVert(new Vector2(x, y + half), c, Vector2.zero);
        }
        for (int i = 0; i < segs; i++)
        {
            int v = first + i * 2;
            mesh.AddTriangle(v, v + 1, v + 3);
            mesh.AddTriangle(v, v + 3, v + 2);
        }
    }

    private void DrawTopSheen(VertexHelper mesh, Rect rect, float radius, Color color)
    {
        float inset = Mathf.Max(radius * 0.9f, 18f);
        float x0 = rect.xMin + inset;
        float x1 = rect.xMax - inset;
        if (x1 <= x0 + 10f) return;

        float yTop = rect.yMax - (style == PanelStyle.Button ? 5f : 10f);
        float thickness = style == PanelStyle.Button ? rect.height * 0.22f : Mathf.Min(rect.height * 0.08f, 22f);
        const int segs = 20;
        int first = mesh.currentVertCount;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float env = Mathf.Sin(t * Mathf.PI);
            float x = Mathf.Lerp(x0, x1, t);
            Color topC = ApplyGraphicAlpha(new Color(color.r, color.g, color.b, color.a * env));
            Color botC = ApplyGraphicAlpha(new Color(color.r, color.g, color.b, 0f));
            mesh.AddVert(new Vector2(x, yTop - thickness * env), botC, Vector2.zero);
            mesh.AddVert(new Vector2(x, yTop), topC, Vector2.zero);
        }
        for (int i = 0; i < segs; i++)
        {
            int v = first + i * 2;
            mesh.AddTriangle(v, v + 1, v + 3);
            mesh.AddTriangle(v, v + 3, v + 2);
        }
    }

    private void DrawPearls(VertexHelper mesh, Rect rect, float radius)
    {
        if (style == PanelStyle.Button)
        {
            if (!highlighted) return;
            float r = Mathf.Clamp(rect.height * 0.085f, 3.2f, 5.5f);
            float inset = Mathf.Max(radius * 0.72f, 18f);
            Pearl(mesh, new Vector2(rect.xMin + inset, rect.center.y), r);
            Pearl(mesh, new Vector2(rect.xMax - inset, rect.center.y), r);
            return;
        }
        if (style == PanelStyle.Well) return;

        float scale = Mathf.Clamp(Mathf.Min(rect.width, rect.height) / 560f, 0.7f, 1.25f);
        // Rising bioluminescent pearl trio near upper-right and lower-left corners.
        Vector2 tr = new Vector2(rect.xMax - 22f * scale, rect.yMax - 24f * scale);
        Pearl(mesh, tr, 5.4f * scale);
        Pearl(mesh, tr + new Vector2(-14f * scale, 9f * scale), 3.4f * scale);
        Pearl(mesh, tr + new Vector2(7f * scale, -15f * scale), 2.5f * scale);

        Vector2 bl = new Vector2(rect.xMin + 24f * scale, rect.yMin + 24f * scale);
        Pearl(mesh, bl, 4.8f * scale);
        Pearl(mesh, bl + new Vector2(15f * scale, -7f * scale), 3.0f * scale);
        Pearl(mesh, bl + new Vector2(-7f * scale, 15f * scale), 2.3f * scale);

        if (style == PanelStyle.Banner)
        {
            // Subtle lanternshark-style photophore dots along the lower center swell.
            for (int i = -3; i <= 3; i++)
            {
                float x = rect.center.x + i * 26f * scale;
                float y = rect.yMin + 24f * scale - Mathf.Abs(i) * 1.4f * scale;
                float pr = (i == 0 ? 3.4f : 2.3f) * scale;
                Circle(mesh, new Vector2(x, y), pr * 2.2f, ApplyGraphicAlpha(Tint(0.14f)));
                Circle(mesh, new Vector2(x, y), pr, ApplyGraphicAlpha(Tint(0.75f)));
            }
        }
    }

    private void DrawWaveDivider(VertexHelper mesh, Rect rect)
    {
        const int segs = 36;
        float x0 = rect.xMin + 8f;
        float x1 = rect.xMax - 8f;
        float cy = rect.center.y;
        float amp = Mathf.Min(rect.height * 0.28f, 4.5f);
        float maxHalf = Mathf.Min(rect.height * 0.14f, 1.9f);

        // Soft glow behind wave line
        DrawDividerStroke(mesh, x0, x1, cy, amp, maxHalf * 3.0f, segs, Tint(0.18f));
        // Crisp wave line
        DrawDividerStroke(mesh, x0, x1, cy, amp, maxHalf, segs, Tint(0.85f));
        // Center bioluminescent pearl
        if (showPearls)
            Pearl(mesh, new Vector2(rect.center.x, cy), Mathf.Clamp(rect.height * 0.26f, 3.2f, 5.2f));
    }

    private void DrawDividerStroke(VertexHelper mesh, float x0, float x1, float cy, float amp, float maxHalf, int segs, Color color)
    {
        int first = mesh.currentVertCount;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float env = Mathf.Sin(t * Mathf.PI);
            float x = Mathf.Lerp(x0, x1, t);
            float y = cy + Mathf.Sin(t * Mathf.PI * 4f + wavePhase) * amp * env;
            float half = maxHalf * (0.2f + 0.8f * env);
            Color c = ApplyGraphicAlpha(new Color(color.r, color.g, color.b, color.a * env));
            mesh.AddVert(new Vector2(x, y - half), c, Vector2.zero);
            mesh.AddVert(new Vector2(x, y + half), c, Vector2.zero);
        }
        for (int i = 0; i < segs; i++)
        {
            int v = first + i * 2;
            mesh.AddTriangle(v, v + 1, v + 3);
            mesh.AddTriangle(v, v + 3, v + 2);
        }
    }

    private void Pearl(VertexHelper mesh, Vector2 center, float radius)
    {
        Circle(mesh, center, radius * 1.9f, ApplyGraphicAlpha(Tint(0.11f)));
        Circle(mesh, center, radius, ApplyGraphicAlpha(Tint(0.82f)));
        Circle(mesh, center, radius * 0.68f, ApplyGraphicAlpha(bottomFill));
        Circle(mesh, center + new Vector2(-radius * 0.25f, radius * 0.28f), radius * 0.22f,
               ApplyGraphicAlpha(new Color(0.88f, 0.98f, 1f, 0.85f)));
    }

    private static void Circle(VertexHelper mesh, Vector2 center, float radius, Color color)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(center, color, Vector2.zero);
        const int steps = 20;
        for (int i = 0; i <= steps; i++)
        {
            float a = i / (float)steps * Mathf.PI * 2f;
            mesh.AddVert(center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, color, Vector2.zero);
            if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
        }
    }

    private Color Tint(float alpha) => new Color(accent.r, accent.g, accent.b, alpha);

    private Color ApplyGraphicAlpha(Color c)
    {
        c.a *= color.a;
        return c;
    }
}
