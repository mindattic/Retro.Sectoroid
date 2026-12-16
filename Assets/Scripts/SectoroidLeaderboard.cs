using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Sectoroid
{
    /// <summary>The top five runs (initials, score, stage reached), kept as JSON in persistentDataPath.</summary>
    public sealed class SectoroidLeaderboard
    {
        public const int Size = 5;

        [Serializable]
        public sealed class Entry
        {
            public string initials = "AAA";
            public int score;
            public int stage = 1;
        }

        [Serializable]
        sealed class Data
        {
            public List<Entry> entries = new List<Entry>();
        }

        readonly string path;
        Data data = new Data();

        public IReadOnlyList<Entry> Entries => data.entries;
        public int Best => data.entries.Count > 0 ? data.entries[0].score : 0;

        /// <param name="fileName">The self-test passes its own file so it never touches real scores.</param>
        public SectoroidLeaderboard(string fileName = "sectoroid_highscores.json")
        {
            path = Path.Combine(Application.persistentDataPath, fileName);
            Load();
        }

        void Load()
        {
            try
            {
                if (File.Exists(path)) data = JsonUtility.FromJson<Data>(File.ReadAllText(path)) ?? new Data();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Sectoroid] could not read high scores: " + e.Message);
                data = new Data();
            }
            data.entries ??= new List<Entry>();
            Sort();
        }

        void Save()
        {
            try
            {
                File.WriteAllText(path, JsonUtility.ToJson(data, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Sectoroid] could not save high scores: " + e.Message);
            }
        }

        void Sort()
        {
            data.entries.Sort((a, b) => b.score != a.score ? b.score.CompareTo(a.score) : b.stage.CompareTo(a.stage));
            if (data.entries.Count > Size) data.entries.RemoveRange(Size, data.entries.Count - Size);
        }

        public bool Qualifies(int score) => score > 0 && (data.entries.Count < Size || score > data.entries[data.entries.Count - 1].score);

        /// <summary>Adds a run and returns its rank (0-based), or -1 if it didn't make the table.</summary>
        public int Add(string initials, int score, int stage)
        {
            if (!Qualifies(score)) return -1;
            var e = new Entry { initials = initials, score = score, stage = stage };
            data.entries.Add(e);
            Sort();
            Save();
            return data.entries.IndexOf(e);
        }
    }
}
