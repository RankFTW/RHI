// NvidiaDriverHelpers.cs -- pure helpers for NVIDIA driver updates (unit-tested, no I/O): version compare, the
// GeForce Experience lookup URL and answer parser, setup.cfg / presentations.cfg edits and the component table.
// Method after TinyNvidiaUpdateChecker (GPL-3.0), written from scratch. Plan: docs/nvidia-driver-updates-plan.md.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

/// <summary>What NVIDIA's lookup says the newest driver is.</summary>
public sealed record NvidiaDriverInfo(
    string Version,
    DateTimeOffset? Released,
    string DownloadUrl,
    string DetailsUrl,
    long SizeBytes,
    bool IsBeta,
    bool IsWhql);

/// <summary>One optional part of the driver package.</summary>
public sealed record NvidiaDriverComponent(string Id, string Label, string Note, bool DefaultOn, bool LockedOn, bool LaptopOnly, string[] Folders);

public static class NvidiaDriverHelpers
{
    public const string LookupBase =
        "https://gfwsl.geforce.com/nvidia_web_services/controller.gfeclientcontent.NG.php/com.nvidia.services.GFEClientContent_NG.getDispDrvrByDevid/";

    // ── Versions ─────────────────────────────────────────────────────────────────

    /// <summary>"621.47" -> (621, 47). Minor is read as a number (the driver string writes it as two digits). False when unparsable.</summary>
    public static bool TryParseVersion(string? text, out int major, out int minor)
    {
        major = minor = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('.');
        if (parts.Length < 1 || parts.Length > 2) return false;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out major)) return false;
        if (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor)) return false;
        return true;
    }

    /// <summary>Negative when a is older than b, 0 when equal, positive when newer. Null when either is unparsable.</summary>
    public static int? Compare(string? a, string? b)
    {
        if (!TryParseVersion(a, out var am, out var an) || !TryParseVersion(b, out var bm, out var bn)) return null;
        return am != bm ? am.CompareTo(bm) : an.CompareTo(bn);
    }

    /// <summary>True only when <paramref name="latest"/> is strictly newer than <paramref name="installed"/>.</summary>
    public static bool IsNewer(string? latest, string? installed) => Compare(latest, installed) is > 0;

    // ── Lookup request ───────────────────────────────────────────────────────────

    /// <summary>"PCI\VEN_10DE&amp;DEV_2B85&amp;SUBSYS_416F1458&amp;REV_A1\..." -> "2B85_10DE_416F_1458". Null when it isn't an NVIDIA PCI id.</summary>
    public static string? BuildDida(string? pnpId)
    {
        if (string.IsNullOrWhiteSpace(pnpId)) return null;
        var ven = Regex.Match(pnpId, @"VEN_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        var dev = Regex.Match(pnpId, @"DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        var sub = Regex.Match(pnpId, @"SUBSYS_([0-9A-F]{4})([0-9A-F]{4})", RegexOptions.IgnoreCase);
        if (!ven.Success || !dev.Success || !sub.Success) return null;
        if (!ven.Groups[1].Value.Equals("10DE", StringComparison.OrdinalIgnoreCase)) return null;
        // SUBSYS is device(low 16 bits) then vendor: 416F1458 = 416F (low) 1458 (high)
        return $"{dev.Groups[1].Value}_{ven.Groups[1].Value}_{sub.Groups[1].Value}_{sub.Groups[2].Value}".ToUpperInvariant();
    }

    /// <summary>The full lookup URL (JSON parameter URL-encoded).</summary>
    public static string BuildLookupUrl(string dida, bool laptop, bool studio, int osBuild)
    {
        var json = "{\"dIDa\":[\"" + dida + "\"],\"osC\":\"10.0\",\"osB\":\"" + osBuild.ToString(CultureInfo.InvariantCulture)
            + "\",\"is6\":\"1\",\"lg\":\"1033\",\"iLp\":\"" + (laptop ? "1" : "0")
            + "\",\"prvMd\":\"0\",\"gcV\":\"3.28.0.417\",\"gIsB\":\"0\",\"dch\":\"1\",\"upCRD\":\"" + (studio ? "1" : "0")
            + "\",\"isCRD\":\"" + (studio ? "1" : "0") + "\"}";
        return LookupBase + Uri.EscapeDataString(json);
    }

    // ── Lookup answer ────────────────────────────────────────────────────────────

    /// <summary>Reads the answer; null when there is no driver in it. Fields may be strings or numbers.</summary>
    public static NvidiaDriverInfo? ParseAnswer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            // getDispDrvrByDevid answers with DriverAttributes; nvidia.com's AjaxDriverService with IDS[0].downloadInfo
            JsonElement di;
            if (doc.RootElement.TryGetProperty("DriverAttributes", out var attrs) && attrs.ValueKind == JsonValueKind.Object)
                di = attrs;
            else if (doc.RootElement.TryGetProperty("IDS", out var ids) && ids.ValueKind == JsonValueKind.Array && ids.GetArrayLength() > 0
                && ids[0].ValueKind == JsonValueKind.Object && ids[0].TryGetProperty("downloadInfo", out var info) && info.ValueKind == JsonValueKind.Object)
                di = info;
            else return null;

            var version = Str(di, "Version");
            // DownloadURLAdmin = the standard nvidia.com package (the -g one is GeForce Experience's build)
            var url = Str(di, "DownloadURLAdmin") is { Length: > 0 } admin ? admin : Str(di, "DownloadURL");
            if (!TryParseVersion(version, out _, out _) || string.IsNullOrEmpty(url)) return null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
            return new NvidiaDriverInfo(
                version!.Trim(),
                ParseDate(Str(di, "ReleaseDateTime")),
                url,
                Str(di, "DetailsURL") ?? "",
                ParseSize(Str(di, "DownloadURLFileSize")),
                Str(di, "IsBeta") is "1" or "true" or "True",
                Str(di, "IsWHQL") is "1" or "true" or "True");
        }
        catch (JsonException) { return null; }
    }

    private static string? Str(JsonElement e, string name)
    {
        foreach (var p in e.EnumerateObject())
        {
            if (!p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            return p.Value.ValueKind switch
            {
                JsonValueKind.String => p.Value.GetString(),
                JsonValueKind.Number => p.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null,
            };
        }
        return null;
    }

    /// <summary>"2026-12-01T00:00:00+0000" (offset without a colon) and the usual forms.</summary>
    public static DateTimeOffset? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var fixedText = Regex.Replace(text.Trim(), @"([+-]\d\d)(\d\d)$", "$1:$2");
        return DateTimeOffset.TryParse(fixedText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }

    /// <summary>"1.04 GB" / "850 MB" / "123456" -> bytes; 0 when unknown.</summary>
    public static long ParseSize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var m = Regex.Match(text.Trim(), @"^([0-9]+(?:[.,][0-9]+)?)\s*(KB|MB|GB|B)?$", RegexOptions.IgnoreCase);
        if (!m.Success) return 0;
        if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return 0;
        double mult = m.Groups[2].Value.ToUpperInvariant() switch { "KB" => 1024d, "MB" => 1024d * 1024, "GB" => 1024d * 1024 * 1024, _ => 1d };
        return (long)(n * mult);
    }

    // ── Components ───────────────────────────────────────────────────────────────

    public const string DisplayDriverId = "Display.Driver";

    /// <summary>The optional parts, in the order shown. NvTelemetry is never offered (always dropped). No NVIDIA Control Panel:
    /// current drivers don't bundle it (it comes from the Microsoft Store).</summary>
    public static readonly NvidiaDriverComponent[] Components =
    {
        new("Display.Driver", N("Display driver"), N("Required"), true, true, false, new[] { "Display.Driver" }),
        new("HDAudio", N("HD Audio driver"), N("HDMI / DisplayPort sound (TVs)"), false, false, false, new[] { "HDAudio" }),
        new("PhysX", N("PhysX"), N("Older games"), false, false, false, new[] { "PhysX" }),
        new("NvApp", N("NVIDIA App"), N("Extra RTX Video settings need it"), false, false, false,
            new[] { "NvApp", "NvApp.MessageBus", "NvBackend", "NvContainer", "GFExperience", "GFExperience.NvStreamSrv" }),
        new("NVPCF", N("Power management (NVPCF, PPC, Optimus)"), N("Laptops"), true, true, true, new[] { "NVPCF", "PPC", "Display.Optimus" }),
    };

    /// <summary>
    /// Package names in a component's .nvi "requires" list that aren't the folder name (from TinyNvidiaUpdateChecker's
    /// observations of real packages).
    /// </summary>
    private static readonly Dictionary<string, string> RequiresNameToFolder = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Display.GFExperience"] = "GFExperience",
        ["Display.NvApp.MessageBus"] = "NvApp.MessageBus",
        ["Display.NvApp.NvBackend"] = "NvBackend",
        ["Display.NvApp.NvCPL"] = "NvCpl",
        ["NvNodejs"] = "nodejs",
        ["NvContainer.MessageBus"] = "NvContainer",
        ["NvContainer.AIUser"] = "NvContainer",
        ["NvContainer.LocalSystem"] = "NvContainer",
        ["NvContainer.ServiceUser"] = "NvContainer",
        ["NvContainer.Session"] = "NvContainer",
        ["NvContainer.NvapiMonitor"] = "NvContainer",
        ["NvContainer.User"] = "NvContainer",
        ["NvContainerLocalSystem"] = "NvContainer",
        ["VirtualAudio.Driver"] = "NvVAD",
        ["GpxCommon.Oss"] = "Display.Driver",
    };

    /// <summary>
    /// The folders a component's .nvi file says it requires (<c>dependencies/package type="requires"</c>), mapped to
    /// folder names. Empty when the text isn't XML.
    /// </summary>
    public static List<string> ReadNviRequires(string nviXml)
    {
        var result = new List<string>();
        try
        {
            var doc = XDocument.Parse(nviXml);
            foreach (var deps in doc.Root?.Elements().Where(e => e.Name.LocalName.Equals("dependencies", StringComparison.OrdinalIgnoreCase)) ?? Enumerable.Empty<XElement>())
                foreach (var p in deps.Elements())
                {
                    if (!string.Equals(p.Attribute("type")?.Value, "requires", StringComparison.OrdinalIgnoreCase)) continue;
                    var name = p.Attribute("package")?.Value?.Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    var folder = RequiresNameToFolder.TryGetValue(name, out var f) ? f : name;
                    if (!result.Contains(folder, StringComparer.OrdinalIgnoreCase)) result.Add(folder);
                }
        }
        catch (System.Xml.XmlException) { }
        return result;
    }

    /// <summary>Folders that are always kept next to the chosen components.</summary>
    public static readonly string[] AlwaysKeepFolders = { "NVI2" };
    public static readonly string[] AlwaysKeepFiles = { "EULA.txt", "license.txt", "ListDevices.txt", "setup.cfg", "setup.exe" };

    /// <summary>Component ids that should be installed: the chosen ones plus the locked ones (NVPCF only on laptops).</summary>
    public static HashSet<string> EffectiveComponents(IEnumerable<string> chosen, bool laptop)
    {
        var set = new HashSet<string>(chosen, StringComparer.OrdinalIgnoreCase);
        foreach (var c in Components)
            if (c.LockedOn && (!c.LaptopOnly || laptop)) set.Add(c.Id);
        return set;
    }

    /// <summary>Default selection for "Driver only".</summary>
    public static List<string> DefaultComponentIds(bool laptop)
        => Components.Where(c => (c.DefaultOn || c.LockedOn) && (!c.LaptopOnly || laptop)).Select(c => c.Id).ToList();

    /// <summary>
    /// Which top-level entries of the extracted folder to delete. Everything not kept goes: folders of unchosen components,
    /// unknown folders (NvTelemetry among them), loose files that aren't in the keep list.
    /// Folders a kept component requires (<paramref name="requires"/>: folder → required folders, read from each .nvi)
    /// are kept too, transitively, so NVIDIA's installer never misses a dependency.
    /// </summary>
    public static (List<string> DeleteFolders, List<string> DeleteFiles) PlanPrune(IEnumerable<string> topFolders, IEnumerable<string> topFiles, IEnumerable<string> chosen, bool laptop,
        IReadOnlyDictionary<string, List<string>>? requires = null)
    {
        var chosenSet = EffectiveComponents(chosen, laptop);
        var keepFolders = new HashSet<string>(AlwaysKeepFolders, StringComparer.OrdinalIgnoreCase);
        foreach (var c in Components)
            if (chosenSet.Contains(c.Id)) foreach (var f in c.Folders) keepFolders.Add(f);
        if (requires != null)
        {
            var queue = new Queue<string>(keepFolders);
            while (queue.Count > 0)
            {
                var folder = queue.Dequeue();
                var deps = requires.FirstOrDefault(kv => string.Equals(kv.Key, folder, StringComparison.OrdinalIgnoreCase)).Value;
                if (deps == null) continue;
                foreach (var d in deps)
                    if (keepFolders.Add(d)) queue.Enqueue(d);
            }
        }
        var keepFiles = new HashSet<string>(AlwaysKeepFiles, StringComparer.OrdinalIgnoreCase);
        return (topFolders.Where(f => !keepFolders.Contains(f)).ToList(), topFiles.Where(f => !keepFiles.Contains(f)).ToList());
    }

    public static string ComponentIdsToSetting(IEnumerable<string> ids) => string.Join(",", ids);

    public static List<string> ComponentIdsFromSetting(string? text, bool laptop)
    {
        if (string.IsNullOrWhiteSpace(text)) return DefaultComponentIds(laptop);
        var known = new HashSet<string>(Components.Select(c => c.Id), StringComparer.OrdinalIgnoreCase);
        return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(known.Contains).ToList();
    }

    // ── setup.cfg / presentations.cfg ────────────────────────────────────────────

    private static readonly string[] RemovedFileNames =
    {
        "${{EulaHtmlFile}}", "${{FunctionalConsentFile}}", "${{PrivacyPolicyFile}}",
    };

    /// <summary>
    /// Removes the three EULA / consent / privacy file nodes from setup.cfg so setup.exe doesn't look for the deleted
    /// files. Returns the new text, or null when the text isn't XML. <paramref name="removed"/> = nodes taken out.
    /// </summary>
    public static string? EditSetupCfg(string xml, out int removed)
    {
        removed = 0;
        try
        {
            var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
            var nodes = doc.Descendants()
                .Where(e => e.Name.LocalName == "file"
                    && e.Attribute("name")?.Value is { } n
                    && RemovedFileNames.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToList();
            foreach (var n in nodes) n.Remove();
            removed = nodes.Count;
            var sb = new StringBuilder();
            if (doc.Declaration != null) sb.Append(doc.Declaration).Append("\r\n");
            sb.Append(doc.ToString(SaveOptions.DisableFormatting));
            return sb.ToString();
        }
        catch (System.Xml.XmlException) { return null; }
    }

    /// <summary>Empties ProgressPresentationUrl and ProgressPresentationSelectedPackageUrl in NVI2\presentations.cfg.</summary>
    public static string EditPresentationsCfg(string text, out int changed)
    {
        int count = 0;
        var result = Regex.Replace(text,
            "(name\\s*=\\s*\"(?:ProgressPresentationUrl|ProgressPresentationSelectedPackageUrl)\"[^>]*?value\\s*=\\s*\")[^\"]*(\")",
            m => { count++; return m.Groups[1].Value + m.Groups[2].Value; }, RegexOptions.IgnoreCase);
        changed = count;
        return result;
    }
}
