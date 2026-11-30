using UnityEngine;
using UnityEngine.UI;

/// <summary>A bioluminescent navigation dial. Pulses decorate the display; contacts remain live.</summary>
[AddComponentMenu("")]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class LanternSonarGraphic : MaskableGraphic
{
    private static readonly Color Cyan = new Color(0.32f, 0.9f, 1f);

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
        Vector2 perpendicular = new Vector2(a.y - b.y, b.x - a.x).normalized * width * 0.5f;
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
