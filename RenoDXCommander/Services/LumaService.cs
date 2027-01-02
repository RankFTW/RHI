using System.IO.Compression;
using System.Text.Json;
using HtmlAgilityPack;
using RenoDXCommander.Models;
using RenoDXCommander;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>
/// Fetches the Luma Framework wiki, parses the Completed Mods table,
/// fetches per-game feature notes, and handles install/uninstall of Luma zips.
/// Tracks installed files so they can be cleanly removed when toggling out of Luma mode.
/// </summary>
public class LumaService : ILumaService
{
    private const string WikiUrl = "https://github.com/Filoppi/Luma-Framework/wiki";

    private static readonly string DbPath = RhiPaths.Combine("luma_installed.json");

    private readonly HttpClient _http;
    private readonly IGitHubReleaseClient _releases;
    private readonly ShaderPackService _shaderPackService;
    private readonly IAuxFileService _auxFileService;

    public LumaService(HttpClient http, IAuxFileService auxFileService, IGitHubReleaseClient releases)
    {
        _http = http;
        _releases = releases;
        _auxFileService = auxFileService;
        _shaderPackService = new ShaderPackService(http, releases);
    }

    // ── Wiki fetch & parse ────────────────────────────────────────────────────────

    private readonly object _wikiLock = new();
    private readonly object _wikiDocReadLock = new();
    private Task<string>? _wikiHtmlTask;
    private Task<HtmlDocument>? _wikiDocTask;
    private DateTime _wikiHtmlAtUtc;

    // Both wiki readers start together: share one download AND one HtmlDocument parse (10 s TTL).
    private Task<string> GetWikiHtmlAsync()
    {
        lock (_wikiLock)
        {
            if (_wikiHtmlTask != null && !_wikiHtmlTask.IsFaulted && !_wikiHtmlTask.IsCanceled
                && (!_wikiHtmlTask.IsCompleted || DateTime.UtcNow - _wikiHtmlAtUtc < TimeSpan.FromSeconds(10)))
                return _wikiHtmlTask;
            _wikiHtmlAtUtc = DateTime.UtcNow;
            _wikiDocTask = null;
            return _wikiHtmlTask = PageFetch.GetStringAsync(_http, WikiUrl);
        }
    }

    private async Task<HtmlDocument> GetWikiDocAsync()
    {
        Task<HtmlDocument> task;
        lock (_wikiLock)
        {
            if (_wikiDocTask != null && !_wikiDocTask.IsFaulted && !_wikiDocTask.IsCanceled
                && (!_wikiDocTask.IsCompleted || DateTime.UtcNow - _wikiHtmlAtUtc < TimeSpan.FromSeconds(10)))
            {
                task = _wikiDocTask;
            }
            else
            {
                var htmlTask = GetWikiHtmlAsync();
                task = _wikiDocTask = ParseWikiDocAsync(htmlTask);
            }
        }
        return await task.ConfigureAwait(false);
    }

    private static async Task<HtmlDocument> ParseWikiDocAsync(Task<string> htmlTask)
    {
        var html = await htmlTask.ConfigureAwait(false);
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        return doc;
    }

    /// <summary>
    /// Fetches the Luma wiki and returns completed mods with their metadata.
    /// </summary>
    public async Task<List<LumaMod>> FetchCompletedModsAsync(IProgress<string>? progress = null)
    {
        progress?.Report(L("Fetching Luma wiki..."));
        var doc = await GetWikiDocAsync().ConfigureAwait(false);

        var mods = new List<LumaMod>();
        var allAnchors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var modAnchors = new List<string?>(); // parallel to mods — one per mod

        // Find the "Completed Mods" table — it's the first table with 6 columns
        // (Name | Author | Download Link | Status | Special Notes | Features)
        // Serialize DOM traversal across concurrent readers sharing the cached HtmlDocument.
        lock (_wikiDocReadLock)
        {
            var tables = doc.DocumentNode.SelectNodes("//table");
            if (tables == null) return mods;

            HtmlNode? completedTable = null;
            foreach (var table in tables)
            {
                var headerRow = table.SelectSingleNode(".//tr");
                var headerCells = headerRow?.SelectNodes("th|td");
                int colCount = headerCells?.Count ?? 0;
                if (colCount >= 6)
                {
                    // Check if first header says "Name"
                    var firstHeader = Clean(headerCells![0].InnerText);
                    if (firstHeader.Equals("Name", StringComparison.OrdinalIgnoreCase))
                    {
                        completedTable = table;
                        break;
                    }
                }
            }

            if (completedTable == null) return mods;

            var rows = completedTable.SelectNodes(".//tr")?.Skip(1);
            if (rows == null) return mods;

            foreach (var row in rows)
            {
                var cells = row.SelectNodes("td");
                if (cells == null || cells.Count < 4) continue;

                var name = Clean(cells[0].InnerText);
                if (string.IsNullOrWhiteSpace(name)) continue;

                var author = cells.Count > 1 ? Clean(cells[1].InnerText) : "";

                // Download Link cell — extract GitHub URL, Nexus URL, and/or Discord URL
                // Patterns: GitHub only, GitHub + Nexus, Nexus only, Discord only
                string? downloadUrl = null;
                string? nexusUrl = null;
                string? discordUrl = null;
                if (cells.Count > 2)
                {
                    foreach (var a in cells[2].SelectNodes(".//a") ?? Enumerable.Empty<HtmlNode>())
                    {
                        var href = a.GetAttributeValue("href", "").Trim();
                        if (string.IsNullOrEmpty(href) || !href.StartsWith("http")) continue;
                        if (href.Contains("nexusmods.com", StringComparison.OrdinalIgnoreCase))
                            nexusUrl = href;
                        else if (href.Contains("discord.com", StringComparison.OrdinalIgnoreCase)
                              || href.Contains("discord.gg", StringComparison.OrdinalIgnoreCase))
                            discordUrl = href;
                        else if (downloadUrl == null)
                            downloadUrl = href;
                    }
                }

                // Status
                var statusText = cells.Count > 3 ? cells[3].InnerText : "";
                var status = statusText.Contains("🚧") ? "🚧" : "✅";

                // Special Notes — preserve structure
                string specialNotes = "";
                if (cells.Count > 4)
                {
                    var noteCell = cells[4];
                    var noteHtml = noteCell.InnerHtml;
                    noteHtml = System.Text.RegularExpressions.Regex.Replace(noteHtml, "<br\\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    noteHtml = System.Text.RegularExpressions.Regex.Replace(noteHtml, "<li[^>]*>", "\n• ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    var tempDoc = new HtmlDocument();
                    tempDoc.LoadHtml(noteHtml);
                    var raw = HtmlEntity.DeEntitize(tempDoc.DocumentNode.InnerText ?? "").Trim();
                    // Insert newlines before section headers like [General], [DirectX]
                    raw = System.Text.RegularExpressions.Regex.Replace(raw, @"(\S)\[", "$1\n[");
                    // Insert newlines before bullet chars
                    raw = raw.Replace("•", "\n•");
                    // Collapse multiple newlines and trim
                    raw = System.Text.RegularExpressions.Regex.Replace(raw, @"\n{2,}", "\n\n");
                    specialNotes = System.Text.RegularExpressions.Regex.Replace(raw, @"[ \t]+", " ").Trim();
                }

                // Features — look for 📌 link pointing to an anchor
                string? featuresAnchor = null;
                if (cells.Count > 5)
                {
                    foreach (var a in cells[5].SelectNodes(".//a") ?? Enumerable.Empty<HtmlNode>())
                    {
                        var href = a.GetAttributeValue("href", "").Trim();
                        if (href.Contains("#"))
                        {
                            // Extract anchor fragment
                            var hashIdx = href.LastIndexOf('#');
                            featuresAnchor = href[(hashIdx + 1)..];
                            break;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(featuresAnchor))
                    allAnchors.Add(featuresAnchor);

                // Fetch feature notes from the same page if there's an anchor
                // (deferred — will be filled in after all anchors are collected)
                modAnchors.Add(featuresAnchor);

                mods.Add(new LumaMod
                {
                    Name = name,
                    Author = author,
                    DownloadUrl = downloadUrl,
                    NexusUrl = nexusUrl,
                    DiscordUrl = discordUrl,
                    Status = status,
                    SpecialNotes = specialNotes,
                    FeatureNotes = null, // filled in below
                    RequiresDgVoodoo = specialNotes.Contains("dgVoodoo", StringComparison.OrdinalIgnoreCase),
                    DgVoodooVersion  = ExtractDgVoodooVersion(specialNotes),
                });
            }

            // Second pass: extract feature notes now that we know ALL anchor IDs.
            // This lets us stop extraction at the boundary of the next game's section.
            for (int i = 0; i < mods.Count; i++)
            {
                var anchor = modAnchors[i];
                if (!string.IsNullOrEmpty(anchor))
                    mods[i].FeatureNotes = ExtractAnchorSection(doc, anchor, allAnchors);
            }
        }

        progress?.Report(L("Found {0} Luma mods", mods.Count));
        return mods;
    }

    /// <summary>
    /// Fetches and parses the Luma Framework generic Unreal Engine wiki table.
    /// Returns a dictionary keyed by game name (case-insensitive) with per-game metadata:
    /// notes text, Engine.ini keys, HDR flag, UE version, and -dx11 launch arg requirement.
    /// </summary>
    public async Task<Dictionary<string, LumaGenericGameEntry>> FetchGenericUeTableAsync(IProgress<string>? progress = null)
    {
        progress?.Report(L("Fetching Luma UE wiki..."));
        var result = new Dictionary<string, LumaGenericGameEntry>(StringComparer.OrdinalIgnoreCase);

        try
        {
            // The UE table is on the main Luma wiki page (same page and shared parse as completed mods)
            var doc = await GetWikiDocAsync().ConfigureAwait(false);

            // Serialize DOM traversal across concurrent readers sharing the cached HtmlDocument.
            lock (_wikiDocReadLock)
            {
                var tables = doc.DocumentNode.SelectNodes("//table");
                if (tables == null) return result;

                // Find the UE game table — specifically the one with DLSS/FSR and HDR columns
                HtmlNode? gameTable = null;
                foreach (var table in tables)
                {
                    var headerRow = table.SelectSingleNode(".//tr");
                    var headerCells = headerRow?.SelectNodes("th|td");
                    if (headerCells == null || headerCells.Count < 4) continue;
                    var headers = headerCells.Select(h => Clean(h.InnerText).ToLowerInvariant()).ToList();
                    bool hasName = headers.Any(h => h.Contains("name"));
                    bool hasDlss = headers.Any(h => h.Contains("dlss") || h.Contains("fsr"));
                    bool hasHdr  = headers.Any(h => h.Contains("hdr"));
                    bool hasUeVer = headers.Any(h => h.Contains("ue") || h.Contains("version"));
                    if (hasName && hasDlss && hasHdr && hasUeVer)
                    {
                        gameTable = table;
                        break;
                    }
                }

                if (gameTable == null)
                {
                    CrashReporter.Log("[LumaService.FetchGenericUeTableAsync] No suitable table found on UE wiki page");
                    return result;
                }

                var headerRowMain = gameTable.SelectSingleNode(".//tr");
                var headerCellsMain = headerRowMain?.SelectNodes("th|td");
                if (headerCellsMain == null) return result;

                var headerTexts = headerCellsMain.Select(h => Clean(h.InnerText).ToLowerInvariant()).ToList();
                int nameCol    = headerTexts.FindIndex(h => h.Contains("name"));
                int hdrCol     = headerTexts.FindIndex(h => h.Contains("hdr"));
                int dlssCol    = headerTexts.FindIndex(h => h.Contains("dlss") || h.Contains("fsr") || h.Contains("upscal"));
                int notesCol   = headerTexts.FindIndex(h => h.Contains("notes") || h.Contains("note"));
                int ueVerCol   = headerTexts.FindIndex(h => (h.Contains("ue") && h.Contains("version")) || h == "ue version");
                // Fallback: last column is usually UE version
                if (ueVerCol < 0) ueVerCol = headerTexts.Count - 1;
                if (nameCol < 0) nameCol = 0;

                CrashReporter.Log($"[LumaService.FetchGenericUeTableAsync] Table cols: name={nameCol} hdr={hdrCol} dlss={dlssCol} notes={notesCol} ueVer={ueVerCol} headers=[{string.Join("|", headerTexts)}]");

                var rows = gameTable.SelectNodes(".//tr")?.Skip(1);
                if (rows == null) return result;

                foreach (var row in rows)
                {
                    var cells = row.SelectNodes("td");
                    if (cells == null || cells.Count < 2) continue;

                    var name = Clean(cells[nameCol].InnerText);
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    // HDR: check for green checkbox emoji or ✅
                    bool hdrSupported = false;
                    if (hdrCol >= 0 && hdrCol < cells.Count)
                    {
                        var hdrText = cells[hdrCol].InnerText;
                        hdrSupported = hdrText.Contains("✅") || hdrText.Contains("☑")
                            || hdrText.Contains("✓") || hdrText.Contains("🟢");
                    }

                    // DLSS/FSR support
                    bool dlssFsrSupported = false;
                    bool dlssFsrBlocked = false;
                    if (dlssCol >= 0 && dlssCol < cells.Count)
                    {
                        var dlssText = cells[dlssCol].InnerText;
                        dlssFsrSupported = dlssText.Contains("✅") || dlssText.Contains("☑")
                            || dlssText.Contains("✓") || dlssText.Contains("🟢");
                        dlssFsrBlocked = dlssText.Contains("⛔") || dlssText.Contains("🚫");
                    }

                    // Notes: parse text + detect Engine.ini block
                    string? notesText = null;
                    var iniKeys = new List<(string Section, string Key, string Value)>();
                    if (notesCol >= 0 && notesCol < cells.Count)
                    {
                        var notesCell = cells[notesCol];
                        notesText = ParseNotesCell(notesCell, out iniKeys);
                    }

                    // UE version
                    string? ueVersion = null;
                    if (ueVerCol >= 0 && ueVerCol < cells.Count)
                    {
                        ueVersion = Clean(cells[ueVerCol].InnerText);
                        if (string.IsNullOrWhiteSpace(ueVersion)) ueVersion = null;
                    }

                    // Extract launch args from code elements in the notes cell
                    // e.g. <code>-dx11</code>, <code>-nod3d9ex</code>, <code>-oss=Steam -dx11</code>
                    // Only extract args that appear alongside "launch" or "argument" keywords
                    string? launchArgs = null;
                    if (notesCol >= 0 && notesCol < cells.Count && notesText != null)
                    {
                        var notesLower = notesText.ToLowerInvariant();
                        bool hasLaunchKeyword = notesLower.Contains("launch") || notesLower.Contains("argument");
                        if (hasLaunchKeyword)
                        {
                            // Collect all <code> elements that look like launch args (start with -)
                            var codeNodes = cells[notesCol].SelectNodes(".//code");
                            if (codeNodes != null)
                            {
                                var argParts = new List<string>();
                                foreach (var codeNode in codeNodes)
                                {
                                    var codeText = HtmlEntity.DeEntitize(codeNode.InnerText).Trim();
                                    // Skip if it looks like an Engine.ini key (contains = and no spaces before =)
                                    if (codeText.StartsWith('-') || (codeText.Contains(' ') && codeText.TrimStart().StartsWith('-')))
                                        argParts.Add(codeText);
                                }
                                if (argParts.Count > 0)
                                    launchArgs = string.Join(" ", argParts);
                            }
                            // Fallback: regex match -word patterns in the notes text
                            if (launchArgs == null)
                            {
                                var argMatch = System.Text.RegularExpressions.Regex.Match(notesText,
                                    @"(?:launch(?:ing)?\s+using|use|argument)[^\-]*(-[\w=\s-]+?)(?:\.|,|\s+In-game|\s+Recommended|$)",
                                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                                if (argMatch.Success)
                                    launchArgs = argMatch.Groups[1].Value.Trim();
                            }
                        }
                    }

                    result[name] = new LumaGenericGameEntry
                    {
                        Name = name,
                        Notes = notesText,
                        EngineIniKeys = iniKeys,
                        LaunchArgs = launchArgs,
                        HdrSupported = hdrSupported,
                        DlssFsrSupported = dlssFsrSupported,
                        DlssFsrBlocked = dlssFsrBlocked,
                        UeVersion = ueVersion,
                    };
                }
            }

            CrashReporter.Log($"[LumaService.FetchGenericUeTableAsync] Parsed {result.Count} UE game entries");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[LumaService.FetchGenericUeTableAsync] Failed — {ex.Message}");
        }

        return result;
    }

    /// <summary>
    /// Parses a Notes cell from the UE wiki table.
    /// Extracts plain text notes and expands any "▶ Modify Engine.ini" collapsible sections
    /// into structured (Section, Key, Value) tuples.
    /// </summary>
    private static string? ParseNotesCell(HtmlNode cell, out List<(string Section, string Key, string Value)> iniKeys)
    {
        iniKeys = new List<(string, string, string)>();
        var sb = new System.Text.StringBuilder();

        // Walk child nodes — look for <details> elements (collapsible Engine.ini blocks)
        // and plain text nodes
        foreach (var node in cell.ChildNodes)
        {
            if (node.NodeType == HtmlNodeType.Text)
            {
                var t = HtmlEntity.DeEntitize(node.InnerText).Trim();
                if (!string.IsNullOrEmpty(t))
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(t);
                }
            }
            else if (node.Name == "details")
            {
                // Collapsible section — could be "▶ Modify Engine.ini" or a generic notes block
                // Walk child nodes properly to preserve <br> line breaks between <code> elements
                var detailsSb = new System.Text.StringBuilder();
                var summaryNode = node.SelectSingleNode("summary");
                foreach (var child in node.ChildNodes)
                {
                    if (summaryNode != null && child == summaryNode) continue; // skip summary
                    if (child.Name == "br")
                        detailsSb.Append('\n');
                    else if (child.NodeType == HtmlNodeType.Text)
                    {
                        var t = HtmlEntity.DeEntitize(child.InnerText).Trim();
                        if (!string.IsNullOrEmpty(t)) detailsSb.Append(t);
                    }
                    else
                    {
                        var t = HtmlEntity.DeEntitize(child.InnerText ?? "").Trim();
                        if (!string.IsNullOrEmpty(t)) detailsSb.Append(t);
                    }
                }
                var innerText = detailsSb.ToString().Trim();

                // Check if this is an Engine.ini block (contains [Section] headers or key=value)
                bool isIniBlock = innerText.Contains('[') && innerText.Contains(']');

                if (isIniBlock)
                {
                    // Parse [Section] + key=value lines
                    string currentSection = "SystemSettings";
                    foreach (var line in innerText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (line.StartsWith('[') && line.EndsWith(']'))
                        {
                            currentSection = line[1..^1].Trim();
                        }
                        else if (line.Contains('='))
                        {
                            var eqIdx = line.IndexOf('=');
                            var key = line[..eqIdx].Trim();
                            var val = line[(eqIdx + 1)..].Trim();
                            if (!string.IsNullOrEmpty(key))
                                iniKeys.Add((currentSection, key, val));
                        }
                    }
                }
                else if (!string.IsNullOrEmpty(innerText))
                {
                    // Generic notes block — append as regular text
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(innerText);
                }
            }
            else if (node.Name == "br")
            {
                sb.Append('\n');
            }
            else
            {
                var t = HtmlEntity.DeEntitize(node.InnerText ?? "").Trim();
                if (!string.IsNullOrEmpty(t))
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(t);
                }
            }
        }

        var result = sb.ToString().Trim();
        return string.IsNullOrEmpty(result) ? null : result;
    }

    /// <summary>
    /// Extracts the content section for a given anchor ID from the wiki page.
    /// Reads text until the next heading or the next game's anchor section is encountered.
    /// </summary>
    private static string? ExtractAnchorSection(HtmlDocument doc, string anchorId, HashSet<string> allAnchors)
    {
        try
        {
            // Find the heading element with matching id
            var heading = doc.DocumentNode.SelectSingleNode($"//*[@id='{anchorId}']")
                       ?? doc.DocumentNode.SelectSingleNode($"//*[@id='user-content-{anchorId}']");
            if (heading == null) return null;

            // Walk up to the parent heading element if the id is on an anchor child
            var headingEl = heading;
            if (heading.Name == "a" && heading.ParentNode != null)
                headingEl = heading.ParentNode;

            var sb = new System.Text.StringBuilder();
            var sibling = headingEl.NextSibling;
            while (sibling != null)
            {
                // Stop at the next heading
                if (sibling.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                    break;

                // Stop if this element contains an anchor id belonging to another game's section
                if (ContainsAnyAnchor(sibling, anchorId, allAnchors))
                    break;

                // Stop at bold text that starts a new game section (but not inline bold)
                if (sibling.Name == "p")
                {
                    var firstChild = sibling.FirstChild;
                    if (firstChild != null && firstChild.Name is "strong" or "b"
                        && sb.Length > 0)
                        break;
                }

                var text = sibling.Name is "ul" or "ol"
                    ? ExtractListItems(sibling)
                    : Clean(sibling.InnerText);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(text);
                }

                sibling = sibling.NextSibling;
            }

            var result = sb.ToString().Trim();
            return string.IsNullOrEmpty(result) ? null : result;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Extracts list items from a ul/ol element, one per line with bullet prefix.</summary>
    private static string ExtractListItems(HtmlNode listNode)
    {
        var items = listNode.SelectNodes(".//li");
        if (items == null || items.Count == 0) return Clean(listNode.InnerText);
        return string.Join('\n', items.Select(li => "• " + Clean(li.InnerText)));
    }

    /// <summary>
    /// Checks whether an HTML node (or any of its descendants) contains an element
    /// whose id matches one of the known game-section anchors, excluding the current one.
    /// </summary>
    private static bool ContainsAnyAnchor(HtmlNode node, string currentAnchor, HashSet<string> allAnchors)
    {
        // Check the node itself
        var nodeId = node.GetAttributeValue("id", "");
        if (!string.IsNullOrEmpty(nodeId) && !nodeId.Equals(currentAnchor, StringComparison.OrdinalIgnoreCase))
        {
            var bare = nodeId.StartsWith("user-content-", StringComparison.OrdinalIgnoreCase)
                ? nodeId["user-content-".Length..] : nodeId;
            if (allAnchors.Contains(bare))
                return true;
        }

        // Check descendants — look for any element with an id matching another anchor
        var descendants = node.SelectNodes(".//*[@id]");
        if (descendants != null)
        {
            foreach (var desc in descendants)
            {
                var descId = desc.GetAttributeValue("id", "");
                if (string.IsNullOrEmpty(descId)) continue;
                if (descId.Equals(currentAnchor, StringComparison.OrdinalIgnoreCase)) continue;
                var bareDesc = descId.StartsWith("user-content-", StringComparison.OrdinalIgnoreCase)
                    ? descId["user-content-".Length..] : descId;
                if (allAnchors.Contains(bareDesc))
                    return true;
            }
        }

        return false;
    }

    // ── Install ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Downloads and extracts a Luma mod zip into the game folder.
    /// Tracks all extracted files for clean uninstall.
    /// </summary>
    public async Task<LumaInstalledRecord> InstallAsync(
        LumaMod mod,
        string gameInstallPath,
        IEnumerable<string>? selectedShaderPacks = null,
        string? screenshotSavePath = null,
        string? overlayHotkey = null,
        string? screenshotHotkey = null,
        string? gameName = null,
        IProgress<(string message, double percent)>? progress = null,
        string? store = null,
        Func<LumaFormat, Task<string?>>? beforeExtract = null,
        bool mergeIni = true)
    {
        if (mod.DownloadUrl == null)
            throw new InvalidOperationException($"{mod.Name} has no download URL.");

        // A test repo set with unlock.txt + luma_repo.txt serves the same asset from its latest release
        var downloadUrl = LumaSource.ResolveDownloadUrl(mod.DownloadUrl);

        // Only allow downloads from Filoppi's GitHub (or the test repo) to prevent untrusted sources.
        if (!LumaSource.IsAllowedDownload(downloadUrl))
            throw new InvalidOperationException(
                $"Blocked Luma download for {mod.Name}: URL does not originate from https://github.com/Filoppi/");

        Directory.CreateDirectory(DownloadPaths.Luma);

        var fileName = Path.GetFileName(new Uri(downloadUrl).LocalPath);
        var cachePath = Path.Combine(DownloadPaths.Luma, "luma_" + fileName);

        // Check if cached file is still valid (compare Content-Length via HEAD request)
        bool needsDownload = true;
        if (File.Exists(cachePath))
        {
            try
            {
                using var headReq = new HttpRequestMessage(HttpMethod.Head, downloadUrl);
                using var headResp = await _http.SendAsync(headReq);
                if (headResp.IsSuccessStatusCode)
                {
                    var remoteSize = headResp.Content.Headers.ContentLength;
                    var localSize = new FileInfo(cachePath).Length;
                    if (remoteSize.HasValue && remoteSize.Value == localSize)
                    {
                        needsDownload = false;
                        CrashReporter.Log($"[LumaService.InstallAsync] Cache hit for '{fileName}' ({localSize} bytes) — skipping download");
                    }
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[LumaService.InstallAsync] HEAD check failed for '{downloadUrl}' — {ex.Message}, re-downloading");
            }
        }

        // Download
        if (needsDownload)
        {
        progress?.Report((L("Downloading Luma mod..."), 0));
        HttpResponseMessage? response = null;
        try
        {
            response = await _http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? -1L;
            var buffer = new byte[1024 * 1024]; // 1 MB
            long downloaded = 0;

            var tempPath = cachePath + ".tmp";
            using (var netStream = await response.Content.ReadAsStreamAsync())
            using (var cacheFile = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
            {
                int read;
                while ((read = await netStream.ReadAsync(buffer)) > 0)
                {
                    await cacheFile.WriteAsync(buffer.AsMemory(0, read));
                    downloaded += read;
                    if (total > 0)
                        progress?.Report((L("Downloading... {0} KB", downloaded / 1024),
                                          (double)downloaded / total * 100));
                }
                cacheFile.Flush();
            }

            if (File.Exists(cachePath)) File.Delete(cachePath);
            File.Move(tempPath, cachePath);
        }
        catch (HttpRequestException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new HttpRequestException($"Failed to download Luma mod: {ex.Message}");
        }
        finally
        {
            response?.Dispose();
        }
        } // end if (needsDownload)

        // Extract zip to game folder, tracking all extracted file names
        progress?.Report((L("Extracting Luma files..."), 80));
        var installedFiles = new List<string>();

        // ── Deploy reshade.ini FIRST ──────────────────────────────────────────────
        // Must happen before zip extraction so that the AddonPath setting in
        // reshade.ini is available when resolving where .addon files should go.
        progress?.Report((L("Deploying ReShade config..."), 75));
        try
        {
            _auxFileService.EnsureInisDir();
            // mergeIni false = the game keeps its own reshade.ini: only written when there is none
            if (File.Exists(AuxInstallService.RsIniPath)
                && (mergeIni || !File.Exists(Path.Combine(gameInstallPath, "reshade.ini"))))
            {
                _auxFileService.MergeRsIni(gameInstallPath, screenshotSavePath, overlayHotkey, screenshotHotkey, gameName);
                installedFiles.Add("reshade.ini");
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.Install] reshade.ini deploy failed — {ex.Message}"); }

        // ── Extract zip ───────────────────────────────────────────────────────────
        progress?.Report((L("Extracting Luma files..."), 80));

        var format = LumaFormat.ReShadeAddon;
        var previous = GetRecordByPath(gameInstallPath);
        using var deployed = new DeployLog();
        if (cachePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            // Resolve the addon deploy path once — this respects the AddonPath
            // setting in reshade.ini so .addon files land in the correct folder
            // (e.g. .\ue4ss) rather than always going to the game root.
            var addonDeployPath = ModInstallService.GetAddonDeployPath(gameInstallPath);

            using var archive = ZipFile.OpenRead(cachePath);
            format = DetectZipFormat(archive, prefix: "");
            bool hasBundledDgVoodoo = archive.Entries.Any(e => e.Name.Equals("dgVoodoo.conf", StringComparison.OrdinalIgnoreCase));
            CrashReporter.Log($"[LumaService.Install] '{fileName}' is the {format} format{(hasBundledDgVoodoo ? " (bundled dgVoodoo2)" : "")}");
            CheckBridgeHost(gameInstallPath, format, hasBundledDgVoodoo);
            if (beforeExtract != null && await beforeExtract(format) is { } refusal)
                throw new LumaInstallRefusedException(refusal);

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // skip directory entries
                if (SkipArchiveFile(entry.Name, entry.FullName, format, hasBundledDgVoodoo)) continue;

                // Route .addon files to the addon deploy path
                var isAddonFile = LumaPackage.IsAddonFile(entry.Name);
                var baseDir = isAddonFile ? addonDeployPath : gameInstallPath;
                var destPath = FileHelper.SafeCombine(baseDir, entry.FullName);
                if (destPath == null)
                {
                    CrashReporter.Log($"[LumaService.Install] Skipping archive entry outside the game folder: '{entry.FullName}'");
                    continue;
                }

                DeployFile(destPath, entry.FullName, format, hasBundledDgVoodoo, gameInstallPath, previous, deployed,
                    () => entry.ExtractToFile(destPath, overwrite: true));
                installedFiles.Add(entry.FullName);
            }
            RemoveFilesOfOtherFormat(previous, installedFiles, format, gameInstallPath, addonDeployPath);
        }
        else
        {
            // Not a zip — a single ReShade dxgi.dll. Not copied: it went straight over dxgi.dll
            // with no foreign-DLL check or backup (OptiScaler, DXVK, Special K, ENB). The caller's
            // ApplyLumaPostInstallAsync installs RHI's own ReShade through the guarded install
            // path, the same as for zip archives (whose ReShade DLLs are skipped above).
            CrashReporter.Log($"[LumaService.Install] '{fileName}' isn't a zip; not copying it over dxgi.dll — ReShade is installed by the post-install step");
        }

        // ── Deploy shaders (same as normal ReShade — respects global/per-game selection) ──
        progress?.Report((L("Deploying shaders..."), 95));
        try
        {
            var exclLuma1 = selectedShaderPacks == null ? null : await Task.Run(() =>
                selectedShaderPacks.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id),
                    StringComparer.OrdinalIgnoreCase));
            _shaderPackService.SyncGameFolder(gameInstallPath, selectedShaderPacks, exclLuma1);

            // Track deployed shader files for clean uninstall — only when the folder is RHI's.
            // SyncGameFolder leaves a user's own reshade-shaders alone when it can't be moved
            // aside; tracking those files would make Uninstall delete them.
            var rsDir = Path.Combine(gameInstallPath, ShaderPackService.GameReShadeShaders);
            if (Directory.Exists(rsDir) && !_shaderPackService.IsManagedByRdxc(gameInstallPath))
                CrashReporter.Log($"[LumaService.Install] reshade-shaders in '{gameInstallPath}' isn't RHI-managed; not tracking its files");
            else if (Directory.Exists(rsDir))
            {
                foreach (var file in Directory.GetFiles(rsDir, "*", SearchOption.AllDirectories))
                {
                    var relToGame = Path.GetRelativePath(gameInstallPath, file);
                    installedFiles.Add(relToGame);
                }
                var marker = Path.Combine(rsDir, ".rdxc-managed");
                if (File.Exists(marker))
                    installedFiles.Add(Path.GetRelativePath(gameInstallPath, marker));
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.Install] Shader deploy failed — {ex.Message}"); }

        var record = new LumaInstalledRecord
        {
            GameName = gameName ?? mod.Name, // RHI's name for the game: a wiki name wouldn't be found by renames and folder moves
            InstallPath = gameInstallPath,
            Store = store ?? "",
            DownloadUrl = mod.DownloadUrl,
            InstalledFiles = installedFiles,
            FileHashes = deployed.Hashes,
            InstalledAt = DateTime.UtcNow,
            InstalledBuildNumber = await GetLatestBuildNumberAsync().ConfigureAwait(false),
            Standalone = format == LumaFormat.Standalone,
        };
        SaveRecord(record);
        progress?.Report((L("Luma installed!"), 100));
        return record;
    }

    // ── Uninstall ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Removes all files that were extracted during Luma install,
    /// including reshade.ini and shader packs. Also cleans up empty directories.
    /// </summary>
    public void Uninstall(LumaInstalledRecord record)
    {
        // Resolve addon deploy path so .addon files placed in a custom AddonPath
        // (e.g. .\ue4ss) are found and deleted during uninstall.
        var addonDeployPath = ModInstallService.GetAddonDeployPath(record.InstallPath);
        bool bridgeHost = AuxInstallService.HasBridgeReShade(record.InstallPath);

        // Remove the RDXC-managed reshade-shaders folder via ShaderPackService
        // — but only when ReShade is NOT installed. If ReShade is present, the
        // reshade-shaders folder belongs to it and must not be deleted; the
        // CleanEmptyDirs pass below will remove any empty Luma subdirectories.
        try
        {
            bool reShadePresent = bridgeHost || DllOverrideConstants.CommonDllNames
                .Any(n => File.Exists(Path.Combine(record.InstallPath, n))
                       && AuxInstallService.IsReShadeFile(Path.Combine(record.InstallPath, n)));
            if (!reShadePresent)
            {
                _shaderPackService.RemoveFromGameFolder(record.InstallPath);
                // Put the user's own shaders back (moved aside to reshade-shaders-original when RHI
                // first deployed), as ReShade uninstall does. Done before the tracked-file loop below,
                // so shader files that came from the Luma archive are still removed from it.
                _shaderPackService.RestoreOriginalIfPresent(record.InstallPath);
                CrashReporter.Log($"[LumaService.Uninstall] Removed managed reshade-shaders (no ReShade present) from '{record.InstallPath}'");
            }
            else
            {
                CrashReporter.Log($"[LumaService.Uninstall] Skipping reshade-shaders removal — ReShade still installed in '{record.InstallPath}'");
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.Uninstall] ShaderPackService cleanup failed — {ex.Message}"); }

        var optiScalerFiles = OptiScalerService.FilesListedIn(record.InstallPath);
        foreach (var relPath in record.InstalledFiles)
        {
            // Skip ReShade DLLs — RHI now manages ReShade independently for Luma games.
            // Old records may have dxgi.dll etc. tracked from before this change.
            // Exception: D3D9.dll / D3D8.dll deployed by dgVoodoo2 goes through the sentinel pattern
            // and must be processed (not skipped) — detect by presence of our sentinel file.
            var fileName = Path.GetFileName(relPath);
            if (bridgeHost && (IsDgVoodooWrapperDll(fileName) || fileName.Equals("dgVoodoo.conf", StringComparison.OrdinalIgnoreCase))) continue;
            if (IsDgVoodooWrapperDll(fileName))
            {
                // If RHI deployed this via dgVoodoo (sentinel exists), fall through to normal
                // file handling so SentinelRestore can clean it up correctly.
                var d3d9FullPath = FileHelper.SafeCombine(record.InstallPath, relPath);
                var sentinelPath = d3d9FullPath + ".original";
                if (d3d9FullPath == null || !File.Exists(sentinelPath))
                {
                    CrashReporter.Log($"[LumaService.Uninstall] Skipping RHI-managed ReShade DLL '{relPath}' (no sentinel)");
                    continue;
                }
                // Sentinel present — fall through to handle via SentinelRestore below
            }
            else if (record.Standalone && LumaPackage.IsRootFile(relPath, LumaPackage.StandaloneDll))
            {
                // Standalone Luma: dxgi.dll is Luma itself. Removed (its .original put back) unless it's
                // ReShade by now, which isn't Luma's to delete.
                RemoveStandaloneDll(record.InstallPath);
                continue;
            }
            else if (fileName.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("opengl32.dll", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[LumaService.Uninstall] Skipping RHI-managed ReShade DLL '{relPath}'");
                continue;
            }
            // Skip nvngx_dlss.dll — cleaned up by the ViewModel caller (UninstallLuma)
            // since it was deployed post-record-save and is not in InstalledFiles
            if (fileName.Equals("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[LumaService.Uninstall] Skipping nvngx_dlss.dll — handled by caller");
                continue;
            }
            // Skip reshade.ini — RHI manages it independently; caller will redeploy a fresh one
            if (fileName.Equals("reshade.ini", StringComparison.OrdinalIgnoreCase)
                || fileName.Equals("ReShade.ini", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[LumaService.Uninstall] Skipping reshade.ini — will be redeployed by caller");
                continue;
            }
            // Skip the RHI shader pack marker — preserving it lets SyncGameFolder correctly
            // identify the reshade-shaders folder as RHI-managed and redeploy rather than rename
            if (fileName.Equals(ShaderPackService.ManagedMarkerFileName, StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.Log($"[LumaService.Uninstall] Skipping shader pack marker — preserving managed state");
                continue;
            }

            // Recorded paths are relative; never delete anything outside the game folder
            var fullPath = FileHelper.SafeCombine(record.InstallPath, relPath);
            if (fullPath == null)
            {
                CrashReporter.Log($"[LumaService.Uninstall] Skipping recorded path outside the game folder: '{relPath}'");
                continue;
            }
            try
            {
                if (File.Exists(fullPath))
                {
                    if (AddonPackService.IsBridgeAddon(record.InstallPath, fullPath)) continue;
                    // OptiScaler installed this file too: it still needs it, and its uninstall puts the game's own back
                    if (optiScalerFiles.Contains(NormRel(relPath)))
                    {
                        CrashReporter.Log($"[LumaService.Uninstall] Keeping '{relPath}' — OptiScaler uses it too");
                        continue;
                    }
                    // No backup and not the file Luma put there: the game's own (restored since), or another mod's
                    if (!File.Exists(fullPath + ".original") && RecordedHash(record, relPath) is { } lumaHash
                        && !lumaHash.Equals(CustomDllService.Sha256Of(fullPath), StringComparison.OrdinalIgnoreCase))
                    {
                        CrashReporter.Log($"[LumaService.Uninstall] Keeping '{relPath}' — it isn't Luma's file any more");
                        continue;
                    }
                    File.Delete(fullPath);
                    // Restore game-original if a sentinel exists (e.g. dgVoodoo D3D9.dll)
                    AuxInstallService.SentinelRestore(fullPath);
                }
                else if (addonDeployPath != record.InstallPath)
                {
                    // File not at game root — check addon deploy path
                    var addonPath = FileHelper.SafeCombine(addonDeployPath, relPath);
                    if (addonPath != null && File.Exists(addonPath) && !AddonPackService.IsBridgeAddon(record.InstallPath, addonPath))
                        File.Delete(addonPath);
                }
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[LumaService.Uninstall] Failed to delete '{relPath}' — {ex.Message}");
            }
        }

        // A game-local AddonPath can put the Bridge frontend inside Luma's tree.
        var lumaDir = Path.Combine(record.InstallPath, "Luma");
        try
        {
            if (Directory.Exists(lumaDir) && AddonPackService.BridgeFrontendPath(record.InstallPath)
                ?.StartsWith(Path.GetFullPath(lumaDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) != true)
            {
                Directory.Delete(lumaDir, recursive: true);
                CrashReporter.Log($"[LumaService.Uninstall] Removed Luma folder from '{record.InstallPath}'");
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.Uninstall] Failed to remove Luma folder — {ex.Message}"); }

        // Clean up empty subdirectories within reshade-shaders — but never the root itself,
        // as it belongs to ReShade which may still be installed.
        var rsDir = Path.Combine(record.InstallPath, ShaderPackService.GameReShadeShaders);
        try
        {
            if (Directory.Exists(rsDir))
            {
                foreach (var sub in Directory.GetDirectories(rsDir))
                    CleanEmptyDirs(sub);
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.Uninstall] Failed to clean empty dirs in '{rsDir}' — {ex.Message}"); }

        // reshade-shaders-original is never deleted: it holds the user's own shaders, moved aside when RHI
        // first deployed. (Deleting it here dates from when Luma's shaders had no managed marker and
        // uninstall renamed Luma's folder to -original; since cda50d4 Luma deploys a managed folder.)

        RemoveRecord(record.GameName, record.InstallPath);
    }

    // ── Standalone format (docs/luma-standalone-plan.md) ─────────────────────────

    /// <summary>dgVoodoo2's DX9 / DX8 wrapper names (only dgVoodoo2's when dgVoodoo.conf is in the same archive).</summary>
    private static bool IsDgVoodooWrapperDll(string fileName) =>
        fileName.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase);

    // An add-on can share the host. A replacement dxgi.dll or a bundled wrapper
    // would change the Bridge's load chain before the normal ReShade install runs.
    private static void CheckBridgeHost(string folder, LumaFormat format, bool bundledWrapper)
    {
        if ((format == LumaFormat.Standalone || bundledWrapper) && AuxInstallService.HasBridgeReShade(folder))
            throw new LumaInstallRefusedException(AuxInstallService.BridgeReShadeMessage);
    }

    /// <summary>
    /// Files an install leaves out: reshade.ini (RHI deploys its own), ReShade DLLs (RHI installs its own ReShade)
    /// and nvngx_dlss.dll (RHI deploys the newest). In the standalone format the root dxgi.dll is Luma and is kept.
    /// </summary>
    private static bool SkipArchiveFile(string fileName, string relativePath, LumaFormat format, bool hasBundledDgVoodoo = false)
    {
        if (fileName.Equals("reshade.ini", StringComparison.OrdinalIgnoreCase)) return true;
        if (fileName.Equals("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase)) return true;
        if (IsStandaloneDll(relativePath, format)) return false;
        // When the archive bundles dgVoodoo2 (dgVoodoo.conf), d3d9.dll / d3d8.dll are dgVoodoo2's
        // DX9/DX8->DX11 wrappers (NOT ReShade) and must be extracted as-is; ReShade goes in dxgi.dll.
        if (hasBundledDgVoodoo && IsDgVoodooWrapperDll(fileName)) return false;
        return fileName.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("d3d11.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("d3d12.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("opengl32.dll", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStandaloneDll(string relativePath, LumaFormat format) =>
        format == LumaFormat.Standalone && LumaPackage.IsRootFile(relativePath, LumaPackage.StandaloneDll);

    /// <summary>The zip's format, from the files at its content root (below <paramref name="prefix"/>).</summary>
    private static LumaFormat DetectZipFormat(ZipArchive archive, string prefix)
    {
        var rootNames = new List<string>();
        ZipArchiveEntry? dxgi = null;
        foreach (var e in archive.Entries)
        {
            if (string.IsNullOrEmpty(e.Name)) continue;
            var rel = e.FullName;
            if (prefix.Length > 0)
            {
                if (!rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                rel = rel[prefix.Length..];
            }
            if (rel.Contains('/') || rel.Contains('\\')) continue;
            rootNames.Add(e.Name);
            if (e.Name.Equals(LumaPackage.StandaloneDll, StringComparison.OrdinalIgnoreCase)) dxgi = e;
        }
        return LumaPackage.Detect(rootNames, dxgi != null && ZipEntryIsReShade(dxgi));
    }

    /// <summary>Whether a zipped DLL is ReShade (its version resource), read from a temporary copy.</summary>
    private static bool ZipEntryIsReShade(ZipArchiveEntry entry)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"RHI_LumaDxgi_{Guid.NewGuid():N}.dll");
        try
        {
            entry.ExtractToFile(temp, overwrite: true);
            return AuxInstallService.IsReShadeFileStrict(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[LumaService.ZipEntryIsReShade] Couldn't read '{entry.FullName}' — {ex.Message}");
            return true; // unreadable: treat as the add-on format (as before)
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[LumaService.ZipEntryIsReShade] Temp cleanup failed — {ex.Message}"); }
        }
    }

    /// <summary>
    /// Before Luma's dxgi.dll is written: the file there is kept as dxgi.dll.original (a 0-byte sentinel when there's
    /// none). RHI's own earlier standalone Luma is replaced without becoming the "original". Throws when the file
    /// couldn't be moved aside (SentinelBackup), so the game's own file is never lost.
    /// </summary>
    private static void BackUpBeforeStandaloneDll(string destPath, LumaInstalledRecord? previous)
    {
        bool ownLuma = previous?.Standalone == true && File.Exists(destPath) && !AuxInstallService.IsReShadeFileStrict(destPath);
        if (ownLuma) AuxInstallService.SentinelBackupReplacingOwn(destPath, existingIsRhiCopy: true);
        else AuxInstallService.SentinelBackup(destPath);
    }

    /// <summary>
    /// Writes one file of the package. A file of the game's own (or another mod's) at that path is kept as .original
    /// first, which <see cref="Uninstall"/> puts back. If the write fails, the files this install added are removed and
    /// the kept ones put back before the error goes on to the caller (or a retry would take them for the game's own).
    /// </summary>
    private void DeployFile(string destPath, string relativePath, LumaFormat format, bool hasBundledDgVoodoo,
        string gameInstallPath, LumaInstalledRecord? previous, DeployLog log, Action write)
    {
        bool existed = File.Exists(destPath);
        bool hadOriginal = File.Exists(destPath + ".original");
        try
        {
            if (AddonPackService.IsBridgeAddon(gameInstallPath, destPath))
                throw new LumaInstallRefusedException(AuxInstallService.BridgeReShadeMessage);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            if (IsStandaloneDll(relativePath, format)) BackUpBeforeStandaloneDll(destPath, previous);
            else if (hasBundledDgVoodoo && IsDgVoodooWrapperDll(Path.GetFileName(relativePath))) AuxInstallService.SentinelBackup(destPath);
            else if (existed && !hadOriginal
                && (NeedsBackup(relativePath, previous, _shaderPackService.IsManagedByRdxc(gameInstallPath))
                    // Listed as Luma's, but the game's own file has come back since (or another mod's)
                    || (RecordedHash(previous, relativePath) is { } oldHash
                        && !oldHash.Equals(CustomDllService.Sha256Of(destPath), StringComparison.OrdinalIgnoreCase))))
                AuxInstallService.SentinelBackup(destPath);

            // What a failure below has to undo. Not Luma's own dxgi.dll getting a new sentinel: that file stays.
            if (!hadOriginal && !File.Exists(destPath) && File.Exists(destPath + ".original")) log.BackedUp.Add(destPath);
            else if (!existed) log.Created.Add(destPath);
            else if (HasHash(relativePath) && File.Exists(destPath)) log.KeepCopy(destPath);
            write();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[LumaService.DeployFile] '{relativePath}' failed — {ex.Message}; removing {log.Created.Count} new file(s), putting back {log.BackedUp.Count}");
            foreach (var path in log.Created)
            {
                try { File.Delete(path); }
                catch (Exception delEx) when (delEx is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[LumaService.DeployFile] Couldn't remove '{path}' — {delEx.Message}"); }
            }
            foreach (var path in log.BackedUp) AuxInstallService.SentinelRestore(path);
            // Luma's own DLLs back to the version the record knows, or a retry would take the new one for the game's
            foreach (var (path, copy) in log.Replaced)
            {
                try { File.Copy(copy, path, overwrite: true); }
                catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[LumaService.DeployFile] Couldn't put back '{path}' — {copyEx.Message}"); }
            }
            throw;
        }

        if (!HasHash(relativePath)) return;
        try { log.Hashes[NormRel(relativePath)] = CustomDllService.Sha256Of(destPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[LumaService.DeployFile] No hash for '{relativePath}' — {ex.Message}"); }
    }

    /// <summary>What one install did so far: files kept as .original, files that weren't there before, copies of Luma's own replaced DLLs, hashes for the record.</summary>
    private sealed class DeployLog : IDisposable
    {
        public List<string> BackedUp { get; } = new();
        public List<string> Created { get; } = new();
        public Dictionary<string, string> Hashes { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Luma's DLLs this install overwrites, with a temporary copy of the earlier version.</summary>
        public List<(string Path, string Copy)> Replaced { get; } = new();

        public void KeepCopy(string path)
        {
            var copy = Path.Combine(Path.GetTempPath(), $"RHI_LumaOld_{Guid.NewGuid():N}.tmp");
            Replaced.Add((path, copy));
            File.Copy(path, copy);
        }

        public void Dispose()
        {
            foreach (var (_, copy) in Replaced)
            {
                try { File.Delete(copy); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[LumaService.DeployLog] Temp cleanup failed — {ex.Message}"); }
            }
        }
    }

    private static string NormRel(string relativePath) => relativePath.Replace('/', '\\').TrimStart('\\');

    /// <summary>The DLLs beside the game (libxess.dll, FidelityFX...), which the game or OptiScaler can have too.</summary>
    private static bool HasHash(string relativePath) =>
        relativePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
        && !NormRel(relativePath).StartsWith("Luma\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The hash of Luma's copy of a file, or null when the record doesn't have it (older installs).</summary>
    private static string? RecordedHash(LumaInstalledRecord? record, string relativePath)
    {
        if (record?.FileHashes == null) return null;
        var rel = NormRel(relativePath);
        return record.FileHashes.FirstOrDefault(h => h.Key.Equals(rel, StringComparison.OrdinalIgnoreCase)).Value;
    }

    /// <summary>The files (paths with backslashes) RHI's Luma install in this folder lists; empty without Luma.</summary>
    internal static HashSet<string> FilesListedIn(string gameDir) =>
        new(LoadAllRecords().FirstOrDefault(r => RecordRename.SamePath(r.InstallPath, gameDir))?.InstalledFiles.Select(NormRel)
            ?? [], StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the file there is the copy Luma's install put there, unchanged (never the game's own).</summary>
    internal static bool IsLumaCopy(string gameDir, string fileName)
    {
        var record = LoadAllRecords().FirstOrDefault(r => RecordRename.SamePath(r.InstallPath, gameDir));
        if (record == null) return false;
        try
        {
            var path = Path.Combine(gameDir, fileName);
            if (RecordedHash(record, fileName) is not { } hash)
                // Installed by 2.9.7.1 or older: compare with the download it came from
                return record.FileHashes == null && !string.IsNullOrEmpty(record.DownloadUrl)
                    && record.InstalledFiles.Any(f => NormRel(f).Equals(NormRel(fileName), StringComparison.OrdinalIgnoreCase))
                    && Uri.TryCreate(record.DownloadUrl, UriKind.Absolute, out var url)
                    && ArchiveHasCopyOf(Path.Combine(DownloadPaths.Luma, "luma_" + Path.GetFileName(url.LocalPath)), path);
            return File.Exists(path) && hash.Equals(CustomDllService.Sha256Of(path), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[LumaService.IsLumaCopy] '{fileName}' in '{gameDir}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>True when the zip holds a file of the same name and content.</summary>
    internal static bool ArchiveHasCopyOf(string archivePath, string filePath)
    {
        if (!File.Exists(archivePath) || !File.Exists(filePath)) return false;
        try
        {
            var size = new FileInfo(filePath).Length;
            using var zip = System.IO.Compression.ZipFile.OpenRead(archivePath);
            string? hash = null;
            foreach (var entry in zip.Entries.Where(e => e.Length == size && e.Name.Equals(Path.GetFileName(filePath), StringComparison.OrdinalIgnoreCase)))
            {
                hash ??= CustomDllService.Sha256Of(filePath);
                using var stream = entry.Open();
                if (hash.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)), StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) // not a zip, or damaged
        {
            CrashReporter.Log($"[LumaService.ArchiveHasCopyOf] '{Path.GetFileName(archivePath)}' — {ex.Message}");
        }
        return false;
    }

    /// <summary>
    /// Whether an existing file at a package path isn't Luma's: not listed in the previous install's record, not in the
    /// Luma folder (removed whole on uninstall), not a Luma add-on, and not in a reshade-shaders folder RHI manages.
    /// </summary>
    internal static bool NeedsBackup(string relativePath, LumaInstalledRecord? previous, bool shadersManaged)
    {
        var rel = relativePath.Replace('/', '\\').TrimStart('\\');
        if (rel.StartsWith("Luma\\", StringComparison.OrdinalIgnoreCase)) return false;
        if (LumaPackage.IsAddonFile(rel)) return false;
        if (shadersManaged && rel.StartsWith(ShaderPackService.GameReShadeShaders + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        return previous == null || !previous.InstalledFiles.Any(f =>
            f.Replace('/', '\\').TrimStart('\\').Equals(rel, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether an install gets Luma's first-install settings (HDR on, peak brightness): there was no Luma in the folder,
    /// or it was the other format, which keeps its settings in another file. Updates and reinstalls keep the user's.
    /// </summary>
    internal static bool NeedsFirstSettings(LumaInstalledRecord? previous, LumaInstalledRecord current) =>
        previous == null || previous.Standalone != current.Standalone;

    /// <summary>
    /// The record after a single Luma add-on was dropped on a game: the existing install's record with the file added
    /// (so its other files stay tracked), or a new one.
    /// </summary>
    internal static LumaInstalledRecord RecordForDroppedAddon(LumaInstalledRecord? existing, string gameName,
        string installPath, string store, string addonFileName)
    {
        var record = existing ?? new LumaInstalledRecord { GameName = gameName, InstallPath = installPath, Store = store };
        if (!record.InstalledFiles.Contains(addonFileName, StringComparer.OrdinalIgnoreCase))
            record.InstalledFiles.Add(addonFileName);
        record.InstalledAt = DateTime.UtcNow;
        return record;
    }

    /// <summary>
    /// After a reinstall or update in the other format: the old add-on format's Luma-*.addon files (going standalone),
    /// or the standalone dxgi.dll (going back), which the new package doesn't have.
    /// </summary>
    private static void RemoveFilesOfOtherFormat(LumaInstalledRecord? previous, List<string> newFiles, LumaFormat format,
        string gameDir, string addonDeployPath)
    {
        if (previous == null) return;
        foreach (var rel in previous.InstalledFiles)
        {
            if (!LumaPackage.IsAddonFile(Path.GetFileName(rel))) continue;
            if (newFiles.Contains(rel, StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var baseDir in new[] { gameDir, addonDeployPath }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var path = FileHelper.SafeCombine(baseDir, rel);
                if (path == null || !File.Exists(path)) continue;
                if (AddonPackService.IsBridgeAddon(gameDir, path)) continue;
                try
                {
                    File.Delete(path);
                    CrashReporter.Log($"[LumaService.RemoveFilesOfOtherFormat] Removed old Luma add-on '{rel}' from '{baseDir}'");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { CrashReporter.Log($"[LumaService.RemoveFilesOfOtherFormat] Couldn't remove '{path}' — {ex.Message}"); }
            }
        }
        if (previous.Standalone && format != LumaFormat.Standalone)
            RemoveStandaloneDll(gameDir);
    }

    /// <summary>Deletes standalone Luma's dxgi.dll (never a ReShade one) and puts its .original back.</summary>
    private static void RemoveStandaloneDll(string gameDir)
    {
        if (AuxInstallService.HasBridgeReShade(gameDir)) return;
        var path = Path.Combine(gameDir, LumaPackage.StandaloneDll);
        try
        {
            if (File.Exists(path))
            {
                if (AuxInstallService.IsReShadeFileStrict(path))
                {
                    CrashReporter.Log($"[LumaService.RemoveStandaloneDll] '{path}' is ReShade now — left alone");
                    return;
                }
                File.Delete(path);
            }
            AuxInstallService.SentinelRestore(path);
            CrashReporter.Log($"[LumaService.RemoveStandaloneDll] Removed Luma's dxgi.dll from '{gameDir}'");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { CrashReporter.Log($"[LumaService.RemoveStandaloneDll] Failed for '{gameDir}' — {ex.Message}"); }
    }

    private static List<LumaInstalledRecord>? _recordCache;
    private static DateTime _recordCacheStamp;

    /// <summary>
    /// True when RHI installed standalone Luma in this folder: its dxgi.dll is Luma, and ReShade belongs beside it as
    /// ReShade64.dll / ReShade32.dll. Read from the records file, cached by its write time (called per game in loops).
    /// </summary>
    public static bool HasStandaloneLuma(string? installPath)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        List<LumaInstalledRecord> records;
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var stamp = File.Exists(DbPath) ? File.GetLastWriteTimeUtc(DbPath) : DateTime.MinValue;
            if (_recordCache == null || stamp != _recordCacheStamp)
            {
                _recordCache = LoadAllRecords();
                _recordCacheStamp = stamp;
            }
            records = _recordCache;
        }
        var norm = installPath.Replace('/', '\\').TrimEnd('\\');
        return records.Any(r => r.Standalone
            && r.InstallPath.Replace('/', '\\').TrimEnd('\\').Equals(norm, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether any game has standalone Luma (Settings shows the Luma card then).</summary>
    public static bool AnyStandaloneLuma()
    {
        lock (SafeJsonFile.LockFor(DbPath)) return LoadAllRecords().Any(r => r.Standalone);
    }

    /// <summary>Recursively removes empty directories bottom-up.</summary>
    private static void CleanEmptyDirs(string dir)
    {
        foreach (var sub in Directory.GetDirectories(dir))
            CleanEmptyDirs(sub);
        try
        {
            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.CleanEmptyDirs] Failed to delete empty dir '{dir}' — {ex.Message}"); }
    }

    // ── Record persistence ────────────────────────────────────────────────────────

    // SafeJsonFile: atomic write + .bak, corrupt-file recovery, no save over an unreadable file.
    private static List<LumaInstalledRecord> LoadAllRecords() => OnePerFolder(SafeJsonFile.ReadList<LumaInstalledRecord>(DbPath));

    /// <summary>
    /// A folder holds one Luma install. Older versions could save two records for it (the wiki's name and RHI's name for
    /// the game): the newest is kept, with the files of the others added so uninstall removes them all.
    /// </summary>
    internal static List<LumaInstalledRecord> OnePerFolder(List<LumaInstalledRecord> records)
    {
        var result = new List<LumaInstalledRecord>(records.Count);
        foreach (var r in records)
        {
            int i = result.FindIndex(o => RecordRename.SamePath(o.InstallPath, r.InstallPath));
            if (i < 0) { result.Add(r); continue; }
            var (keep, drop) = r.InstalledAt >= result[i].InstalledAt ? (r, result[i]) : (result[i], r);
            foreach (var (file, hash) in drop.FileHashes ?? new())
                if (!keep.InstalledFiles.Contains(file, StringComparer.OrdinalIgnoreCase)) (keep.FileHashes ??= new())[file] = hash;
            keep.InstalledFiles.AddRange(drop.InstalledFiles.Where(f => !keep.InstalledFiles.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList());
            result[i] = keep;
        }
        return result;
    }

    private static void SaveAllRecords(List<LumaInstalledRecord> records) =>
        SafeJsonFile.Write(DbPath, records, "LumaService.SaveAllRecords", SafeJsonFile.Indented);

    private void SaveRecord(LumaInstalledRecord record)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var records = LoadAllRecords();
            records.RemoveAll(r => RecordRename.SamePath(r.InstallPath, record.InstallPath));
            records.Add(record);
            SaveAllRecords(records);
        }
    }

    public void SaveLumaRecord(LumaInstalledRecord record) => SaveRecord(record);

    public void RemoveLumaRecord(string gameName, string installPath) => RemoveRecord(gameName, installPath);

    private void RemoveRecord(string gameName, string installPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var records = LoadAllRecords();
            // By folder only (it holds one Luma install): the record may still have the wiki's name for the game
            var count = records.RemoveAll(r => RecordRename.SamePath(r.InstallPath, installPath));
            if (count > 0) CrashReporter.Log($"[LumaService.RemoveRecord] '{gameName}': removed the record for '{installPath}'");
            SaveAllRecords(records);
        }
    }

    /// <summary>Every Luma install record (install folder migration looks for a game's old folders).</summary>
    public static List<LumaInstalledRecord> GetAllRecords() => LoadAllRecords();

    /// <inheritdoc/>
    public int RepointRecords(string gameName, string oldPath, string newPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var db = LoadAllRecords();
            int changed = 0;
            foreach (var r in db.Where(r => r.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                                         && r.InstallPath.Equals(oldPath, StringComparison.OrdinalIgnoreCase)
                                         ).ToList())
            {
                bool newExists = db.Any(o => o != r && o.InstallPath.Equals(newPath, StringComparison.OrdinalIgnoreCase));
                if (newExists) db.Remove(r); else r.InstallPath = newPath;
                changed++;
                CrashReporter.Log($"[LumaService.RepointRecords] '{gameName}': {(newExists ? "dropped old record (new folder has one)" : "moved")} '{oldPath}' → '{newPath}'");
            }
            if (changed > 0) SaveAllRecords(db);
            return changed;
        }
    }

    /// <summary>Get record by install path only (for matching by game folder).</summary>
    public static LumaInstalledRecord? GetRecordByPath(string installPath)
    {
        return LoadAllRecords().FirstOrDefault(r =>
            r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Removes any persisted record matching the install path.</summary>
    public static void RemoveRecordByPath(string installPath)
    {
        lock (SafeJsonFile.LockFor(DbPath))
        {
            var records = LoadAllRecords();
            var count = records.RemoveAll(r =>
                r.InstallPath.Equals(installPath, StringComparison.OrdinalIgnoreCase));
            if (count > 0) SaveAllRecords(records);
        }
    }

    private static string Clean(string s) => System.Text.RegularExpressions.Regex.Replace(HtmlEntity.DeEntitize(s ?? "").Trim(), @"\s+", " ");

    /// <summary>
    /// Extracts the recommended dgVoodoo2 version from Luma wiki Special Notes text.
    /// Handles patterns like "dgVoodoo2 v2.87.3", "dgVoodoo2 v2.81.3 or dgVoodoo2 v2.87.3".
    /// Returns the last (highest) version found, or null if none.
    /// </summary>
    private static string? ExtractDgVoodooVersion(string notes)
    {
        if (string.IsNullOrEmpty(notes)) return null;
        var matches = System.Text.RegularExpressions.Regex.Matches(
            notes, @"dgVoodoo2?\s+v?(\d+\.\d+(?:\.\d+)?)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (matches.Count == 0) return null;
        // Take the last version mentioned — wiki pattern is "v2.81.3 or v2.87.3", last is recommended
        return matches[matches.Count - 1].Groups[1].Value;
    }

    // ── Releases API — asset discovery ───────────────────────────────────────────

    // Only the newest release is read. One, not five: the list answer is ~1.2 MB for five. Not /releases/latest,
    // which skips pre-releases and could return a different release.
    private static string LumaReleasesListApi => LumaSource.ReleasesListApi;

    // Generics and dev tools — not real game mods, skip them
    private static readonly HashSet<string> ReleasesApiExclusions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Generic Mod", "Unreal Engine", "Unity Engine", "Graphics Analyzer"
    };

    /// <summary>
    /// Fetches the latest Luma release assets from the GitHub Releases API and returns
    /// LumaMod stubs for any named game mods found. These are merged with the wiki results
    /// by <see cref="MergeLumaMods"/> — wiki always wins on conflict.
    /// </summary>
    public async Task<List<LumaMod>> FetchReleasesModsAsync()
    {
        var result = new List<LumaMod>();
        try
        {
            var releases = await _releases.GetReleasesAsync(LumaReleasesListApi).ConfigureAwait(false);
            if (releases == null)
            {
                CrashReporter.Log($"[LumaService.FetchReleasesModsAsync] GitHub API request failed");
                return result;
            }

            // Use the first (latest) release only
            if (releases.Count == 0) return result;

            var latest = releases[0];

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var asset in latest.Assets)
            {
                var assetName = asset.Name;

                // Only standard release zips — skip -Test, -Dev, bitness variants
                if (!assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (assetName.Contains("-Test", StringComparison.OrdinalIgnoreCase)) continue;
                if (assetName.Contains("-Dev", StringComparison.OrdinalIgnoreCase)) continue;
                if (!assetName.StartsWith("Luma-", StringComparison.OrdinalIgnoreCase)) continue;

                // Extract game name: strip "Luma-" prefix and ".zip" suffix, replace _ with space
                var stem = assetName[5..^4]; // strip "Luma-" (5) and ".zip" (4)

                // Strip bitness suffix (-x32, -x64)
                if (stem.EndsWith("-x32", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];
                else if (stem.EndsWith("-x64", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];

                var gameName = stem.Replace('_', ' ').Replace('.', '\'').Trim();

                // Skip generics and dev tools
                if (ReleasesApiExclusions.Contains(gameName)) continue;

                // Deduplicate (x32 and x64 variants would produce the same name)
                if (!seenNames.Add(gameName)) continue;

                var downloadUrl = asset.Url;
                if (string.IsNullOrEmpty(downloadUrl)) continue;

                result.Add(new LumaMod
                {
                    Name = gameName,
                    DownloadUrl = downloadUrl,
                    Status = "✅",
                });
            }

            CrashReporter.Log($"[LumaService.FetchReleasesModsAsync] Found {result.Count} mods from release assets");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[LumaService.FetchReleasesModsAsync] Failed — {ex.Message}");
        }
        return result;
    }

    /// <summary>
    /// Merges wiki mods with release asset mods using wiki-wins priority:
    /// 1. Wiki entry with any URL → keep as-is, discard release asset
    /// 2. Wiki entry with NO URL → fill in DownloadUrl from matching release asset
    /// 3. No wiki entry → add release asset as new LumaMod
    /// Matching uses NormalizeForLookup for fuzzy name comparison.
    /// </summary>
    public static List<LumaMod> MergeLumaMods(
        List<LumaMod> wikiMods,
        List<LumaMod> releaseMods,
        Dictionary<string, LumaExtraModEntry>? manifestExtraMods = null)
    {
        // Build lookup from normalized name → release mod
        var releaseByNorm = new Dictionary<string, LumaMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var rm in releaseMods)
        {
            var norm = NormalizeForMerge(rm.Name);
            if (!string.IsNullOrEmpty(norm) && !releaseByNorm.ContainsKey(norm))
                releaseByNorm[norm] = rm;
        }

        var merged = new List<LumaMod>(wikiMods.Count + releaseMods.Count);
        var wikiNorms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var wm in wikiMods)
        {
            var norm = NormalizeForMerge(wm.Name);
            // Wiki names can carry a bracketed suffix the release zip lacks:
            // "Metro Redux (2033 and Last Light)" vs Luma-Metro_Redux.zip
            var baseNorm = NormalizeForMerge(StripBracketed(wm.Name));
            wikiNorms.Add(norm);
            wikiNorms.Add(baseNorm);

            // Case 2: wiki entry has no download URL and no Nexus URL — fill in from release asset
            if (wm.DownloadUrl == null && wm.NexusUrl == null
                && (releaseByNorm.TryGetValue(norm, out var match)
                    || releaseByNorm.TryGetValue(baseNorm, out match)))
            {
                merged.Add(new LumaMod
                {
                    Name        = wm.Name,
                    Author      = wm.Author,
                    DownloadUrl = match.DownloadUrl,  // from release asset
                    NexusUrl    = wm.NexusUrl,
                    Status      = wm.Status,
                    SpecialNotes  = wm.SpecialNotes,
                    FeatureNotes  = wm.FeatureNotes,
                    IsGenericLuma = wm.IsGenericLuma,
                    RequiresDgVoodoo = wm.RequiresDgVoodoo,
                    DgVoodooVersion  = wm.DgVoodooVersion,
                });
            }
            else
            {
                // Cases 1 & default — keep wiki entry unchanged
                merged.Add(wm);
            }
        }

        // Case 3: release mods with no wiki entry
        foreach (var rm in releaseMods)
        {
            var norm = NormalizeForMerge(rm.Name);
            if (!wikiNorms.Contains(norm))
            {
                wikiNorms.Add(norm);
                merged.Add(rm);
            }
        }

        // Case 4: manifest-defined extra Luma mods (e.g. Nexus Mods releases not yet on the Luma wiki).
        // Wiki and GitHub release entries always win on conflict.
        if (manifestExtraMods != null)
        {
            foreach (var (name, entry) in manifestExtraMods)
            {
                if (string.IsNullOrWhiteSpace(name) || entry == null) continue;
                if (string.IsNullOrWhiteSpace(entry.DownloadUrl)
                    && string.IsNullOrWhiteSpace(entry.NexusUrl)
                    && string.IsNullOrWhiteSpace(entry.DiscordUrl))
                    continue;
                var norm = NormalizeForMerge(name);
                if (string.IsNullOrEmpty(norm) || wikiNorms.Contains(norm)) continue;
                wikiNorms.Add(norm);
                merged.Add(ToLumaMod(name, entry));
            }
        }

        return merged;
    }

    public static LumaMod ToLumaMod(string name, LumaExtraModEntry entry) => new()
    {
        Name             = name,
        Author           = entry.Author ?? "",
        DownloadUrl      = string.IsNullOrWhiteSpace(entry.DownloadUrl) ? null : entry.DownloadUrl.Trim(),
        NexusUrl         = string.IsNullOrWhiteSpace(entry.NexusUrl) ? null : entry.NexusUrl.Trim(),
        DiscordUrl       = string.IsNullOrWhiteSpace(entry.DiscordUrl) ? null : entry.DiscordUrl.Trim(),
        Status           = string.IsNullOrWhiteSpace(entry.Status) ? "✅" : entry.Status.Trim(),
        SpecialNotes     = string.IsNullOrWhiteSpace(entry.SpecialNotes) ? null : entry.SpecialNotes.Trim(),
        FeatureNotes     = string.IsNullOrWhiteSpace(entry.FeatureNotes) ? null : entry.FeatureNotes.Trim(),
        RequiresDgVoodoo = entry.RequiresDgVoodoo == true,
        DgVoodooVersion  = string.IsNullOrWhiteSpace(entry.DgVoodooVersion) ? null : entry.DgVoodooVersion.Trim(),
    };

    private static string StripBracketed(string name)
        => System.Text.RegularExpressions.Regex.Replace(name, @"\s*\([^)]*\)", "").Trim();

    private static string NormalizeForMerge(string name)
    {
        // Lowercase, strip punctuation except spaces, collapse spaces
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (char.IsWhiteSpace(c)) sb.Append(' ');
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString().Trim(), @"\s+", " ");
    }

    // ── Update detection ──────────────────────────────────────────────────────────

    private static string LumaReleasesApi => LumaSource.LatestReleaseApi;

    /// <summary>
    /// Fetches the latest Luma-Framework release tag from GitHub and extracts the
    /// build number (e.g. "latest-428" → 428). Returns 0 on failure.
    /// </summary>
    public int LastKnownBuildNumber { get; private set; }

    public async Task<int> GetLatestBuildNumberAsync()
    {
        try
        {
            var release = await _releases.GetReleaseAsync(LumaReleasesApi).ConfigureAwait(false);
            if (release == null)
            {
                CrashReporter.Log($"[LumaService.GetLatestBuildNumberAsync] GitHub API request failed");
                return 0;
            }
            var tagName = release.Tag;
            // Tag format: "latest-428"
            var dashIdx = tagName.LastIndexOf('-');
            if (dashIdx >= 0 && int.TryParse(tagName[(dashIdx + 1)..], out var buildNumber))
            {
                LastKnownBuildNumber = buildNumber;
                return buildNumber;
            }
            CrashReporter.Log($"[LumaService.GetLatestBuildNumberAsync] Could not parse build number from tag '{tagName}'");
            return 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[LumaService.GetLatestBuildNumberAsync] Failed — {ex.Message}");
            return 0;
        }
    }

    /// <inheritdoc />
    public async Task<bool> CheckForUpdateAsync(LumaInstalledRecord record)
    {
        if (record.InstalledBuildNumber <= 0) return false; // no version info — can't compare
        var latest = await GetLatestBuildNumberAsync().ConfigureAwait(false);
        return latest > 0 && latest > record.InstalledBuildNumber;
    }

    // ── Install from local archive (drag-drop / file watcher) ─────────────────────

    /// <summary>
    /// Installs a Luma mod from a local archive (zip or 7z) to the game folder.
    /// Handles game-name subfolders, skips reshade.ini and ReShade DLLs from the archive
    /// (callers install ReShade afterwards via ApplyLumaPostInstallAsync).
    /// </summary>
    public async Task<LumaInstalledRecord> InstallFromArchiveAsync(
        string archivePath,
        string gameInstallPath,
        bool is32Bit,
        IEnumerable<string>? selectedShaderPacks = null,
        string? screenshotSavePath = null,
        string? overlayHotkey = null,
        string? screenshotHotkey = null,
        string? gameName = null,
        Func<List<string>, Task<string?>>? folderPicker = null,
        string? store = null,
        Func<LumaFormat, Task<string?>>? beforeExtract = null,
        bool mergeIni = true)
    {
        var installedFiles = new List<string>();
        var format = LumaFormat.ReShadeAddon;
        var previous = GetRecordByPath(gameInstallPath);
        using var deployed = new DeployLog();

        // ── 1. Deploy reshade.ini FIRST (for AddonPath routing) ──
        try
        {
            _auxFileService.EnsureInisDir();
            // mergeIni false = the game keeps its own reshade.ini: only written when there is none
            if (File.Exists(AuxInstallService.RsIniPath)
                && (mergeIni || !File.Exists(Path.Combine(gameInstallPath, "reshade.ini"))))
            {
                _auxFileService.MergeRsIni(gameInstallPath, screenshotSavePath, overlayHotkey, screenshotHotkey, gameName);
                installedFiles.Add("reshade.ini");
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.InstallFromArchive] reshade.ini deploy failed — {ex.Message}"); }

        // ── 2. Extract archive ──
        var addonDeployPath = ModInstallService.GetAddonDeployPath(gameInstallPath);

        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = System.IO.Compression.ZipFile.OpenRead(archivePath);

            // Detect game-name subfolder prefix to strip
            var prefix = DetectSubfolderPrefix(archive.Entries.Select(e => e.FullName));

            // If no single prefix found, check for multiple valid candidates and ask user
            if (string.IsNullOrEmpty(prefix) && folderPicker != null)
            {
                var entryPaths = archive.Entries.Select(e => e.FullName).Where(p => !string.IsNullOrEmpty(p)).ToList();
                var topFolders = entryPaths
                    .Select(p => { var idx = p.IndexOfAny(new[] { '/', '\\' }); return idx > 0 ? p[..(idx + 1)] : null; })
                    .Where(f => f != null && !f.TrimStart('/').TrimStart('\\').StartsWith("("))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var validFolders = topFolders.Where(f =>
                {
                    bool hasLuma = entryPaths.Any(p => p.StartsWith(f!, StringComparison.OrdinalIgnoreCase)
                        && p.Length > f!.Length && p[f.Length..].StartsWith("Luma", StringComparison.OrdinalIgnoreCase));
                    bool hasDxgi = entryPaths.Any(p => p.Equals(f + "dxgi.dll", StringComparison.OrdinalIgnoreCase));
                    return hasLuma || hasDxgi;
                }).ToList();

                if (validFolders.Count > 1)
                {
                    var folderNames = validFolders.Select(f => f!.TrimEnd('/', '\\')).ToList();
                    var chosen = await folderPicker(folderNames!);
                    if (chosen == null)
                    {
                        return new LumaInstalledRecord
                        {
                            GameName = gameName ?? Path.GetFileNameWithoutExtension(archivePath),
                            InstallPath = gameInstallPath,
                            Store = store ?? "",
                            DownloadUrl = $"local:{Path.GetFileName(archivePath)}",
                            InstalledFiles = new List<string>(),
                            InstalledAt = DateTime.UtcNow,
                            InstalledBuildNumber = 0,
                        };
                    }
                    prefix = validFolders.FirstOrDefault(f => f!.TrimEnd('/', '\\').Equals(chosen, StringComparison.OrdinalIgnoreCase)) ?? chosen + "/";
                }
            }

            format = DetectZipFormat(archive, prefix ?? "");
            bool hasBundledDgVoodoo = archive.Entries.Any(e =>
                !string.IsNullOrEmpty(e.Name)
                && (string.IsNullOrEmpty(prefix) || e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                && e.Name.Equals("dgVoodoo.conf", StringComparison.OrdinalIgnoreCase));
            CrashReporter.Log($"[LumaService.InstallFromArchive] '{Path.GetFileName(archivePath)}' is the {format} format{(hasBundledDgVoodoo ? " (bundled dgVoodoo2)" : "")}");
            CheckBridgeHost(gameInstallPath, format, hasBundledDgVoodoo);
            if (beforeExtract != null && await beforeExtract(format) is { } refusal)
                throw new LumaInstallRefusedException(refusal);

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;

                // Files in the archive's other folders (other games) aren't part of the chosen one
                if (!string.IsNullOrEmpty(prefix) && !entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && entry.FullName.IndexOfAny(new[] { '/', '\\' }) >= 0) continue;

                // Strip prefix
                var relativePath = entry.FullName;
                if (!string.IsNullOrEmpty(prefix) && relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    relativePath = relativePath[prefix.Length..];

                if (string.IsNullOrEmpty(relativePath)) continue;

                // reshade.ini, ReShade DLLs (Luma's own dxgi.dll in the standalone format and dgVoodoo2's d3d9/d3d8 are kept), nvngx_dlss.dll
                if (SkipArchiveFile(entry.Name, relativePath, format, hasBundledDgVoodoo)) continue;

                // Skip non-game files
                if (entry.Name.Equals("README.txt", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || entry.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.Contains("(Debug)", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.Contains("(Optional)", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.Contains("(Alternatives)", StringComparison.OrdinalIgnoreCase))
                    continue;

                // Route .addon files to the addon deploy path
                var isAddonFile = LumaPackage.IsAddonFile(entry.Name);
                var baseDir = isAddonFile ? addonDeployPath : gameInstallPath;
                var destPath = FileHelper.SafeCombine(baseDir, relativePath);
                if (destPath == null)
                {
                    CrashReporter.Log($"[LumaService.InstallFromArchive] Skipping archive entry outside the game folder: '{entry.FullName}'");
                    continue;
                }

                DeployFile(destPath, relativePath, format, hasBundledDgVoodoo, gameInstallPath, previous, deployed,
                    () => entry.ExtractToFile(destPath, overwrite: true));
                installedFiles.Add(relativePath);
            }
            RemoveFilesOfOtherFormat(previous, installedFiles, format, gameInstallPath, addonDeployPath);
        }
        else if (archivePath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
        {
            // Extract to temp, then copy with prefix stripping
            var tempDir = Path.Combine(Path.GetTempPath(), "RHI_Luma_" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Directory.CreateDirectory(tempDir);
                var sevenZipExe = AppPaths.Bundled7Zip;
                var psi = new System.Diagnostics.ProcessStartInfo(sevenZipExe, $"x \"{archivePath}\" -o\"{tempDir}\" -y")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var proc = System.Diagnostics.Process.Start(psi)
                    ?? throw new IOException("Couldn't start 7-Zip to extract the Luma archive.");
                if (!proc.WaitForExit(60000))
                {
                    // A timed-out extraction may be partial: never deploy it
                    try { proc.Kill(entireProcessTree: true); proc.WaitForExit(5000); }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                    { CrashReporter.Log($"[LumaService.InstallFromArchive] Failed to kill timed-out 7z — {ex.Message}"); }
                    throw new IOException("Extracting the Luma archive timed out. Nothing was installed.");
                }
                if (proc.ExitCode >= 2) // 7z: 1 = warnings only, 2+ = error
                    throw new IOException($"Extracting the Luma archive failed (7-Zip exit code {proc.ExitCode}). Nothing was installed.");

                // Find the content root (strip game-name subfolder)
                var contentRoot = tempDir;
                var validCandidates = DetectContentRootCandidates(tempDir);

                if (validCandidates.Count == 1)
                {
                    contentRoot = validCandidates[0];
                }
                else if (validCandidates.Count > 1)
                {
                    // Multiple valid folders — ask the user to pick
                    if (folderPicker != null)
                    {
                        var folderNames = validCandidates.Select(Path.GetFileName).ToList()!;
                        var chosen = await folderPicker(folderNames!);
                        if (chosen == null)
                        {
                            CrashReporter.Log("[LumaService.InstallFromArchive] User cancelled folder selection");
                            return new LumaInstalledRecord
                            {
                                GameName = gameName ?? Path.GetFileNameWithoutExtension(archivePath),
                                InstallPath = gameInstallPath,
                                Store = store ?? "",
                                DownloadUrl = $"local:{Path.GetFileName(archivePath)}",
                                InstalledFiles = new List<string>(),
                                InstalledAt = DateTime.UtcNow,
                                InstalledBuildNumber = 0,
                            };
                        }
                        contentRoot = validCandidates.FirstOrDefault(d =>
                            Path.GetFileName(d).Equals(chosen, StringComparison.OrdinalIgnoreCase)) ?? tempDir;
                    }
                    else
                    {
                        // No picker available — use the first valid candidate
                        contentRoot = validCandidates[0];
                        CrashReporter.Log($"[LumaService.InstallFromArchive] Multiple candidates found, using first: '{Path.GetFileName(contentRoot)}'");
                    }
                }
                else
                {
                    // No valid candidates with Luma/ or dxgi.dll — check for single subfolder fallback
                    var allSubdirs = Directory.GetDirectories(tempDir)
                        .Where(d => !Path.GetFileName(d).StartsWith("("))
                        .ToArray();
                    if (allSubdirs.Length == 1)
                        contentRoot = allSubdirs[0];
                }

                var rootDxgi = Path.Combine(contentRoot, LumaPackage.StandaloneDll);
                format = LumaPackage.Detect(Directory.GetFiles(contentRoot).Select(f => Path.GetFileName(f)),
                    File.Exists(rootDxgi) && AuxInstallService.IsReShadeFileStrict(rootDxgi));
                bool hasBundledDgVoodoo = Directory.GetFiles(contentRoot, "dgVoodoo.conf", SearchOption.AllDirectories).Length > 0;
                CrashReporter.Log($"[LumaService.InstallFromArchive] '{Path.GetFileName(archivePath)}' is the {format} format{(hasBundledDgVoodoo ? " (bundled dgVoodoo2)" : "")}");
                CheckBridgeHost(gameInstallPath, format, hasBundledDgVoodoo);
                if (beforeExtract != null && await beforeExtract(format) is { } refusal)
                    throw new LumaInstallRefusedException(refusal);

                foreach (var file in Directory.GetFiles(contentRoot, "*", SearchOption.AllDirectories))
                {
                    var relativePath = Path.GetRelativePath(contentRoot, file);
                    var fileName = Path.GetFileName(file);

                    // Skip README, images, debug/optional folders; reshade.ini, ReShade DLLs, nvngx_dlss.dll
                    if (fileName.Equals("README.txt", StringComparison.OrdinalIgnoreCase)
                        || fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                        || fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        || relativePath.Contains("(Debug)", StringComparison.OrdinalIgnoreCase)
                        || relativePath.Contains("(Optional)", StringComparison.OrdinalIgnoreCase)
                        || relativePath.Contains("(Alternatives)", StringComparison.OrdinalIgnoreCase)
                        || SkipArchiveFile(fileName, relativePath, format, hasBundledDgVoodoo))
                        continue;

                    var isAddonFile = LumaPackage.IsAddonFile(fileName);
                    var baseDir = isAddonFile ? addonDeployPath : gameInstallPath;
                    var destPath = FileHelper.SafeCombine(baseDir, relativePath);
                    if (destPath == null)
                    {
                        CrashReporter.Log($"[LumaService.InstallFromArchive] Skipping archive entry outside the game folder: '{relativePath}'");
                        continue;
                    }

                    DeployFile(destPath, relativePath, format, hasBundledDgVoodoo, gameInstallPath, previous, deployed,
                        () => File.Copy(file, destPath, overwrite: true));
                    installedFiles.Add(relativePath);
                }
                RemoveFilesOfOtherFormat(previous, installedFiles, format, gameInstallPath, addonDeployPath);
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (Exception ex) { CrashReporter.Log($"[LumaService.InstallFromArchiveAsync] Temp dir cleanup failed — {ex.Message}"); }
            }
        }

        // ── 3. ReShade ──
        // Not deployed here: ApplyLumaPostInstallAsync installs RHI's ReShade through the normal
        // install path, which checks for a foreign dxgi.dll (OptiScaler, DXVK, Special K, ENB)
        // and backs it up. Copying ReShade over dxgi.dll here bypassed both.

        // ── 4. Deploy shaders ──
        try
        {
            var exclLuma2 = selectedShaderPacks == null ? null : await Task.Run(() =>
                selectedShaderPacks.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(id => id, id => _shaderPackService.GetExcludedFiles(id),
                    StringComparer.OrdinalIgnoreCase));
            _shaderPackService.SyncGameFolder(gameInstallPath, selectedShaderPacks, exclLuma2);
            // Only track the files when the folder is RHI's (see InstallAsync).
            var rsDir = Path.Combine(gameInstallPath, ShaderPackService.GameReShadeShaders);
            if (Directory.Exists(rsDir) && !_shaderPackService.IsManagedByRdxc(gameInstallPath))
                CrashReporter.Log($"[LumaService.InstallFromArchive] reshade-shaders in '{gameInstallPath}' isn't RHI-managed; not tracking its files");
            else if (Directory.Exists(rsDir))
            {
                foreach (var file in Directory.GetFiles(rsDir, "*", SearchOption.AllDirectories))
                    installedFiles.Add(Path.GetRelativePath(gameInstallPath, file));
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[LumaService.InstallFromArchive] Shader deploy failed — {ex.Message}"); }

        // ── 5. Save record ──
        var record = new LumaInstalledRecord
        {
            GameName = gameName ?? Path.GetFileNameWithoutExtension(archivePath),
            InstallPath = gameInstallPath,
            Store = store ?? "",
            DownloadUrl = $"local:{Path.GetFileName(archivePath)}",
            InstalledFiles = installedFiles,
            FileHashes = deployed.Hashes,
            InstalledAt = DateTime.UtcNow,
            InstalledBuildNumber = 0,
            Standalone = format == LumaFormat.Standalone,
        };
        SaveRecord(record);
        CrashReporter.Log($"[LumaService.InstallFromArchive] Installed {installedFiles.Count} files to '{gameInstallPath}'");
        return record;
    }

    /// <summary>
    /// Detects a common game-name subfolder prefix in archive entries.
    /// Returns the prefix to strip (e.g. "Call of Duty Black Ops III/") or empty string.
    /// Filters out folders starting with '(' (Alternatives, Debug, Optional) before checking.
    /// </summary>
    private static string DetectSubfolderPrefix(IEnumerable<string> entryPaths)
    {
        var paths = entryPaths.Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (paths.Count == 0) return "";

        // Get all unique top-level folder names
        var topFolders = paths
            .Select(p =>
            {
                var slashIdx = p.IndexOfAny(new[] { '/', '\\' });
                return slashIdx > 0 ? p[..(slashIdx + 1)] : null;
            })
            .Where(f => f != null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (topFolders.Count == 0) return "";

        // Filter out folders starting with '(' (Alternatives, Debug, Optional, etc.)
        var candidates = topFolders
            .Where(f => !f!.TrimStart('/').TrimStart('\\').StartsWith("("))
            .ToList();

        // Among remaining candidates, find ones that contain Luma/ or dxgi.dll
        var validCandidates = candidates.Where(candidate =>
        {
            bool hasLuma = paths.Any(p =>
                p.StartsWith(candidate!, StringComparison.OrdinalIgnoreCase)
                && p.Length > candidate!.Length
                && p[candidate.Length..].StartsWith("Luma", StringComparison.OrdinalIgnoreCase));
            bool hasDxgi = paths.Any(p =>
                p.Equals(candidate + "dxgi.dll", StringComparison.OrdinalIgnoreCase));
            return hasLuma || hasDxgi;
        }).ToList();

        if (validCandidates.Count == 1)
            return validCandidates[0]!;

        // Fallback: original logic for single-folder archives
        if (topFolders.Count == 1)
        {
            var candidate = topFolders[0]!;
            bool hasLuma = paths.Any(p =>
                p.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)
                && p.Length > candidate.Length
                && p[candidate.Length..].StartsWith("Luma", StringComparison.OrdinalIgnoreCase));
            bool hasDxgi = paths.Any(p =>
                p.Equals(candidate + "dxgi.dll", StringComparison.OrdinalIgnoreCase));
            if (hasLuma || hasDxgi)
                return candidate;
        }

        return "";
    }

    /// <summary>
    /// Detects valid game content folders in a 7z extraction directory.
    /// Filters out folders starting with '(' and returns folders containing Luma/ or dxgi.dll.
    /// </summary>
    private static List<string> DetectContentRootCandidates(string tempDir)
    {
        var subdirs = Directory.GetDirectories(tempDir);

        // Filter out folders starting with '(' (Alternatives, Debug, Optional, etc.)
        var candidates = subdirs
            .Where(d => !Path.GetFileName(d).StartsWith("("))
            .ToList();

        // Among remaining, find ones that contain Luma/ or dxgi.dll
        var valid = candidates.Where(d =>
            Directory.Exists(Path.Combine(d, "Luma"))
            || File.Exists(Path.Combine(d, "dxgi.dll")))
            .ToList();

        return valid;
    }

}

/// <summary>A Luma install that was stopped before anything changed (the message says why).</summary>
public sealed class LumaInstallRefusedException : Exception
{
    public LumaInstallRefusedException(string message) : base(message) { }
}
