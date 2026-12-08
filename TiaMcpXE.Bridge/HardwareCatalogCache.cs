// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Disk cache of <c>HardwareCatalog.Find</c> results per TIA Portal version, shared by all workers. The first catalog
    /// search of a TIA instance loads the hardware catalog and took 17 s in the median, every later one 0.8 s (call
    /// transcripts to, 26 instances); the catalog itself only changes when an HSP or GSD is installed.
    /// Only non-empty results are kept, for <see cref="MaxAge"/>; TiaDevice(typeSearch | catalogSearch) with refresh true
    /// bypasses and renews the entry.
    /// </summary>
    internal static class HardwareCatalogCache
    {
        internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

        private const int MaxEntries = 500;
        private static readonly object Gate = new object();

        /// <summary>Folder of the cache files; tests point it elsewhere.</summary>
        internal static string Directory { get; set; } = Path.Combine(TiaMcpUserData.Directory, "cache");

        internal sealed class Entry
        {
            public DateTime SavedUtc { get; set; }

            public string Filter { get; set; }

            public bool Truncated { get; set; }

            public List<HardwareCatalogRow> Rows { get; set; }
        }

        private sealed class CacheFile
        {
            public Dictionary<string, Entry> Entries { get; set; }
        }

        internal static string Key(string query, string compatibleWith, int maxEntries)
        {
            return (query ?? string.Empty).Trim().ToUpperInvariant() + "|" + (compatibleWith ?? string.Empty).Trim() + "|" + maxEntries;
        }

        internal static string FilePath(string versionLabel)
        {
            return Path.Combine(Directory, "hardware-catalog-" + (string.IsNullOrEmpty(versionLabel) ? "unknown" : versionLabel) + ".json");
        }

        /// <summary>A fresh entry for <paramref name="key"/>, or null; <paramref name="problem"/> names a read failure.</summary>
        internal static Entry TryGet(string versionLabel, string key, DateTime utcNow, out string problem)
        {
            problem = null;
            if (string.IsNullOrEmpty(versionLabel))
            {
                return null;
            }

            lock (Gate)
            {
                var file = Load(versionLabel, out problem);
                if (file.Entries.TryGetValue(key, out var entry)
                    && entry?.Rows != null
                    && entry.Rows.Count > 0
                    && utcNow - entry.SavedUtc <= MaxAge
                    && entry.SavedUtc <= utcNow.AddMinutes(5))
                {
                    return entry;
                }

                return null;
            }
        }

        /// <summary>Stores a non-empty result; returns a problem text when the file could not be written, else null.</summary>
        internal static string Put(string versionLabel, string key, Entry entry, DateTime utcNow)
        {
            if (string.IsNullOrEmpty(versionLabel) || entry?.Rows == null || entry.Rows.Count == 0)
            {
                return null;
            }

            lock (Gate)
            {
                var file = Load(versionLabel, out _);
                file.Entries[key] = entry;
                var stale = new List<string>();
                foreach (var pair in file.Entries)
                {
                    if (pair.Value == null || utcNow - pair.Value.SavedUtc > MaxAge)
                    {
                        stale.Add(pair.Key);
                    }
                }

                stale.ForEach(k => file.Entries.Remove(k));
                if (file.Entries.Count > MaxEntries)
                {
                    var oldest = new List<KeyValuePair<string, Entry>>(file.Entries);
                    oldest.Sort((a, b) => a.Value.SavedUtc.CompareTo(b.Value.SavedUtc));
                    for (var i = 0; i < oldest.Count - MaxEntries; i++)
                    {
                        file.Entries.Remove(oldest[i].Key);
                    }
                }

                var path = FilePath(versionLabel);
                var temp = path + "." + Process.GetCurrentProcess().Id + ".tmp";
                try
                {
                    System.IO.Directory.CreateDirectory(Directory);
                    File.WriteAllText(temp, JsonSerializer.Serialize(file));
                    if (File.Exists(path))
                    {
                        File.Replace(temp, path, null);
                    }
                    else
                    {
                        File.Move(temp, path);
                    }

                    return null;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    TryDelete(temp);
                    return "Catalog cache " + path + " not written: " + ex.Message;
                }
            }
        }

        private static CacheFile Load(string versionLabel, out string problem)
        {
            problem = null;
            var path = FilePath(versionLabel);
            try
            {
                if (File.Exists(path))
                {
                    var file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path));
                    if (file?.Entries != null)
                    {
                        return file;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                problem = "Catalog cache " + path + " not read: " + ex.Message;
            }

            return new CacheFile { Entries = new Dictionary<string, Entry>(StringComparer.Ordinal) };
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Trace.TraceWarning("Could not delete " + path + ": " + ex.Message);
            }
        }
    }
}
