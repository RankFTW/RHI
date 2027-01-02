using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RenoDXCommander.Models;

public sealed record RecommendedMod
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Author { get; init; } = "";
    public string Description { get; init; } = "";
    public string Url { get; init; } = "";
    public string Source { get; init; } = "Manual";
    public string Repository { get; init; } = "";
    public string AssetPattern { get; init; } = "*.zip";
    public string InstallBase { get; init; } = "SelectedFolder";
    public string InstallPath { get; init; } = ".";
    public string ArchiveRoot { get; init; } = "";
    public string Warning { get; init; } = "";
    public string Instructions { get; init; } = "";
    public string Version { get; init; } = "";
    public string DownloadUrl { get; init; } = "";

    public static bool IsHttps(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo.Length == 0 && uri.Host.Length != 0;

    public static bool SafeRelative(string path) =>
        path.Replace('/', '\\').Split('\\').All(part =>
            !string.IsNullOrWhiteSpace(part) && !part.EndsWith('.') && !part.EndsWith(' ') &&
            part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            !Regex.IsMatch(part, @"^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase));

    public string? Validate()
    {
        if (new[] { Id, Name, Author, Description, Url, Source, Repository, AssetPattern,
                    InstallBase, InstallPath, ArchiveRoot, Warning, Instructions, Version, DownloadUrl }.Any(s => s == null))
            return "Use empty strings instead of null.";
        if (!Regex.IsMatch(Id, @"\A[a-zA-Z0-9][a-zA-Z0-9_-]{0,79}\z") || string.IsNullOrWhiteSpace(Name))
            return "Enter a name and a stable ID using letters, numbers, hyphens or underscores.";
        if (!IsHttps(Url) || (DownloadUrl.Length > 0 && !IsHttps(DownloadUrl)))
            return "Enter an HTTPS homepage and use HTTPS for downloads.";
        if (Source is not ("Manual" or "Direct" or "GitHub" or "GitHubNightly" or "Nexus")) return "Unknown download source.";
        if (Source == "Manual") return null;
        if (Source == "Nexus")
        {
            var page = new Uri(Url);
            if (page.IdnHost is not ("www.nexusmods.com" or "nexusmods.com") || !page.IsDefaultPort ||
                !Regex.IsMatch(page.AbsolutePath, @"\A/[a-zA-Z0-9_-]+/mods/[1-9][0-9]*/?\z") ||
                !int.TryParse(page.AbsolutePath.TrimEnd('/').Split('/').Last(), out _))
                return "Enter a Nexus Mods page such as https://www.nexusmods.com/atomfall/mods/15.";
        }
        if (Source == "Direct" && !IsHttps(DownloadUrl)) return "Enter a direct ZIP download URL.";
        if (InstallBase is not ("SelectedFolder" or "GameRoot")) return "Unknown installation base.";
        if (Source is ("GitHub" or "GitHubNightly") && (!Regex.IsMatch(Repository, @"\A[\w-]+/[\w-][\w.-]*\z") ||
            !AssetPattern.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            return "Enter owner/repository and a ZIP asset pattern.";
        if ((InstallPath is not ("" or ".") && !SafeRelative(InstallPath)) ||
            (ArchiveRoot is not ("" or ".") && !SafeRelative(ArchiveRoot)))
            return "Use relative folders without trailing slashes or parent segments.";
        return null;
    }
}
