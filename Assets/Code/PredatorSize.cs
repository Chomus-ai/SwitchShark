using UnityEngine;

/// <summary>
/// Put on a predator prefab to give it its own size: DangerSpawner scales the predator so its
/// length is this many times the lantern shark's (instead of DangerSpawner's 'Size Vs Shark').
/// </summary>
public class PredatorSize : MonoBehaviour
{
    [Tooltip("Predator length compared with the lantern shark (1 = same length).")]
    [Min(0.1f)] public float lengthVsShark = 1.2f;
    [Tooltip("Ticked by SwitchShark > Set Up Imported Creatures: the prefab is already built at this size, " +
             "so DangerSpawner uses it as it is (no measuring at runtime).")]
    public bool sizedInPrefab;
}
