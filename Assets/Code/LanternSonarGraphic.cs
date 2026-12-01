using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A bioluminescent navigation dial. Pulses decorate the display; live predator yellow sight wedges
/// are drawn clipped cleanly inside the circular sonar rim underneath contact markers.
/// </summary>
[AddComponentMenu("")]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class LanternSonarGraphic : MaskableGraphic
{
    private static readonly Color Cyan = new Color(0.32f, 0.9f, 1f);

    public struct SightWedge
    {
        /// <summary>Position relative to sonar centre in normalized radar units (1 = full sonar range).</summary>
        public Vector2 origin;
        /// <summary>Unit 2D forward direction in heading-up radar space (+Y = ahead of player shark).</summary>
        public Vector2 forward;
        /// <summary>Sight reach in normalized radar units (sightRange / RadarRange).</summary>
        public float radius;
        /// <summary>Half-angle of the vision cone in degrees.</summary>
        public float halfAngleDeg;
        /// <summary>360-degree non-visual feel sphere in normalized radar units (senseRadius / RadarRange); 0 = none.</summary>
        public float senseRadius;
        /// <summary>Base tint (yellow while patrolling, amber while searching, red while chasing).</summary>
        public Color color;
    }

    private readonly List<SightWedge> sightWedges = new List<SightWedge>(16);

    public void ClearSightWedges() => sightWedges.Clear();

    public void AddSightWedge(SightWedge wedge) => sightWedges.Add(wedge);

    private void Update()
    {
        if (Application.isPlaying && !canvasRenderer.cull) SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        float radius = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height) * 0.5f;
        if (radius <= 0f) return;
        Vector2 centre = rectTransform.rect.center;

        Band(mesh, centre, 0f, radius * 0.93f,
            new Color(0.014f, 0.07f, 0.09f, 0.96f), new Color(0.004f, 0.025f, 0.045f, 0.94f));
        Band(mesh, centre, radius * 0.88f, radius,
            Tint(0.10f), Tint(0f));
        Band(mesh, centre, radius * 0.1f, radius * 0.84f,
            Tint(0.08f), Tint(0.015f), 65f, 115f, 20);

        for (int i = 1; i <= 4; i++) Ring(mesh, centre, radius * 0.216f * i, 0.8f, Tint(0.19f));

        // Predator sight cones & 360-deg feel spheres: drawn underneath blips and clipped cleanly to the circular sonar rim.
        float mapRadius = radius * 0.864f; // matches RadarSize * 0.432f blip scale
        float clipRadius = radius * 0.90f;
        for (int i = 0; i < sightWedges.Count; i++)
        {
            DrawClippedSenseCircle(mesh, centre, mapRadius, clipRadius, sightWedges[i]);
            DrawClippedWedge(mesh, centre, mapRadius, clipRadius, sightWedges[i]);
        }

        Ring(mesh, centre, radius * 0.91f, 1.2f, Tint(0.48f));
        Ring(mesh, centre, radius * 0.94f, 0.65f, Tint(0.23f));

        // Fine bearing marks, with a brighter forward notch.
        for (int i = 0; i < 24; i++)
        {
            Vector2 direction = Direction(i * 15f);
            bool major = i % 6 == 0;
            Line(mesh, centre + direction * radius * (major ? 0.94f : 0.965f),
                 centre + direction * radius * 0.99f, major ? 1.6f : 0.8f, Tint(major ? 0.7f : 0.28f));
        }
        Line(mesh, centre + Vector2.up * 16f, centre + Vector2.up * radius * 0.79f, 0.7f, Tint(0.12f));

        // Pearl-like lights follow the lower rim, echoing a lantern shark's belly photophores.
        for (int i = 0; i <= 12; i++)
        {
            Vector2 at = centre + Direction(195f + i * 12.5f) * radius * 0.916f;
            Disc(mesh, at, 4.5f, Tint(0.24f), Tint(0f));
            Disc(mesh, at, i % 3 == 0 ? 1.8f : 1.2f, Tint(0.94f), Tint(0.7f));
        }

        float phase = Application.isPlaying ? Mathf.Repeat(Time.unscaledTime / 3.6f, 1f) : 0.42f;
        for (int i = 0; i < 2; i++)
        {
            float p = Mathf.Repeat(phase + i * 0.5f, 1f);
            float distance = Mathf.Lerp(8f, radius * 0.88f, p);
            float alpha = 0.36f * (1f - p) * (1f - p);
            Band(mesh, centre, Mathf.Max(0f, distance - 9f), distance, Tint(0f), Tint(alpha * 0.45f));
            Ring(mesh, centre, distance, 1.3f, Tint(alpha));
        }
        Disc(mesh, centre, 18f, Tint(0.19f), Tint(0f));
    }

    private static void DrawClippedSenseCircle(VertexHelper mesh, Vector2 centre, float mapRadius, float clipRadius, SightWedge w)
    {
        if (w.senseRadius <= 0.005f || w.color.a <= 0.005f) return;
        Vector2 originLocal = w.origin * mapRadius;
        float reachPx = w.senseRadius * mapRadius;
        float clipSqr = clipRadius * clipRadius;
        float originDot = Vector2.Dot(originLocal, originLocal) - clipSqr;

        const int slices = 28;
        Color innerCol = new Color(w.color.r, w.color.g, w.color.b, w.color.a * 0.24f);
        Color outerCol = new Color(w.color.r, w.color.g, w.color.b, w.color.a * 0.06f);
        Color ringCol = new Color(w.color.r, w.color.g, w.color.b, w.color.a * 0.56f);

        bool hasPrev = false;
        Vector2 prevNear = Vector2.zero, prevFar = Vector2.zero;
        Color prevNearCol = Color.clear, prevFarCol = Color.clear;

        for (int i = 0; i <= slices; i++)
        {
            float angle = i / (float)slices * Mathf.PI * 2f;
            Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

            float b = Vector2.Dot(originLocal, dir);
            float disc = b * b - originDot;
            if (disc <= 0f) { hasPrev = false; continue; }
            float root = Mathf.Sqrt(disc);
            float t0 = Mathf.Max(0f, -b - root);
            float t1 = Mathf.Min(reachPx, -b + root);
            if (t1 <= t0 + 0.2f) { hasPrev = false; continue; }

            Vector2 nearPt = centre + originLocal + dir * t0;
            Vector2 farPt = centre + originLocal + dir * t1;
            Color nearC = Color.Lerp(innerCol, outerCol, t0 / reachPx);
            Color farC = Color.Lerp(innerCol, outerCol, t1 / reachPx);

            if (hasPrev)
            {
                Quad(mesh, prevNear, prevFar, farPt, nearPt, prevNearCol, prevFarCol, farC, nearC);
                // Crisp ring outline along the predator's 360-deg feel radius (only where not clipped by the sonar rim).
                if (t1 >= reachPx - 0.5f)
                    Line(mesh, prevFar, farPt, 1.05f, ringCol);
            }

            prevNear = nearPt;
            prevFar = farPt;
            prevNearCol = nearC;
            prevFarCol = farC;
            hasPrev = true;
        }
    }

    private static void DrawClippedWedge(VertexHelper mesh, Vector2 centre, float mapRadius, float clipRadius, SightWedge w)
    {
        if (w.radius <= 0.001f || w.halfAngleDeg <= 0.5f || w.color.a <= 0.005f) return;
        Vector2 fwd = w.forward.sqrMagnitude > 1e-4f ? w.forward.normalized : Vector2.up;
        Vector2 originLocal = w.origin * mapRadius;
        float reachPx = w.radius * mapRadius;
        float baseAngle = Mathf.Atan2(fwd.y, fwd.x);
        float halfRad = w.halfAngleDeg * Mathf.Deg2Rad;

        const int slices = 14;
        float clipSqr = clipRadius * clipRadius;
        float originDot = Vector2.Dot(originLocal, originLocal) - clipSqr;
        Color innerBase = new Color(w.color.r, w.color.g, w.color.b, w.color.a * 0.44f);
        Color outerBase = new Color(w.color.r, w.color.g, w.color.b, w.color.a * 0.09f);
        Color edgeColor = new Color(w.color.r, w.color.g, w.color.b, w.color.a * 0.68f);

        bool hasPrev = false;
        Vector2 prevNear = Vector2.zero, prevFar = Vector2.zero;
        Color prevNearCol = Color.clear, prevFarCol = Color.clear;

        for (int i = 0; i <= slices; i++)
        {
            float frac = i / (float)slices;
            float angle = baseAngle + Mathf.Lerp(-halfRad, halfRad, frac);
            Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));

            // Ray-circle intersection with sonar scope circle so wedges never poke outside the dial.
            float b = Vector2.Dot(originLocal, dir);
            float disc = b * b - originDot;
            if (disc <= 0f)
            {
                hasPrev = false;
                continue;
            }
            float root = Mathf.Sqrt(disc);
            float t0 = Mathf.Max(0f, -b - root);
            float t1 = Mathf.Min(reachPx, -b + root);
            if (t1 <= t0 + 0.25f)
            {
                hasPrev = false;
                continue;
            }

            Vector2 nearPt = centre + originLocal + dir * t0;
            Vector2 farPt = centre + originLocal + dir * t1;
            Color nearCol = Color.Lerp(innerBase, outerBase, t0 / reachPx);
            Color farCol = Color.Lerp(innerBase, outerBase, t1 / reachPx);

            if (hasPrev)
            {
                Quad(mesh, prevNear, prevFar, farPt, nearPt, prevNearCol, prevFarCol, farCol, nearCol);
                // Soft outer arc edge along the far limit of the sight wedge.
                Line(mesh, prevFar, farPt, 1.15f, edgeColor * new Color(1f, 1f, 1f, 0.72f));
            }

            // Crisp side boundary rays for the leftmost and rightmost cone limits.
            if (i == 0 || i == slices)
                Line(mesh, nearPt, farPt, 1.35f, edgeColor);

            prevNear = nearPt;
            prevFar = farPt;
            prevNearCol = nearCol;
            prevFarCol = farCol;
            hasPrev = true;
        }
    }

    private static Color Tint(float alpha) => new Color(Cyan.r, Cyan.g, Cyan.b, alpha);
    private static Vector2 Direction(float degrees) => new Vector2(Mathf.Cos(degrees * Mathf.Deg2Rad), Mathf.Sin(degrees * Mathf.Deg2Rad));

    private static void Ring(VertexHelper mesh, Vector2 centre, float radius, float thickness, Color color) =>
        Band(mesh, centre, radius - thickness * 0.5f, radius + thickness * 0.5f, color, color);

    private static void Disc(VertexHelper mesh, Vector2 centre, float radius, Color inner, Color outer) =>
        Band(mesh, centre, 0f, radius, inner, outer, 0f, 360f, 20);

    private static void Band(VertexHelper mesh, Vector2 centre, float innerRadius, float outerRadius,
                             Color inner, Color outer, float start = 0f, float end = 360f, int segments = 96)
    {
        for (int i = 0; i < segments; i++)
        {
            Vector2 a = Direction(Mathf.Lerp(start, end, i / (float)segments));
            Vector2 b = Direction(Mathf.Lerp(start, end, (i + 1f) / segments));
            Quad(mesh, centre + a * innerRadius, centre + a * outerRadius,
                 centre + b * outerRadius, centre + b * innerRadius, inner, outer, outer, inner);
        }
    }

    private static void Line(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color color)
    {
        Vector2 diff = b - a;
        if (diff.sqrMagnitude < 1e-5f) return;
        Vector2 perpendicular = new Vector2(-diff.y, diff.x).normalized * width * 0.5f;
        Quad(mesh, a - perpendicular, a + perpendicular, b + perpendicular, b - perpendicular, color, color, color, color);
    }

    private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d,
                             Color ca, Color cb, Color cc, Color cd)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(a, ca, Vector2.zero);
        mesh.AddVert(b, cb, Vector2.zero);
        mesh.AddVert(c, cc, Vector2.zero);
        mesh.AddVert(d, cd, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
