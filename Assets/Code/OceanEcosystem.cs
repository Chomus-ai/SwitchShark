using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lightweight shared food-web registry connecting the player lantern shark, predators,
/// ambient hunters, and edible prey so creatures can evade threats and hunt each other
/// with minimal CPU overhead.
/// </summary>
public static class OceanEcosystem
{
    /// <summary>True on Main Menu / Intro / Game Over: creatures pre-load cleanly in place and start moving when gameplay begins.</summary>
    public static bool WorldFrozen { get; set; } = true;

    /// <summary>0 = pitch night, ~0.5 = dawn/dusk twilight, 1 = full daylight (synced from GameManager).</summary>
    public static float Daylight { get; set; }

    /// <summary>
    /// Returns a creature's natural alertness multiplier (0.45 .. 1.15) for the current time of day:
    ///   Diurnal     : 1.00 by day -> 0.45 resting at night
    ///   Nocturnal   : 1.00 active at night -> 0.62 conserving energy by day
    ///   Crepuscular : 1.12 peak at dawn/dusk, 0.90 at night, 0.65 at midday
    ///   Constant    : 1.00 day &amp; night (deep sea &amp; plankton-driven giants)
    /// </summary>
    public static float AlertnessFor(MarineLifeCatalog.ActivityCycle cycle)
    {
        float d = Mathf.Clamp01(Daylight);
        switch (cycle)
        {
            case MarineLifeCatalog.ActivityCycle.Diurnal:
                return Mathf.Lerp(0.45f, 1.0f, d);
            case MarineLifeCatalog.ActivityCycle.Nocturnal:
                return Mathf.Lerp(1.0f, 0.62f, d);
            case MarineLifeCatalog.ActivityCycle.Crepuscular:
                float twilight = 1f - Mathf.Abs(d * 2f - 1f); // 0 at midnight/noon, 1 at dawn/dusk
                return Mathf.Lerp(0.90f, 0.65f, d) + 0.34f * twilight;
            default:
                return 1.0f;
        }
    }

    public static Transform Player { get; set; }
    public static GameObject EatBurstPrefab { get; set; }

    public struct SolidBody
    {
        public Transform t;
        public float radius;
        public float halfLength;
    }

    public static readonly List<Transform> Predators = new List<Transform>(24);
    public static readonly List<Transform> AmbientHunters = new List<Transform>(128);
    public static readonly List<Edible> Prey = new List<Edible>(1600);
    public static readonly List<SolidBody> SolidBodies = new List<SolidBody>(640);

    public static void RegisterSolidBody(Transform t, float bodyLength, bool wideBody = false)
    {
        if (t == null) return;
        float len = Mathf.Max(0.4f, bodyLength);
        float radius = wideBody ? Mathf.Clamp(len * 0.28f, 0.35f, 2.2f) : Mathf.Clamp(len * 0.19f, 0.3f, 1.7f);
        float halfLen = Mathf.Max(0f, len * (wideBody ? 0.22f : 0.34f));
        for (int i = 0; i < SolidBodies.Count; i++)
        {
            if (SolidBodies[i].t == t)
            {
                SolidBodies[i] = new SolidBody { t = t, radius = radius, halfLength = halfLen };
                return;
            }
        }
        SolidBodies.Add(new SolidBody { t = t, radius = radius, halfLength = halfLen });
    }

    public static void UnregisterSolidBody(Transform t)
    {
        if (t == null) return;
        for (int i = SolidBodies.Count - 1; i >= 0; i--)
        {
            if (SolidBodies[i].t == t || SolidBodies[i].t == null)
                SolidBodies.RemoveAt(i);
        }
    }

    /// <summary>
    /// Smoothly pushes a moving swimmer out of solid sea creatures (sea turtles, whale sharks,
    /// manta rays, reef fish, deep residents, predators) using oriented capsule bounds so you
    /// slide realistically around them instead of clipping through.
    /// </summary>
    public static Vector3 ResolveSolidCollisions(Vector3 pos, float moverRadius, Transform self)
    {
        if (SolidBodies.Count == 0) return pos;
        for (int pass = 0; pass < 2; pass++)
        {
            bool pushed = false;
            for (int i = SolidBodies.Count - 1; i >= 0; i--)
            {
                SolidBody b = SolidBodies[i];
                if (b.t == null) { SolidBodies.RemoveAt(i); continue; }
                if (b.t == self || !b.t.gameObject.activeInHierarchy) continue;

                float broad = b.radius + b.halfLength + moverRadius;
                Vector3 c = b.t.position;
                Vector3 toMover = pos - c;
                if (toMover.sqrMagnitude >= broad * broad) continue;

                Vector3 axis = b.t.forward;
                float proj = Mathf.Clamp(Vector3.Dot(toMover, axis), -b.halfLength, b.halfLength);
                Vector3 closest = c + axis * proj;
                Vector3 delta = pos - closest;
                float minDist = b.radius + moverRadius;
                float d2 = delta.sqrMagnitude;
                if (d2 < minDist * minDist)
                {
                    Vector3 normal = d2 > 1e-6f ? delta / Mathf.Sqrt(d2) : Vector3.up;
                    pos = closest + normal * minDist;
                    pushed = true;
                }
            }
            if (!pushed) break;
        }
        return pos;
    }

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
        SolidBodies.Clear();
    }

    /// <summary>Half-angle (degrees) of prey &amp; reef fish forward sight cone (~104 deg total, side-set eyes).</summary>
    public const float FishSightHalfAngle = 52f;
    /// <summary>Half-angle (degrees) of predator &amp; hunter forward sight cone (~70 deg total, focused hunting vision).</summary>
    public const float PredatorSightHalfAngle = 35f;

    /// <summary>
    /// True when targetPos lies inside the viewer's forward vision cone within maxRange,
    /// or within closeSenseRadius (short lateral-line / bump awareness).
    /// </summary>
    public static bool CanSeeTarget(Vector3 viewerPos, Vector3 viewerForward, Vector3 targetPos,
                                    float maxRange, float cosHalfAngle, float closeSenseRadius = 3.2f)
    {
        Vector3 toTarget = targetPos - viewerPos;
        float d2 = toTarget.sqrMagnitude;
        float reach = Mathf.Max(maxRange, closeSenseRadius);
        if (d2 > reach * reach) return false;
        if ((closeSenseRadius > 0f && d2 <= closeSenseRadius * closeSenseRadius) || cosHalfAngle <= -0.99f) return true;
        if (d2 > maxRange * maxRange) return false;
        float fwdSqr = viewerForward.sqrMagnitude;
        if (fwdSqr < 1e-5f) return true;
        return Vector3.Dot(viewerForward / Mathf.Sqrt(fwdSqr), toTarget / Mathf.Sqrt(d2)) >= cosHalfAngle;
    }

    public static bool IsNearPlayer(Vector3 pos, float maxDistance)
    {
        if (Player == null) return false;
        return (pos - Player.position).sqrMagnitude <= maxDistance * maxDistance;
    }

    /// <summary>
    /// Computes a combined repulsion direction away from all visible nearby threats (inside the creature's
    /// forward vision cone or close lateral-line sense) so fish dart cleanly out of danger.
    /// </summary>
    public static bool TryComputeRepulsion(Vector3 pos, Transform self, bool fearPlayer, bool fearAmbientHunters,
                                           float playerRange, float predatorRange, float hunterRange,
                                           out Vector3 fleeDirection,
                                           Vector3 viewerForward = default, float cosHalfAngle = -1f, float closeSenseRadius = 3.0f)
    {
        Vector3 sum = Vector3.zero;
        int hits = 0;
        bool useCone = cosHalfAngle > -0.99f && viewerForward.sqrMagnitude > 1e-4f;
        Vector3 fwd = useCone ? viewerForward.normalized : Vector3.forward;

        if (fearPlayer && Player != null && Player != self)
        {
            Vector3 away = pos - Player.position;
            float d2 = away.sqrMagnitude;
            if (d2 < playerRange * playerRange && d2 > 1e-5f)
            {
                float d = Mathf.Sqrt(d2);
                if (!useCone || (closeSenseRadius > 0f && d <= closeSenseRadius) || Vector3.Dot(fwd, -away / d) >= cosHalfAngle)
                {
                    sum += (away / d) * (1.25f * (1f - d / playerRange) + 0.35f);
                    hits++;
                }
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
                if (!useCone || (closeSenseRadius > 0f && d <= closeSenseRadius) || Vector3.Dot(fwd, -away / d) >= cosHalfAngle)
                {
                    sum += (away / d) * (1.4f * (1f - d / predatorRange) + 0.4f);
                    hits++;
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
                Vector3 away = pos - t.position;
                float d2 = away.sqrMagnitude;
                if (d2 < huntR2 && d2 > 1e-5f)
                {
                    float d = Mathf.Sqrt(d2);
                    if (!useCone || (closeSenseRadius > 0f && d <= closeSenseRadius) || Vector3.Dot(fwd, -away / d) >= cosHalfAngle)
                    {
                        sum += (away / d) * (1.0f * (1f - d / hunterRange) + 0.25f);
                        hits++;
                    }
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
    /// Finds the closest visible threat to a creature (predators, optionally the player lantern shark,
    /// and optionally mid-size ambient hunters) inside its forward sight cone or close sense radius.
    /// </summary>
    public static bool TryFindNearestThreat(Vector3 pos, Transform self, bool fearPlayer, bool fearAmbientHunters,
                                            float playerRange, float predatorRange, float hunterRange,
                                            out Vector3 threatPos, out float threatDistance,
                                            Vector3 viewerForward = default, float cosHalfAngle = -1f, float closeSenseRadius = 3.2f)
    {
        threatPos = Vector3.zero;
        threatDistance = float.MaxValue;
        bool found = false;
        bool useCone = cosHalfAngle > -0.99f && viewerForward.sqrMagnitude > 1e-4f;
        Vector3 fwd = useCone ? viewerForward.normalized : Vector3.forward;

        if (fearPlayer && Player != null && Player != self)
        {
            Vector3 toTarget = Player.position - pos;
            float d2 = toTarget.sqrMagnitude;
            if (d2 < playerRange * playerRange)
            {
                float d = Mathf.Sqrt(d2);
                if (!useCone || (closeSenseRadius > 0f && d <= closeSenseRadius) || (d > 1e-4f && Vector3.Dot(fwd, toTarget / d) >= cosHalfAngle))
                {
                    threatDistance = d;
                    threatPos = Player.position;
                    found = true;
                }
            }
        }

        float predR2 = predatorRange * predatorRange;
        for (int i = Predators.Count - 1; i >= 0; i--)
        {
            Transform t = Predators[i];
            if (t == null) { Predators.RemoveAt(i); continue; }
            if (t == self) continue;
            Vector3 toTarget = t.position - pos;
            float d2 = toTarget.sqrMagnitude;
            if (d2 < predR2)
            {
                float d = Mathf.Sqrt(d2);
                if (d < threatDistance && (!useCone || (closeSenseRadius > 0f && d <= closeSenseRadius) || (d > 1e-4f && Vector3.Dot(fwd, toTarget / d) >= cosHalfAngle)))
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
                Vector3 toTarget = t.position - pos;
                float d2 = toTarget.sqrMagnitude;
                if (d2 < huntR2)
                {
                    float d = Mathf.Sqrt(d2);
                    if (d < threatDistance && (!useCone || (closeSenseRadius > 0f && d <= closeSenseRadius) || (d > 1e-4f && Vector3.Dot(fwd, toTarget / d) >= cosHalfAngle)))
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

    /// <summary>Finds the nearest visible edible prey inside a vertical band, search radius, and optional forward sight cone.</summary>
    public static Edible FindNearestPrey(Vector3 pos, float maxRange, float minY, float maxY, Transform ignore = null,
                                         Vector3 viewerForward = default, float cosHalfAngle = -1f, float closeSenseRadius = 2.8f)
    {
        Edible best = null;
        float bestD2 = maxRange * maxRange;
        bool useCone = cosHalfAngle > -0.99f && viewerForward.sqrMagnitude > 1e-4f;
        Vector3 fwd = useCone ? viewerForward.normalized : Vector3.forward;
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
            Vector3 toTarget = p - pos;
            float d2 = toTarget.sqrMagnitude;
            if (d2 < bestD2)
            {
                if (useCone && (closeSenseRadius <= 0f || d2 > closeSenseRadius * closeSenseRadius))
                {
                    float d = Mathf.Sqrt(d2);
                    if (d > 1e-4f && Vector3.Dot(fwd, toTarget / d) < cosHalfAngle) continue;
                }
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
