using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The arcade HIGH SCORE board: the top 10 runs (name, carbon stored in the deep, days survived),
/// saved on this computer (PlayerPrefs). Ranked by carbon first, then by days survived.
/// NameEntry adds a run after GAME OVER; the main menu's HIGH SCORE page shows the board.
/// </summary>
public static class HighScoreTable
{
    public const int Size = 10;
    public const int MaxNameLength = 8;
    private const string Key = "SwitchShark.HighScores";

    [Serializable]
    public class Entry
    {
        public string name;
        public float carbon;
        public int days;
    }

    [Serializable]
    private class Saved
    {
        public List<Entry> entries = new List<Entry>();
    }

    private static List<Entry> cache;

    /// <summary>The board, best first.</summary>
    public static IReadOnlyList<Entry> Entries => Load();

    /// <summary>The place (1 = top) this run would take on the board, or 0 if it doesn't make it (or scored nothing).</summary>
    public static int RankFor(float carbon, int days)
    {
        if (carbon <= 0.001f && days <= 0) return 0;
        var run = new Entry { carbon = carbon, days = days };
        int rank = 1;
        foreach (Entry e in Load()) if (Compare(e, run) <= 0) rank++;   // equal scores: the older run stays ahead
        return rank <= Size ? rank : 0;
    }

    /// <summary>Puts a run on the board. Returns its place (1 = top), or 0 if it didn't make it.</summary>
    public static int Add(string name, float carbon, int days)
    {
        int rank = RankFor(carbon, days);
        if (rank == 0) return 0;
        List<Entry> list = Load();
        list.Insert(rank - 1, new Entry { name = name, carbon = carbon, days = days });
        while (list.Count > Size) list.RemoveAt(list.Count - 1);
        PlayerPrefs.SetString(Key, JsonUtility.ToJson(new Saved { entries = list }));
        PlayerPrefs.Save();
        return rank;
    }

    public static void Clear()
    {
        cache = new List<Entry>();
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
    }

    private static List<Entry> Load()
    {
        if (cache != null) return cache;
        cache = new List<Entry>();
        string json = PlayerPrefs.GetString(Key, "");
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                Saved saved = JsonUtility.FromJson<Saved>(json);
                if (saved != null && saved.entries != null) cache = saved.entries;
            }
            catch (ArgumentException) { }   // unreadable: start a new board
        }
        cache.RemoveAll(e => e == null);
        cache.Sort(Compare);
        return cache;
    }

    // Negative = a ranks above b.
    private static int Compare(Entry a, Entry b)
    {
        int byCarbon = b.carbon.CompareTo(a.carbon);
        return byCarbon != 0 ? byCarbon : b.days.CompareTo(a.days);
    }
}
