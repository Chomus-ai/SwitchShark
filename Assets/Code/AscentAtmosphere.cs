using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Blends the deep / shallow look by the shark's height, and dims the sun at night using
/// GameManager's clock (the lantern shark rises at night and sinks home before sunrise).
/// </summary>
public class AscentAtmosphere : MonoBehaviour
{
    [SerializeField] private Transform shark;
    [SerializeField] private float bottomY = 0f;
    [SerializeField] private float surfaceY = 100f; // match GameManager maxHeight
    [SerializeField] private Volume deepVolume;
    [SerializeField] private Volume shallowVolume;
    [SerializeField] private Light sun;
    [SerializeField] private Vector2 sunIntensity = new Vector2(0.1f, 1.5f);
    [SerializeField] private AudioLowPassFilter lowPass; // on the audio listener / camera
    [SerializeField] private Vector2 cutoffHz = new Vector2(800f, 22000f);
    [SerializeField] private AnimationCurve curve = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Night (from GameManager's clock)")]
    [Tooltip("Found automatically if empty.")]
    [SerializeField] private GameManager gameManager;
    [Tooltip("Sun brightness at night as a fraction of daylight (moonlight). 1 = no night dimming.")]
    [SerializeField, Range(0f, 1f)] private float nightSunMultiplier = 0.35f;

    private float daylight = 1f;

    private void Awake()
    {
        if (gameManager == null) gameManager = FindAnyObjectByType<GameManager>();
    }

    private void Update()
    {
        if (shark == null) return;
        float t = curve.Evaluate(Mathf.InverseLerp(bottomY, surfaceY, shark.position.y));
        // Ease towards the clock's daylight so jumps (title -> midnight, a new night) fade, not snap.
        float target = gameManager != null ? gameManager.Daylight : 1f;
        daylight = Mathf.MoveTowards(daylight, target, Time.deltaTime * 0.5f);

        if (deepVolume) deepVolume.weight = 1f - t;
        if (shallowVolume) shallowVolume.weight = t;
        if (sun) sun.intensity = Mathf.Lerp(sunIntensity.x, sunIntensity.y, t) * Mathf.Lerp(nightSunMultiplier, 1f, daylight);
        if (lowPass) lowPass.cutoffFrequency = Mathf.Lerp(cutoffHz.x, cutoffHz.y, t);
    }
}
