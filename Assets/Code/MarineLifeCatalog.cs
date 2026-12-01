using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What each sea animal does in the game, its size compared with the lantern shark,
/// its biologically scaled cruising speed (relative to the lantern shark's 4.5 u/s cruise / 9.0 u/s 2x boost),
/// its food-web trophic level, and its natural day/night circadian alertness cycle:
///   Diurnal     : peak alert & active by day, calm/resting at night (tangs, parrotfish, butterflyfish, sea turtles)
///   Nocturnal   : peak alert & active at night, conserving energy by day (nurse shark, lionfish, DVM prey)
///   Crepuscular : peak hunting alertness at dawn/dusk, active at night, quieter at midday (snapper, grouper, tarpon)
///   Constant    : steady alertness day & night (perpetual midnight zone residents & plankton-following filter giants)
/// </summary>
public static class MarineLifeCatalog
{
    public enum Role { Hunter, OpenWater, Reef }
    public enum ActivityCycle { Constant, Diurnal, Nocturnal, Crepuscular }

    public struct Info
    {
        public Role role;
        public float size;           // length in lantern-shark lengths
        public float speed;          // cruising speed (units/s)
        public int trophic;          // food-web tier (0 = gentle giant, 2 = small reef, 3 = mid carnivore, 4-5 = big hunter/apex)
        public ActivityCycle cycle;
        public float senseRadius;    // 360-deg non-visual feel radius (electroreception / lateral line / antennae; 0 = sight only)
        public float sightHalfAngle; // forward eye FOV half-angle in degrees
        public float sightScale;     // multiplier on species vision distance (heated pelagic eyes = 1.2x, anglerfish = 0.42x)
    }

    private static readonly Dictionary<string, Info> Table = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase)
    {
        // Apex & large twilight hunters:
        //   Sharks (lateral eyes 42-44 deg, strong electroreception + lateral line 11.5-14 u).
        //   Billfish (giant heated eyes 1.2x range, narrow forward 34 deg, bony-fish lateral line 7.2-7.5 u).
        //   Tuna/Wahoo/Barracuda/Dorado/Jacks (keen visual 1.05-1.15x, 36-40 deg, lateral line 5.8-6.8 u).
        { "great white shark", H(7f, 3.6f, 5, 14.0f, 44f, 1.00f) }, { "tiger shark", H(6f, 3.4f, 5, 13.5f, 44f, 0.95f) },
        { "mako shark", H(5f, 4.0f, 4, 11.5f, 42f, 1.08f) }, { "swordfish", H(5f, 4.0f, 4, 7.5f, 34f, 1.22f) },
        { "marlin", H(5.5f, 4.0f, 4, 7.5f, 34f, 1.20f) }, { "sailfish", H(5f, 4.0f, 4, 7.2f, 34f, 1.18f) },
        { "tuna", H(4f, 3.9f, 4, 6.8f, 38f, 1.15f) }, { "wahoo", H(3.2f, 3.8f, 4, 6.2f, 36f, 1.12f) },
        { "barracuda", H(3f, 3.6f, 4, 6.2f, 35f, 1.15f) }, { "dorado", H(2.6f, 3.5f, 4, 5.8f, 40f, 1.10f) },
        { "amberjack", H(3f, 3.3f, 4, 6.2f, 40f, 1.05f) }, { "king fish", H(2.8f, 3.4f, 4, 6.0f, 38f, 1.08f) },
        { "leervis", H(2.8f, 3.3f, 4, 6.0f, 40f, 1.05f) },

        // Open-water filter giants & rays (wide side-set eyes 58-60 deg + elasmobranch 7.5-8.5 u feel),
        // sea turtles (marine reptiles: side-set 55 deg eyes, ZERO 360-deg non-visual feel!),
        // crepuscular coastal hunters (44-46 deg ambush eyes + 5.5-6.0 u lateral line).
        { "whale shark", O(9f, 1.6f, 0, ActivityCycle.Constant, 8.5f, 60f, 0.78f) },
        { "basking shark", O(8f, 1.5f, 0, ActivityCycle.Constant, 8.0f, 60f, 0.75f) },
        { "manta ray", O(5f, 1.8f, 0, ActivityCycle.Constant, 7.5f, 62f, 0.85f) },
        { "eagle ray", O(3f, 2.0f, 3, ActivityCycle.Diurnal, 7.5f, 58f, 0.90f) },
        { "green turtle", O(2.6f, 1.2f, 0, ActivityCycle.Diurnal, 0f, 55f, 0.92f) },
        { "leatherback", O(4f, 1.5f, 0, ActivityCycle.Diurnal, 0f, 55f, 0.90f) },
        { "loggerhead", O(2.8f, 1.2f, 0, ActivityCycle.Diurnal, 0f, 55f, 0.92f) },
        { "olive ridley", O(2.2f, 1.2f, 0, ActivityCycle.Diurnal, 0f, 55f, 0.92f) },
        { "tarpon", O(3.5f, 2.9f, 3, ActivityCycle.Crepuscular, 6.0f, 44f, 1.10f) },
        { "striped bass", O(2f, 2.6f, 3, ActivityCycle.Crepuscular, 5.5f, 46f, 1.05f) },

        // Reef fish:
        //   Diurnal grazers (wide side-set 58-60 deg eyes, sharp daylight 1.05x, short lateral line 2.8-3.2 u),
        //   Crepuscular/nocturnal ambush carnivores (44-48 deg eyes, 1.05x, stronger lateral line 5.0-6.0 u),
        //   Nurse shark (small nocturnal eyes 0.65x / 42 deg + strong 9.0 u feel).
        { "blue tang", R(1.1f, 1.5f, 2, ActivityCycle.Diurnal, 3.0f, 60f, 1.05f) },
        { "butterfly fish", R(0.95f, 1.3f, 2, ActivityCycle.Diurnal, 2.8f, 60f, 1.05f) },
        { "emperor angelfish", R(1.3f, 1.4f, 2, ActivityCycle.Diurnal, 3.0f, 58f, 1.05f) },
        { "queen angelfish", R(1.3f, 1.4f, 2, ActivityCycle.Diurnal, 3.0f, 58f, 1.05f) },
        { "parrot fish", R(1.6f, 1.6f, 2, ActivityCycle.Diurnal, 3.2f, 58f, 1.05f) },
        { "trigger fish", R(1.3f, 1.5f, 2, ActivityCycle.Diurnal, 3.2f, 58f, 1.08f) },
        { "bream", R(1.2f, 1.5f, 2, ActivityCycle.Diurnal, 3.2f, 56f, 1.02f) },
        { "tripletail", R(1.6f, 1.6f, 2, ActivityCycle.Diurnal, 3.2f, 54f, 1.00f) },
        { "humphead wrasse", R(3.2f, 2.2f, 3, ActivityCycle.Diurnal, 5.0f, 50f, 1.05f) },
        { "coral grouper", R(1.9f, 1.9f, 3, ActivityCycle.Crepuscular, 5.5f, 45f, 1.05f) },
        { "red snapper", R(1.9f, 2.1f, 3, ActivityCycle.Crepuscular, 5.5f, 46f, 1.08f) },
        { "steenbras", R(2.2f, 2.0f, 3, ActivityCycle.Crepuscular, 5.0f, 48f, 1.00f) },
        { "grouper", R(2.6f, 2.0f, 3, ActivityCycle.Crepuscular, 6.0f, 44f, 1.05f) },
        { "lion fish", R(1.2f, 1.3f, 3, ActivityCycle.Nocturnal, 5.0f, 44f, 1.00f) },
        { "nurse shark", R(4f, 2.4f, 3, ActivityCycle.Nocturnal, 9.0f, 42f, 0.65f) },
    };

    private static Info H(float size, float speed, int trophic, float senseRadius, float sightHalfAngle, float sightScale) =>
        new Info { role = Role.Hunter, size = size, speed = speed, trophic = trophic, cycle = ActivityCycle.Diurnal, senseRadius = senseRadius, sightHalfAngle = sightHalfAngle, sightScale = sightScale };
    private static Info O(float size, float speed, int trophic, ActivityCycle cycle, float senseRadius, float sightHalfAngle, float sightScale) =>
        new Info { role = Role.OpenWater, size = size, speed = speed, trophic = trophic, cycle = cycle, senseRadius = senseRadius, sightHalfAngle = sightHalfAngle, sightScale = sightScale };
    private static Info R(float size, float speed, int trophic, ActivityCycle cycle, float senseRadius, float sightHalfAngle, float sightScale) =>
        new Info { role = Role.Reef, size = size, speed = speed, trophic = trophic, cycle = cycle, senseRadius = senseRadius, sightHalfAngle = sightHalfAngle, sightScale = sightScale };

    /// <summary>
    /// Biologically grounded senses for any species (both catalog and deep/twilight prefabs):
    ///   - senseRadius    : 360-deg non-visual feel (electroreception / neuromasts / lateral line / antennae; 0 = sight only)
    ///   - sightHalfAngle : forward eye FOV half-angle in degrees
    ///   - sightScale     : multiplier on base vision distance
    /// </summary>
    public static void GetSpeciesSenses(string speciesName, bool isPredator, out float senseRadius, out float sightHalfAngle, out float sightScale)
    {
        if (!string.IsNullOrEmpty(speciesName) && TryGet(speciesName, out Info info))
        {
            senseRadius = info.senseRadius;
            sightHalfAngle = info.sightHalfAngle;
            sightScale = info.sightScale;
            return;
        }

        string s = string.IsNullOrEmpty(speciesName) ? "" : speciesName.ToLowerInvariant();
        if (s.Contains("turtle") || s.Contains("leatherback") || s.Contains("loggerhead") || s.Contains("ridley"))
        { senseRadius = 0f; sightHalfAngle = 55f; sightScale = 0.92f; return; }
        if (s.Contains("jelly"))
        { senseRadius = 0f; sightHalfAngle = 0f; sightScale = 0f; return; }
        if (s.Contains("glass") && s.Contains("squid"))
        { senseRadius = 0.8f; sightHalfAngle = 52f; sightScale = 0.72f; return; }
        if (s.Contains("vampire"))
        { senseRadius = 3.5f; sightHalfAngle = 56f; sightScale = 0.85f; return; }
        if (s.Contains("squid") || s.StartsWith("squ"))
        { senseRadius = 2.0f; sightHalfAngle = 62f; sightScale = 1.10f; return; }
        if (s.Contains("krill") || s.Contains("prawn") || s.Contains("shrimp"))
        { senseRadius = 3.0f; sightHalfAngle = 65f; sightScale = 0.75f; return; }
        if (s.Contains("hatchet"))
        { senseRadius = 4.2f; sightHalfAngle = 54f; sightScale = 1.15f; return; }
        if (s.Contains("lanternfish") || s.Contains("bristlemouth"))
        { senseRadius = 4.2f; sightHalfAngle = 58f; sightScale = 1.10f; return; }
        if (s.Contains("angler"))
        { senseRadius = 12.5f; sightHalfAngle = 28f; sightScale = 0.42f; return; } // tiny abyssal eyes, huge neuromast feel sphere!
        if (s.Contains("shark"))
        { senseRadius = 13.0f; sightHalfAngle = 42f; sightScale = 0.88f; return; } // deep shark: dark eyes + ampullae of Lorenzini
        if (s.Contains("eel"))
        { senseRadius = 7.0f; sightHalfAngle = 36f; sightScale = 0.55f; return; }   // poor eyesight, strong lateral line & smell
        if (s.Contains("barramundi"))
        { senseRadius = 5.5f; sightHalfAngle = 46f; sightScale = 1.05f; return; }

        senseRadius = isPredator ? 10.5f : 3.2f;
        sightHalfAngle = isPredator ? OceanEcosystem.PredatorSightHalfAngle : OceanEcosystem.FishSightHalfAngle;
        sightScale = 1.0f;
    }

    public static float SpeciesSenseRadius(string speciesName, bool isPredator = false)
    {
        GetSpeciesSenses(speciesName, isPredator, out float sense, out _, out _);
        return sense;
    }

    /// <summary>Biologically scaled cruising speed (u/s) for deep & twilight prey and residents.</summary>
    public static float DeepSpeciesSpeed(string speciesName)
    {
        if (string.IsNullOrEmpty(speciesName)) return 2.0f;
        string s = speciesName.ToLowerInvariant();
        if (s.Contains("krill") || s.Contains("prawn") || s.Contains("shrimp")) return 1.5f;
        if (s.Contains("lanternfish") || s.Contains("bristlemouth") || s.Contains("hatchet")) return 2.1f;
        if (s.Contains("vampire")) return 1.7f;
        if (s.Contains("squid") || s.StartsWith("squ")) return 2.6f;
        if (s.Contains("eel")) return 1.9f;
        if (s.Contains("barramundi")) return 2.4f;
        return 2.0f;
    }

    /// <summary>Natural circadian alertness profile for deep & twilight spawned species.</summary>
    public static ActivityCycle DeepSpeciesCycle(string speciesName, bool isNightMigrantPrey)
    {
        if (string.IsNullOrEmpty(speciesName))
            return isNightMigrantPrey ? ActivityCycle.Nocturnal : ActivityCycle.Constant;
        string s = speciesName.ToLowerInvariant();
        if (s.Contains("vampire") || s.Contains("eel") || s.Contains("angler")) return ActivityCycle.Constant;
        if (s.Contains("barramundi")) return ActivityCycle.Crepuscular;
        return isNightMigrantPrey ? ActivityCycle.Nocturnal : ActivityCycle.Constant;
    }

    /// <summary>Looks an animal up by its prefab (or instance) name.</summary>
    public static bool TryGet(string name, out Info info) => Table.TryGetValue(Clean(name), out info);

    public static bool TryGet(GameObject prefab, out Info info)
    {
        info = default;
        return prefab != null && TryGet(prefab.name, out info);
    }

    public static bool Is(GameObject prefab, Role role) => TryGet(prefab, out Info info) && info.role == role;

    /// <summary>The pack's own scripts (Shoal, attack...) need its demo scene; the game moves the animals itself.</summary>
    public static void RemovePackScripts(GameObject go)
    {
        foreach (MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb != null && mb.GetType().Namespace == "SaltwaterFish") UnityEngine.Object.Destroy(mb);
    }

    private static string Clean(string name) => name.Replace("(Clone)", "").Trim();
}
