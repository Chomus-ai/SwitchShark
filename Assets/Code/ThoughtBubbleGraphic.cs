using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Bioluminescent deep-ocean thought panel matching OceanPanelGraphic and the lantern shark HUD:
/// translucent twilight-to-abyss gradient, gentle flowing wave contours, internal current ribbons,
/// recessed wells for the depth gauge &amp; tip/warning area, belly photophore pearls, and luminous
/// rising bubbles connecting the shark to the panel.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class ThoughtBubbleGraphic : MaskableGraphic
{
    [SerializeField] private Color accent = new Color(0.28f, 0.88f, 0.98f);

    private static readonly Color OceanTop = new Color(0.028f, 0.155f, 0.248f, 0.93f);
    private static readonly Color OceanBot = new Color(0.006f, 0.036f, 0.082f, 0.96f);
    private static readonly Color WellTop = new Color(0.006f, 0.044f, 0.088f, 0.72f);
    private static readonly Color WellBot = new Color(0.003f, 0.020f, 0.048f, 0.84f);

    private readonly List<Vector2> contour = new List<Vector2>(256);
    private readonly List<Vector2> normals = new List<Vector2>(256);

    public Color Accent
    {
        get => accent;
        set { if (accent == value) return; accent = value; SetVerticesDirty(); }
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect rect = rectTransform.rect;
        if (rect.width <= 0f || rect.height <= 0f) return;

        float scale = Mathf.Min(rect.width / 860f, rect.height / 260f);
        BuildOceanContour();
        for (int i = 0; i < contour.Count; i++)
            contour[i] = Map(rect, contour[i]);

        normals.Clear();
        for (int i = 0; i < contour.Count; i++)
        {
            Vector2 tangent = contour[(i + 1) % contour.Count] - contour[(i + contour.Count - 1) % contour.Count];
            normals.Add(new Vector2(-tangent.y, tangent.x).normalized);
        }

        // 1. Soft outer bioluminescent aura.
        Stroke(mesh, 10f * scale, 2f * scale, Tint(0.05f));
        Stroke(mesh, 5f * scale, 0.8f * scale, Tint(0.11f));

        // 2. Translucent twilight-to-abyss vertical ocean gradient fill.
        FillGradient(mesh, rect, Map(rect, new Vector2(454f, 130f)));

        // 3. Subtle flowing underwater current ribbons across the panel interior.
        CurrentRibbon(mesh, rect, 186f, 7f, 16f * scale, 0.0f, Tint(0.055f));
        CurrentRibbon(mesh, rect, 128f, 6f, 14f * scale, 1.8f, Tint(0.040f));
        CurrentRibbon(mesh, rect, 74f, 5f, 12f * scale, 3.3f, Tint(0.032f));

        // 4. Recessed glass well for the left Depth Gauge column + glowing vertical separator.
        RoundedWell(mesh, rect, 74f, 22f, 162f, 214f, 14f, WellTop, WellBot, Tint(0.24f), scale);
        Line(mesh, Map(rect, new Vector2(242f, 30f)), Map(rect, new Vector2(242f, 228f)), 1.2f * scale, Tint(0.22f));

        // 5. Subtle glowing wave divider under the clock/day header.
        WaveDivider(mesh, rect, 254f, 818f, 198f, 2.2f, 1.15f * scale, Tint(0.32f));

        // 6. Recessed glass pill cradling the bottom TIP / DANGER line.
        RoundedWell(mesh, rect, 252f, 22f, 570f, 74f, 12f, WellTop, WellBot, Tint(0.20f), scale);

        // 7. Crisp bioluminescent outer rim + delicate inner glass highlight.
        Stroke(mesh, 1.9f * scale, 0f, Tint(0.84f));
        Stroke(mesh, 0.85f * scale, -3.2f * scale, Tint(0.16f));

        // 8. Soft photophore pearls along the bottom ocean curve (echoing the lantern shark's belly lights).
        for (int i = 0; i < 9; i++)
        {
            float px = Mathf.Lerp(116f, 790f, i / 8f);
            float wave = Mathf.Sin(i * 0.9f + 0.4f) * 2.5f;
            Photophore(mesh, Map(rect, new Vector2(px, 14f + wave)), (i % 2 == 0 ? 2.4f : 1.7f) * scale);
        }

        // 9. Luminous rising water bubbles connecting the lantern shark's nose to the panel.
        WaterBubble(mesh, Map(rect, new Vector2(9f, 152f)), 4.6f * scale);
        WaterBubble(mesh, Map(rect, new Vector2(26f, 167f)), 7.0f * scale);
        WaterBubble(mesh, Map(rect, new Vector2(46f, 185f)), 10.2f * scale);
    }

    private static Vector2 Map(Rect rect, Vector2 point) =>
        rect.min + new Vector2(point.x * rect.width / 860f, point.y * rect.height / 260f);

    private Color Tint(float alpha) => new Color(accent.r, accent.g, accent.b, alpha);

    private void BuildOceanContour()
    {
        contour.Clear();
        const float left = 62f;
        const float right = 846f;
        const float bottom = 14f;
        const float top = 246f;
        const float corner = 26f;

        // Top edge: smooth gentle double ocean swell (matching OceanPanelGraphic).
        const int hSteps = 32;
        for (int i = 0; i <= hSteps; i++)
        {
            float t = i / (float)hSteps;
            float x = Mathf.Lerp(left + corner, right - corner, t);
            float env = Mathf.Sin(t * Mathf.PI);
            float wave = Mathf.Sin(t * Mathf.PI * 2.5f + 0.4f) * 4.5f * env;
            contour.Add(new Vector2(x, top + wave));
        }

        // Top-right rounded corner
        AddArc(right - corner, top - corner, corner, 90f, 0f, 8);

        // Right edge: subtle vertical glide
        AddArc(right - corner, bottom + corner, corner, 0f, -90f, 8);

        // Bottom edge: gentle counter-swell
        for (int i = 0; i <= hSteps; i++)
        {
            float t = i / (float)hSteps;
            float x = Mathf.Lerp(right - corner, left + corner, t);
            float env = Mathf.Sin(t * Mathf.PI);
            float wave = Mathf.Sin(t * Mathf.PI * 2.5f + 2.0f) * 4.0f * env;
            contour.Add(new Vector2(x, bottom + wave));
        }

        // Bottom-left & top-left rounded corners
        AddArc(left + corner, bottom + corner, corner, -90f, -180f, 8);
        AddArc(left + corner, top - corner, corner, 180f, 90f, 8);
    }

    private void AddArc(float cx, float cy, float r, float startDeg, float endDeg, int steps)
    {
        for (int i = 1; i <= steps; i++)
        {
            float a = Mathf.Lerp(startDeg, endDeg, i / (float)steps) * Mathf.Deg2Rad;
            contour.Add(new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r));
        }
    }

    private void FillGradient(VertexHelper mesh, Rect rect, Vector2 centre)
    {
        float yMin = rect.yMin;
        float ySpan = Mathf.Max(1f, rect.height);
        Color cMid = Color.Lerp(OceanBot, OceanTop, (centre.y - yMin) / ySpan);
        // Subtle accent tint blended into the upper ocean crest for mood coherence.
        Color topCol = Color.Lerp(OceanTop, new Color(accent.r * 0.26f, accent.g * 0.26f, accent.b * 0.26f, OceanTop.a), 0.18f);

        int first = mesh.currentVertCount;
        mesh.AddVert(centre, cMid, Vector2.zero);
        for (int i = 0; i < contour.Count; i++)
        {
            float v = Mathf.Clamp01((contour[i].y - yMin) / ySpan);
            mesh.AddVert(contour[i], Color.Lerp(OceanBot, topCol, v), Vector2.zero);
        }
        for (int i = 0; i < contour.Count; i++)
            mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % contour.Count);
    }

    private void CurrentRibbon(VertexHelper mesh, Rect rect, float yBase, float amp, float thickness, float phase, Color color)
    {
        const int segs = 28;
        Vector2 prevTop = Vector2.zero, prevBot = Vector2.zero;
        Color prevCol = Color.clear;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float x = Mathf.Lerp(82f, 826f, t);
            float y = yBase + Mathf.Sin(t * Mathf.PI * 2.2f + phase) * amp;
            float env = Mathf.Sin(t * Mathf.PI);
            float half = thickness * 0.5f * (0.4f + 0.6f * env);
            Vector2 p = Map(rect, new Vector2(x, y));
            Vector2 ptTop = p + Vector2.up * half;
            Vector2 ptBot = p - Vector2.up * half;
            Color c = new Color(color.r, color.g, color.b, color.a * env);
            if (i > 0)
            {
                int first = mesh.currentVertCount;
                mesh.AddVert(prevBot, prevCol, Vector2.zero);
                mesh.AddVert(prevTop, prevCol, Vector2.zero);
                mesh.AddVert(ptTop, c, Vector2.zero);
                mesh.AddVert(ptBot, c, Vector2.zero);
                mesh.AddTriangle(first, first + 1, first + 2);
                mesh.AddTriangle(first, first + 2, first + 3);
            }
            prevTop = ptTop;
            prevBot = ptBot;
            prevCol = c;
        }
    }

    private void RoundedWell(VertexHelper mesh, Rect rect, float x, float y, float w, float h, float r,
                             Color topCol, Color botCol, Color borderCol, float scale)
    {
        var pts = new List<Vector2>(40);
        void Arc(float cx, float cy, float a0, float a1)
        {
            for (int i = 0; i <= 5; i++)
            {
                float a = Mathf.Lerp(a0, a1, i / 5f) * Mathf.Deg2Rad;
                pts.Add(Map(rect, new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r)));
            }
        }
        Arc(x + w - r, y + h - r, 90f, 0f);
        Arc(x + w - r, y + r, 0f, -90f);
        Arc(x + r, y + r, -90f, -180f);
        Arc(x + r, y + h - r, 180f, 90f);

        Vector2 centre = Map(rect, new Vector2(x + w * 0.5f, y + h * 0.5f));
        float yMin = Map(rect, new Vector2(x, y)).y;
        float yMax = Map(rect, new Vector2(x, y + h)).y;
        float span = Mathf.Max(1f, yMax - yMin);

        int first = mesh.currentVertCount;
        mesh.AddVert(centre, Color.Lerp(botCol, topCol, 0.5f), Vector2.zero);
        for (int i = 0; i < pts.Count; i++)
        {
            float v = Mathf.Clamp01((pts[i].y - yMin) / span);
            mesh.AddVert(pts[i], Color.Lerp(botCol, topCol, v), Vector2.zero);
        }
        for (int i = 0; i < pts.Count; i++)
            mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % pts.Count);

        for (int i = 0; i < pts.Count; i++)
            Line(mesh, pts[i], pts[(i + 1) % pts.Count], 1.1f * scale, borderCol);
    }

    private static void WaveDivider(VertexHelper mesh, Rect rect, float x0, float x1, float yBase, float amp, float thickness, Color color)
    {
        const int segs = 24;
        Vector2 prev = Vector2.zero;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float x = Mathf.Lerp(x0, x1, t);
            float y = yBase + Mathf.Sin(t * Mathf.PI * 3f) * amp * Mathf.Sin(t * Mathf.PI);
            Vector2 pt = Map(rect, new Vector2(x, y));
            if (i > 0)
            {
                float alpha = Mathf.Sin(t * Mathf.PI);
                Line(mesh, prev, pt, thickness, new Color(color.r, color.g, color.b, color.a * (0.25f + 0.75f * alpha)));
            }
            prev = pt;
        }
    }

    private void Stroke(VertexHelper mesh, float width, float inset, Color color)
    {
        for (int i = 0; i < contour.Count; i++)
        {
            int j = (i + 1) % contour.Count, first = mesh.currentVertCount;
            mesh.AddVert(contour[i] + normals[i] * (inset - width * 0.5f), color, Vector2.zero);
            mesh.AddVert(contour[i] + normals[i] * (inset + width * 0.5f), color, Vector2.zero);
            mesh.AddVert(contour[j] + normals[j] * (inset + width * 0.5f), color, Vector2.zero);
            mesh.AddVert(contour[j] + normals[j] * (inset - width * 0.5f), color, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }

    private void Photophore(VertexHelper mesh, Vector2 centre, float radius)
    {
        Disc(mesh, centre, radius * 2.5f, Tint(0.24f), Tint(0f));
        Disc(mesh, centre, radius, new Color(0.88f, 0.99f, 1f, 0.92f), Tint(0.65f));
    }

    private void WaterBubble(VertexHelper mesh, Vector2 centre, float radius)
    {
        // Soft bioluminescent outer halo + translucent dark-aqua glass orb + glowing rim + specular glint.
        Disc(mesh, centre, radius * 1.9f, Tint(0.18f), Tint(0f));
        Disc(mesh, centre, radius, new Color(0.015f, 0.085f, 0.145f, 0.88f), new Color(0.03f, 0.16f, 0.25f, 0.92f));
        Ring(mesh, centre, radius, Mathf.Max(1.1f, radius * 0.18f), Tint(0.85f));
        Disc(mesh, centre + new Vector2(-radius * 0.30f, radius * 0.32f), radius * 0.28f,
             new Color(0.95f, 1f, 1f, 0.92f), new Color(0.95f, 1f, 1f, 0f));
    }

    private static void Disc(VertexHelper mesh, Vector2 centre, float radius, Color inner, Color outer)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(centre, inner, Vector2.zero);
        const int segs = 20;
        for (int i = 0; i <= segs; i++)
        {
            float a = i / (float)segs * Mathf.PI * 2f;
            mesh.AddVert(centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, outer, Vector2.zero);
            if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
        }
    }

    private static void Ring(VertexHelper mesh, Vector2 centre, float radius, float thickness, Color color)
    {
        const int segs = 24;
        float r0 = radius - thickness * 0.5f;
        float r1 = radius + thickness * 0.5f;
        for (int i = 0; i < segs; i++)
        {
            float a0 = i / (float)segs * Mathf.PI * 2f;
            float a1 = (i + 1) / (float)segs * Mathf.PI * 2f;
            Vector2 d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
            Vector2 d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
            int first = mesh.currentVertCount;
            mesh.AddVert(centre + d0 * r0, color, Vector2.zero);
            mesh.AddVert(centre + d0 * r1, color, Vector2.zero);
            mesh.AddVert(centre + d1 * r1, color, Vector2.zero);
            mesh.AddVert(centre + d1 * r0, color, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }

    private static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color color)
    {
        Vector2 diff = b - a;
        if (diff.sqrMagnitude < 1e-5f) return;
        Vector2 p = new Vector2(-diff.y, diff.x).normalized * width * 0.5f;
        int first = mesh.currentVertCount;
        mesh.AddVert(a - p, color, Vector2.zero);
        mesh.AddVert(a + p, color, Vector2.zero);
        mesh.AddVert(b + p, color, Vector2.zero);
        mesh.AddVert(b - p, color, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
