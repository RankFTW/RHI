using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace RenoDXCommander;

/// <summary>
/// Builds a readable markdown game report from a GameCardViewModel,
/// saves it to disk, and places the file on the clipboard so it can
/// be pasted directly into Discord as a file attachment.
/// </summary>
public static class GameReportEncoder
{
    private static readonly string ReportsDir = RhiPaths.Combine("reports");

    public static async Task ShowAndCopyAsync(XamlRoot xamlRoot, GameCardViewModel card, MainViewModel vm)
    {
        // Gatekeep: ask user to correct overrides first
        var gateDlg = new ContentDialog
        {
            Title = "Before you submit",
            Content = new TextBlock
            {
                Text = "Please use the overrides on this panel to correct any wrong values " +
                       "(bitness, graphics API, game name, etc.) before generating a report. " +
                       "This helps us update the manifest faster.\n\n" +
                       "Have you corrected everything you can?",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
            },
            PrimaryButtonText = "Yes, continue",
            CloseButtonText = "Go back",
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var gateResult = await DialogService.ShowSafeAsync(gateDlg);
        if (gateResult != ContentDialogResult.Primary) return;

        // Show dialog with optional note
        var noteBox = new TextBox
        {
            PlaceholderText = "Describe the issue (optional)",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 80,
            MaxHeight = 160,
        };

        var dlg = new ContentDialog
        {
            Title = "Copy Game Report",
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = "This saves a report file and copies it to your clipboard. " +
                               "Paste it directly into Discord or attach it to a GitHub issue.",
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12,
                        Opacity = 0.7,
                    },
                    noteBox,
                },
            },
            PrimaryButtonText = "Copy to Clipboard",
            CloseButtonText = "Cancel",
            XamlRoot = xamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var result = await DialogService.ShowSafeAsync(dlg);
        if (result != ContentDialogResult.Primary) return;

        var report = BuildReport(card, vm, noteBox.Text?.Trim() ?? "");
        var markdown = FormatMarkdown(report);

        // Write to disk
        Directory.CreateDirectory(ReportsDir);
        var safeName = SanitizeFileName(card.GameName);
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        var fileName = $"{safeName}_{timestamp}.md";
        var filePath = Path.Combine(ReportsDir, fileName);
        await File.WriteAllTextAsync(filePath, markdown, Encoding.UTF8);

        // Place file on clipboard so Discord receives it as an attachment
        var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
        var dp = new DataPackage();
        dp.SetStorageItems(new[] { storageFile });
        dp.SetText(markdown); // fallback: plain text for apps that don't support file paste
        Clipboard.SetContent(dp);

        CrashReporter.Log($"[GameReportEncoder] Report file copied for '{card.GameName}' → {filePath}");
    }

    private static string FormatMarkdown(Dictionary<string, object?> r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# RHI Game Report — {r["gameName"]}");
        sb.AppendLine();
        sb.AppendLine($"- **Date:** {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- **RHI Version:** {r["rhiVersion"]}");
        sb.AppendLine($"- **Store:** {r["store"]}");
        if (r["originalStoreName"] is string osn && osn != (string?)r["gameName"])
            sb.AppendLine($"- **Original Store Name:** {osn}");
        sb.AppendLine();

        sb.AppendLine("## Game Info");
        sb.AppendLine();
        sb.AppendLine($"| Field | Value |");
        sb.AppendLine($"|-------|-------|");
        sb.AppendLine($"| Install Path | `{r["installPath"]}` |");
        sb.AppendLine($"| Engine | {r["engine"]} |");
        sb.AppendLine($"| Bitness | {((bool?)r["is32Bit"] == true ? "32-bit" : "64-bit")} |");
        sb.AppendLine($"| Graphics API | {r["graphicsApi"]} |");
        sb.AppendLine($"| Detected APIs | {r["detectedApis"]} |");
        sb.AppendLine($"| Rendering Path | {r["renderingPath"]} |");
        if (r["wikiMatch"] is string wm) sb.AppendLine($"| Wiki Match | {wm} |");
        if ((bool?)r["isLumaMode"] == true) sb.AppendLine($"| Luma Mode | Yes ({r["lumaMod"]}) |");
        if ((bool?)r["ueExtended"] == true) sb.AppendLine($"| UE-Extended | Yes |");
        if ((bool?)r["nativeHdr"] == true) sb.AppendLine($"| Native HDR | Yes |");
        if ((bool?)r["isREEngine"] == true) sb.AppendLine($"| RE Engine | Yes |");
        sb.AppendLine();

        // Detected vs Corrected diff
        if (r["detected"] is Dictionary<string, object?> det && r["corrected"] is Dictionary<string, object?> cor)
        {
            var diffs = new List<string>();
            if ($"{det["is32Bit"]}" != $"{cor["is32Bit"]}") diffs.Add($"Bitness: {(det["is32Bit"] is true ? "32-bit" : "64-bit")} → {(cor["is32Bit"] is true ? "32-bit" : "64-bit")}");
            if ($"{det["graphicsApi"]}" != $"{cor["graphicsApi"]}") diffs.Add($"API: {det["graphicsApi"]} → {cor["graphicsApi"]}");
            if (diffs.Count > 0)
            {
                sb.AppendLine("## Corrections (Detected → Overridden)");
                sb.AppendLine();
                foreach (var d in diffs) sb.AppendLine($"- {d}");
                sb.AppendLine();
            }
        }

        // Components
        if (r["components"] is List<Dictionary<string, string?>> comps)
        {
            sb.AppendLine("## Components");
            sb.AppendLine();
            sb.AppendLine("| Component | Status | Version | Filename |");
            sb.AppendLine("|-----------|--------|---------|----------|");
            foreach (var c in comps)
                sb.AppendLine($"| {c["name"]} | {c["status"]} | {c["version"]} | {c["filename"]} |");
            sb.AppendLine();
        }

        // Overrides
        if (r["overrides"] is Dictionary<string, object?> ov)
        {
            var ovLines = new List<string>();
            if (ov["bitnessOverride"] is string bov && bov != "Auto") ovLines.Add($"Bitness: {bov}");
            if (ov["sdrGammaOverride"] is string gamma && gamma != "Auto") ovLines.Add($"SDR gamma correction: {gamma}");
            if (ov["apiOverride"] is string aov && aov != "Auto") ovLines.Add($"API: {aov}");
            if (ov["reShadeChannelOverride"] is string rcov && rcov != "Global") ovLines.Add($"RS Channel: {rcov}");
            if (ov["folderOverride"] is string fov && !string.IsNullOrEmpty(fov)) ovLines.Add($"Folder: `{fov}`");
            if (ov["dllOverride"] is string dov && !string.IsNullOrEmpty(dov)) ovLines.Add($"ReShade DLL: {dov}");
            if (ov["dcDllOverride"] is string dcov && !string.IsNullOrEmpty(dcov)) ovLines.Add($"DC DLL: {dcov}");
            if (ov["wikiNameOverride"] is string wnov && !string.IsNullOrEmpty(wnov)) ovLines.Add($"Wiki Name: {wnov}");
            if ((bool?)ov["wikiExcluded"] == true) ovLines.Add("Wiki Excluded: Yes");
            if (ov.TryGetValue("rsLoadAsAsi", out var rsAsi) && rsAsi is true) ovLines.Add("ReShade loaded as ASI: Yes");
            if (ov.TryGetValue("rhiOverlayOff", out var ovOff) && ovOff is true) ovLines.Add("RHI overlay: Off");
            if (ov["shaderMode"] is string sm && !string.IsNullOrEmpty(sm)) ovLines.Add($"Shader Mode: {sm}");
            if (ov["addonMode"] is string am && !string.IsNullOrEmpty(am)) ovLines.Add($"Addon Mode: {am}");
            if (ov.TryGetValue("nrNexusSrVersion", out var srChoice) && srChoice is string choice)
                ovLines.Add($"NR Nexus SR selection: {choice}");
            if (ov["launchExe"] is string le && !string.IsNullOrEmpty(le)) ovLines.Add($"Launch Exe: `{le}`");

            // Update exclusions
            var excluded = new List<string>();
            if ((bool?)ov["updateExcludedRS"] == true) excluded.Add("RS");
            if ((bool?)ov["updateExcludedRDX"] == true) excluded.Add("RDX");
            if ((bool?)ov["updateExcludedUL"] == true) excluded.Add("RL");
            if ((bool?)ov["updateExcludedDC"] == true) excluded.Add("DC");
            if ((bool?)ov["updateExcludedOS"] == true) excluded.Add("OS");
            if (ov.TryGetValue("updateExcludedLuma", out var exLuma) && exLuma is true) excluded.Add("Luma");
            if (excluded.Count > 0) ovLines.Add($"Update Excluded: {string.Join(", ", excluded)}");

            if (ovLines.Count > 0)
            {
                sb.AppendLine("## Overrides");
                sb.AppendLine();
                foreach (var l in ovLines) sb.AppendLine($"- {l}");
                sb.AppendLine();
            }
        }

        // Addons
        if (r["addons"] is Dictionary<string, object?> addons)
        {
            var addonLines = new List<string>();
            if (addons["mode"] is string mode && mode != "Global") addonLines.Add($"Mode: {mode}");
            if (addons["enabled"] is List<string> enabled && enabled.Count > 0)
                addonLines.Add($"Enabled: {string.Join(", ", enabled)}");
            if (addons["perGameSelection"] is List<string> perGame && perGame.Count > 0)
                addonLines.Add($"Per-Game Selection: {string.Join(", ", perGame)}");

            if (addonLines.Count > 0)
            {
                sb.AppendLine("## Addons");
                sb.AppendLine();
                foreach (var l in addonLines) sb.AppendLine($"- {l}");
                sb.AppendLine();
            }
        }

        // User note
        if (r["userNote"] is string note && !string.IsNullOrEmpty(note))
        {
            sb.AppendLine("## User Note");
            sb.AppendLine();
            sb.AppendLine(note);
            sb.AppendLine();
        }

        // DLSS / Streamline
        if (r["dlssStreamline"] is Dictionary<string, object?> dlss)
        {
            sb.AppendLine("## DLSS / Streamline");
            sb.AppendLine();
            if (dlss["dlssVersion"] is string dv) sb.AppendLine($"- DLSS SR: {dv} (`{dlss["dlssPath"]}`)");
            if (dlss["dlssdVersion"] is string ddv) sb.AppendLine($"- DLSS RR: {ddv} (`{dlss["dlssdPath"]}`)");
            if (dlss["dlssgVersion"] is string dgv) sb.AppendLine($"- DLSS FG: {dgv} (`{dlss["dlssgPath"]}`)");
            if (dlss["streamlineVersion"] is string slv) sb.AppendLine($"- Streamline: {slv} (`{dlss["streamlineFolder"]}`)");
            if (dlss.TryGetValue("srPreset", out var srp) && srp is uint srVal && srVal != 0) sb.AppendLine($"- SR Preset: {PresetValueToName(srVal, DlssPresetService.SrPresets)}");
            if (dlss.TryGetValue("rrPreset", out var rrp) && rrp is uint rrVal && rrVal != 0) sb.AppendLine($"- RR Preset: {PresetValueToName(rrVal, DlssPresetService.RrPresets)}");
            if (dlss.TryGetValue("fgPreset", out var fgp) && fgp is uint fgVal && fgVal != 0) sb.AppendLine($"- FG Preset: {PresetValueToName(fgVal, DlssPresetService.FgPresets)}");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string PresetValueToName(uint value, (string Name, uint Value)[] presets)
    {
        var match = presets.FirstOrDefault(p => p.Value == value);
        return match.Name ?? $"0x{value:X}";
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.ToString().Trim();
    }

    internal static Dictionary<string, object?> BuildReport(GameCardViewModel card, MainViewModel vm, string userNote)
    {
        var gameName = card.GameName;
        var gns = App.Services.GetRequiredService<IGameNameService>();
        var peHeaderService = App.Services.GetRequiredService<IPeHeaderService>();
        var presetService = App.Services.GetRequiredService<DlssPresetService>();
        var updateService = App.Services.GetRequiredService<IUpdateService>();

        // Readable API strings (these reflect overrides already applied to the card)
        var apiStr = card.GraphicsApi.ToString();
        var detectedApisStr = card.DetectedApis.Count > 0
            ? string.Join(", ", card.DetectedApis.Select(a => a.ToString()))
            : card.GraphicsApiLabel;

        // ── Raw auto-detected values (before user overrides) ─────────────────
        // Bitness: re-detect from PE header to get the raw value
        bool autoIs32Bit = card.Is32Bit; // fallback
        if (!string.IsNullOrEmpty(card.InstallPath))
        {
            var rawMachine = peHeaderService.DetectGameArchitecture(card.InstallPath);
            autoIs32Bit = rawMachine == Services.MachineType.I386;
        }

        // Graphics API: if user has an API override, the card already shows the overridden value.
        // Re-detect the raw API to get the original auto-detected value.
        var autoApiStr = apiStr; // fallback
        // Per-store key: a name-only lookup never matched, so the detected API was always the overridden one
        var storeKey = Models.GameKey.From(gameName, card.Source ?? "").ToKey();
        if (gns.ApiOverrides.ContainsKey(storeKey) && !string.IsNullOrEmpty(card.InstallPath))
        {
            // Temporarily ignore the override by detecting fresh
            var rawApi = vm.DetectGraphicsApi(card.InstallPath, Models.EngineType.Unknown, null);
            autoApiStr = rawApi.ToString();
        }

        // Detected (auto) values — raw, before any user overrides
        var detected = new Dictionary<string, object?>
        {
            ["installPath"] = card.InstallPath,
            ["engine"] = card.EngineHint,
            ["is32Bit"] = autoIs32Bit,
            ["graphicsApi"] = autoApiStr,
            ["detectedApis"] = detectedApisStr,
            ["wikiMatch"] = card.NameUrl != null ? card.GameName : null,
        };

        // Corrected (user override) values — use composite key for per-store overrides
        var bitnessOv = gns.BitnessOverrides.TryGetValue(storeKey, out var bv) ? bv : "Auto";
        var apiOv = gns.ApiOverrides.TryGetValue(storeKey, out var av) ? string.Join(", ", av) : "Auto";
        var channelOv = vm.GetReShadeChannelOverride(gameName, card.Source ?? "") ?? "Global";
        var dxvkVariantOv = gns.DxvkVariantOverrides.TryGetValue(storeKey, out var dvv) ? dvv : "Global";
        var folderOv = gns.FolderOverrides.TryGetValue(storeKey, out var fv) ? fv : "";
        var wikiOv = vm.GetNameMapping(gameName);
        var dllOv = card.DllOverrideEnabled ? (card.RsInstalledFile ?? "") : "";
        var dcDllOv = "";

        var corrected = new Dictionary<string, object?>
        {
            ["installPath"] = card.InstallPath,
            ["engine"] = card.EngineHint,
            ["is32Bit"] = card.Is32Bit,
            ["graphicsApi"] = apiStr,
            ["detectedApis"] = detectedApisStr,
            ["wikiMatch"] = card.NameUrl != null ? card.GameName : null,
            ["bitnessOverride"] = bitnessOv,
            ["apiOverride"] = apiOv,
            ["reShadeChannelOverride"] = channelOv,
            ["folderOverride"] = folderOv,
            ["dllOverride"] = dllOv,
            ["dcDllOverride"] = dcDllOv,
            ["wikiNameOverride"] = wikiOv,
            ["renderingPath"] = card.RequiresVulkanInstall ? "Vulkan" : "DirectX",
        };

        // Components
        var components = new List<Dictionary<string, string?>>
        {
            new() { ["name"] = "ReShade", ["status"] = card.RsStatusText, ["version"] = card.RsInstalledVersion ?? "", ["filename"] = card.RsInstalledFile ?? "" },
            new() { ["name"] = "RenoDX", ["status"] = card.RdxStatusText, ["version"] = card.RdxInstalledVersion ?? "", ["filename"] = card.InstalledAddonFileName },
            new() { ["name"] = "ReLimiter", ["status"] = card.UlStatusText, ["version"] = card.UlInstalledVersion ?? "", ["filename"] = card.UlInstalledFile ?? "" },
            new() { ["name"] = "Display Commander", ["status"] = card.DcStatusText, ["version"] = card.DcInstalledVersion ?? "", ["filename"] = card.DcInstalledFile ?? "" },
            new() { ["name"] = "OptiScaler", ["status"] = card.OsStatusText, ["version"] = card.OsInstalledVersion ?? "", ["filename"] = card.OsInstalledFile ?? "" },
        };

        if (card.IsREEngineGame)
            components.Add(new() { ["name"] = "RE Framework", ["status"] = card.RefStatusText, ["version"] = "", ["filename"] = "" });

        if (card.AntiDeadzoneDll is { } proxy)
            components.Add(new() { ["name"] = "Anti-Deadzone", ["status"] = "Installed", ["filename"] = proxy });
        if (card.Gyro4AllRecord is { } gyro)
            components.Add(new() { ["name"] = "Gyro4All", ["status"] = "Installed", ["version"] = gyro.InstalledVersion, ["filename"] = gyro.DllName });

        if (card.IsLumaMode)
            components.Add(new() { ["name"] = "Luma", ["status"] = card.LumaStatusText, ["version"] = "", ["filename"] = "" });

        if (!string.IsNullOrEmpty(card.InstallPath) && NrNexusService.IsInstalledIn(card.InstallPath))
        {
            var srPath = NrNexusService.SrDllPath(card.InstallPath);
            var srVersion = File.Exists(srPath)
                ? DlssStreamlineService.FormatVersion(App.Services.GetRequiredService<IDlssStreamlineService>().GetFileVersion(srPath))
                : null;
            components.Add(new() { ["name"] = "NR Nexus private SR", ["status"] = srVersion == null ? "Missing" : "Installed",
                ["version"] = srVersion, ["filename"] = NrNexusService.CompanionFolder + "/" + NrNexusService.SrDllName });
        }

        // DLSS / Streamline
        Dictionary<string, object?>? dlssInfo = null;
        if (card.HasAnyDlssStreamline)
        {
            dlssInfo = new Dictionary<string, object?>
            {
                ["dlssVersion"] = card.DlssInstalledVersion,
                ["dlssPath"] = card.DlssDetection?.DlssPath,
                ["dlssdVersion"] = card.DlssdInstalledVersion,
                ["dlssdPath"] = card.DlssDetection?.DlssdPath,
                ["dlssgVersion"] = card.DlssgInstalledVersion,
                ["dlssgPath"] = card.DlssDetection?.DlssgPath,
                ["streamlineVersion"] = card.StreamlineInstalledVersion,
                ["streamlineFolder"] = card.DlssDetection?.StreamlineFolder,
            };

            // Add preset & FG Mode info if available
            if (presetService.IsSupported)
            {
                dlssInfo["srPreset"] = presetService.GetSrPreset(gameName, card.InstallPath);
                dlssInfo["rrPreset"] = presetService.GetRrPreset(gameName, card.InstallPath);
                dlssInfo["fgPreset"] = presetService.GetFgPreset(gameName, card.InstallPath);
                var fgModeVal = presetService.GetMfgMode(gameName, card.InstallPath);
                dlssInfo["fgMode"] = ControlCommands.FormatPresetName(DlssPresetService.MfgModeOptions, fgModeVal);
                dlssInfo["dmfgOn"] = fgModeVal == 4u;
            }
        }

        // Overrides
        var shaderMode = vm.GetPerGameShaderMode(gameName, card.Source ?? "");
        var addonMode = vm.GetPerGameAddonMode(gameName, card.Source ?? "");
        var overrides = new Dictionary<string, object?>
        {
            ["shaderMode"] = shaderMode,
            ["addonMode"] = addonMode,
            ["bitnessOverride"] = bitnessOv,
            ["apiOverride"] = apiOv,
            ["reShadeChannelOverride"] = channelOv,
            ["dxvkVariantOverride"] = dxvkVariantOv,
            ["folderOverride"] = folderOv,
            ["dllOverride"] = dllOv,
            ["dcDllOverride"] = dcDllOv,
            ["wikiNameOverride"] = wikiOv,
            ["wikiExcluded"] = vm.IsWikiExcluded(gameName),
            ["updateExcludedRS"] = vm.IsUpdateAllExcludedReShade(gameName, card.Source ?? ""),
            ["updateExcludedRDX"] = vm.IsUpdateAllExcludedRenoDx(gameName, card.Source ?? ""),
            ["updateExcludedUL"] = vm.IsUpdateAllExcludedUl(gameName, card.Source ?? ""),
            ["ulPinnedVersion"] = vm.GetUlPinnedVersion(gameName, card.Source ?? ""),
            ["customScreenshotFolder"] = vm.GetScreenshotFolder(gameName, card.Source ?? "") != null,
            ["ulMajorChoice"] = vm.GetUlMajorChoice(gameName, card.Source ?? "") ?? "auto",
            ["encoreKeepGameIntel"] = vm.GetRtxEncoreKeepGameIntel(gameName, card.Source ?? ""),
            ["nrNexusSrVersion"] = vm.GetNrNexusSrVersion(gameName, card.Source ?? "") is { Length: > 0 } selectedSr
                ? selectedSr : NrNexusService.IsInstalledIn(card.InstallPath ?? "") ? "Bundled" : null,
            ["updateExcludedDC"] = vm.IsUpdateAllExcludedDc(gameName, card.Source ?? ""),
            ["updateExcludedOS"] = vm.IsUpdateAllExcludedOs(gameName, card.Source ?? ""),
            ["updateExcludedLuma"] = vm.IsUpdateAllExcludedLuma(gameName, card.Source ?? ""),
            ["displayLayout"] = gns.DisplayLayoutOverrides.TryGetValue(gameName, out var layoutOv) ? DisplayLayoutService.Kind(layoutOv) : null,
            ["launchExe"] = gns.LaunchExeOverrides.TryGetValue(gameName, out var launchOv) ? launchOv : "",
            ["keepRsIniUpdated"] = vm.GetKeepRsIniUpdated(gameName, card.Source ?? ""),
            ["rsLoadAsAsi"] = vm.GetRsAsiMode(gameName, card.Source ?? ""),
            ["rhiOverlayOff"] = vm.IsOverlayDisabled(gameName, card.Source ?? ""),
            ["sdrGammaOverride"] = vm.GetGammaOverride(card.GameName, card.Source ?? ""),
            ["displayMode"] = vm.DisplayModesOn ? vm.ActiveDisplayModeName(card) : null,
            ["displayModeItems"] = vm.DisplayModesOn ? vm.DisplayModeStore.ItemsFor(ViewModels.MainViewModel.DisplayModeKey(card)).ToList() : null,
            ["tunePreset"] = vm.TunedStateFor(card)?.PresetName,
            ["customDlls"] = vm.CustomDlls.GetRecords(gameName, card.Source ?? "") is { Count: > 0 } customDlls
                ? customDlls.Select(r => $"{r.Source} -> {r.InstalledAs}").ToList()
                : null,
        };

        // Addons
        var enabledAddons = vm.Settings.EnabledGlobalAddons;
        List<string>? perGameAddons = null;
        gns.PerGameAddonSelection.TryGetValue(storeKey, out perGameAddons);
        var addons = new Dictionary<string, object?>
        {
            ["mode"] = addonMode,
            ["enabled"] = enabledAddons,
            ["perGameSelection"] = perGameAddons,
        };

        // Original store name
        var originalName = gns.GetOriginalStoreName(gameName);

        return new Dictionary<string, object?>
        {
            ["gameName"] = gameName,
            ["originalStoreName"] = originalName ?? gameName,
            ["installPath"] = card.InstallPath,
            ["store"] = card.Source,
            ["engine"] = card.EngineHint,
            ["is32Bit"] = card.Is32Bit,
            ["graphicsApi"] = apiStr,
            ["detectedApis"] = detectedApisStr,
            ["renderingPath"] = card.RequiresVulkanInstall ? "Vulkan" : "DirectX",
            ["isLumaMode"] = card.IsLumaMode,
            ["lumaMod"] = card.LumaMod?.Name,
            ["ueExtended"] = card.UseUeExtended,
            ["nativeHdr"] = card.IsNativeHdrGame,
            ["isREEngine"] = card.IsREEngineGame,
            ["isVacProtected"] = card.IsVacProtected,
            ["antiCheatFiles"] = string.Join(", ", AntiCheatDetector.Find(card.InstallPath, vm.StoreFolderOf(card))),
            ["frameWarpInstalled"] = !string.IsNullOrEmpty(card.InstallPath) && FrameWarpService.IsInstalledIn(card.InstallPath),
            ["reflex2WarpInstalled"] = !string.IsNullOrEmpty(card.InstallPath) && Reflex2WarpService.IsInstalledIn(card.InstallPath),
            ["isBlacklisted"] = false,
            ["isHidden"] = card.IsHidden,
            ["isFavourite"] = card.IsFavourite,
            ["wikiMatch"] = card.NameUrl != null ? card.GameName : null,
            ["wikiExcluded"] = vm.IsWikiExcluded(gameName),
            ["wikiNameOverride"] = wikiOv,
            ["detected"] = detected,
            ["corrected"] = corrected,
            ["components"] = components,
            ["overrides"] = overrides,
            ["addons"] = addons,
            ["dlssStreamline"] = dlssInfo,
            ["userNote"] = userNote,
            ["rhiVersion"] = AppVersionInfo.Display,
            ["timestamp"] = DateTime.UtcNow.ToString("O"),
        };
    }
}
