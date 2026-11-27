using UnityEngine;

/// <summary>
/// Measures models from their actual posed mesh vertices, in world space.
/// Skinned meshes are skinned here on the CPU (bone matrix x bind pose x vertex, by bone weight) -
/// the same maths the GPU uses to draw them - so the result matches what is on screen even when
/// the bones are scaled (e.g. an FBX imported at 12x). Renderer.bounds and BakeMesh both gave
/// wrong sizes for such models, so creature sizes are always measured with this.
/// </summary>
public static class MeshMeasure
{
    /// <summary>Longest side of the model's world-space vertex bounds (0 if it has no meshes).</summary>
    public static float Length(GameObject go)
    {
        Bounds b = WorldBounds(go, out bool any);
        return any ? Mathf.Max(b.size.x, b.size.y, b.size.z) : 0f;
    }

    public static Bounds WorldBounds(GameObject go, out bool any)
    {
        any = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
            Vector3[] verts = WorldVertices(r);
            if (verts == null)
            {
                // Unreadable mesh (a build without Read/Write): best effort with the renderer's bounds.
                Bounds rb = r.bounds;
                if (!any) { min = rb.min; max = rb.max; any = true; }
                else { min = Vector3.Min(min, rb.min); max = Vector3.Max(max, rb.max); }
                continue;
            }
            foreach (Vector3 p in verts)
            {
                if (!any) { min = max = p; any = true; }
                else { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            }
        }
        return any ? new Bounds((min + max) / 2f, max - min) : new Bounds(go.transform.position, Vector3.zero);
    }

    /// <summary>
    /// The renderer's vertices in world space, in their current pose (same order as the mesh's
    /// vertices, so sub-mesh indices still apply). Null if the mesh can't be read.
    /// </summary>
    public static Vector3[] WorldVertices(Renderer r)
    {
        Mesh mesh = r is SkinnedMeshRenderer s ? s.sharedMesh
                  : r.TryGetComponent(out MeshFilter mf) ? mf.sharedMesh : null;
        if (mesh == null || !mesh.isReadable) return null;

        Vector3[] v = mesh.vertices;
        var world = new Vector3[v.Length];

        if (r is SkinnedMeshRenderer sk)
        {
            Transform[] bones = sk.bones;
            Matrix4x4[] bind = mesh.bindposes;
            BoneWeight[] weights = mesh.boneWeights;
            if (bones != null && bones.Length > 0 && bind.Length == bones.Length && weights.Length == v.Length)
            {
                var skin = new Matrix4x4[bones.Length];
                for (int b = 0; b < bones.Length; b++)
                    skin[b] = (bones[b] != null ? bones[b].localToWorldMatrix : sk.transform.localToWorldMatrix) * bind[b];

                for (int i = 0; i < v.Length; i++)
                {
                    BoneWeight w = weights[i];
                    world[i] = skin[w.boneIndex0].MultiplyPoint3x4(v[i]) * w.weight0
                             + skin[w.boneIndex1].MultiplyPoint3x4(v[i]) * w.weight1
                             + skin[w.boneIndex2].MultiplyPoint3x4(v[i]) * w.weight2
                             + skin[w.boneIndex3].MultiplyPoint3x4(v[i]) * w.weight3;
                }
                return world;
            }
        }

        // Rigid mesh (or a skinned mesh without usable bones): just the renderer's transform.
        Matrix4x4 m = r.transform.localToWorldMatrix;
        for (int i = 0; i < v.Length; i++) world[i] = m.MultiplyPoint3x4(v[i]);
        return world;
    }
}
