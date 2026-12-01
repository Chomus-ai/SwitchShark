using UnityEngine;
using UnityEngine.UI;

/// <summary>Live facial expressions drawn over the companion's deliberately blank face.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class CompanionFaceGraphic : MaskableGraphic
{
    public enum Expression { Calm, Eating, Alert, Panic, Hurt }
    [SerializeField] private Expression expression;
    public Expression Mood { get => expression; set { if (expression == value) return; expression = value; SetVerticesDirty(); } }
    private static readonly Color Dark = new Color(0.012f, 0.025f, 0.05f);
    private static readonly Color Light = new Color(0.87f, 0.98f, 1f);
    private static readonly Color Cyan = new Color(0.25f, 0.93f, 1f);

    private void Update() { if (Application.isPlaying && !canvasRenderer.cull) SetVerticesDirty(); }
    private Vector2 At(float x, float y) => rectTransform.rect.min + new Vector2(x * rectTransform.rect.width / 780f, y * rectTransform.rect.height / 390f);
    private float Scale => rectTransform.rect.width / 780f;

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Vector2 eye = At(694f, 199f), mouth = At(729f, 177f);
        bool blink = Application.isPlaying && Mathf.Repeat(Time.unscaledTime, 5f) > 4.86f;
        if (expression == Expression.Hurt)
        {
            Line(mesh, eye + AtDelta(-7f,-7f), eye + AtDelta(7f,7f), 2.7f, Light);
            Line(mesh, eye + AtDelta(-7f,7f), eye + AtDelta(7f,-7f), 2.7f, Light);
            Curve(mesh, mouth, 13f, -4f, Light);
        }
        else if (expression == Expression.Eating || blink)
        {
            Curve(mesh, eye, 10f, -5f, Cyan);
            if (expression == Expression.Eating)
            {
                Ellipse(mesh, mouth, 8f, 6f, Dark);
                Ellipse(mesh, mouth + AtDelta(0f,-2f), 4f, 2f, new Color(1f,.65f,.6f));
                Ellipse(mesh, At(750f,194f), 2f, 2f, new Color(1f,.82f,.35f));
                Ellipse(mesh, At(759f,201f), 1.3f, 1.3f, new Color(1f,.82f,.35f));
            }
            else Curve(mesh, mouth, 13f, 3f, Dark);
        }
        else if (expression == Expression.Alert)
        {
            // Watchful stealth expression: glancing pupil left/right, focused brow, cautious tight mouth.
            float glance = Application.isPlaying ? Mathf.Sin(Time.unscaledTime * 3.8f) * 3.4f : 2f;
            Ellipse(mesh, eye, 12.5f, 10.5f, Dark);
            Ellipse(mesh, eye, 9.5f, 7.8f, Light);
            Ellipse(mesh, eye + AtDelta(1.5f + glance, 0f), 5f, 6f, Dark);
            Ellipse(mesh, eye + AtDelta(3f + glance, 3f), 1.8f, 1.8f, Color.white);
            Line(mesh, eye + AtDelta(-10f, 13f), eye + AtDelta(10f, 15.5f), 2.2f, new Color(1f, 0.86f, 0.32f));
            Line(mesh, mouth + AtDelta(-10f, 0f), mouth + AtDelta(10f, 0f), 2.2f, Dark);
        }
        else
        {
            bool panic = expression == Expression.Panic;
            Ellipse(mesh, eye, panic ? 14f : 12f, panic ? 14f : 12f, Dark);
            Ellipse(mesh, eye, panic ? 11f : 9f, panic ? 11f : 9f, Light);
            Ellipse(mesh, eye + AtDelta(2f,0f), panic ? 4f : 6f, panic ? 5f : 7f, Dark);
            Ellipse(mesh, eye + AtDelta(4f,4f), 2f, 2f, Color.white);
            if (panic)
            {
                Line(mesh, eye + AtDelta(-11f,18f), eye + AtDelta(8f,22f), 2f, Light);
                Ellipse(mesh, At(674f,215f), 2.5f, 6f, Cyan);
                Ellipse(mesh, mouth, 3.5f, 6f, Dark);
            }
            else Curve(mesh, mouth, 13f, 3f, Dark);
        }
    }

    private Vector2 AtDelta(float x,float y) => new Vector2(x * rectTransform.rect.width / 780f,y * rectTransform.rect.height / 390f);
    private void Curve(VertexHelper mesh, Vector2 centre, float width, float dip, Color color)
    {
        Vector2 previous = centre + AtDelta(-width,0f);
        for(int i=1;i<=16;i++)
        {
            float t=i/16f;
            Vector2 next=centre + AtDelta(Mathf.Lerp(-width,width,t),-Mathf.Sin(t*Mathf.PI)*dip);
            Line(mesh,previous,next,2f,color); previous=next;
        }
    }
    private void Ellipse(VertexHelper mesh, Vector2 centre, float x, float y, Color color)
    {
        int first=mesh.currentVertCount; mesh.AddVert(centre,color,Vector2.zero);
        for(int i=0;i<=32;i++)
        {
            float a=i/32f*Mathf.PI*2f;
            mesh.AddVert(centre+AtDelta(Mathf.Cos(a)*x,Mathf.Sin(a)*y),color,Vector2.zero);
            if(i>0)mesh.AddTriangle(first,first+i,first+i+1);
        }
    }
    private void Line(VertexHelper mesh,Vector2 a,Vector2 b,float width,Color color)
    {
        Vector2 p=new Vector2(a.y-b.y,b.x-a.x).normalized*width*Scale*.5f;
        int first=mesh.currentVertCount;
        mesh.AddVert(a-p,color,Vector2.zero); mesh.AddVert(a+p,color,Vector2.zero);
        mesh.AddVert(b+p,color,Vector2.zero); mesh.AddVert(b-p,color,Vector2.zero);
        mesh.AddTriangle(first,first+1,first+2);mesh.AddTriangle(first,first+2,first+3);
    }
}
