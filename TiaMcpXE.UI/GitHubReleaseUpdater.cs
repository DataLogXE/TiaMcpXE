// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace TiaMcpXE.UI;

/// <summary>One GitHub release that carries a Velopack feed (releases.win.json).</summary>
internal sealed class GitHubReleaseInfo
{
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    public SemanticVersion Version { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public bool IsPrerelease { get; set; }
    public string Notes { get; set; } = "";
    public string HtmlUrl { get; set; } = "";

    /// <summary>Folder URL of the release assets; Velopack reads releases.win.json and the .nupkg from here.</summary>
    public string FeedBaseUrl { get; set; } = "";

    public string DisplayVersion => "V" + Version;
}

/// <summary>
/// Updates (or downgrades) the installed TiaMcpXE with Velopack from the releases of the GitHub repository
/// (<see cref="RepositoryUrl"/>, from the RepositoryUrl property of TiaMcpXE.UI.csproj). Every release has its own feed,
/// so any listed release can be installed, also an older one.
/// </summary>
internal static class GitHubReleaseUpdater
{
    /// <summary>Name of the Velopack feed asset that marks a release as installable (default channel "win").</summary>
    public const string FeedAssetName = "releases.win.json";

    private static readonly HttpClient Http = CreateHttpClient();

    public static string RepositoryUrl
    {
        get
        {
            var url = typeof(GitHubReleaseUpdater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "RepositoryUrl")?.Value;
            return string.IsNullOrWhiteSpace(url) ? "" : url.Trim().TrimEnd('/');
        }
    }

    /// <summary>The installed Velopack version, or null when TiaMcpXE runs outside a Velopack installation (e.g. from Visual Studio).</summary>
    public static SemanticVersion InstalledVersion
    {
        get
        {
            try
            {
                var manager = new UpdateManager(new SimpleWebSource("https://localhost/"));
                return manager.IsInstalled ? manager.CurrentVersion : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>The version this process reports: the Velopack version when installed, otherwise the assembly version.</summary>
    public static SemanticVersion CurrentVersion
        => InstalledVersion ?? (SemanticVersion.TryParse(AppAssemblyInfo.DisplayVersion, out var v) ? v : null);

    /// <summary>Lists the installable releases, newest first.</summary>
    public static async Task<IReadOnlyList<GitHubReleaseInfo>> ListReleasesAsync(bool includePrereleases, CancellationToken cancellationToken)
    {
        var (owner, repo) = ParseRepository(RepositoryUrl);
        var url = "https://api.github.com/repos/" + owner + "/" + repo + "/releases?per_page=100";
        using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("GitHub answered " + (int)response.StatusCode + " " + response.ReasonPhrase
                + " for " + url + "." + DescribeGitHubError(body));
        }

        var result = new List<GitHubReleaseInfo>();
        using var doc = JsonDocument.Parse(body);
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (GetBool(release, "draft"))
            {
                continue;
            }

            var prerelease = GetBool(release, "prerelease");
            if (prerelease && !includePrereleases)
            {
                continue;
            }

            var feedUrl = FindFeedUrl(release);
            var tag = GetString(release, "tag_name");
            if (feedUrl == null || !TryParseTagVersion(tag, out var version))
            {
                continue;
            }

            result.Add(new GitHubReleaseInfo
            {
                Tag = tag,
                Name = GetString(release, "name"),
                Version = version,
                PublishedAt = DateTimeOffset.TryParse(GetString(release, "published_at"), out var published) ? published : null,
                IsPrerelease = prerelease,
                Notes = GetString(release, "body"),
                HtmlUrl = GetString(release, "html_url"),
                FeedBaseUrl = feedUrl.Substring(0, feedUrl.Length - FeedAssetName.Length),
            });
        }

        return result.OrderByDescending(r => r.Version).ToList();
    }

    /// <summary>
    /// Downloads <paramref name="release"/> and starts the Velopack updater, which waits until this process has exited,
    /// installs the release and starts TiaMcpXE again. Returns false when that version is already installed.
    /// The caller must close the application right after a true result (the updater waits at most 60 seconds).
    /// </summary>
    public static async Task<bool> DownloadAndScheduleInstallAsync(GitHubReleaseInfo release, Action<int> progress, CancellationToken cancellationToken)
    {
        var manager = CreateManager(release);
        if (!manager.IsInstalled)
        {
            throw new InvalidOperationException("TiaMcpXE was not installed with the setup, so it cannot update itself.");
        }

        var update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (update == null)
        {
            return false;
        }

        await manager.DownloadUpdatesAsync(update, progress, cancellationToken).ConfigureAwait(false);
        var restartArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
        manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: false, restart: true, restartArgs);
        return true;
    }

    private static UpdateManager CreateManager(GitHubReleaseInfo release)
        => new UpdateManager(new SimpleWebSource(release.FeedBaseUrl), new UpdateOptions { AllowVersionDowngrade = true });

    private static string FindFeedUrl(JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (string.Equals(GetString(asset, "name"), FeedAssetName, StringComparison.OrdinalIgnoreCase))
            {
                var url = GetString(asset, "browser_download_url");
                return url.EndsWith(FeedAssetName, StringComparison.OrdinalIgnoreCase) ? url : null;
            }
        }

        return null;
    }

    internal static bool TryParseTagVersion(string tag, out SemanticVersion version)
    {
        var text = (tag ?? "").Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            text = text.Substring(1);
        }

        return SemanticVersion.TryParse(text, out version);
    }

    internal static (string Owner, string Repo) ParseRepository(string repositoryUrl)
    {
        if (Uri.TryCreate(repositoryUrl, UriKind.Absolute, out var uri)
            && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0)
            {
                var repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1].Substring(0, parts[1].Length - 4) : parts[1];
                return (parts[0], repo);
            }
        }

        throw new InvalidOperationException("No GitHub repository is configured for updates (RepositoryUrl: '" + repositoryUrl + "').");
    }

    private static string DescribeGitHubError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var message = GetString(doc.RootElement, "message");
            return message.Length == 0 ? "" : " " + message;
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static string GetString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static bool GetBool(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TiaMcpXE", AppAssemblyInfo.DisplayVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
