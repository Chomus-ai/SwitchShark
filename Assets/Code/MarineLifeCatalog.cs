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
        public float size;    // length in lantern-shark lengths
        public float speed;   // cruising speed (units/s)
        public int trophic;   // food-web tier (0 = gentle giant, 2 = small reef, 3 = mid carnivore, 4-5 = big hunter/apex)
        public ActivityCycle cycle;
    }

    private static readonly Dictionary<string, Info> Table = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase)
    {
        // Apex & large twilight sight hunters (DangerSpawner uses their special light-dependent HunterSight).
        { "great white shark", H(7f, 3.6f, 5) }, { "tiger shark", H(6f, 3.4f, 5) },
        { "mako shark", H(5f, 4.0f, 4) }, { "swordfish", H(5f, 4.0f, 4) },
        { "marlin", H(5.5f, 4.0f, 4) }, { "sailfish", H(5f, 4.0f, 4) },
        { "tuna", H(4f, 3.9f, 4) }, { "wahoo", H(3.2f, 3.8f, 4) },
        { "barracuda", H(3f, 3.6f, 4) }, { "dorado", H(2.6f, 3.5f, 4) },
        { "amberjack", H(3f, 3.3f, 4) }, { "king fish", H(2.8f, 3.4f, 4) },
        { "leervis", H(2.8f, 3.3f, 4) },

        // Open-water filter giants (constant/plankton-driven), diurnal sea turtles & rays, crepuscular hunters.
        { "whale shark", O(9f, 1.6f, 0, ActivityCycle.Constant) },
        { "basking shark", O(8f, 1.5f, 0, ActivityCycle.Constant) },
        { "manta ray", O(5f, 1.8f, 0, ActivityCycle.Constant) },
        { "eagle ray", O(3f, 2.0f, 3, ActivityCycle.Diurnal) },
        { "green turtle", O(2.6f, 1.2f, 0, ActivityCycle.Diurnal) },
        { "leatherback", O(4f, 1.5f, 0, ActivityCycle.Diurnal) },
        { "loggerhead", O(2.8f, 1.2f, 0, ActivityCycle.Diurnal) },
        { "olive ridley", O(2.2f, 1.2f, 0, ActivityCycle.Diurnal) },
        { "tarpon", O(3.5f, 2.9f, 3, ActivityCycle.Crepuscular) },
        { "striped bass", O(2f, 2.6f, 3, ActivityCycle.Crepuscular) },

        // Reef fish: diurnal grazers/corallivores, crepuscular ambushers, and nocturnal reef hunters.
        { "blue tang", R(1.1f, 1.5f, 2, ActivityCycle.Diurnal) },
        { "butterfly fish", R(0.95f, 1.3f, 2, ActivityCycle.Diurnal) },
        { "emperor angelfish", R(1.3f, 1.4f, 2, ActivityCycle.Diurnal) },
        { "queen angelfish", R(1.3f, 1.4f, 2, ActivityCycle.Diurnal) },
        { "parrot fish", R(1.6f, 1.6f, 2, ActivityCycle.Diurnal) },
        { "trigger fish", R(1.3f, 1.5f, 2, ActivityCycle.Diurnal) },
        { "bream", R(1.2f, 1.5f, 2, ActivityCycle.Diurnal) },
        { "tripletail", R(1.6f, 1.6f, 2, ActivityCycle.Diurnal) },
        { "humphead wrasse", R(3.2f, 2.2f, 3, ActivityCycle.Diurnal) },
        { "coral grouper", R(1.9f, 1.9f, 3, ActivityCycle.Crepuscular) },
        { "red snapper", R(1.9f, 2.1f, 3, ActivityCycle.Crepuscular) },
        { "steenbras", R(2.2f, 2.0f, 3, ActivityCycle.Crepuscular) },
        { "grouper", R(2.6f, 2.0f, 3, ActivityCycle.Crepuscular) },
        { "lion fish", R(1.2f, 1.3f, 3, ActivityCycle.Nocturnal) },
        { "nurse shark", R(4f, 2.4f, 3, ActivityCycle.Nocturnal) },
    };

    private static Info H(float size, float speed, int trophic) =>
        new Info { role = Role.Hunter, size = size, speed = speed, trophic = trophic, cycle = ActivityCycle.Diurnal };
    private static Info O(float size, float speed, int trophic, ActivityCycle cycle) =>
        new Info { role = Role.OpenWater, size = size, speed = speed, trophic = trophic, cycle = cycle };
    private static Info R(float size, float speed, int trophic, ActivityCycle cycle) =>
        new Info { role = Role.Reef, size = size, speed = speed, trophic = trophic, cycle = cycle };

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
