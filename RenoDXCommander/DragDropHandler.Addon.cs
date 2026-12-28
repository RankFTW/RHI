// DragDropHandler.Addon.cs — Addon, archive, and URL drop processing: install flows for .addon64/.addon32 files.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;
using System.Net.Http;

namespace RenoDXCommander;

public partial class DragDropHandler
{
    /// <summary>
    /// Shared HttpClient for URL downloads. Static to follow best practices
    /// (avoid socket exhaustion).
    /// </summary>
    private static readonly HttpClient s_httpClient = new();

    /// <summary>
    /// Handles a dropped archive file (.zip, .7z, .rar, etc.) — extracts it using 7-Zip,
    /// looks for .addon64/.addon32 files inside, and passes them to ProcessDroppedAddon.
    /// </summary>
    /// <param name="sourceUrl">The link it was downloaded from, when it was a dropped link.</param>
    public async Task<bool> ProcessDroppedArchive(string archivePath, string? sourceUrl = null)
    {
        var archiveName = Path.GetFileName(archivePath);
        _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] Received '{archiveName}'");

        var sevenZipExe = await App.Services.GetRequiredService<ISevenZipExtractor>().Find7ZipExeAsync();
        if (sevenZipExe == null)
        {
            var errDialog = new ContentDialog
            {
                Title = L("7-Zip Not Found"),
                Content = L("Cannot extract archive — 7-Zip was not found. Please reinstall RDXC."),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(errDialog);
            return false;
        }

        // Extract entire archive to a temp directory
        var tempDir = Path.Combine(Path.GetTempPath(), $"RHI_archive_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = sevenZipExe,
                Arguments = $"x \"{archivePath}\" -o\"{tempDir}\" -y",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] Extracting with {psi.FileName} {psi.Arguments}");

            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc == null)
            {
                _crashReporter.Log("[DragDropHandler.ProcessDroppedArchive] Failed to start 7z process");
                return false;
            }

            // Read output asynchronously to prevent deadlock
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            
            // Wait asynchronously with 60 second timeout for large archives
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                _crashReporter.Log("[DragDropHandler.ProcessDroppedArchive] 7z timed out after 60 seconds — killing process");
                proc.Kill();
            }

            var stderr = await stderrTask;
            if (!string.IsNullOrWhiteSpace(stderr))
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] 7z stderr: {stderr}");

            if (proc.ExitCode != 0)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] 7z exit code {proc.ExitCode}");
                var failDialog = new ContentDialog
                {
                    Title = L("Archive Extraction Failed"),
                    Content = L("Failed to extract '{0}'. The file may be corrupt or in an unsupported format.", archiveName),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(failDialog);
                return false;
            }

            // An HSF build (hsf.addon64 / hsf.addon32 + HSF_streamline\): a test build shared on Discord
            if (HsfService.FindPackageRoot(tempDir) is { } hsfRoot)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] '{archiveName}' holds an HSF build — offering to install it");
                return await OfferHsfBetaAsync(hsfRoot, archiveName);
            }

            // Search for renodx- prefixed .addon64, .addon32, and .addon files in the extracted contents
            // .addon files (no bitness suffix) are treated as .addon64 for compatibility
            var addonFiles = Directory.GetFiles(tempDir, "*.addon64", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(tempDir, "*.addon32", SearchOption.AllDirectories))
                .Concat(Directory.GetFiles(tempDir, "*.addon", SearchOption.AllDirectories))
                .Where(f => Path.GetFileName(f).StartsWith("renodx-", StringComparison.OrdinalIgnoreCase)
                         || Path.GetFileName(f).Contains("Luma", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // No RenoDX addon but an OptiScaler build: offer to add it as a custom OptiScaler build
            if (addonFiles.Count == 0 && OsCustomBuildService.FindOptiScalerDll(tempDir) != null)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] '{archiveName}' holds an OptiScaler build — offering to add it");
                return await OfferCustomOptiScalerBuildAsync(archivePath, archiveName, sourceUrl);
            }

            if (addonFiles.Count == 0)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] No addon files found in '{archiveName}'");
                var noAddonDialog = new ContentDialog
                {
                    Title = L("No Addon Found"),
                    Content = L("No .addon64, .addon32, or .addon files were found inside '{0}'.", archiveName),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(noAddonDialog);
                return false;
            }

            _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] Found {addonFiles.Count} addon file(s): [{string.Join(", ", addonFiles.Select(Path.GetFileName))}]");

            // If multiple addons found, let the user pick; otherwise use the single one
            string addonToInstall;
            if (addonFiles.Count == 1)
            {
                addonToInstall = addonFiles[0];
            }
            else
            {
                // Show a picker dialog for multiple addons
                var combo = new ComboBox
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    PlaceholderText = L("Select addon to install..."),
                };
                foreach (var af in addonFiles)
                    combo.Items.Add(new ComboBoxItem { Content = Path.GetFileName(af), Tag = af });
                combo.SelectedIndex = 0;

                var pickDialog = new ContentDialog
                {
                    Title = L("Multiple Addons in '{0}'", archiveName),
                    Content = combo,
                    PrimaryButtonText = L("Install"),
                    CloseButtonText = L("Cancel"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                if (await DialogService.ShowSafeAsync(pickDialog) != ContentDialogResult.Primary) return false;
                addonToInstall = (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? addonFiles[0];
            }

            // Route to the correct handler based on file type
            bool isLumaFile = Path.GetFileName(addonToInstall).Contains("Luma", StringComparison.OrdinalIgnoreCase);

            if (isLumaFile)
            {
                // Luma addon found inside the archive — route the original archive to the full Luma install flow
                // (which extracts the Luma subfolder, shaders, etc. via InstallFromArchiveAsync)
                var lumaGames = _window.ViewModel.AllCards
                    .Where(c => c.LumaFeatureEnabled && !string.IsNullOrEmpty(c.InstallPath))
                    .OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (lumaGames.Count > 0)
                {
                    var gameNames = lumaGames.Select(c => c.GameName).ToList();
                    var preSelectIndex = FuzzyMatchGameIndex(gameNames, archiveName);
                    var lumaCombo = new ComboBox
                    {
                        ItemsSource = PickerNames(lumaGames),
                        SelectedIndex = preSelectIndex,
                        FontSize = 12,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                    };
                    var lumaPickDialog = new ContentDialog
                    {
                        Title = "🌙 " + L("Install Luma Addon"),
                        Content = new StackPanel
                        {
                            Spacing = 8,
                            Children =
                            {
                                new TextBlock { Text = L("Install {0} to:", archiveName), TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                                lumaCombo,
                            }
                        },
                        PrimaryButtonText = L("Install"),
                        CloseButtonText = L("Cancel"),
                        XamlRoot = _window.Content.XamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    };
                    var lumaResult = await DialogService.ShowSafeAsync(lumaPickDialog);
                    if (lumaResult == ContentDialogResult.Primary)
                    {
                        var card = PickedGame(lumaGames, lumaCombo.SelectedIndex);
                        if (card != null)
                            await ProcessDroppedLumaArchiveAsync(archivePath, card);
                    }
                }
                else
                {
                    await ProcessDroppedAddon(addonToInstall);
                }
            }
            else
            {
                await ProcessDroppedAddon(addonToInstall);
            }
        }
        finally
        {
            // Clean up temp directory
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception ex) { _crashReporter.Log($"[DragDropHandler.ProcessDroppedArchive] Failed to clean up temp dir '{tempDir}' — {ex.Message}"); }
        }
        return true;
    }

    /// <summary>
    /// Handles a dropped .addon64/.addon32 file — prompts the user to pick a game
    /// and installs the addon to that game's folder after confirmation.
    /// </summary>
    public async Task ProcessDroppedAddon(string addonPath, bool deleteSourceAfterInstall = false)
    {
        var addonFileName = Path.GetFileName(addonPath);
        _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Received '{addonFileName}'");

        // Build a list of all detected games to choose from
        var cards = ViewModel.AllCards?.ToList() ?? new();
        if (cards.Count == 0)
        {
            var noGamesDialog = new ContentDialog
            {
                Title = L("No Games Available"),
                Content = L("No games are currently detected. Add a game first."),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(noGamesDialog);
            return;
        }

        // Build a ComboBox for game selection
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = L("Select a game..."),
        };

        // Sort alphabetically and populate
        var sortedCards = cards.OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase).ToList();
        var pickerNames = PickerNames(sortedCards);
        for (int i = 0; i < sortedCards.Count; i++)
            combo.Items.Add(new ComboBoxItem { Content = pickerNames[i], Tag = sortedCards[i] });

        // Try to auto-select a game by matching addon filename to game names
        var addonNameLower = Path.GetFileNameWithoutExtension(addonFileName).ToLowerInvariant();
        bool autoMatched = false;
        for (int i = 0; i < sortedCards.Count; i++)
        {
            // Check if the addon name contains a significant part of the game name
            string[] gameWords = sortedCards[i].GameName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (gameWords.Length >= 2)
            {
                bool matched = false;
                foreach (var w in gameWords)
                {
                    if (w.Length > 3 && addonNameLower.Contains(w.ToLowerInvariant()))
                    {
                        matched = true;
                        break;
                    }
                }
                if (matched)
                {
                    combo.SelectedIndex = i;
                    autoMatched = true;
                    break;
                }
            }
        }

        // Fall back to the currently selected game in the sidebar if no filename match
        if (!autoMatched && ViewModel.SelectedGame != null)
        {
            for (int i = 0; i < sortedCards.Count; i++)
            {
                if (string.Equals(sortedCards[i].GameName, ViewModel.SelectedGame.GameName, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    break;
                }
            }
        }

        bool isLumaAddon = addonFileName.Contains("Luma", StringComparison.OrdinalIgnoreCase)
                        || addonFileName.Contains("luma", StringComparison.OrdinalIgnoreCase);

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = L("Install {0} to a game folder.", addonFileName),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
        });
        panel.Children.Add(combo);

        var pickDialog = new ContentDialog
        {
            Title = isLumaAddon ? "🌙 " + L("Install Luma Addon") : "📦 " + L("Install RenoDX Addon"),
            Content = panel,
            PrimaryButtonText = L("Next"),
            CloseButtonText = L("Cancel"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var pickResult = await DialogService.ShowSafeAsync(pickDialog);
        if (pickResult != ContentDialogResult.Primary) return;

        if (combo.SelectedItem is not ComboBoxItem selected || selected.Tag is not GameCardViewModel targetCard)
        {
            var noSelection = new ContentDialog
            {
                Title = L("No Game Selected"),
                Content = L("Please select a game to install the addon to."),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(noSelection);
            return;
        }

        var gameName = targetCard.GameName;
        var installPath = targetCard.InstallPath;

        // Check for existing RenoDX addon files in the game folder that would conflict.
        // Only applies when the dropped file is itself a renodx-* addon — non-renodx addons
        // (e.g. tw3-darkernights-remastered) coexist alongside the RenoDX mod and should
        // never trigger removal of renodx-*.addon64.
        string? existingAddon = null;
        // Only conflict-check and remove existing renodx-* addons when the dropped file is itself
        // a renodx-* addon (i.e. a direct replacement). Community addons with other naming
        // conventions (e.g. tw3-darkernights-remastered) coexist alongside renodx mods.
        bool incomingIsRenodx = AddonFileNames.IsGameMod(addonFileName);
        var sourcePath = Path.GetFullPath(addonPath);
        if (incomingIsRenodx)
        try
        {
            var existing = Directory.GetFiles(installPath, "*.addon64")
                .Concat(Directory.GetFiles(installPath, "*.addon32"))
                .Concat(Directory.GetFiles(installPath, "*.addon"))
                .Where(f => Path.GetFileName(f).StartsWith("renodx", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-devkit", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-dlssfix", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-upgrade", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-mfgunlock", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-dlss.", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-universal_ue", StringComparison.OrdinalIgnoreCase)
                         && !RecordRename.SamePath(f, sourcePath))
                .ToList();
            if (existing.Count > 0)
                existingAddon = string.Join(", ", existing.Select(Path.GetFileName));
        }
        catch (Exception ex) { _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Failed to check existing addons in '{installPath}' — {ex.Message}"); }

        // Confirmation dialog
        var warningText = L("Are you sure you want to install {0} for {1}?", addonFileName, gameName);
        if (!string.IsNullOrEmpty(existingAddon))
            warningText += "\n\n" + L("This will replace the existing addon: {0}", existingAddon);
        warningText += "\n\n" + L("Install path: {0}", installPath);

        // Control Ultimate Edition — inject mod-specific warning into the confirm dialog
        string confirmTitle = "⚠ " + L("Confirm Addon Install");
        if (ControlUePostInstallService.IsControlAddon(addonFileName))
        {
            confirmTitle = "⚠ " + L("Control UE — Not an HDR Mod");
            warningText = L("This is NOT an HDR mod.\n\n"
                + "It fixes RT noise using Ray Reconstruction. Two strategies (pick one):\n"
                + "• Turn off the in-game RT denoiser — use DLSS SR preset M or L\n"
                + "• Use Ray Reconstruction with extra inputs from the game's shaders\n\n"
                + "Installing will also:\n"
                + "• Upgrade DLSS and deploy nvngx_dlssd.dll\n"
                + "• Set renderer.ini HDR preset to the correct value\n"
                + "• Clear the DLSS SR preset in the NVIDIA driver profile\n\n"
                + "These changes are not reverted on uninstall.\n\n") + L("Install path: {0}", installPath);
        }

        var confirmDialog = new ContentDialog
        {
            Title = confirmTitle,
            Content = new TextBlock
            {
                Text = warningText,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13,
            },
            PrimaryButtonText = L("Install"),
            CloseButtonText = L("Cancel"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        var confirmResult = await DialogService.ShowSafeAsync(confirmDialog);
        if (confirmResult != ContentDialogResult.Primary) return;

        // Remove existing RenoDX addon files — only when the incoming file is itself renodx-*.
        // Non-renodx addons coexist with renodx mods and must not trigger removal.
        // Copy the addon file to the resolved addon folder
        var addonDeployPath = ModInstallService.GetAddonDeployPath(installPath);

        // Another add-on dropped on a game that has a RenoDX mod: the file is copied, and the mod stays the one RHI tracks
        // (a helper add-on such as MFG Unlock never becomes the game's mod, also when it has none)
        bool keepsRenodxMod = AddonFileNames.IsHelper(addonFileName)
                           || (!incomingIsRenodx && HasRenodxMod(targetCard, installPath, addonDeployPath));

        // Remove existing RenoDX addon files — only when the incoming file is itself renodx-*.
        // Non-renodx addons coexist with renodx mods and must not trigger removal.
        if (incomingIsRenodx)
        {
        try
        {
            var searchPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { installPath };
            if (!string.Equals(addonDeployPath, installPath, StringComparison.OrdinalIgnoreCase))
                searchPaths.Add(addonDeployPath);

            foreach (var searchDir in searchPaths)
            {
                if (!Directory.Exists(searchDir)) continue;
                var toRemove = Directory.GetFiles(searchDir, "*.addon64")
                    .Concat(Directory.GetFiles(searchDir, "*.addon32"))
                    .Concat(Directory.GetFiles(searchDir, "*.addon"))
                    .Where(f => Path.GetFileName(f).StartsWith("renodx", StringComparison.OrdinalIgnoreCase)
                             && !Path.GetFileName(f).StartsWith("renodx-devkit", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-dlssfix", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-upgrade", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-dlss5", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-dlss.", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-universal_ue", StringComparison.OrdinalIgnoreCase)
                         && !Path.GetFileName(f).StartsWith("renodx-mfgunlock", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var f in toRemove)
                {
                    if (RecordRename.SamePath(f, sourcePath)) continue; // the dropped file itself, still to be copied
                    _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Removing existing '{Path.GetFileName(f)}' from '{searchDir}'");
                    File.Delete(f);
                }
            }
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Failed to remove existing addons — {ex.Message}");
        }
        } // end if (incomingIsRenodx)

        // A second download is named "renodx-x (1).addon64": install it as renodx-x.addon64 so RHI recognises it
        var effectiveAddonFileName = AddonFileNames.Canonical(addonFileName);
        var destPath = Path.Combine(addonDeployPath, effectiveAddonFileName);
        try
        {
            // Capture the previously-installed version before overwriting — for update log
            string? previousVersion = null;
            try { previousVersion = AuxInstallService.ReadInstalledVersion(addonDeployPath, effectiveAddonFileName); } catch (Exception ex) { CrashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Failed to read previous addon version — {ex.Message}"); }

            bool sourceIsDest = RecordRename.SamePath(sourcePath, Path.GetFullPath(destPath));
            if (!sourceIsDest)
            {
                File.Copy(addonPath, destPath, overwrite: true);
                // Dropped from the game's own folder under another name or place: moved, or ReShade could load both
                var sourceDir = Path.GetDirectoryName(sourcePath);
                if (incomingIsRenodx && (RecordRename.SamePath(sourceDir, installPath) || RecordRename.SamePath(sourceDir, addonDeployPath)))
                    AddonFileNames.DeleteAll(new[] { sourceDir! }, Path.GetFileName(sourcePath));
            }
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Installed '{effectiveAddonFileName}' to '{addonDeployPath}'");
            if (keepsRenodxMod)
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] '{gameName}' keeps '{targetCard.InstalledAddonFileName ?? "none"}' as its RenoDX mod");

            // Determine if this is a named mod (not UE-Extended or generic UE)
            bool isNamedMod = !keepsRenodxMod
                           && !effectiveAddonFileName.Equals("renodx-ue-extended.addon64", StringComparison.OrdinalIgnoreCase)
                           && !effectiveAddonFileName.Equals("renodx-unrealengine.addon64", StringComparison.OrdinalIgnoreCase);

            // Save an InstalledModRecord so the addon survives refresh/restart
            var installRecord = new InstalledModRecord
            {
                GameName      = gameName,
                InstallPath   = installPath, // the game folder, like every other install (the add-on folder is worked out from it)
                Store         = targetCard.Source ?? "",
                AddonFileName = effectiveAddonFileName,
                InstalledAt   = DateTime.UtcNow,
                // For named mods from Discord, don't use the card's existing SnapshotUrl (could be UE-Extended)
                SnapshotUrl   = isNamedMod ? null : targetCard.Mod?.SnapshotUrl,
            };
            if (!keepsRenodxMod)
            {
                // Older versions saved the add-on folder here: drop that record, or the game would have two
                if (!RecordRename.SamePath(addonDeployPath, installPath))
                    _modInstallService.RemoveRecord(new InstalledModRecord { GameName = gameName, InstallPath = addonDeployPath });
                _modInstallService.SaveRecordPublic(installRecord);
            }

            // Record in update log
            if (!keepsRenodxMod)
            try
            {
                var newVersion = AuxInstallService.ReadInstalledVersion(addonDeployPath, effectiveAddonFileName);
                var modId = System.IO.Path.GetFileNameWithoutExtension(effectiveAddonFileName);
                if (modId.StartsWith("renodx-", StringComparison.OrdinalIgnoreCase))
                    modId = modId.Substring(7);
                App.Services.GetRequiredService<IUpdateLogService>().Record(new Models.UpdateLogEntry
                {
                    Timestamp     = DateTime.UtcNow,
                    Category      = "RenoDX",
                    ComponentName = gameName,
                    OldVersion    = previousVersion,
                    NewVersion    = newVersion ?? (string.IsNullOrEmpty(modId) ? effectiveAddonFileName : modId),
                });
            }
            catch (Exception ex) { CrashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Failed to record update log entry — {ex.Message}"); }

            // Deploy Engine.ini LUT setting for Unreal Engine games (same as normal install flow)
            if (!keepsRenodxMod && targetCard.EngineHint?.Contains("Unreal") == true)
            {
                try
                {
                    AuxInstallService.ApplyEngineIniLutSetting(targetCard.InstallPath, targetCard.EngineIniProjectOverride, gameName, targetCard.Source);
                }
                catch (Exception ex) { _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Engine.ini LUT deploy failed — {ex.Message}"); }
            }

            // ── Control Ultimate Edition special post-install ──────────────────
            if (ControlUePostInstallService.IsControlAddon(effectiveAddonFileName))
            {
                await ControlUePostInstallService.RunAsync(gameName, targetCard.InstallPath);

                // Rescan DLSS and rebuild the overrides panel so the NVIDIA Profile section
                // reflects the newly deployed nvngx_dlss.dll and nvngx_dlssd.dll immediately.
                try
                {
                    var dlssSvc = App.Services.GetRequiredService<IDlssStreamlineService>();
                    var detection = dlssSvc.Detect(targetCard.InstallPath);
                    if (detection.HasAny)
                    {
                        dlssSvc.RecordDlssFound(gameName);
                        dlssSvc.RecordTrustedPath(gameName, detection);
                    }
                    _window.DispatcherQueue?.TryEnqueue(() =>
                    {
                        var live = _window.ViewModel.AllCards.FirstOrDefault(c =>
                            c.GameName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                            && c.Source == targetCard.Source) ?? targetCard;
                        live.DlssDetection = detection;
                        live.ApplyDlssDetection(detection);
                        live.RefreshDlssVersions(dlssSvc);
                        _window.ViewModel.RequestDetailPanelRebuild?.Invoke(live);
                        _window.ViewModel.RequestOverridesPanelRebuild?.Invoke(live);
                    });
                }
                catch (Exception dlssEx)
                {
                    _crashReporter.Log($"[DragDropHandler] Control UE DLSS rescan failed — {dlssEx.Message}");
                }
            }

            // If this is a named mod from Discord, update the card to reflect it's no longer UE-Extended
            if (isNamedMod && targetCard.UseUeExtended)
            {
                targetCard.UseUeExtended = false;
                targetCard.IsGenericMod = false;
                // Remove from UE-Extended set so it persists across restarts
                _window.ViewModel.RemoveFromUeExtendedGames(gameName);
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Cleared UE-Extended state for '{gameName}' — named mod installed");
            }

            // Update card's Mod to reflect external-only state after drag-drop.
            // Preserve existing Nexus/snapshot URLs if the card already has them —
            // only fall back to the Discord channel when there's no better download URL.
            if (isNamedMod)
            {
                var existingNexus    = targetCard.Mod?.NexusUrl ?? targetCard.NexusUrl;
                var existingSnapshot = targetCard.Mod?.SnapshotUrl;

                if (!string.IsNullOrEmpty(existingSnapshot))
                {
                    // Card has a snapshot URL — keep the existing mod, just mark installed
                    // (no ExternalOnly needed — install button will show Reinstall)
                }
                else if (!string.IsNullOrEmpty(existingNexus))
                {
                    // Nexus-hosted mod — preserve the Nexus URL
                    targetCard.Mod = new GameMod
                    {
                        Name     = gameName,
                        Status   = "💬",
                        NexusUrl = existingNexus,
                    };
                    targetCard.IsExternalOnly = true;
                    targetCard.ExternalUrl    = existingNexus;
                    targetCard.ExternalLabel  = "Download from Nexus Mods";
                }
                else
                {
                    // No known URL — fall back to Discord channel
                    targetCard.Mod = new GameMod
                    {
                        Name       = gameName,
                        Status     = "💬",
                        DiscordUrl = "https://discord.gg/gF4GRJWZ2A",
                    };
                    targetCard.IsExternalOnly = true;
                    targetCard.ExternalUrl    = "https://discord.gg/gF4GRJWZ2A";
                    targetCard.ExternalLabel  = "Download from Discord";
                }
            }

            var dlssFixWarning = incomingIsRenodx
                ? await _window.ViewModel.EnsureAtomicHeartDlssFixAsync(targetCard)
                : null;

            // Update card status
            if (!keepsRenodxMod)
            {
                targetCard.InstalledRecord = installRecord;
                targetCard.Status = GameStatus.Installed;
                targetCard.InstalledAddonFileName = effectiveAddonFileName;
                targetCard.RdxInstalledVersion = AuxInstallService.ReadInstalledVersion(addonDeployPath, effectiveAddonFileName);
            }
            targetCard.NotifyAll();
            _window.ViewModel.SaveLibraryPublic();

            // Delete the source file from Downloads if requested (file watcher flow)
            if (deleteSourceAfterInstall && !sourceIsDest)
            {
                try
                {
                    File.Delete(addonPath);
                    _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Deleted source file '{addonFileName}' from watch folder");
                }
                catch (Exception delEx)
                {
                    _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Failed to delete source file — {delEx.Message}");
                }
            }

            var successDialog = new ContentDialog
            {
                Title = "✅ " + L("Addon Installed"),
                Content = dlssFixWarning ?? L("{0} has been installed for {1}.", addonFileName, gameName),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(successDialog);
        }
        catch (Exception ex)
        {
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedAddon] Install failed — {ex.Message}");
            var errDialog = new ContentDialog
            {
                Title = "❌ " + L("Install Failed"),
                Content = L("Failed to install addon: {0}", ex.Message),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(errDialog);
        }
    }

    /// <summary>Whether the game has a RenoDX mod: the one RHI tracks, or a renodx-* file in its folders (helper add-ons don't count).</summary>
    private static bool HasRenodxMod(GameCardViewModel card, params string[] dirs)
    {
        if (card.InstalledRecord != null && AddonFileNames.IsGameMod(card.InstalledRecord.AddonFileName)) return true;
        try
        {
            return dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "renodx*.addon*"))
                .Any(f => LumaPackage.IsAddonFile(f) && AddonFileNames.IsGameMod(Path.GetFileName(f)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DragDropHandler.HasRenodxMod] '{card.GameName}' — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Processes a URL dropped onto the window. Validates the URL, downloads the addon
    /// to the cache, PE-validates it, then routes to ProcessDroppedAddon.
    /// </summary>
    /// <summary>
    /// A dropped archive turned out to be an OptiScaler build: name it and add it as a custom build
    /// (Settings › Components › Custom OptiScaler builds).
    /// </summary>
    private async Task<bool> OfferCustomOptiScalerBuildAsync(string archivePath, string archiveName, string? sourceUrl)
    {
        var name = await OsCustomBuildDialogs.AskNameAsync(_window.Content.XamlRoot, L("Add custom OptiScaler build?"),
            OsCustomBuildService.SuggestName(sourceUrl ?? archivePath),
            intro: L("{0} contains an OptiScaler build. Add it to your custom OptiScaler builds? "
                 + "You can then pick it in a game's OptiScaler settings. RHI never updates custom builds. Only add builds from people you trust.", archiveName));
        if (name == null) return false;
        _window.ShowStatusBarMessage(L("Adding custom OptiScaler build {0}...", name), TimeSpan.FromSeconds(30));
        var result = await Task.Run(() => OsCustomBuildService.ImportAsync(archivePath, name, null, null, _window.LifetimeToken,
            originLabel: sourceUrl != null ? new Uri(sourceUrl).GetLeftPart(UriPartial.Path) : archiveName));
        var done = new ContentDialog
        {
            Title = result.Build != null ? L("Custom OptiScaler build added") : L("Couldn't add it"),
            Content = new TextBlock
            {
                Text = result.Build != null
                    ? L("Added {0}. Pick it in a game's OptiScaler settings (Version), or as the Default version in Settings › Components.", result.Build.Label)
                      + (result.Note != null ? Environment.NewLine + Environment.NewLine + result.Note : "")
                    : result.Error ?? L("Something went wrong."),
                TextWrapping = TextWrapping.Wrap,
            },
            CloseButtonText = L("OK"),
            XamlRoot = _window.Content.XamlRoot,
        };
        _window.ShowStatusBarMessage(result.Build != null ? L("Added custom OptiScaler build {0}", result.Build.Name) : L("Couldn't add the OptiScaler build"), TimeSpan.FromSeconds(6));
        await DialogService.ShowSafeAsync(done);
        return result.Build != null;
    }

    public async Task ProcessDroppedUrl(string url)
    {
        _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Received URL: {url}");

        // ── Step 1: Validate URL is parseable ─────────────────────────────────────
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Invalid URL: {url}");
            var errDialog = new ContentDialog
            {
                Title = "❌ " + L("Invalid URL"),
                Content = L("The dropped URL could not be parsed. Please check the link and try again."),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(errDialog);
            return;
        }

        // ── Step 2: Extract filename and validate extension ───────────────────────
        var filename = ExtractFileNameFromUrl(url);
        if (string.IsNullOrEmpty(filename))
        {
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Could not extract filename from URL: {url}");
            var errDialog = new ContentDialog
            {
                Title = "❌ " + L("Invalid URL"),
                Content = L("Could not determine a filename from the dropped URL."),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(errDialog);
            return;
        }

        var ext = Path.GetExtension(filename);

        // Handle zip/7z URLs — download and check if it's a Luma archive
        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) || ext.Equals(".7z", StringComparison.OrdinalIgnoreCase))
        {
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Archive URL detected: {filename} — downloading to check for Luma");
            var lumaTemp = Path.Combine(Path.GetTempPath(), filename);
            try
            {
                _window.ShowStatusBarMessage(L("Downloading {0}...", filename), TimeSpan.FromSeconds(60));
                byte[] bytes;
                try { bytes = await s_httpClient.GetByteArrayAsync(url); }
                catch (HttpRequestException ex)
                {
                    // Discord attachment links expire after a while; a fresh copy of the link works again
                    _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Download failed for '{filename}' — {ex.Message}");
                    _window.ShowStatusBarMessage(L("Couldn't download {0}", filename), TimeSpan.FromSeconds(6));
                    await ShowDropMessageAsync(L("Download failed"),
                        L("Couldn't download {0} ({1}). ", filename, ex.StatusCode is { } code ? $"{(int)code} {code}" : ex.Message)
                        + L("If it's a Discord attachment, the link may have expired: drag it from Discord again, or save the file and drop that."));
                    return;
                }
                // A zip starts with "PK", a 7z with "7z": anything else is a web page (expired or private link)
                if (bytes.Length < 2 || !((bytes[0] == 'P' && bytes[1] == 'K') || (bytes[0] == '7' && bytes[1] == 'z')))
                {
                    _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] '{filename}' download isn't an archive ({bytes.Length} bytes)");
                    _window.ShowStatusBarMessage(L("Couldn't download {0}", filename), TimeSpan.FromSeconds(6));
                    await ShowDropMessageAsync(L("Download failed"),
                        L("The link didn't give back the archive itself (got a web page instead). If it's a Discord attachment, the link may have "
                        + "expired: drag it from Discord again, or save the file and drop that."));
                    return;
                }
                await File.WriteAllBytesAsync(lumaTemp, bytes);
                _window.ShowStatusBarMessage(L("Downloaded {0}", filename), TimeSpan.FromSeconds(4));

                if (IsLumaArchive(lumaTemp))
                {
                    // Show game picker and install
                    var lumaGames = _window.ViewModel.AllCards
                        .Where(c => c.LumaFeatureEnabled && !string.IsNullOrEmpty(c.InstallPath))
                        .OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (lumaGames.Count > 0)
                    {
                        var gameNames = lumaGames.Select(c => c.GameName).ToList();
                        var preSelectIndex = FuzzyMatchGameIndex(gameNames, filename);

                        var combo = new ComboBox
                        {
                            ItemsSource = PickerNames(lumaGames),
                            SelectedIndex = preSelectIndex,
                            FontSize = 12,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                        };
                        var pickerDialog = new ContentDialog
                        {
                            Title = L("Install Luma Mod"),
                            Content = new StackPanel
                            {
                                Spacing = 8,
                                Children =
                                {
                                    new TextBlock { Text = L("Luma mod detected: {0}\n\nSelect game to install to:", filename), TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                                    combo,
                                }
                            },
                            PrimaryButtonText = L("Install"),
                            CloseButtonText = L("Cancel"),
                            XamlRoot = _window.Content.XamlRoot,
                            RequestedTheme = ElementTheme.Dark,
                        };
                        var result = await DialogService.ShowSafeAsync(pickerDialog);
                        if (result == ContentDialogResult.Primary)
                        {
                            var card = PickedGame(lumaGames, combo.SelectedIndex);
                            if (card != null)
                                await ProcessDroppedLumaArchiveAsync(lumaTemp, card);
                        }
                    }
                }
                else
                {
                    // Not a Luma archive — treat as a regular archive (extract for addons)
                    await ProcessDroppedArchive(lumaTemp, sourceUrl: url);
                }
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Failed to download/process archive — {ex.Message}");
            }
            finally
            {
                try { if (File.Exists(lumaTemp)) File.Delete(lumaTemp); } catch (Exception ex) { CrashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Failed to delete temp file '{lumaTemp}' — {ex.Message}"); }
            }
            return;
        }

        if (!ext.Equals(".addon64", StringComparison.OrdinalIgnoreCase)
            && !ext.Equals(".addon32", StringComparison.OrdinalIgnoreCase))
        {
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Unsupported extension '{ext}' for file '{filename}' from URL: {url}");
            var errDialog = new ContentDialog
            {
                Title = "❌ " + L("Unsupported File Type"),
                Content = L("Only .addon64 and .addon32 files are supported.\n\nThe URL points to: {0}", filename),
                CloseButtonText = L("OK"),
                XamlRoot = _window.Content.XamlRoot,
                RequestedTheme = ElementTheme.Dark,
            };
            await DialogService.ShowSafeAsync(errDialog);
            return;
        }

        // ── Step 3: Prepare download paths ────────────────────────────────────────
        var cacheDir = DownloadPaths.RenoDX;
        Directory.CreateDirectory(cacheDir);

        var tempPath = Path.Combine(cacheDir, filename + ".tmp");
        var cachePath = Path.Combine(cacheDir, filename);

        // ── Step 4: Show progress dialog and download ─────────────────────────────
        var progressText = new TextBlock
        {
            Text = L("Downloading {0}...", filename),
            TextWrapping = TextWrapping.Wrap,
            Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            FontSize = 13,
        };
        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Height = 6,
            IsIndeterminate = true,
        };
        var progressDialog = new ContentDialog
        {
            Title = "⬇ " + L("Downloading Addon"),
            Content = new StackPanel
            {
                Spacing = 12,
                Children = { progressText, progressBar },
            },
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };

        await using var progressSession = await DialogService.ShowProgressAsync(progressDialog);
        if (progressSession == null)
        {
            CrashReporter.Log("[DragDropHandler.Addon] Skipped progress dialog — another dialog is open");
            return;
        }

        try
        {
            try
            {
                using var response = await s_httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);

                if (!response.IsSuccessStatusCode)
                {
                    _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] HTTP {(int)response.StatusCode} for URL: {url}");
                    await progressSession.DisposeAsync();
                    var errDialog = new ContentDialog
                    {
                        Title = "❌ " + L("Download Failed"),
                        Content = L("The server returned HTTP {0}.\n\nURL: {1}", (int)response.StatusCode, url),
                        CloseButtonText = L("OK"),
                        XamlRoot = _window.Content.XamlRoot,
                        RequestedTheme = ElementTheme.Dark,
                    };
                    await DialogService.ShowSafeAsync(errDialog);
                    return;
                }

                var totalBytes = response.Content.Headers.ContentLength;
                long downloaded = 0;
                var buffer = new byte[1024 * 1024]; // 1 MB

                if (totalBytes.HasValue)
                {
                    progressBar.IsIndeterminate = false;
                }

                using (var netStream = await response.Content.ReadAsStreamAsync())
                using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1024 * 1024, useAsync: true))
                {
                    int read;
                    while ((read = await netStream.ReadAsync(buffer)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read));
                        downloaded += read;

                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            var pct = (double)downloaded / totalBytes.Value * 100;
                            _window.DispatcherQueue.TryEnqueue(() =>
                            {
                                progressBar.Value = pct;
                                progressText.Text = L("Downloading {0}... {1} KB ({2:F0}%)", filename, downloaded / 1024, pct);
                            });
                        }
                        else
                        {
                            _window.DispatcherQueue.TryEnqueue(() =>
                            {
                                progressText.Text = L("Downloading {0}... {1} KB", filename, downloaded / 1024);
                            });
                        }
                    }
                }

                _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Downloaded {downloaded} bytes to '{tempPath}'");
            }
            catch (HttpRequestException ex)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Network error downloading '{url}' — {ex.Message}");
                await progressSession.DisposeAsync();
                var errDialog = new ContentDialog
                {
                    Title = "❌ " + L("Download Failed"),
                    Content = L("A network error occurred while downloading the addon.\n\n{0}", ex.Message),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(errDialog);
                return;
            }
            catch (TaskCanceledException ex)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Download timed out for '{url}' — {ex.Message}");
                await progressSession.DisposeAsync();
                var errDialog = new ContentDialog
                {
                    Title = "❌ " + L("Download Timed Out"),
                    Content = L("The download timed out. Please check your connection and try again."),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(errDialog);
                return;
            }

            // ── Step 5: Rename temp file to final filename ────────────────────────
            if (File.Exists(cachePath))
                File.Delete(cachePath);
            File.Move(tempPath, cachePath);

            // ── Step 6: PE-validate the downloaded file ───────────────────────────
            if (!HasPeSignature(cachePath))
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Downloaded file '{filename}' is not a valid PE binary — deleting");
                try { File.Delete(cachePath); } catch (Exception ex) { CrashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Failed to delete cache file '{cachePath}' — {ex.Message}"); }
                await progressSession.DisposeAsync();
                var errDialog = new ContentDialog
                {
                    Title = "❌ " + L("Invalid Addon File"),
                    Content = L("The downloaded file is not a valid addon binary. The server may have returned an error page."),
                    CloseButtonText = L("OK"),
                    XamlRoot = _window.Content.XamlRoot,
                    RequestedTheme = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(errDialog);
                return;
            }

            // ── Step 7: Dismiss progress and route to existing install flow ───────
            await progressSession.DisposeAsync();
            _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] PE validation passed for '{filename}', routing to ProcessDroppedAddon");
            await ProcessDroppedAddon(cachePath);
        }
        finally
        {
            // Clean up temp file if it still exists (e.g. on error before rename)
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception ex)
            {
                _crashReporter.Log($"[DragDropHandler.ProcessDroppedUrl] Failed to clean up temp file '{tempPath}' — {ex.Message}");
            }
        }
    }
}
