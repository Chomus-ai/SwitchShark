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

    public struct SolidBox
    {
        public Transform t;
        public Vector3 halfExtents;
    }

    public struct SolidVerticalCapsule
    {
        public Transform t;
        public float bottomY;
        public float topY;
        public float bottomRadius;
        public float topRadius;
    }

    public struct SolidSphere
    {
        public Transform t;
        public float radius;
    }

    public static readonly List<Transform> Predators = new List<Transform>(24);
    public static readonly List<Transform> AmbientHunters = new List<Transform>(128);
    public static readonly List<Edible> Prey = new List<Edible>(1600);
    public static readonly List<SolidBody> SolidBodies = new List<SolidBody>(640);
    public static readonly List<SolidBox> SolidBoxes = new List<SolidBox>(128);
    public static readonly List<SolidVerticalCapsule> SolidCapsules = new List<SolidVerticalCapsule>(256);
    public static readonly List<SolidSphere> SolidSpheres = new List<SolidSphere>(256);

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

    /// <summary>Registers an exact oriented 3D box (local space, unit-cube compatible using lossyScale or explicit halfExtents).</summary>
    public static void RegisterSolidBox(Transform t, Vector3 halfExtents)
    {
        if (t == null) return;
        for (int i = 0; i < SolidBoxes.Count; i++)
        {
            if (SolidBoxes[i].t == t)
            {
                SolidBoxes[i] = new SolidBox { t = t, halfExtents = halfExtents };
                return;
            }
        }
        SolidBoxes.Add(new SolidBox { t = t, halfExtents = halfExtents });
    }

    /// <summary>Registers an exact tapered capsule along t.up (ideal for rock spires, vent chimneys, barrels, masts).</summary>
    public static void RegisterSolidVerticalCapsule(Transform t, float bottomY, float topY, float bottomRadius, float topRadius)
    {
        if (t == null) return;
        var cap = new SolidVerticalCapsule
        {
            t = t,
            bottomY = bottomY,
            topY = Mathf.Max(bottomY + 0.05f, topY),
            bottomRadius = Mathf.Max(0.15f, bottomRadius),
            topRadius = Mathf.Max(0.15f, topRadius)
        };
        for (int i = 0; i < SolidCapsules.Count; i++)
        {
            if (SolidCapsules[i].t == t) { SolidCapsules[i] = cap; return; }
        }
        SolidCapsules.Add(cap);
    }

    /// <summary>Registers an unclamped world-space solid sphere (ideal for seabed boulders &amp; crater rim rocks).</summary>
    public static void RegisterSolidSphere(Transform t, float radius)
    {
        if (t == null) return;
        float r = Mathf.Max(0.2f, radius);
        for (int i = 0; i < SolidSpheres.Count; i++)
        {
            if (SolidSpheres[i].t == t) { SolidSpheres[i] = new SolidSphere { t = t, radius = r }; return; }
        }
        SolidSpheres.Add(new SolidSphere { t = t, radius = r });
    }

    public static void UnregisterSolidBody(Transform t)
    {
        if (t == null) return;
        for (int i = SolidBodies.Count - 1; i >= 0; i--)
            if (SolidBodies[i].t == t || SolidBodies[i].t == null) SolidBodies.RemoveAt(i);
        for (int i = SolidBoxes.Count - 1; i >= 0; i--)
            if (SolidBoxes[i].t == t || SolidBoxes[i].t == null) SolidBoxes.RemoveAt(i);
        for (int i = SolidCapsules.Count - 1; i >= 0; i--)
            if (SolidCapsules[i].t == t || SolidCapsules[i].t == null) SolidCapsules.RemoveAt(i);
        for (int i = SolidSpheres.Count - 1; i >= 0; i--)
            if (SolidSpheres[i].t == t || SolidSpheres[i].t == null) SolidSpheres.RemoveAt(i);
    }

    /// <summary>
    /// Smoothly pushes a moving swimmer out of solid sea creatures AND solid 3D ocean structures
    /// (shipwrecks, waste drums, basalt spires, cold-seep chimneys, crater rim rocks, mine sinkers)
    /// so swimmers slide realistically around them without ever intersecting inside.
    /// </summary>
    public static Vector3 ResolveSolidCollisions(Vector3 pos, float moverRadius, Transform self)
    {
        if (SolidBodies.Count == 0 && SolidBoxes.Count == 0 && SolidCapsules.Count == 0 && SolidSpheres.Count == 0)
            return pos;

        for (int pass = 0; pass < 3; pass++)
        {
            bool pushed = false;

            // 1. Living sea creatures (oriented horizontal capsules)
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

            // 2. Oriented 3D boxes (shipwreck hull/bridge/stern, mine sinker blocks)
            for (int i = SolidBoxes.Count - 1; i >= 0; i--)
            {
                SolidBox box = SolidBoxes[i];
                if (box.t == null) { SolidBoxes.RemoveAt(i); continue; }
                if (box.t == self || !box.t.gameObject.activeInHierarchy) continue;

                Vector3 c = box.t.position;
                Vector3 h = box.halfExtents;
                float broad = h.magnitude + moverRadius + 0.5f;
                if ((pos - c).sqrMagnitude >= broad * broad) continue;

                Quaternion invRot = Quaternion.Inverse(box.t.rotation);
                Vector3 local = invRot * (pos - c);
                Vector3 clamped = new Vector3(
                    Mathf.Clamp(local.x, -h.x, h.x),
                    Mathf.Clamp(local.y, -h.y, h.y),
                    Mathf.Clamp(local.z, -h.z, h.z));

                Vector3 diff = local - clamped;
                float d2 = diff.sqrMagnitude;
                if (d2 < moverRadius * moverRadius)
                {
                    Vector3 resolvedLocal;
                    if (d2 > 1e-6f)
                    {
                        resolvedLocal = clamped + diff / Mathf.Sqrt(d2) * moverRadius;
                    }
                    else
                    {
                        // Mover center is strictly inside the box: push cleanly out the nearest face!
                        float dx = h.x - Mathf.Abs(local.x);
                        float dy = h.y - Mathf.Abs(local.y);
                        float dz = h.z - Mathf.Abs(local.z);
                        resolvedLocal = local;
                        if (dx <= dy && dx <= dz) resolvedLocal.x = (local.x >= 0f ? 1f : -1f) * (h.x + moverRadius);
                        else if (dy <= dx && dy <= dz) resolvedLocal.y = (local.y >= 0f ? 1f : -1f) * (h.y + moverRadius);
                        else resolvedLocal.z = (local.z >= 0f ? 1f : -1f) * (h.z + moverRadius);
                    }
                    pos = c + box.t.rotation * resolvedLocal;
                    pushed = true;
                }
            }

            // 3. Tapered vertical capsules (basalt spires, cold-seep chimneys, waste drums, smokestacks, masts)
            for (int i = SolidCapsules.Count - 1; i >= 0; i--)
            {
                SolidVerticalCapsule cap = SolidCapsules[i];
                if (cap.t == null) { SolidCapsules.RemoveAt(i); continue; }
                if (cap.t == self || !cap.t.gameObject.activeInHierarchy) continue;

                Vector3 up = cap.t.up;
                Vector3 a = cap.t.position + up * cap.bottomY;
                Vector3 bPos = cap.t.position + up * cap.topY;
                Vector3 mid = (a + bPos) * 0.5f;
                float halfH = (cap.topY - cap.bottomY) * 0.5f;
                float maxR = Mathf.Max(cap.bottomRadius, cap.topRadius);
                float broad = halfH + maxR + moverRadius;
                if ((pos - mid).sqrMagnitude >= broad * broad) continue;

                Vector3 ab = bPos - a;
                float abSqr = ab.sqrMagnitude;
                float tProj = abSqr > 1e-5f ? Mathf.Clamp01(Vector3.Dot(pos - a, ab) / abSqr) : 0f;
                Vector3 closest = a + ab * tProj;
                float radAtT = Mathf.Lerp(cap.bottomRadius, cap.topRadius, tProj);
                float minDist = radAtT + moverRadius;
                Vector3 delta = pos - closest;
                float d2 = delta.sqrMagnitude;
                if (d2 < minDist * minDist)
                {
                    Vector3 normal = d2 > 1e-6f ? delta / Mathf.Sqrt(d2) : Vector3.up;
                    pos = closest + normal * minDist;
                    pushed = true;
                }
            }

            // 4. Unclamped solid spheres (brine crater rim boulders)
            for (int i = SolidSpheres.Count - 1; i >= 0; i--)
            {
                SolidSphere s = SolidSpheres[i];
                if (s.t == null) { SolidSpheres.RemoveAt(i); continue; }
                if (s.t == self || !s.t.gameObject.activeInHierarchy) continue;

                Vector3 c = s.t.position;
                float minDist = s.radius + moverRadius;
                Vector3 delta = pos - c;
                float d2 = delta.sqrMagnitude;
                if (d2 < minDist * minDist)
                {
                    Vector3 normal = d2 > 1e-6f ? delta / Mathf.Sqrt(d2) : Vector3.up;
                    pos = c + normal * minDist;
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

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticRegistries()
    {
        ClearAll();
        Player = null;
        WorldFrozen = false;
        Daylight = 0f;
    }

    public static void ClearAll()
    {
        Predators.Clear();
        AmbientHunters.Clear();
        Prey.Clear();
        SolidBodies.Clear();
        SolidBoxes.Clear();
        SolidCapsules.Clear();
        SolidSpheres.Clear();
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
