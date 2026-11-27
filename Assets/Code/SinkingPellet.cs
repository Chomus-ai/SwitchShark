using UnityEngine;

/// <summary>
/// A fecal pellet left by the digesting lantern shark: sinks slowly (carrying carbon down),
/// drifts a little and shrinks away at the end of its life. Created by SharkEater.
/// </summary>
public class SinkingPellet : MonoBehaviour
{
    private float sinkSpeed, lifetime, age;
    private Vector3 startScale, drift;

    public void Init(float sink, float life)
    {
        sinkSpeed = sink;
        lifetime = life;
        startScale = transform.localScale;
        drift = new Vector3(Random.Range(-0.15f, 0.15f), 0f, Random.Range(-0.15f, 0.15f));
    }

    private void Update()
    {
        age += Time.deltaTime;
        transform.position += (Vector3.down * sinkSpeed + drift) * Time.deltaTime;
        float fade = Mathf.Clamp01((lifetime - age) / 1.5f);
        transform.localScale = startScale * fade;
        if (age >= lifetime) Destroy(gameObject);
    }
}
