using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What each bought sea animal (Saltwater Fish URP Complete Pack, Assets/Saltwater fish/Prefabs) does in
/// the game, and its size compared with the lantern shark. Real sizes are squeezed, because the game's
/// ocean is small, but they keep their order (a great white is bigger than a tuna, and so on).
///   Hunter    : sight hunters that dive into the twilight zone (DangerSpawner): alert by day, poor sight at night.
///   OpenWater : harmless animals cruising the sunlit zone above the lantern shark (SunlitLife).
///   Reef      : fish of the shallow reefs and rocky seabed (SunlitLife).
/// None of them is food: lantern sharks eat small prey (krill, shrimp, lanternfish, small squid).
/// </summary>
public static class MarineLifeCatalog
{
    public enum Role { Hunter, OpenWater, Reef }

    public struct Info
    {
        public Role role;
        public float size;    // length in lantern-shark lengths
        public float speed;   // cruising speed (units/s) for scenery animals
    }

    private static readonly Dictionary<string, Info> Table = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase)
    {
        // Sight hunters of the open ocean that dive into the twilight zone.
        { "swordfish", H(5f) }, { "tuna", H(4f) }, { "marlin", H(5.5f) }, { "sailfish", H(5f) },
        { "mako shark", H(5f) }, { "great white shark", H(7f) }, { "tiger shark", H(6f) },
        { "barracuda", H(3f) }, { "wahoo", H(3.2f) }, { "dorado", H(2.6f) }, { "amberjack", H(3f) },
        { "king fish", H(2.8f) }, { "leervis", H(2.8f) },

        // Harmless giants, turtles and big fish of the sunlit open water.
        { "whale shark", O(9f, 1.2f) }, { "basking shark", O(8f, 1.1f) }, { "manta ray", O(5f, 1.4f) },
        { "eagle ray", O(3f, 1.6f) }, { "green turtle", O(2.6f, 1f) }, { "leatherback", O(4f, 1.1f) },
        { "loggerhead", O(2.8f, 1f) }, { "olive ridley", O(2.2f, 1f) }, { "tarpon", O(3.5f, 2f) },
        { "striped bass", O(2f, 1.8f) },

        // Reef and rocky-seabed fish of the shallows.
        { "blue tang", R(0.7f) }, { "butterfly fish", R(0.5f) }, { "emperor angelfish", R(0.9f) },
        { "queen angelfish", R(0.9f) }, { "lion fish", R(0.8f) }, { "parrot fish", R(1.2f) },
        { "trigger fish", R(0.9f) }, { "humphead wrasse", R(3f) }, { "grouper", R(2.4f) },
        { "coral grouper", R(1.6f) }, { "red snapper", R(1.6f) }, { "steenbras", R(2f) },
        { "bream", R(0.8f) }, { "tripletail", R(1.2f) }, { "nurse shark", R(4f) },
    };

    private static Info H(float size) => new Info { role = Role.Hunter, size = size, speed = 3f };
    private static Info O(float size, float speed) => new Info { role = Role.OpenWater, size = size, speed = speed };
    private static Info R(float size) => new Info { role = Role.Reef, size = size, speed = 0.6f + 0.25f * size };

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
