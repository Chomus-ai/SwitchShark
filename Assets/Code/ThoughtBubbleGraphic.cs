using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>A soft vector thought cloud with individual curved puffs and bioluminescent pearls.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class ThoughtBubbleGraphic : MaskableGraphic
{
    [SerializeField] private Color accent = new Color(.3f, .85f, .95f);
    private static readonly Color OceanFill = new Color(.022f, .065f, .09f, .97f);
    private readonly List<Vector2> contour = new List<Vector2>(384);
    private readonly List<Vector2> normals = new List<Vector2>(384);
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
        BuildContour();
        for (int i = 0; i < contour.Count; i++)
            contour[i] = Map(rect, contour[i]);
        normals.Clear();
        for (int i = 0; i < contour.Count; i++)
        {
            Vector2 tangent = contour[(i + 1) % contour.Count] - contour[(i + contour.Count - 1) % contour.Count];
            normals.Add(new Vector2(-tangent.y, tangent.x).normalized);
        }

        float scale = Mathf.Min(rect.width / 860f, rect.height / 260f);
        // Draw the glow first so the solid ocean fill keeps the interior crisp.
        Stroke(mesh, 6f * scale, 0f, Tint(.035f));
        Stroke(mesh, 3.5f * scale, 0f, Tint(.065f));
        Fill(mesh, Map(rect, new Vector2(452f, 130f)), OceanFill);
        Stroke(mesh, 1.5f * scale, 0f, Tint(.72f));
        Stroke(mesh, .65f * scale, -2.3f * scale, Tint(.10f));

        Pearl(mesh, Map(rect, new Vector2(8f, 159f)), 3.2f * scale);
        Pearl(mesh, Map(rect, new Vector2(25f, 171f)), 4.7f * scale);
        Pearl(mesh, Map(rect, new Vector2(44f, 185f)), 6.8f * scale);
    }

    private static Vector2 Map(Rect rect, Vector2 point) =>
        rect.min + new Vector2(point.x * rect.width / 860f, point.y * rect.height / 260f);

    private Color Tint(float alpha) => new Color(accent.r, accent.g, accent.b, alpha);

    private void BuildContour()
    {
        contour.Clear();
        contour.Add(new Vector2(88f, 242f));
        // Different widths and crests make the cloud feel drawn, with no repeated wave pattern.
        // Keep the upper troughs above the clock and the lower troughs below the tips.
        Puff(new Vector2(176f, 244f), new Vector2(132f, 253f), Vector2.right);
        Puff(new Vector2(286f, 241f), new Vector2(231f, 254f), Vector2.right);
        Puff(new Vector2(395f, 244f), new Vector2(340f, 258f), Vector2.right);
        Puff(new Vector2(510f, 242f), new Vector2(452f, 255f), Vector2.right);
        Puff(new Vector2(628f, 244f), new Vector2(569f, 258f), Vector2.right);
        Puff(new Vector2(733f, 242f), new Vector2(680f, 255f), Vector2.right);
        Puff(new Vector2(812f, 243f), new Vector2(772f, 250f), Vector2.right);
        Curve(new Vector2(831f, 243f), new Vector2(842f, 235f), new Vector2(842f, 218f));
        Puff(new Vector2(844f, 164f), new Vector2(855f, 191f), Vector2.down);
        Puff(new Vector2(842f, 111f), new Vector2(857f, 137f), Vector2.down);
        Puff(new Vector2(844f, 57f), new Vector2(855f, 84f), Vector2.down);
        Curve(new Vector2(844f, 32f), new Vector2(834f, 17f), new Vector2(812f, 17f));
        Puff(new Vector2(710f, 16f), new Vector2(762f, 4f), Vector2.left);
        Puff(new Vector2(600f, 19f), new Vector2(655f, 6f), Vector2.left);
        Puff(new Vector2(486f, 17f), new Vector2(543f, 3f), Vector2.left);
        Puff(new Vector2(374f, 19f), new Vector2(430f, 7f), Vector2.left);
        Puff(new Vector2(265f, 16f), new Vector2(320f, 4f), Vector2.left);
        Puff(new Vector2(168f, 18f), new Vector2(216f, 6f), Vector2.left);
        Puff(new Vector2(100f, 18f), new Vector2(134f, 11f), Vector2.left);
        Curve(new Vector2(79f, 18f), new Vector2(62f, 40f), new Vector2(62f, 58f));
        Puff(new Vector2(62f, 111f), new Vector2(52f, 84f), Vector2.up);
        Puff(new Vector2(64f, 167f), new Vector2(54f, 139f), Vector2.up);
        Puff(new Vector2(64f, 218f), new Vector2(56f, 193f), Vector2.up);
        Curve(new Vector2(64f, 233f), new Vector2(74f, 242f), new Vector2(88f, 242f));
        contour.RemoveAt(contour.Count - 1); // The closed stroke already joins back to its first point.
    }

    private void Puff(Vector2 end, Vector2 crest, Vector2 direction)
    {
        Vector2 start = contour[contour.Count - 1];
        float length = Mathf.Abs(Vector2.Dot(end - start, direction));
        // Horizontal/vertical tangents at both ends keep neighbouring puffs smoothly joined.
        Curve(start + direction * length * .12f, crest - direction * length * .28f, crest);
        Curve(crest + direction * length * .28f, end - direction * length * .12f, end);
    }

    private void Curve(Vector2 controlA, Vector2 controlB, Vector2 end)
    {
        Vector2 start = contour[contour.Count - 1];
        const int steps = 8;
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps, u = 1f - t;
            contour.Add(u * u * u * start + 3f * u * u * t * controlA + 3f * u * t * t * controlB + t * t * t * end);
        }
    }

    private void Fill(VertexHelper mesh, Vector2 centre, Color color)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(centre, color, Vector2.zero);
        foreach (var point in contour) mesh.AddVert(point, color, Vector2.zero);
        for (int i = 0; i < contour.Count; i++)
            mesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % contour.Count);
    }

    private void Stroke(VertexHelper mesh, float width, float inset, Color color)
    {
        for (int i = 0; i < contour.Count; i++)
        {
            int j = (i + 1) % contour.Count, first = mesh.currentVertCount;
            mesh.AddVert(contour[i] + normals[i] * (inset - width * .5f), color, Vector2.zero);
            mesh.AddVert(contour[i] + normals[i] * (inset + width * .5f), color, Vector2.zero);
            mesh.AddVert(contour[j] + normals[j] * (inset + width * .5f), color, Vector2.zero);
            mesh.AddVert(contour[j] + normals[j] * (inset - width * .5f), color, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }

    private void Pearl(VertexHelper mesh, Vector2 centre, float radius)
    {
        Circle(mesh, centre, radius * 1.35f, Tint(.045f));
        Circle(mesh, centre, radius, Tint(.72f));
        Circle(mesh, centre, radius * .80f, OceanFill);
        Circle(mesh, centre + new Vector2(-radius * .28f, radius * .3f), radius * .12f, Tint(.28f));
    }

    private static void Circle(VertexHelper mesh, Vector2 centre, float radius, Color color)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(centre, color, Vector2.zero);
        for (int i = 0; i <= 32; i++)
        {
            float angle = i / 32f * Mathf.PI * 2f;
            mesh.AddVert(centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, color, Vector2.zero);
            if (i > 0) mesh.AddTriangle(first, first + i, first + i + 1);
        }
    }
}
