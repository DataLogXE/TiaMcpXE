// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using OpenPEData;
using OpenPEData.Projects.Tia;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// The projects a reader process has open. In the one-call mode every project is closed after its call; in the serve
/// mode (<see cref="Program"/> --serve) up to <see cref="MaxProjects"/> stay open, so the next call on the same,
/// unchanged project answers without loading it again (OpenPEData keeps its computed results per instance). A project
/// counts as unchanged while the size and write time of its files (PEData.plf, PEData.idx, XRef.db; the archive file)
/// stay the same; TIA Portal changes them with every save.
/// </summary>
internal static class ProjectCache
{
    public const int MaxProjects = 2;

    private static readonly List<Entry> Open = new List<Entry>();

    /// <summary>True in the serve mode: projects stay open between calls.</summary>
    public static bool Enabled { get; set; }

    /// <summary>Whether the last <see cref="Acquire"/> of this call found the project open (reported as reader.cached).</summary>
    public static bool? LastCached { get; private set; }

    public static void ResetCallState()
    {
        LastCached = null;
    }

    /// <summary>The project for one call; dispose the lease after the call (closes it unless it is cached).</summary>
    public static Lease Acquire(string path, OpenOptions options, CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            LastCached = false;
            return new Lease(TiaProject.Open(path, options, cancellationToken), owned: true);
        }

        var key = Key(path, options);
        var stamp = Stamp(path);
        var entry = Open.FirstOrDefault(e => e.Key == key);
        if (entry != null && entry.Stamp == stamp)
        {
            entry.LastUse = DateTime.UtcNow;
            LastCached = LastCached ?? true;
            return new Lease(entry.Project, owned: false);
        }

        if (entry != null)
        {
            Open.Remove(entry);
            entry.Project.Dispose();
        }

        while (Open.Count >= MaxProjects)
        {
            var oldest = Open.OrderBy(e => e.LastUse).First();
            Open.Remove(oldest);
            oldest.Project.Dispose();
        }

        var project = TiaProject.Open(path, options, cancellationToken);
        Open.Add(new Entry(key, stamp, project));
        LastCached = false;
        return new Lease(project, owned: false);
    }

    /// <summary>Closes every cached project (end of the serve mode, or after a failed call).</summary>
    public static void Clear()
    {
        foreach (var entry in Open)
        {
            entry.Project.Dispose();
        }

        Open.Clear();
    }

    private static string Key(string path, OpenOptions options)
    {
        return Path.GetFullPath(path).TrimEnd('\\', '/').ToUpperInvariant() + "|" + options.AllowUnknownVersion;
    }

    /// <summary>
    /// The folder with System\PEData.plf. The folder of a multiuser session (with its .alsNN file) has none itself: the
    /// reader then reads the local session in its subfolder LS, so the stamp must follow that copy.
    /// </summary>
    private static string DataFolder(string folder)
    {
        var session = Path.Combine(folder, "LS");
        return !File.Exists(Path.Combine(folder, "System", "PEData.plf")) && File.Exists(Path.Combine(session, "System", "PEData.plf"))
            ? session
            : folder;
    }

    /// <summary>Size and write time of the files TIA Portal writes on save; "missing" for files that are not there.</summary>
    internal static string Stamp(string path)
    {
        var full = Path.GetFullPath(path);
        var files = new List<string>();
        if (File.Exists(full) && Path.GetExtension(full).StartsWith(".z", StringComparison.OrdinalIgnoreCase))
        {
            files.Add(full);
        }
        else
        {
            var folder = DataFolder(Directory.Exists(full) ? full : Path.GetDirectoryName(full) ?? full);
            files.Add(Path.Combine(folder, "System", "PEData.plf"));
            files.Add(Path.Combine(folder, "System", "PEData.idx"));
            files.Add(Path.Combine(folder, "XRef", "XRef.db"));
        }

        return string.Join("|", files.Select(f =>
        {
            var info = new FileInfo(f);
            return info.Exists
                ? info.Length.ToString(CultureInfo.InvariantCulture) + "@" + info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                : "missing";
        }));
    }

    private sealed class Entry
    {
        public Entry(string key, string stamp, TiaProject project)
        {
            Key = key;
            Stamp = stamp;
            Project = project;
            LastUse = DateTime.UtcNow;
        }

        public string Key { get; }

        public string Stamp { get; }

        public TiaProject Project { get; }

        public DateTime LastUse { get; set; }
    }

    /// <summary>A project for the duration of one call.</summary>
    internal sealed class Lease : IDisposable
    {
        private readonly bool _owned;

        public Lease(TiaProject project, bool owned)
        {
            Project = project;
            _owned = owned;
        }

        public TiaProject Project { get; }

        public void Dispose()
        {
            if (_owned)
            {
                Project.Dispose();
            }
        }
    }
}
