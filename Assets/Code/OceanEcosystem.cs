using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lightweight shared food-web registry connecting the player lantern shark, predators,
/// ambient hunters, and edible prey so creatures can evade threats and hunt each other
/// with minimal CPU overhead.
/// </summary>
public static class OceanEcosystem
{
    public static Transform Player { get; set; }
    public static GameObject EatBurstPrefab { get; set; }

    public static readonly List<Transform> Predators = new List<Transform>(24);
    public static readonly List<Transform> AmbientHunters = new List<Transform>(128);
    public static readonly List<Edible> Prey = new List<Edible>(1600);

    public static void RegisterPredator(Transform t)
    {
        if (t != null && !Predators.Contains(t)) Predators.Add(t);
    }

    public static void UnregisterPredator(Transform t)
    {
        Predators.Remove(t);
    }

    public static void RegisterAmbientHunter(Transform t)
    {
        if (t != null && !AmbientHunters.Contains(t)) AmbientHunters.Add(t);
    }

    public static void UnregisterAmbientHunter(Transform t)
    {
        AmbientHunters.Remove(t);
    }

    public static void RegisterPrey(Edible edible)
    {
        if (edible != null && edible.IsFood && !Prey.Contains(edible)) Prey.Add(edible);
    }

    public static void UnregisterPrey(Edible edible)
    {
        Prey.Remove(edible);
    }

    public static void ClearAll()
    {
        Predators.Clear();
        AmbientHunters.Clear();
        Prey.Clear();
    }

    public static bool IsNearPlayer(Vector3 pos, float maxDistance)
    {
        if (Player == null) return false;
        return (pos - Player.position).sqrMagnitude <= maxDistance * maxDistance;
    }

    /// <summary>
    /// Computes a combined repulsion direction away from all nearby threats so fish caught
    /// between two hunters dart cleanly out of danger instead of oscillating in place.
    /// </summary>
    public static bool TryComputeRepulsion(Vector3 pos, Transform self, bool fearPlayer, bool fearAmbientHunters,
                                           float playerRange, float predatorRange, float hunterRange,
                                           out Vector3 fleeDirection)
    {
        Vector3 sum = Vector3.zero;
        int hits = 0;

        if (fearPlayer && Player != null && Player != self)
        {
            Vector3 away = pos - Player.position;
            float d2 = away.sqrMagnitude;
            if (d2 < playerRange * playerRange && d2 > 1e-5f)
            {
                float d = Mathf.Sqrt(d2);
                sum += (away / d) * (1.25f * (1f - d / playerRange) + 0.35f);
                hits++;
            }
        }

        float predR2 = predatorRange * predatorRange;
        for (int i = Predators.Count - 1; i >= 0; i--)
        {
            Transform t = Predators[i];
            if (t == null) { Predators.RemoveAt(i); continue; }
            if (t == self) continue;
            Vector3 away = pos - t.position;
            float d2 = away.sqrMagnitude;
            if (d2 < predR2 && d2 > 1e-5f)
            {
                float d = Mathf.Sqrt(d2);
                sum += (away / d) * (1.4f * (1f - d / predatorRange) + 0.4f);
                hits++;
            }
        }

        if (fearAmbientHunters)
        {
            float huntR2 = hunterRange * hunterRange;
            for (int i = AmbientHunters.Count - 1; i >= 0; i--)
            {
                Transform t = AmbientHunters[i];
                if (t == null) { AmbientHunters.RemoveAt(i); continue; }
                if (t == self) continue;
                Vector3 away = pos - t.position;
                float d2 = away.sqrMagnitude;
                if (d2 < huntR2 && d2 > 1e-5f)
                {
                    float d = Mathf.Sqrt(d2);
                    sum += (away / d) * (1.0f * (1f - d / hunterRange) + 0.25f);
                    hits++;
                }
            }
        }

        if (hits == 0)
        {
            fleeDirection = Vector3.zero;
            return false;
        }

        if (sum.sqrMagnitude < 0.04f)
            sum = Vector3.Cross(Vector3.up, pos - (Player != null ? Player.position : Vector3.zero));
        if (sum.sqrMagnitude < 1e-4f)
            sum = self != null ? self.forward : Vector3.forward;

        fleeDirection = sum.normalized;
        return true;
    }

    /// <summary>
    /// Finds the closest threat to a creature (predators, optionally the player lantern shark,
    /// and optionally mid-size ambient hunters).
    /// </summary>
    public static bool TryFindNearestThreat(Vector3 pos, Transform self, bool fearPlayer, bool fearAmbientHunters,
                                            float playerRange, float predatorRange, float hunterRange,
                                            out Vector3 threatPos, out float threatDistance)
    {
        threatPos = Vector3.zero;
        threatDistance = float.MaxValue;
        bool found = false;

        if (fearPlayer && Player != null && Player != self)
        {
            float d2 = (Player.position - pos).sqrMagnitude;
            if (d2 < playerRange * playerRange)
            {
                threatDistance = Mathf.Sqrt(d2);
                threatPos = Player.position;
                found = true;
            }
        }

        float predR2 = predatorRange * predatorRange;
        for (int i = Predators.Count - 1; i >= 0; i--)
        {
            Transform t = Predators[i];
            if (t == null) { Predators.RemoveAt(i); continue; }
            if (t == self) continue;
            float d2 = (t.position - pos).sqrMagnitude;
            if (d2 < predR2)
            {
                float d = Mathf.Sqrt(d2);
                if (d < threatDistance)
                {
                    threatDistance = d;
                    threatPos = t.position;
                    found = true;
                }
            }
        }

        if (fearAmbientHunters)
        {
            float huntR2 = hunterRange * hunterRange;
            for (int i = AmbientHunters.Count - 1; i >= 0; i--)
            {
                Transform t = AmbientHunters[i];
                if (t == null) { AmbientHunters.RemoveAt(i); continue; }
                if (t == self) continue;
                float d2 = (t.position - pos).sqrMagnitude;
                if (d2 < huntR2)
                {
                    float d = Mathf.Sqrt(d2);
                    if (d < threatDistance)
                    {
                        threatDistance = d;
                        threatPos = t.position;
                        found = true;
                    }
                }
            }
        }

        return found;
    }

    /// <summary>Finds the nearest edible prey inside a vertical band and search radius.</summary>
    public static Edible FindNearestPrey(Vector3 pos, float maxRange, float minY, float maxY, Transform ignore = null)
    {
        Edible best = null;
        float bestD2 = maxRange * maxRange;
        for (int i = Prey.Count - 1; i >= 0; i--)
        {
            Edible e = Prey[i];
            if (e == null || e.IsEaten || !e.IsFood || !e.gameObject.activeInHierarchy)
            {
                Prey.RemoveAt(i);
                continue;
            }
            Transform t = e.transform;
            if (t == ignore) continue;
            Vector3 p = t.position;
            if (p.y < minY || p.y > maxY) continue;
            float d2 = (p - pos).sqrMagnitude;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = e;
            }
        }
        return best;
    }

    public static void SpawnMealBurst(Vector3 pos, float scale = 0.7f)
    {
        if (EatBurstPrefab == null) return;
        GameObject fx = Object.Instantiate(EatBurstPrefab, pos, Quaternion.identity);
        fx.transform.localScale *= scale;
        Object.Destroy(fx, 2.2f);
    }
}
