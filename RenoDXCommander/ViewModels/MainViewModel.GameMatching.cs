// MainViewModel.GameMatching.cs -- Manifest application, engine/API detection, game matching, and card overrides.

using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    /// <summary>
    /// The card to select again: <paramref name="previous"/> itself, else (a refresh replaced every card) the one with the
    /// name from the same store, else the first with the name.
    /// </summary>
    internal static GameCardViewModel? FindReselect(IReadOnlyCollection<GameCardViewModel> cards, string name, GameCardViewModel? previous)
    {
        if (previous != null && cards.Contains(previous)) return previous;
        var sameName = cards.Where(c => c.GameName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return sameName.FirstOrDefault(c => previous != null && string.Equals(c.Source ?? "", previous.Source ?? "", StringComparison.OrdinalIgnoreCase))
            ?? sameName.FirstOrDefault();
    }

    // ── Game-level graphics API cache ──────────────────────────────────────────
    private static readonly ConcurrentDictionary<string, (GraphicsApiType Primary, HashSet<GraphicsApiType> All)> _gameApiCache = new(StringComparer.OrdinalIgnoreCase);

    private static string GameApiCachePath => RhiPaths.Combine("game_api_cache.json");

    internal static void LoadGameApiCache()
    {
        try
        {
            if (!File.Exists(GameApiCachePath)) return;
            var json = File.ReadAllText(GameApiCachePath);
            var entries = JsonSerializer.Deserialize<Dictionary<string, GameApiCacheEntry>>(json);
            if (entries == null) return;
            foreach (var (key, entry) in entries)
            {
                if (entry.ScannerVersion != GraphicsApiDetector.ScannerVersion) continue;
                if (!Enum.TryParse<GraphicsApiType>(entry.Primary, out var primary)) continue;
                var all = new HashSet<GraphicsApiType>();
                foreach (var name in entry.All)
                    if (Enum.TryParse<GraphicsApiType>(name, out var api)) all.Add(api);
                _gameApiCache[key] = (primary, all);
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.LoadGameApiCache] Failed to load API cache — {ex.Message}"); }
    }

    private static readonly JsonSerializerOptions s_compactJson = new() { WriteIndented = false };

    internal static void SaveGameApiCache()
    {
        try
        {
            var dir = Path.GetDirectoryName(GameApiCachePath)!;
            Directory.CreateDirectory(dir);
            var dict = new Dictionary<string, GameApiCacheEntry>(_gameApiCache.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (key, val) in _gameApiCache)
                dict[key] = new GameApiCacheEntry
                {
                    ScannerVersion = GraphicsApiDetector.ScannerVersion,
                    Primary = val.Primary.ToString(),
                    All = val.All.Select(a => a.ToString()).ToList()
                };
            File.WriteAllText(GameApiCachePath, JsonSerializer.Serialize(dict, s_compactJson));
        }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.SaveGameApiCache] Failed — {ex.Message}"); }
    }

    private record GameApiCacheEntry
    {
        public int ScannerVersion { get; init; }
        public string Primary { get; init; } = "";
        public List<string> All { get; init; } = new();
    }

    /// <summary>
    /// Renames installed ReShade and Display Commander files to match any manifest DLL name
    /// overrides. Called after every BuildCards so that adding a manifest override takes
    /// effect on next Refresh without the user needing to reinstall.
    ///
    /// Only runs for games that do NOT already have a user-set DLL override, since user
    /// overrides take priority and their filenames are already correct.
    /// </summary>
    private void ApplyManifestDllRenames(IReadOnlyList<GameCardViewModel>? only = null)
    {
        if (_manifestDllNameOverrides.Count == 0) return;

        foreach (var card in only ?? _allCards)
        {
            // ClearManifestOverrides() removes manifest-injected entries from _dllOverrides
            // without clearing card.DllOverrideEnabled on existing cards — re-sync first.
            if (card.DllOverrideEnabled && !HasDllOverride(card.GameName))
                card.DllOverrideEnabled = false;
            if (card.DllOverrideEnabled) continue;             // user override takes priority
            if (_manifestDllOverrideOptOuts.Contains(card.GameName)) continue; // user opted out
            if (string.IsNullOrEmpty(card.InstallPath)) continue;

            var manifestNames = GetManifestDllNames(card.GameName);
            if (manifestNames == null) continue;

            // Determine effective filename — fall back to current installed name when manifest field is empty
            var effectiveRs = !string.IsNullOrEmpty(manifestNames.ReShade)
                ? manifestNames.ReShade
                : (card.RsRecord?.InstalledAs ?? AuxInstallService.RsNormalName);
            if (ReservedDllNames.IsReserved(card.GameName, effectiveRs)) continue; // CET / RED4ext in Cyberpunk 2077

            // ── Inject into _dllOverrides so the UI toggle turns on and filenames appear ──
            SetDllOverride(card.GameName, effectiveRs, "");
            _manifestDllOverrideGames.Add(card.GameName);
            card.DllOverrideEnabled = true;

            // ── ReShade rename (only if file exists under the old name) ────────────
            if (card.RsRecord != null
                && !GetRsAsiMode(card.GameName, card.Source ?? "") // "Load ReShade as ASI" keeps its .asi name
                && !LumaService.HasStandaloneLuma(card.InstallPath) // standalone Luma (dxgi.dll) loads ReShade64.dll / ReShade32.dll
                && !card.RsRecord.InstalledAs.Equals(effectiveRs, StringComparison.OrdinalIgnoreCase))
            {
                // Never delete a custom DLL the user installed under that name
                if (CustomDllService.IsCustomDllFile(card.InstallPath, effectiveRs))
                {
                    _crashReporter.Log($"[MainViewModel.ApplyManifestDllRenames] RS {card.GameName}: '{effectiveRs}' is a custom DLL — ReShade not renamed");
                    continue;
                }
                // The name an install would use: ReShade64.dll when OptiScaler / Display Commander has the manifest's name
                var target = _auxInstaller.ResolveReShadeDestName(card.GameName, card.InstallPath, effectiveRs, card.Is32Bit, card.Source);
                if (target.Equals(card.RsRecord.InstalledAs, StringComparison.OrdinalIgnoreCase)) continue;
                if (GetRhiDllOwners(card).TryGetValue(target, out var owner) && owner != "ReShade")
                {
                    _crashReporter.Log($"[MainViewModel.ApplyManifestDllRenames] RS {card.GameName}: '{target}' is used by {owner} — ReShade not renamed");
                    continue;
                }
                // Another file with that name is kept as .original, never deleted
                if (RenameInstalledReShade(card.InstallPath, card.RsRecord, target) is { } renameError)
                    _crashReporter.Log($"[MainViewModel.ApplyManifestDllRenames] RS {card.GameName}: not renamed — {renameError}");
                else
                    card.RsInstalledFile = card.RsRecord.InstalledAs;
            }
        }
    }

    /// Games that default to UE-Extended and show "Extended UE Native HDR" instead of "Generic UE".
    /// These games are auto-set to UE-Extended on first build — no toggle needed.
    /// </summary>
    ///
    /// <summary>
    /// The name ReShade should have in a game with these APIs. Null when none are known (not scanned yet, or the folder
    /// couldn't be read): dxgi.dll would only be a guess, and it's wrong for a DirectX 9 or OpenGL game.
    /// </summary>
    internal static string? DefaultReShadeNameFor(HashSet<GraphicsApiType> detectedApis)
        => detectedApis.Count == 0 ? null : ResolveAutoReShadeFilename(detectedApis) ?? AuxInstallService.RsNormalName;

    /// <summary>
    /// After <see cref="ApplyManifestDllRenames"/>, reconciles cards where both overrides are OFF
    /// and no manifest override exists. Ensures RS is deployed as <see cref="AuxInstallService.RsNormalName"/>
    /// and DC is deployed as the default addon name. Uses collision-safe logic: before renaming,
    /// checks if the default name is occupied and falls back if necessary.
    /// </summary>
    private void ReconcileDefaultNaming(IReadOnlyList<GameCardViewModel>? only = null)
    {
        foreach (var card in only ?? _allCards)
        {
            if (card.DllOverrideEnabled) continue;
            if (string.IsNullOrEmpty(card.InstallPath)) continue;
            if (_manifestDllOverrideGames.Contains(card.GameName)) continue;
            if (GetManifestDllNames(card.GameName) != null
                && !_manifestDllOverrideOptOuts.Contains(card.GameName)) continue;

            // ── RS reconciliation ──────────────────────────────────────────────
            // Skip when ShortFuse is installed — it intentionally renames ReShade to
            // Reshade64.asi; reconciling back to dxgi.dll would break the FrameGen setup.
            bool _sfInstalled = !string.IsNullOrEmpty(card.InstallPath)
                && App.Services.GetRequiredService<Renodx5AddonService>().IsSfInstalledIn(card.InstallPath);

            // Resolve the correct default ReShade filename for this game's API.
            // DX9 games should use d3d9.dll, OpenGL should use opengl32.dll, etc.
            // Only rename if the current filename doesn't match the API-correct default.
            // Exception: DX9 games running DLSS5 Feeder have dgVoodoo2 installed as D3D9.dll,
            // so ReShade must stay as dxgi.dll — skip reconciliation for that combination.
            bool isDx9FeederGame = card.DetectedApis.Contains(GraphicsApiType.DirectX9)
                && card.Is32Bit
                && File.Exists(Path.Combine(card.InstallPath, "dgVoodoo.conf"));
            if (isDx9FeederGame) continue;

            var rsDefaultName = DefaultReShadeNameFor(card.DetectedApis);
            if (!_sfInstalled
                && rsDefaultName != null
                && !GetRsAsiMode(card.GameName, card.Source ?? "") // "Load ReShade as ASI" keeps its .asi name
                && !LumaService.HasStandaloneLuma(card.InstallPath) // standalone Luma (dxgi.dll) loads ReShade64.dll / ReShade32.dll
                && card.RsRecord != null
                && !string.IsNullOrEmpty(card.RsRecord.InstalledAs)
                && !card.RsRecord.InstalledAs.Equals(rsDefaultName, StringComparison.OrdinalIgnoreCase)
                // A custom DLL holds the default name: ReShade stays under the name it has
                && !CustomDllService.IsCustomDllFile(card.InstallPath, rsDefaultName))
            {
                var rsOldPath = Path.Combine(card.InstallPath, card.RsRecord.InstalledAs);
                var rsDefaultPath = Path.Combine(card.InstallPath, rsDefaultName);

                if (File.Exists(rsOldPath) && !AuxInstallService.IsLegacyProxy(card.InstallPath, card.RsRecord.InstalledAs)
                    && !AuxInstallService.IsLegacyProxy(card.InstallPath, rsDefaultName))
                {
                    if (File.Exists(rsDefaultPath))
                    {
                        // Default name occupied — fall back to ReShade64/32.dll
                        var fallbackName = card.Is32Bit ? AuxInstallService.RsStaged32 : AuxInstallService.RsStaged64;
                        var fallbackPath = Path.Combine(card.InstallPath, fallbackName);
                        try
                        {
                            if (!rsOldPath.Equals(fallbackPath, StringComparison.OrdinalIgnoreCase))
                            {
                                // Only an old copy of ReShade is replaced; the move below fails on any other file
                                if (AuxInstallService.IsReShadeFileStrict(fallbackPath)) File.Delete(fallbackPath);
                                File.Move(rsOldPath, fallbackPath);
                                AuxInstallService.RestoreForeignDll(rsOldPath);
                                _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] RS {card.GameName}: {card.RsRecord.InstalledAs} → {fallbackName} (default occupied)");
                                card.RsRecord.InstalledAs = fallbackName;
                                _auxInstaller.SaveAuxRecord(card.RsRecord);
                                card.RsInstalledFile = fallbackName;
                            }
                        }
                        catch (Exception ex)
                        {
                            _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] RS fallback rename failed for '{card.GameName}' — {ex.Message}");
                        }
                    }
                    else
                    {
                        // Default name free — rename to default
                        try
                        {
                            File.Move(rsOldPath, rsDefaultPath);
                            AuxInstallService.RestoreForeignDll(rsOldPath);
                            card.RsRecord.InstalledAs = rsDefaultName;
                            _auxInstaller.SaveAuxRecord(card.RsRecord);
                            card.RsInstalledFile = rsDefaultName;
                            _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] RS {card.GameName}: {Path.GetFileName(rsOldPath)} → {rsDefaultName}");
                        }
                        catch (Exception ex)
                        {
                            _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] RS rename failed for '{card.GameName}' — {ex.Message}");
                        }
                    }
                }
            }

            // ── DC reconciliation ──────────────────────────────────────────────
            if (!string.IsNullOrEmpty(card.DcInstalledFile))
            {
                var defaultDcName = GetDcFileName(card.Is32Bit);

                if (!card.DcInstalledFile.Equals(defaultDcName, StringComparison.OrdinalIgnoreCase))
                {
                    var deployPath = ModInstallService.GetAddonDeployPath(card.InstallPath);

                    // Find the DC file — check addon deploy path first, then game install path
                    string? dcOldPath = null;
                    if (File.Exists(Path.Combine(deployPath, card.DcInstalledFile)))
                        dcOldPath = Path.Combine(deployPath, card.DcInstalledFile);
                    else if (File.Exists(Path.Combine(card.InstallPath, card.DcInstalledFile)))
                        dcOldPath = Path.Combine(card.InstallPath, card.DcInstalledFile);

                    if (dcOldPath != null)
                    {
                        var dcDefaultPath = Path.Combine(deployPath, defaultDcName);

                        if (File.Exists(dcDefaultPath))
                        {
                            // Default DC name occupied — keep DC under its current name
                            _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] DC {card.GameName}: default '{defaultDcName}' occupied, keeping '{card.DcInstalledFile}'");
                        }
                        else
                        {
                            try
                            {
                                File.Move(dcOldPath, dcDefaultPath);

                                // Update the AuxInstalledRecord for DC
                                var dcRecord = _auxInstaller.FindRecord(card.GameName, card.InstallPath, "DisplayCommander");
                                if (dcRecord != null)
                                {
                                    dcRecord.InstalledAs = defaultDcName;
                                    _auxInstaller.SaveAuxRecord(dcRecord);
                                }
                                card.DcInstalledFile = defaultDcName;
                                _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] DC {card.GameName}: {Path.GetFileName(dcOldPath)} → {defaultDcName}");
                            }
                            catch (Exception ex)
                            {
                                _crashReporter.Log($"[MainViewModel.ReconcileDefaultNaming] DC rename failed for '{card.GameName}' — {ex.Message}");
                            }
                        }
                    }
                }
            }
        }
    }
    private static readonly HashSet<string> NativeHdrGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Avowed",
        "Lies of P",
        "Lost Soul Aside",
        "Hell is Us",
        "Mafia: The Old Country",
        "Returnal",
        "Marvel's Midnight Suns",
        "Mortal Kombat 1",
        "Alone in the Dark",
        "Still Wakes the Deep",
    };

    /// <summary>
    /// Checks if a game name matches any entry in the NativeHdrGames whitelist
    /// or the remote manifest's native HDR list.
    /// Strips ™, ®, © symbols before comparison to handle store names like "Lost Soul Aside™".
    /// </summary>
    private bool IsNativeHdrGameMatch(string gameName)
        => MatchesGameSet(gameName, NativeHdrGames)
           || (_manifestNativeHdrGames.Count > 0 && MatchesGameSet(gameName, _manifestNativeHdrGames));

    /// <summary>
    /// Checks if a game name matches any entry in the user's _ueExtendedGames set.
    /// Strips ™, ®, © symbols before comparison.
    /// </summary>
    private bool IsUeExtendedGameMatch(string gameName)
        => MatchesGameSet(gameName, _ueExtendedGames);

    /// <summary>
    /// Returns the effective Is32Bit flag for a game.
    /// Priority: user bitness override → manifest overrides → PE header auto-detection.
    /// </summary>
    internal bool ResolveIs32Bit(string gameName, MachineType detectedMachine, string store = "")
    {
        // User bitness override takes highest priority (composite key, fallback to name-only for legacy)
        var key = GameKey.From(gameName, store).ToKey();
        if (_bitnessOverrides.TryGetValue(key, out var bitnessOverride)
            || _bitnessOverrides.TryGetValue(gameName, out bitnessOverride))
        {
            if (bitnessOverride == "32") return true;
            if (bitnessOverride == "64") return false;
        }

        if (_manifest32BitGames.Count > 0 && MatchesGameSet(gameName, _manifest32BitGames))
            return true;
        if (_manifest64BitGames.Count > 0 && MatchesGameSet(gameName, _manifest64BitGames))
            return false;
        return detectedMachine == MachineType.I386;
    }

    /// <summary>
    /// Detects the graphics API for a game install path.
    /// Checks manifest overrides first, then Unity boot.config, PE imports,
    /// engine DLLs, subdirectory exes, D3D12 Agility SDK folders, and finally
    /// the engine type as a last-resort heuristic.
    /// </summary>
    internal GraphicsApiType DetectGraphicsApi(string installPath, EngineType engine = EngineType.Unknown, string? gameName = null, string? store = null, int? steamAppId = null)
    {
        // User API override takes top priority — derive primary API from the override set
        // (composite key, fallback to name-only for legacy)
        List<string>? apiOverrideList = null;
        if (gameName != null)
        {
            var key = GameKey.From(gameName, store ?? "").ToKey();
            if (!_apiOverrides.TryGetValue(key, out apiOverrideList))
                _apiOverrides.TryGetValue(gameName, out apiOverrideList);
        }
        if (apiOverrideList != null)
        {
            var overrideSet = new HashSet<GraphicsApiType>();
            foreach (var name in apiOverrideList)
            {
                if (Enum.TryParse<GraphicsApiType>(name, out var apiType))
                    overrideSet.Add(apiType);
            }
            if (overrideSet.Count == 0)
                return GraphicsApiType.Unknown;
            if (overrideSet.Count == 1)
                return overrideSet.First();
            // Prefer highest DX version when both DX and Vulkan are present
            var dxApis = overrideSet.Where(a => a is not (GraphicsApiType.Vulkan or GraphicsApiType.OpenGL or GraphicsApiType.Unknown)).ToHashSet();
            if (dxApis.Count > 0)
                return GraphicsApiDetector.PreferredApi(dxApis);
            return overrideSet.First();
        }

        // Manifest override (for games where auto-detection fails).
        // Supports comma-separated values (e.g. "DX12, VLK") — returns the first
        // non-Vulkan API for the primary badge (prefers DX for display), falling
        // back to the first entry. The full set is handled by _DetectAllApisForCard.
        if (gameName != null && _manifest?.GraphicsApiOverrides != null
            && _manifest.GraphicsApiOverrides.TryGetValue(gameName, out var apiStr))
        {
            var overrideApis = GraphicsApiDetector.ParseApiStrings(apiStr);
            if (overrideApis.Count > 0)
            {
                // Prefer a DX API for the primary badge when multiple are listed
                var primary = overrideApis.FirstOrDefault(a => a != GraphicsApiType.Vulkan && a != GraphicsApiType.OpenGL);
                return primary != GraphicsApiType.Unknown ? primary : overrideApis.First();
            }
        }

        // Skip WindowsApps for filesystem scanning — always access-denied
        if (XboxPaths.IsWindowsApps(installPath))
        {
            // Trust PCGW if it lists a single definitive graphics API
            var pcgwSingle = TryGetSinglePcgwApi(gameName, steamAppId);
            if (pcgwSingle != GraphicsApiType.Unknown)
                return pcgwSingle;

            // For Unreal Engine games, check if the manifest specifies a UE5+ version.
            // UE5+ defaults to DX12 on Windows — UE4 and unknown versions stay DX11.
            if (engine == EngineType.Unreal && gameName != null)
            {
                string? hint = null;
                _manifest?.EngineHintOverrides?.TryGetValue(gameName, out hint);
                bool isUe5 = hint != null && System.Text.RegularExpressions.Regex.IsMatch(hint, @"Unreal Engine 5\.");
                if (isUe5)
                    return GraphicsApiType.DirectX12;
            }

            // Infer from engine type for all other WindowsApps games
            return engine switch
            {
                EngineType.Unreal       => GraphicsApiType.DirectX11,
                EngineType.UnrealLegacy => GraphicsApiType.DirectX9,
                EngineType.Unity        => GraphicsApiType.DirectX11,
                EngineType.REEngine     => GraphicsApiType.DirectX12,
                _                       => GraphicsApiType.Unknown,
            };
        }

        // Unity: boot.config is the most reliable source — check before cache since cache
        // may contain stale values from before Unity detection was added.
        var unityEarlyResult = GraphicsApiDetector.DetectUnityFromBootConfig(installPath);
        if (unityEarlyResult != GraphicsApiType.Unknown)
        {
            // Update the cache so subsequent hits return the correct value
            CacheGameApi(installPath, unityEarlyResult, new System.Collections.Generic.HashSet<GraphicsApiType> { unityEarlyResult });
            return unityEarlyResult;
        }

        // UE1/2 can change renderers without touching the executable. Even Unknown
        // is deliberate here: a software device does not select an installed Glide driver.
        if (GraphicsApiDetector.UnrealGame(installPath) is { } unreal) return unreal.Primary;

        // PCGW lists exactly one API: trust it over the exe scan (before the cache, so an old scan result
        // is replaced). The scan can pick up a helper exe or DLL (Enshrouded scanned as DX12, runs Vulkan).
        var pcgwOnly = TryGetSinglePcgwApi(gameName, steamAppId);
        if (pcgwOnly != GraphicsApiType.Unknown)
            return pcgwOnly;

        // ── Game-level cache: skip all filesystem scanning if cached ──────────
        if (_gameApiCache.TryGetValue(installPath, out var cached))
            return cached.Primary;

        // Check for D3D12Core.dll (Agility SDK) before PE scanning — this is a definitive
        // DX12 signal even when the PE imports only show d3d11.dll (e.g. RE Engine games
        // that load D3D12 dynamically via LoadLibrary).
        try
        {
            if (ShipsD3D12Core(installPath)) return GraphicsApiType.DirectX12;
        }
        catch (Exception ex) { _crashReporter.Log($"[DetectGraphicsApi] D3D12Core pre-scan failed for '{installPath}' — {ex.Message}"); }

        // Track best detected API across all file-based checks.
        // We don't return OpenGL immediately because Unity and Unreal statically
        // link opengl32.dll as a fallback but actually render with DirectX.
        var bestDetected = GraphicsApiType.Unknown;

        var exePath = _peHeaderService.FindGameExe(installPath);
        if (exePath != null)
        {
            var result = GraphicsApiDetector.Detect(exePath);
            if (result is not (GraphicsApiType.Unknown or GraphicsApiType.OpenGL or GraphicsApiType.DirectDraw))
                return result;
            if (result != GraphicsApiType.Unknown)
                bestDetected = result;
        }

        // Fallback: scan DLLs in the install directory for graphics imports.
        // Many custom engines (Silk, Chrome, etc.) put all graphics calls in an
        // engine DLL rather than the exe. We scan any DLL that isn't a known
        // system/runtime library.
        try
        {
            var dlls = Directory.GetFiles(installPath, "*.dll");
            // Prefer an explicit renderer over support DLLs. e.g. a game's menu
            // can import DirectDraw while Video_3DFx.dll draws the 3D scene.
            var renderers = dlls.Where(p => GraphicsApiDetector.IsRendererModule(Path.GetFileName(p)))
                .Select(GraphicsApiDetector.Detect).ToHashSet();
            renderers.Add(bestDetected);
            bestDetected = GraphicsApiDetector.PreferredApi(renderers);
            if (bestDetected is not (GraphicsApiType.Unknown or GraphicsApiType.OpenGL or GraphicsApiType.DirectDraw))
                return bestDetected;

            foreach (var dllPath in dlls)
            {
                var dllName = Path.GetFileName(dllPath);
                if (IsSystemOrRuntimeDll(dllName) || GraphicsApiDetector.IsRendererModule(dllName))
                    continue;
                // Skip dxgi.dll — games may bundle their own DXGI wrapper (e.g. BLACKTAIL)
                // which imports d3d11.dll internally but doesn't indicate the game's API.
                if (dllName.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase))
                    continue;
                var result = GraphicsApiDetector.Detect(dllPath);
                // Incidental imports from unrelated DLLs (codecs, launchers, etc.)
                // are not enough to identify a legacy game or select its wrapper.
                if (result is GraphicsApiType.DirectDraw or GraphicsApiType.Glide) continue;
                if (result != GraphicsApiType.Unknown && result != GraphicsApiType.OpenGL)
                    return result;
                if (result != GraphicsApiType.Unknown && bestDetected == GraphicsApiType.Unknown)
                    bestDetected = result;
            }
        }
        catch (Exception ex) { _crashReporter.Log($"[MainViewModel.DetectGraphicsApi] DLL scan failed for '{installPath}' — {ex.Message}"); }

        // Fallback: scan exe files in common subdirectories (some games put the
        // real exe in Bin64/, x64/, Win64/, etc. while the root has a launcher)
        string[] subDirs = ["Bin64", "Bin", "x64", "Win64", "Binaries", "Binaries\\Win64", "Binaries\\WinGDK"];
        foreach (var sub in subDirs)
        {
            var subPath = Path.Combine(installPath, sub);
            if (!Directory.Exists(subPath)) continue;
            var subExe = _peHeaderService.FindGameExe(subPath);
            if (subExe != null)
            {
                var result = GraphicsApiDetector.Detect(subExe);
                if (result != GraphicsApiType.Unknown && result != GraphicsApiType.OpenGL)
                    return result;
                if (result != GraphicsApiType.Unknown && bestDetected == GraphicsApiType.Unknown)
                    bestDetected = result;
            }
        }

        // Fallback: check for D3D12Core.dll in subdirectories (e.g. d3d12/ folder).
        // Some games (especially Game Pass/WindowsApps) ship a D3D12 Agility SDK
        // folder next to the exe, which is a strong DX12 signal.
        try
        {
            if (ShipsD3D12Core(installPath)) return GraphicsApiType.DirectX12;
        }
        catch (Exception ex) { _crashReporter.Log($"[MainViewModel.DetectGraphicsApi] D3D12Core scan failed for '{installPath}' — {ex.Message}"); }

        // If the only graphics API found was OpenGL and this is a Unity or Unreal
        // game, override to DX11. Both engines statically link opengl32.dll as a
        // fallback renderer but default to DirectX on Windows.
        if (bestDetected == GraphicsApiType.OpenGL
            && engine is EngineType.Unreal or EngineType.Unity or EngineType.REEngine)
            return GraphicsApiType.DirectX11;

        if (bestDetected != GraphicsApiType.Unknown)
        {
            // UE5+ games default to DX12. Never return DX11 for a UE5+ game
            // unless the user or manifest explicitly overrides (checked at top).
            if (bestDetected == GraphicsApiType.DirectX11
                && engine == EngineType.Unreal
                && gameName != null
                && IsUe5OrHigher(gameName, installPath))
                return GraphicsApiType.DirectX12;
            return bestDetected;
        }

        // If PE scanning couldn't determine the API, trust PCGW when it lists a single API
        var pcgwFallback = TryGetSinglePcgwApi(gameName, steamAppId);
        if (pcgwFallback != GraphicsApiType.Unknown)
            return pcgwFallback;

        // Last resort: infer from engine type (covers access-denied scenarios
        // like WindowsApps/Xbox Game Pass installs)
        // UE5+ games default to DX12 — UE5 uses DX12 by default on Windows.
        // Check engineHintOverrides for a version number to distinguish UE4 vs UE5.
        if (engine == EngineType.Unreal && gameName != null)
        {
            string? hint = null;
            _manifest?.EngineHintOverrides?.TryGetValue(gameName, out hint);

            // UE5+ → DX12 by default. UE4 and unknown version → DX11 (conservative).
            bool isUe5 = hint != null
                && System.Text.RegularExpressions.Regex.IsMatch(hint, @"Unreal Engine 5\.");
            return isUe5 ? GraphicsApiType.DirectX12 : GraphicsApiType.DirectX11;
        }

        return engine switch
        {
            EngineType.Unreal       => GraphicsApiType.DirectX11,
            EngineType.UnrealLegacy => GraphicsApiType.DirectX9,
            EngineType.Unity        => GraphicsApiType.DirectX11,
            EngineType.REEngine     => GraphicsApiType.DirectX12,
            _                       => GraphicsApiType.Unknown,
        };
    }

    /// <summary>
    /// Returns the single graphics API reported by PCGW for <paramref name="gameName"/> when PCGW
    /// lists exactly one API and it is Vulkan or OpenGL; returns <see cref="GraphicsApiType.Unknown"/> otherwise.
    /// </summary>
    private GraphicsApiType TryGetSinglePcgwApi(string? gameName, int? steamAppId)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return GraphicsApiType.Unknown;
        var info = _pcgwService.GetCachedApiInfo(gameName, steamAppId);
        if (info == null) return GraphicsApiType.Unknown;

        var apis = new List<GraphicsApiType>(2);
        if (info.HasDirectX12) apis.Add(GraphicsApiType.DirectX12);
        if (info.HasDirectX11) apis.Add(GraphicsApiType.DirectX11);
        if (info.HasDirectX10) apis.Add(GraphicsApiType.DirectX10);
        if (info.HasDirectX9)  apis.Add(GraphicsApiType.DirectX9);
        if (info.HasVulkan)    apis.Add(GraphicsApiType.Vulkan);
        if (info.HasOpenGL)    apis.Add(GraphicsApiType.OpenGL);
        if (apis.Count != 1) return GraphicsApiType.Unknown;
        // Only Vulkan / OpenGL overrule the scan. PCGW often lists just DirectX 12 for Unreal games that
        // also run DX11 (BLACKTAIL): trusting that dropped DX11 and with it the generic Unreal Luma mod.
        // DirectX listings only fill gaps (DX11 / Unknown -> DX12 etc.), as before.
        return apis[0] is GraphicsApiType.Vulkan or GraphicsApiType.OpenGL ? apis[0] : GraphicsApiType.Unknown;
    }

    /// <summary>
    /// Scans ALL executables in the install directory (and common subdirectories)
    /// and returns the union of all detected graphics APIs. This handles games
    /// like Baldur's Gate 3 that ship separate DX and Vulkan executables.
    /// </summary>
    internal HashSet<GraphicsApiType> _DetectAllApisForCard(string installPath, string? gameName = null, string? store = null, int? steamAppId = null)
    {
        // User API override takes priority — return the override set instead of scanning
        // (composite key, fallback to name-only for legacy)
        List<string>? apiOverrideList = null;
        if (gameName != null)
        {
            var key = GameKey.From(gameName, store ?? "").ToKey();
            if (!_apiOverrides.TryGetValue(key, out apiOverrideList))
                _apiOverrides.TryGetValue(gameName, out apiOverrideList);
        }
        if (apiOverrideList != null)
        {
            var overrideSet = new HashSet<GraphicsApiType>();
            foreach (var name in apiOverrideList)
            {
                if (Enum.TryParse<GraphicsApiType>(name, out var apiType))
                    overrideSet.Add(apiType);
                // Unrecognized values are silently skipped
            }
            return overrideSet;
        }

        // Manifest override — return manifest APIs if present (before filesystem scanning)
        if (gameName != null && _manifest?.GraphicsApiOverrides != null
            && _manifest.GraphicsApiOverrides.TryGetValue(gameName, out var manifestApiStr))
        {
            var manifestApis = GraphicsApiDetector.ParseApiStrings(manifestApiStr);
            if (manifestApis.Count > 0)
                return manifestApis;
        }

        if (!XboxPaths.IsWindowsApps(installPath) && GraphicsApiDetector.UnrealGame(installPath) is { } unreal)
            return unreal.All;

        // PCGW lists exactly one API: same as DetectGraphicsApi (Unity's boot.config still wins there)
        var pcgwOnlyApi = TryGetSinglePcgwApi(gameName, steamAppId);
        if (pcgwOnlyApi != GraphicsApiType.Unknown
            && (XboxPaths.IsWindowsApps(installPath) || GraphicsApiDetector.DetectUnityFromBootConfig(installPath) == GraphicsApiType.Unknown))
            return new HashSet<GraphicsApiType> { pcgwOnlyApi };

        // Skip WindowsApps for filesystem scanning — always access-denied
        if (XboxPaths.IsWindowsApps(installPath))
            return new HashSet<GraphicsApiType>();

        var result = new HashSet<GraphicsApiType>();

        // ── Game-level cache: skip filesystem scanning if cached ──────────
        // Return a defensive copy so concurrent card mutations in Parallel.ForEach never race on cached.All.
        if (_gameApiCache.TryGetValue(installPath, out var cached))
            return new HashSet<GraphicsApiType>(cached.All);

        // Check for D3D12Core.dll (Agility SDK) — definitive DX12 signal
        try
        {
            if (ShipsD3D12Core(installPath)) return new HashSet<GraphicsApiType> { GraphicsApiType.DirectX12 };
        }
        catch (Exception) { /* probe, runs per game each scan; inaccessible folder falls through to exe scan */ }

        // Scan all exes in the install directory
        ScanAllExesInDir(installPath, result);

        // Also scan common subdirectories (mirrors DetectGraphicsApi fallback logic)
        string[] subDirs = ["Bin64", "Bin", "x64", "Win64", "Binaries", "Binaries\\Win64", "Binaries\\WinGDK"];
        foreach (var sub in subDirs)
        {
            var subPath = Path.Combine(installPath, sub);
            if (Directory.Exists(subPath))
                ScanAllExesInDir(subPath, result);
        }

        // UE5+ games default to DX12 — remove DX11 unless user/manifest overrides (checked above)
        if (gameName != null && result.Contains(GraphicsApiType.DirectX11) && IsUe5OrHigher(gameName, installPath))
            result.Remove(GraphicsApiType.DirectX11);

        return result;
    }

    /// <summary>
    /// True when the card's engine hint says Unreal Engine 4. UE4 always ships its DirectX 11 renderer,
    /// so the generic Unreal Luma mod counts these games as DX11 whatever the scan or PCGW report
    /// (BLACKTAIL: PCGW lists only DX12, the scan found DX12).
    /// </summary>
    internal static bool IsUe4Hint(string? engineHint)
        => engineHint?.Contains("Unreal Engine 4", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Returns true if the game is known to be running Unreal Engine 5 or higher,
    /// based on the manifest engineHintOverrides or the engine files in <paramref name="installPath"/> (null = manifest only).
    /// UE5 games default to DX12 and should never show DX11 unless explicitly overridden.
    /// </summary>
    private bool IsUe5OrHigher(string gameName, string? installPath)
    {
        string? hint = null;
        _manifest?.EngineHintOverrides?.TryGetValue(gameName, out hint);
        if (hint != null)
            return hint.Contains("Unreal Engine 5.", StringComparison.Ordinal);
        return installPath != null
            && GameDetectionService.DetectUeVersion(installPath)?.StartsWith("5.", StringComparison.Ordinal) == true;
    }

    /// <summary>
    /// Stores the detected graphics API results in the game-level cache.
    /// Called after card building to persist results for subsequent launches. Keeps a copy: DXVK adds Vulkan to the
    /// card's own set, which must not end up among the game's native APIs.
    /// </summary>
    internal static void CacheGameApi(string installPath, GraphicsApiType primary, HashSet<GraphicsApiType> all)
    {
        _gameApiCache[installPath] = (primary, new HashSet<GraphicsApiType>(all));
    }

    /// <summary>True when the user set this game's Graphics API (per store, or the older entry by name).</summary>
    internal bool HasApiOverride(string gameName, string? store) =>
        _apiOverrides.ContainsKey(GameKey.FromCard(gameName, store).ToKey()) || _apiOverrides.ContainsKey(gameName);

    /// <summary>
    /// What the engine or the mod says about a scanned API. Not for games with a user or manifest API.
    /// </summary>
    internal static void CorrectApisForEngine(GameCardViewModel card, EngineType engine, HashSet<GraphicsApiType>? sourceApis = null)
    {
        // Strip DX11 from UE5+ games — they default to DX12; DX11 is a legacy import shim
        if (engine == EngineType.Unreal
            && card.EngineHint?.Contains("Unreal Engine 5.", StringComparison.OrdinalIgnoreCase) == true)
        {
            card.DetectedApis.Remove(GraphicsApiType.DirectX11);
            if (card.GraphicsApi == GraphicsApiType.DirectX11)
                card.GraphicsApi = GraphicsApiType.DirectX12;
        }

        // Unreal Legacy (UE1/2/3) games ran DX9. If PE scan picked up a DX11 shim
        // (common in older UE titles that added partial DX11 support), cap back to DX9.
        if (card.EngineHint == "Unreal (Legacy)" && card.DetectedApis.Contains(GraphicsApiType.DirectX9))
        {
            card.DetectedApis.Remove(GraphicsApiType.DirectX11);
            if (card.GraphicsApi == GraphicsApiType.DirectX11)
                card.GraphicsApi = GraphicsApiType.DirectX9;
        }

        CorrectSourceRenderer(card, sourceApis);
    }

    internal static void CorrectSourceRenderer(GameCardViewModel card, HashSet<GraphicsApiType>? sourceApis = null)
    {
        // Only an installed Source mod owns the DirectX 9 path. A recommended
        // mod must not hide the game's own optional Vulkan renderer.
        if (card.Mod?.IsGenericSource == true && card.InstalledRecord != null
            && (card.DetectedApis.Contains(GraphicsApiType.Vulkan) || card.GraphicsApi == GraphicsApiType.Vulkan))
        {
            card.DetectedApis = new HashSet<GraphicsApiType>(card.DetectedApis.Where(a => a != GraphicsApiType.Vulkan))
                { GraphicsApiType.DirectX9 };
            card.GraphicsApi = GraphicsApiType.DirectX9;
            card.IsDualApiGame = false;
        }
        else if (card.DxvkRecord == null && card.InstalledRecord == null && sourceApis is { Count: > 0 })
        {
            card.DetectedApis = sourceApis;
            card.GraphicsApi = sourceApis.Contains(GraphicsApiType.DirectX11) ? GraphicsApiType.DirectX11
                : sourceApis.Contains(GraphicsApiType.DirectX9) ? GraphicsApiType.DirectX9 : GraphicsApiType.Vulkan;
            card.IsDualApiGame = GraphicsApiDetector.IsDualApi(sourceApis);
        }
    }

    // The cache-load path uses the saved result, so only fresh/background scans read PE files.
    internal static HashSet<GraphicsApiType>? DetectSourceRenderers(string? installPath, string? detectedPath)
    {
        if (string.IsNullOrEmpty(installPath)) return null;
        try
        {
            string root = installPath;
            if (GraphicsApiDetector.SourceParent(root) is { } parent && !string.IsNullOrEmpty(detectedPath)
                && InstallFolderMover.SamePath(parent, detectedPath) && GraphicsApiDetector.HasSourceModule(root))
                root = detectedPath;
            if (!GraphicsApiDetector.HasSourceRenderers(root)
                || GraphicsApiDetector.UniqueSourceExecutable(root, installPath) is not { } exe) return null;
            root = Path.GetDirectoryName(exe)!;
            var apis = new HashSet<GraphicsApiType>();
            foreach (var api in new[] { GraphicsApiType.DirectX9, GraphicsApiType.DirectX11, GraphicsApiType.Vulkan })
            {
                try
                {
                    if (GraphicsApiDetector.SourceRoute(exe, api) is { } route && route.MatchesFolder(root, installPath))
                        apis.Add(api);
                }
                catch (InvalidDataException) { continue; } // A broken optional renderer does not invalidate the others.
            }
            return apis;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CrashReporter.Log($"[GraphicsApiDetector] Source modules: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// What PCGamingWiki corrects in a scanned API: DX11 or Unknown becomes DX12 when it lists DX12, Unknown becomes its
    /// highest API, and DX9 becomes the listed one when it has no DX9. Not for games with a user or manifest API.
    /// True when the card changed.
    /// </summary>
    internal static bool CorrectApisFromPcgw(GameCardViewModel card, EngineType engine, PcgwApiInfo? pcgwInfo)
    {
        if (pcgwInfo == null) return false;
        if (card.GraphicsApi is GraphicsApiType.Unknown or GraphicsApiType.DirectX9 &&
            !string.IsNullOrEmpty(card.InstallPath) && !XboxPaths.IsWindowsApps(card.InstallPath)
            && GraphicsApiDetector.UnrealGame(card.InstallPath) != null) return false;
        if (pcgwInfo.HasDirectX12 && card.GraphicsApi is GraphicsApiType.DirectX11 or GraphicsApiType.Unknown)
        {
            card.GraphicsApi = GraphicsApiType.DirectX12;
            card.DetectedApis.Add(GraphicsApiType.DirectX12);
            // For non-UE games: remove DX11 from DetectedApis (it was a false PE scan artefact)
            // For UE games: keep DX11 so Luma eligibility is preserved (UE supports -dx11 launch arg)
            bool isUnreal = engine == EngineType.Unreal
                || (card.EngineHint?.Contains("Unreal", StringComparison.OrdinalIgnoreCase) == true);
            if (!isUnreal)
                card.DetectedApis.Remove(GraphicsApiType.DirectX11);
            return true;
        }
        if (card.GraphicsApi == GraphicsApiType.Unknown)
        {
            // PE scan returned Unknown (e.g. Unity games that only import UnityPlayer.dll) —
            // use PCGW's highest-priority API as the primary, since it reflects actual runtime behaviour.
            var pcgwApi =
                pcgwInfo.HasVulkan    ? GraphicsApiType.Vulkan    :
                pcgwInfo.HasDirectX11 ? GraphicsApiType.DirectX11 :
                pcgwInfo.HasDirectX10 ? GraphicsApiType.DirectX10 :
                pcgwInfo.HasDirectX9  ? GraphicsApiType.DirectX9  :
                pcgwInfo.HasOpenGL    ? GraphicsApiType.OpenGL    :
                GraphicsApiType.Unknown;
            if (pcgwApi == GraphicsApiType.Unknown) return false;
            card.GraphicsApi = pcgwApi;
            card.DetectedApis.Add(pcgwApi);
            CrashReporter.Log($"[MainViewModel.CorrectApisFromPcgw] '{card.GameName}': PE scan returned Unknown, PCGW set API to {pcgwApi}");
            return true;
        }
        if (card.GraphicsApi == GraphicsApiType.DirectX9 && !pcgwInfo.HasDirectX9
            && (pcgwInfo.HasDirectX11 || pcgwInfo.HasDirectX12 || pcgwInfo.HasVulkan))
        {
            // PE scan returned DX9 but PCGW says the game doesn't support DX9 at all.
            // Common for NW.js/Electron games whose runtime DLLs import legacy D3D shims
            // but the game itself runs on DX11/DX12. Trust PCGW.
            var pcgwApi =
                pcgwInfo.HasDirectX12 ? GraphicsApiType.DirectX12 :
                pcgwInfo.HasVulkan    ? GraphicsApiType.Vulkan    :
                GraphicsApiType.DirectX11;
            card.GraphicsApi = pcgwApi;
            card.DetectedApis.Remove(GraphicsApiType.DirectX9);
            card.DetectedApis.Add(pcgwApi);
            CrashReporter.Log($"[MainViewModel.CorrectApisFromPcgw] '{card.GameName}': PE scan returned DX9 but PCGW says {pcgwApi} — corrected");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Graphics API back to Auto: detects the card's APIs again. The cached result is the override's own value when the
    /// card was built with it, so it is dropped first and the new one is saved, with the same corrections as BuildCards.
    /// </summary>
    internal async Task RedetectGameApisAsync(GameCardViewModel card)
    {
        var installPath = card.InstallPath ?? "";
        var (name, store, appId) = (card.GameName, card.Source, card.DetectedGame?.SteamAppId);
        if (installPath.Length > 0) ForgetGameApi(installPath);

        var rootKey = (card.DetectedGame?.InstallPath ?? installPath).TrimEnd('\\', '/').ToLowerInvariant();
        var engine = _engineTypeCache.TryGetValue(rootKey, out var known) && Enum.TryParse<EngineType>(known, out var parsed)
            ? parsed : EngineType.Unknown;
        // The cache holds the plain scan result; same correction as BuildCards
        if (engine is EngineType.Unknown or EngineType.UnrealLegacy
            && ResolveEngineOverride(name, out _) == null && KnownUnrealFromData(name, _manifest))
            engine = EngineType.Unreal;

        // Reads the exes and may load the PCGamingWiki data (startup releases it when it's done): not on the UI thread.
        // Primary API first, as in BuildCards: for Unity games it caches the boot.config result the second call uses.
        var detectedPath = card.DetectedGame?.InstallPath;
        bool scanSource = card.InstalledRecord == null && card.DxvkRecord == null;
        var (primary, all, pcgwInfo, sourceApis) = await Task.Run(() =>
        {
            _pcgwService.IsInCentralData(name, appId);
            var api = DetectGraphicsApi(installPath, engine, name, store, appId);
            return (api, _DetectAllApisForCard(installPath, name, store, appId), _pcgwService.GetCachedApiInfo(name, appId),
                scanSource ? DetectSourceRenderers(installPath, detectedPath) : null);
        });
        if (HasApiOverride(name, store)) return; // another API was picked meanwhile

        card.DetectedApis = all;
        card.GraphicsApi = primary;
        if (_manifest?.GraphicsApiOverrides?.ContainsKey(name) != true)
        {
            CorrectApisForEngine(card, engine, sourceApis);
            CorrectApisFromPcgw(card, engine, pcgwInfo);
        }
        card.IsDualApiGame = GraphicsApiDetector.IsDualApi(card.DetectedApis);

        if (installPath.Length == 0) return;
        if (card.GraphicsApi != GraphicsApiType.Unknown) CacheGameApi(installPath, card.GraphicsApi, card.DetectedApis);
        await Task.Run(SaveGameApiCache);
    }

    /// <summary>
    /// True when a folder beside the exe holds D3D12Core.dll (the DirectX 12 Agility SDK): a DX12 game.
    /// OptiScaler's own D3D12_Optiscaler folder says nothing about the game.
    /// </summary>
    internal static bool ShipsD3D12Core(string installPath) =>
        Directory.GetDirectories(installPath).Any(dir =>
            !Path.GetFileName(dir).Equals("D3D12_Optiscaler", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(dir, "D3D12Core.dll")));

    /// <summary>Drops a game's cached API result so the next detection scans its folder again.</summary>
    internal static void ForgetGameApi(string installPath) => _gameApiCache.TryRemove(installPath, out _);

    /// <summary>
    /// Scans game executables and known renderer modules, including optional renderers.
    /// </summary>
    private static void ScanAllExesInDir(string dirPath, HashSet<GraphicsApiType> result)
    {
        try
        {
            // Skip WindowsApps — always access-denied, wastes time on retries
            if (XboxPaths.IsWindowsApps(dirPath))
                return;

            foreach (var exeFile in Directory.GetFiles(dirPath, "*.exe"))
            {
                if (CustomGameExeScorer.IsNeverGameExe(Path.GetFileName(exeFile))) continue;
                var apis = GraphicsApiDetector.DetectAllApis(exeFile);
                result.UnionWith(apis);
            }
            foreach (var module in GraphicsApiDetector.RendererModules(dirPath))
                result.UnionWith(GraphicsApiDetector.DetectAllApis(module));
        }
        catch (Exception ex) { CrashReporter.Log($"[MainViewModel.ScanAllExesInDir] Exe scan failed for '{dirPath}' — {ex.Message}"); }
    }

    /// <summary>
    /// Returns true if the DLL filename is a known system, runtime, or middleware
    /// library that should be skipped when scanning for graphics API imports.
    /// </summary>
    private static bool IsSystemOrRuntimeDll(string fileName)
    {
        var name = fileName.ToLowerInvariant();

        // Known graphics DLLs — we want GraphicsApiDetector to scan these, not skip them
        // (they're handled by the DllMap inside Detect), but they won't contain
        // *other* graphics imports so scanning them is pointless.
        if (name is "d3d8.dll" or "d3d9.dll" or "d3d10.dll" or "d3d10_1.dll"
            or "ddraw.dll" or "d3dim.dll" or "d3dimm.dll" or "d3dim700.dll"
            or "glide.dll" or "glide2x.dll" or "glide3x.dll"
            or "d3d11.dll" or "d3d12.dll" or "dxgi.dll" or "vulkan-1.dll" or "opengl32.dll")
            return true;

        // System / CRT / VC runtime
        if (name.StartsWith("api-ms-win-") || name.StartsWith("vcruntime")
            || name.StartsWith("msvcp") || name.StartsWith("ucrtbase"))
            return true;

        // Common system DLLs
        if (name is "kernel32.dll" or "user32.dll" or "gdi32.dll" or "advapi32.dll"
            or "shell32.dll" or "ole32.dll" or "oleaut32.dll" or "shlwapi.dll"
            or "winmm.dll" or "ws2_32.dll" or "crypt32.dll" or "dbghelp.dll"
            or "imm32.dll" or "setupapi.dll" or "winhttp.dll" or "wininet.dll"
            or "normaliz.dll" or "propsys.dll" or "dwmapi.dll" or "hid.dll"
            or "dnsapi.dll" or "iphlpapi.dll" or "wldap32.dll" or "psapi.dll"
            or "version.dll" or "comctl32.dll" or "comdlg32.dll" or "wintrust.dll"
            or "secur32.dll" or "netapi32.dll" or "userenv.dll" or "bcrypt.dll")
            return true;

        // Common middleware / non-graphics game DLLs
        if (name.StartsWith("steam_api") || name.StartsWith("steamworks")
            || name.StartsWith("xinput") || name.StartsWith("dinput")
            || name.StartsWith("x3daudio") || name.StartsWith("xaudio")
            || name.StartsWith("nvngx") || name.StartsWith("sl.")
            || name.StartsWith("dstorage") || name.StartsWith("mfplat")
            || name.StartsWith("mfreadwrite") || name.StartsWith("ffx_")
            || name.StartsWith("scripthook") || name.StartsWith("bink")
            || name.StartsWith("oo2core") || name.StartsWith("amd_ags")
            || name.StartsWith("nvlowlatency"))
            return true;

        // General-purpose libraries that delay-load D3D11/D3D12 for video decoding, UI or windowing
        // whatever the game renders with: FFmpeg, Qt, SDL, Chromium/CEF and ANGLE. OpenMW (OpenGL)
        // ships avutil, Qt6Gui and SDL2 and was detected as DX12 through them.
        if (name.StartsWith("avutil") || name.StartsWith("avcodec") || name.StartsWith("avformat")
            || name.StartsWith("avfilter") || name.StartsWith("avdevice") || name.StartsWith("swscale")
            || name.StartsWith("swresample") || name.StartsWith("postproc")
            || name.StartsWith("qt5") || name.StartsWith("qt6")
            || name.StartsWith("sdl2") || name.StartsWith("sdl3") || name == "sdl.dll"
            || name.StartsWith("libcef") || name.StartsWith("libegl") || name.StartsWith("libglesv2")
            || name.StartsWith("d3dcompiler"))
            return true;

        return false;
    }

    /// <summary>
    /// True when RHI's own data says the game is UE4/UE5 (used when the file scan said Unknown or UE3):
    /// it has an entry in RenoDXdb-unreal.json, or its manifest engine hint is
    /// "Unreal Engine 4…"/"Unreal Engine 5…". Used so the engine tag and the generic UE mod
    /// can't disagree (e.g. a game first scanned while still downloading).
    /// </summary>
    private bool KnownUnrealFromData(string gameName, RemoteManifest? manifest)
    {
        if (GetDbUnrealEntry(gameName) != null) return true;
        string? hint = null;
        manifest?.EngineHintOverrides?.TryGetValue(gameName, out hint);
        return hint != null
            && System.Text.RegularExpressions.Regex.IsMatch(hint, @"^Unreal Engine [45](\.|$)");
    }

    /// <summary>
    /// Returns the manifest engine override for a game, if one exists.
    /// The out parameter <paramref name="overrideEngine"/> is the EngineType to use for
    /// mod/fallback selection ("Unreal", "Unreal (Legacy)", "Unity" map to their EngineType;
    /// all other values stay Unknown so the game falls into Other).
    /// The return value is the display label to use in EngineHint (may differ from the
    /// EngineType — e.g. "Silk" stays "Silk" but overrideEngine is Unknown).
    /// Returns null if no override is defined for this game.
    /// </summary>
    private string? ResolveEngineOverride(string gameName, out EngineType overrideEngine)
    {
        overrideEngine = EngineType.Unknown;
        if (_manifestEngineOverrides.Count == 0) return null;

        string? label = null;
        if (_manifestEngineOverrides.TryGetValue(gameName, out var raw))
            label = raw;
        else
        {
            // Try stripped name (™®© removed)
            var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
            if (stripped != gameName && _manifestEngineOverrides.TryGetValue(stripped, out raw))
                label = raw;
        }

        if (label == null) return null;

        // Map known engine strings to EngineType for mod/fallback logic
        overrideEngine = label.Equals("Unreal", StringComparison.OrdinalIgnoreCase)            ? EngineType.Unreal
                       : label.Equals("Unreal Engine", StringComparison.OrdinalIgnoreCase)     ? EngineType.Unreal
                       : label.StartsWith("Unreal (Legacy)", StringComparison.OrdinalIgnoreCase) ? EngineType.UnrealLegacy
                       : label.Equals("Unity", StringComparison.OrdinalIgnoreCase)              ? EngineType.Unity
                       : label.Equals("RE Engine", StringComparison.OrdinalIgnoreCase)          ? EngineType.REEngine
                       : EngineType.Unknown;

        return label;
    }

    /// <summary>
    /// Returns the manifest-defined DLL filenames for a game, if any.
    /// User-set per-game DLL overrides always take priority over the manifest.
    /// Returns null if no manifest override is defined.
    /// </summary>
    private ManifestDllNames? GetManifestDllNames(string gameName)
    {
        if (_manifestDllNameOverrides.Count == 0) return null;
        if (_manifestDllNameOverrides.TryGetValue(gameName, out var names)) return names;
        // Try stripped name (™®© removed)
        var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (stripped != gameName && _manifestDllNameOverrides.TryGetValue(stripped, out names)) return names;
        // Normalized comparison as last resort
        var norm = NormalizeForLookup(gameName);
        foreach (var (key, value) in _manifestDllNameOverrides)
        {
            if (NormalizeForLookup(key) == norm) return value;
        }
        return null;
    }

    // Manifest rtxEncoreDllNames (game → recommended RTX Encore DLL name). Swapped whole, read on the UI thread.
    private Dictionary<string, string> _rtxEncoreDllNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Takes the manifest's RTX Encore name recommendations. Called from ApplyManifest and the cache phase.</summary>
    private void SetRtxEncoreDllNames(RemoteManifest? manifest)
    {
        if (manifest == null) return; // keep what we have when the fetch failed
        _rtxEncoreDllNames = manifest.RtxEncoreDllNames != null
            ? new Dictionary<string, string>(manifest.RtxEncoreDllNames, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The DLL name RTX Encore's picker recommends for a game: the manifest's rtxEncoreDllNames entry when it's
    /// a known RTX Encore name, else version.dll. Same name lookup as <see cref="GetManifestDllNames"/>.
    /// </summary>
    internal string GetRtxEncoreRecommendedDll(string gameName)
    {
        const string fallback = "version.dll";
        var map = _rtxEncoreDllNames;
        if (map.Count == 0 || string.IsNullOrEmpty(gameName)) return fallback;
        if (!map.TryGetValue(gameName, out var value))
        {
            var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
            if (stripped == gameName || !map.TryGetValue(stripped, out value))
            {
                var norm = NormalizeForLookup(gameName);
                value = map.FirstOrDefault(kv => NormalizeForLookup(kv.Key) == norm).Value;
            }
        }
        var known = RtxEncoreService.ToKnownProxyName(value);
        if (value != null && known == null)
            _crashReporter.Log($"[MainViewModel.GetRtxEncoreRecommendedDll] Ignoring unknown name '{value}' for '{gameName}'");
        return known ?? fallback;
    }

    /// <summary>The in-memory ReShade record of a GAC symlink install (not saved by the install itself).</summary>
    private static AuxInstalledRecord NewGacReShadeRecord(string gameName, string installPath, string? store, string dllName) => new()
    {
        GameName    = gameName,
        InstallPath = installPath,
        Store       = store ?? "",
        AddonType   = AuxInstallService.TypeReShade,
        InstalledAs = dllName,
        InstalledAt = File.GetLastWriteTimeUtc(Path.Combine(installPath, dllName)),
    };

    /// <summary>
    /// Returns the GAC symlink directory for a game if it requires GAC symlink installation
    /// (e.g. XNA Framework games like Terraria). Returns null for normal games.
    /// </summary>
    internal string? GetGacSymlinkPath(string gameName)
    {
        if (_manifest?.GacSymlinkGames == null || _manifest.GacSymlinkGames.Count == 0) return null;
        if (_manifest.GacSymlinkGames.TryGetValue(gameName, out var path)) return path;
        var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        if (stripped != gameName && _manifest.GacSymlinkGames.TryGetValue(stripped, out path)) return path;
        var norm = NormalizeForLookup(gameName);
        foreach (var (key, value) in _manifest.GacSymlinkGames)
        {
            if (NormalizeForLookup(key) == norm) return value;
        }
        return null;
    }

    private sealed class GameSetSnapshot
    {
        public readonly HashSet<string> Exact;
        public readonly HashSet<string> Normalized;

        private GameSetSnapshot(HashSet<string> exact, HashSet<string> normalized)
        {
            Exact = exact;
            Normalized = normalized;
        }

        public static GameSetSnapshot Build(IEnumerable<string> items)
        {
            var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var normalized = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in items)
            {
                exact.Add(entry);
                var n = NormalizeForLookup(entry);
                if (n.Length > 0) normalized.Add(n);
            }
            return new GameSetSnapshot(exact, normalized);
        }

        public bool Matches(string gameName)
        {
            if (Exact.Count == 0) return false;
            if (Exact.Contains(gameName)) return true;
            var stripped = gameName.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
            if (stripped != gameName && Exact.Contains(stripped)) return true;
            var norm = NormalizeForLookup(gameName);
            return norm.Length > 0 && Normalized.Contains(norm);
        }
    }

    private static readonly Lazy<GameSetSnapshot> s_nativeHdrSnapshot = new(() => GameSetSnapshot.Build(NativeHdrGames));
    private Dictionary<object, GameSetSnapshot>? _gameSetBatch;

    private void BeginGameSetBatch()
    {
        var batch = new Dictionary<object, GameSetSnapshot>(4)
        {
            [_manifestNativeHdrGames] = GameSetSnapshot.Build(_manifestNativeHdrGames),
            [_ueExtendedGames] = GameSetSnapshot.Build(_ueExtendedGames),
            [_manifest32BitGames] = GameSetSnapshot.Build(_manifest32BitGames),
            [_manifest64BitGames] = GameSetSnapshot.Build(_manifest64BitGames),
        };
        Volatile.Write(ref _gameSetBatch, batch);
    }

    private void EndGameSetBatch() => Volatile.Write(ref _gameSetBatch, null);

    /// <summary>
    /// Checks if <paramref name="gameName"/> matches any entry in <paramref name="gameSet"/>.
    /// Uses immutable (Exact, Normalized) snapshots during parallel BuildCards scans.
    /// </summary>
    private bool MatchesGameSet(string gameName, IEnumerable<string> gameSet)
    {
        if (ReferenceEquals(gameSet, NativeHdrGames))
            return s_nativeHdrSnapshot.Value.Matches(gameName);

        var batch = Volatile.Read(ref _gameSetBatch);
        if (batch != null && batch.TryGetValue(gameSet, out var snap))
            return snap.Matches(gameName);

        // Fallback outside BuildCards batch: snapshot once (never touch unsnapshotted HashSet on Contains).
        var arr = gameSet is HashSet<string> hs ? hs.ToArray() : gameSet.ToArray();
        return GameSetSnapshot.Build(arr).Matches(gameName);
    }

    internal static bool MatchesGameSetSnapshotForTests(string gameName, IEnumerable<string> gameSet)
        => GameSetSnapshot.Build(gameSet).Matches(gameName);

    /// <summary>
    /// Applies hardcoded per-game card overrides after BuildCards completes.
    /// Use this for games that need custom notes, forced Discord routing, or
    /// other card-level adjustments that can't be expressed in WikiService alone.
    /// </summary>
    private static void ApplyCardOverrides(List<GameCardViewModel> cards)
        => GameInitializationService.ApplyCardOverrides(cards);

    // ── Remote Manifest ───────────────────────────────────────────────────────────

    /// <summary>
    /// Seeds the working sets (_nameMappings, _ueExtendedGames, etc.)
    /// with values from the remote manifest. Local user overrides always take priority:
    /// manifest values are only applied where no local setting already exists.
    /// Must be called BEFORE BuildCards.
    /// </summary>
    private void ApplyManifest(RemoteManifest? manifest)
    {
        _gameInitializationService.ApplyManifest(
            manifest,
            _gameNameService,
            _dllOverrideService,
            _manifestNativeHdrGames,
            _manifestNoUeExtendedGames,
            _manifestBlacklist,
            _manifestBlacklistPrefixes,
            _manifest32BitGames,
            _manifest64BitGames,
            _manifestEngineOverrides,
            _manifestDllNameOverrides,
            _manifestWikiUnlinks,
            _installPathOverrides,
            NormalizeForLookup,
            _manifestUeExtendedCompat);
        NoteInstallPathMigrations(manifest?.InstallPathMigrations);
        SetRtxEncoreDllNames(manifest);
    }

    /// <summary>
    /// Applies wiki status overrides from the remote manifest to the fetched mod list.
    /// Called after _allMods is populated so that manifest-driven statuses win over
    /// the hardcoded WikiService.ApplyStatusOverrides pass.
    /// </summary>
    private void ApplyManifestStatusOverrides()
        => _gameInitializationService.ApplyManifestStatusOverrides(_manifest, _allMods);

    /// <summary>
    /// Applies manifest-driven card overrides AFTER the hardcoded ApplyCardOverrides pass.
    /// Handles GameNotes (appended/set if no hardcoded notes exist) and ForceExternalOnly.
    /// </summary>
    private static void ApplyManifestCardOverrides(RemoteManifest? manifest, List<GameCardViewModel> cards)
        => GameInitializationService.ApplyManifestCardOverrides(manifest, cards);
}

