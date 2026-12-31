using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Models;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

/// <summary>
/// Builds and shows the shader selection ContentDialog.
/// Supports both global (Deploy/Cancel) and per-game (Confirm/Cancel) contexts.
/// </summary>
public static partial class ShaderPopupHelper
{
    public enum PopupContext { Global, PerGame }

    /// <summary>
    /// Shows the shader selection popup.
    /// Returns the list of selected pack IDs, or null if cancelled.
    /// Persists per-file exclusions as a side effect on confirm.
    /// <paramref name="locked"/> packs are shown ticked and can't be changed ("Global + Select": the global packs); they
    /// aren't in the returned list. <paramref name="note"/> is a line above the packs.
    /// </summary>
    public static async Task<List<string>?> ShowAsync(
        XamlRoot xamlRoot,
        IShaderPackService shaderPackService,
        List<string>? currentSelection,
        PopupContext context,
        IReadOnlyCollection<string>? locked = null,
        string? note = null)
    {
        var packs = shaderPackService.AvailablePacks;
        var primaryButtonText = context == PopupContext.Global ? L("Deploy") : L("Confirm");

        // Handle empty packs state
        if (packs.Count == 0)
        {
            var emptyDlg = new ContentDialog
            {
                Title             = L("Select Shader Packs"),
                Content           = new TextBlock
                {
                    Text       = L("No shader packs available."),
                    FontSize   = 13,
                    Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                },
                PrimaryButtonText      = primaryButtonText,
                IsPrimaryButtonEnabled = false,
                CloseButtonText        = L("Cancel"),
                XamlRoot               = xamlRoot,
                Background             = Brush(ResourceKeys.SurfaceOverlayBrush),
                RequestedTheme         = ElementTheme.Dark,
                MinWidth               = 750,
            };

            await DialogService.ShowSafeAsync(emptyDlg);
            return null;
        }

        var selected = new HashSet<string>(currentSelection ?? [], StringComparer.OrdinalIgnoreCase);
        var lockedIds = new HashSet<string>(locked ?? [], StringComparer.OrdinalIgnoreCase);
        selected.UnionWith(lockedIds);

        // Pre-compute pack cache state, exclusions, per-pack shader file lists, and custom shader list
        // in one background pass (single directory scan + single settings snapshot instead of ~200 awaits).
        var (packCacheState, uncachedPackOwnership, cachedPackFiles, customFiles, customExclusionsById) = await Task.Run(async () =>
        {
            var cacheState = await shaderPackService.GetAllPackCacheStatesAsync().ConfigureAwait(false);

            var uncached = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var cachedFiles = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (packId, _, _) in packs)
            {
                var files = shaderPackService.GetPackShaderFiles(new[] { packId });
                if (cacheState.TryGetValue(packId, out var pcs) && pcs.IsCached)
                    cachedFiles[packId] = files;
                else
                {
                    foreach (var file in files)
                        uncached.TryAdd(file, packId);
                }
            }

            var custom = ShaderPackService.GetCustomPackFiles();
            var customExclMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            if (custom.Count > 0)
            {
                var customPackIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ShaderPackService.CustomFilePackId,
                };
                foreach (var relPath in custom)
                    customPackIds.Add(ShaderPackService.GetCustomFolderPackId(ShaderPackService.GetCustomFolderName(relPath)));

                foreach (var cid in customPackIds)
                {
                    var excl = await shaderPackService.GetExcludedFilesAsync(cid).ConfigureAwait(false);
                    if (excl.Count > 0)
                        customExclMap[cid] = excl;
                }
            }

            return (cacheState, uncached, cachedFiles, custom, customExclMap);
        });

        // Build the #include dependency map in the background without blocking the dialog from opening.
        // It is only needed if the user expands a pack and ticks an individual shader file.
        var includeMapTask = Task.Run(() =>
        {
            try { return shaderPackService.BuildIncludeMap(); }
            catch (Exception ex)
            {
                CrashReporter.Log($"[ShaderPopupHelper] BuildIncludeMap failed: {ex.Message}");
                return new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            }
        });

        var panel = new StackPanel { Spacing = 4 };

        // checkBoxes holds pack-level check boxes for dependency wiring
        var checkBoxes = new List<(string Id, CheckBox Box)>();

        // Per-pack file sub-panels (expand/collapse) and their expand buttons
        var fileSubPanels  = new Dictionary<string, StackPanel>(StringComparer.OrdinalIgnoreCase);
        var expandButtons  = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        // Per-pack file checkboxes: packId → list of (filename, checkbox) (populated lazily on expand)
        var fileCheckBoxes = new Dictionary<string, List<(string File, CheckBox Box)>>(StringComparer.OrdinalIgnoreCase);
        // Lazy builders that materialize a pack's per-file CheckBoxes on first expand/search/dependency
        var materializeFiles = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase);
        // Tracks exclusions for packs whose per-file CheckBoxes have not been materialized yet
        var pendingExclusions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        void EnsureFilesMaterialized(string packId)
        {
            if (materializeFiles.Remove(packId, out var build))
                build();
        }

        List<string> GetPackExclusions(string id, CheckBox box)
        {
            if (fileCheckBoxes.TryGetValue(id, out var fcList) && fcList.Count > 0)
                return fcList.Where(fc => fc.Box.IsChecked != true).Select(fc => fc.File).ToList();
            if (box.IsChecked == null && pendingExclusions.TryGetValue(id, out var pe) && pe.Count > 0)
                return pe.ToList();
            return new List<string>();
        }

        // Guard flag used by profile-loading to suppress checkbox event re-entrancy
        bool profileLoading = false;

        // ── Expand/Collapse All + Deselect All buttons ────────────────────────
        bool allExpanded = false;
        var expandAllBtn = new Button
        {
            Content             = L("Expand All"),
            FontSize            = 12,
            Padding             = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var deselectAllBtn = new Button
        {
            Content             = L("Deselect All"),
            FontSize            = 12,
            Padding             = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        expandAllBtn.Click += (s, ev) =>
        {
            allExpanded = !allExpanded;
            foreach (var (pid, sp) in fileSubPanels)
            {
                if (allExpanded) EnsureFilesMaterialized(pid);
                if (sp.Children.Count == 0) continue;
                sp.Visibility = allExpanded ? Visibility.Visible : Visibility.Collapsed;
                if (expandButtons.TryGetValue(pid, out var eb))
                    SetExpanded(eb, allExpanded);
            }
            expandAllBtn.Content = allExpanded ? L("Collapse All") : L("Expand All");
        };
        var topButtonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing     = 6,
            Margin      = new Thickness(0, 0, 0, 8),
        };
        topButtonRow.Children.Add(expandAllBtn);
        topButtonRow.Children.Add(deselectAllBtn);

        // ── Search box (right of Deselect All) ───────────────────────────────
        var searchBox = new TextBox
        {
            PlaceholderText = L("Search packs or shaders..."),
            FontSize        = 12,
            MinWidth        = 220,
            Background      = Brush(ResourceKeys.SurfaceInputBrush),
            Foreground      = Brush(ResourceKeys.TextSecondaryBrush),
            BorderBrush     = Brush(ResourceKeys.BorderSubtleBrush),
            BorderThickness = new Thickness(1),
            CornerRadius    = new CornerRadius(8),
            Padding         = new Thickness(10, 5, 10, 5),
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Force built-in WinUI 3 clear (✕) button to always show
        searchBox.Loaded += (_, _) => VisualStateManager.GoToState(searchBox, "ButtonVisible", false);
        topButtonRow.Children.Add(searchBox);

        panel.Children.Add(topButtonRow);
        if (!string.IsNullOrEmpty(note))
            panel.Children.Add(new TextBlock
            {
                Text         = note,
                FontSize     = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin       = new Thickness(2, -4, 0, 4),
                Foreground   = Brush(ResourceKeys.TextSecondaryBrush),
            });
        var selectionSummary = new TextBlock
        {
            FontSize   = 12,
            Margin     = new Thickness(2, -2, 0, 2),
            Foreground = Brush(ResourceKeys.TextSecondaryBrush),
        };
        panel.Children.Add(selectionSummary);

        // ── Search filter action — wired after rows are built ─────────────────
        // packRows tracks (id, displayName, packCb, fileSubPanel) for filtering
        var packRows = new List<(string Id, string DisplayName, CheckBox PackCb, StackPanel FileSub)>();
        // categoryHeaders tracks (category, header TextBlock, list of pack ids in that category)
        var categoryHeaders = new List<(string Category, TextBlock Header, List<string> PackIds)>();

        // ── Group packs by category ───────────────────────────────────────────
        var groups = packs
            .GroupBy(p => p.Category)
            .OrderBy(g => g.Key)
            .ToList();

        var customId = ShaderPackService.CustomFilePackId;
        bool IsLocked(string id) => lockedIds.Contains(id)
            || (ShaderPackService.IsCustomFilePackId(id) && lockedIds.Contains(customId));
        bool customSectionBuilt = false;

        void BuildCustomShaderSection()
        {
            if (customSectionBuilt || customFiles.Count == 0) return;
            customSectionBuilt = true;

            // ── "Custom Shaders" plain section header (no checkbox, no expand) ──
            panel.Children.Add(new TextBlock
            {
                Text       = L("Custom Shaders"),
                FontSize   = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                Margin     = new Thickness(0, checkBoxes.Count > 0 ? 10 : 4, 0, 4),
            });
            // No category header tracking needed — section header is decorative only
            var customGrid = NewCardGrid();
            panel.Children.Add(customGrid);

            var customFolders = ComputeCustomFolderStates(customFiles, selected, customExclusionsById);

            // ── Build one pack row per folder ──
            foreach (var folder in customFolders)
            {
                var folderName = folder.FolderName;
                var folderId   = folder.FolderId;

                // Per-folder sub-panel
                var folderSubPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin      = new Thickness(24, 0, 0, 0),
                    Visibility  = Visibility.Collapsed,
                };
                var folderFileCbList = new List<(string File, CheckBox Box)>();

                foreach (var (relPath, leafName, isChecked) in folder.Files)
                {
                    var fileCb = new CheckBox
                    {
                        Content   = new TextBlock
                        {
                            Text       = relPath,
                            FontSize   = 12,
                            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                        },
                        Margin    = new Thickness(0, 1, 0, 1),
                        IsChecked = isChecked,
                    };
                    folderFileCbList.Add((leafName, fileCb));
                    folderSubPanel.Children.Add(fileCb);
                }

                fileSubPanels[folderId]  = folderSubPanel;
                fileCheckBoxes[folderId] = folderFileCbList;

                var folderPackCb = new CheckBox
                {
                    IsThreeState = folderFileCbList.Count > 0,
                    IsChecked    = folder.PackChecked,
                    Margin       = new Thickness(0, 2, 0, 2),
                };

                var folderExpandBtn = MakeExpandButton(folderFileCbList.Count);
                folderExpandBtn.Margin = new Thickness(0, 2, 0, 0);
                ToolTipService.SetToolTip(folderExpandBtn, L("Show or hide the shader files in this folder."));
                var capturedFolderSubPanel = folderSubPanel;
                var capturedExpandBtn = folderExpandBtn;
                folderExpandBtn.Click += (s, ev) =>
                {
                    bool nowExpanded = capturedFolderSubPanel.Visibility == Visibility.Collapsed;
                    capturedFolderSubPanel.Visibility = nowExpanded ? Visibility.Visible : Visibility.Collapsed;
                    SetExpanded(capturedExpandBtn, nowExpanded);
                };
                expandButtons[folderId] = folderExpandBtn;

                var folderInnerPanel = new StackPanel { Spacing = 3 };
                folderInnerPanel.Children.Add(MakeCardTitle(folderName, L("Your files"), good: true));
                folderInnerPanel.Children.Add(folderExpandBtn);
                folderPackCb.Content = folderInnerPanel;

                bool folderCbInitializing = false;
                var capturedFolderFileCbList = folderFileCbList;
                var capturedFolderPackCb = folderPackCb;

                folderPackCb.Checked += (s, ev) =>
                {
                    if (profileLoading || folderCbInitializing) return;
                    folderCbInitializing = true;
                    foreach (var (_, fcb) in capturedFolderFileCbList) fcb.IsChecked = true;
                    folderCbInitializing = false;
                };
                folderPackCb.Unchecked += (s, ev) =>
                {
                    if (profileLoading || folderCbInitializing) return;
                    folderCbInitializing = true;
                    foreach (var (_, fcb) in capturedFolderFileCbList) fcb.IsChecked = false;
                    folderCbInitializing = false;
                };

                foreach (var (_, fileCb) in capturedFolderFileCbList)
                {
                    fileCb.Checked += (s, ev) =>
                    {
                        if (profileLoading || folderCbInitializing) return;
                        folderCbInitializing = true;
                        bool allC = capturedFolderFileCbList.All(f => f.Box.IsChecked == true);
                        bool anyC = capturedFolderFileCbList.Any(f => f.Box.IsChecked == true);
                        capturedFolderPackCb.IsChecked = allC ? true : anyC ? null : false;
                        folderCbInitializing = false;
                    };
                    fileCb.Unchecked += (s, ev) =>
                    {
                        if (profileLoading || folderCbInitializing) return;
                        folderCbInitializing = true;
                        bool allC = capturedFolderFileCbList.All(f => f.Box.IsChecked == true);
                        bool anyC = capturedFolderFileCbList.Any(f => f.Box.IsChecked == true);
                        capturedFolderPackCb.IsChecked = allC ? true : anyC ? null : false;
                        folderCbInitializing = false;
                    };
                }

                // Register with the shared checkBoxes/packRows using folderId so the confirm
                // loop can collect excluded files per folder
                checkBoxes.Add((folderId, folderPackCb));
                packRows.Add((folderId, folderName, folderPackCb, folderSubPanel));

                customGrid.Children.Add(MakePackCard(folderPackCb, folderSubPanel, IsLocked(folderId)));
            }
        }

        foreach (var group in groups)
        {
            // Inject Custom Shaders before the Extra group
            if (group.Key == ShaderPackService.PackCategory.Extra)
                BuildCustomShaderSection();

            var headerText = group.Key switch
            {
                ShaderPackService.PackCategory.Essential   => L("Essential"),
                ShaderPackService.PackCategory.Recommended => L("Recommended"),
                _                                          => L("Extra"),
            };

            var headerTextBlock = new TextBlock
            {
                Text       = headerText,
                FontSize   = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                Margin     = new Thickness(0, checkBoxes.Count > 0 ? 10 : 4, 0, 4),
            };
            panel.Children.Add(headerTextBlock);
            var categoryGrid = NewCardGrid();
            panel.Children.Add(categoryGrid);
            var categoryPackIds = new List<string>();
            categoryHeaders.Add((headerText, headerTextBlock, categoryPackIds));

            foreach (var (id, displayName, _) in group)
            {
                var capturedId  = id;
                var description = shaderPackService.GetPackDescription(id);
                packCacheState.TryGetValue(id, out var packCs);
                var isCached          = packCs.IsCached;
                var initialExclusions = isCached
                    ? packCs.Exclusions
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // ── Build per-file sub-panel (populated lazily on first expand) ──
                var fileSubPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin      = new Thickness(24, 0, 0, 0),
                    Visibility  = Visibility.Collapsed,
                };

                var fileCbList  = new List<(string File, CheckBox Box)>();
                var shaderFiles = isCached && cachedPackFiles.TryGetValue(id, out var cf) ? cf : Array.Empty<string>();
                if (initialExclusions.Count > 0)
                    pendingExclusions[id] = new HashSet<string>(initialExclusions, StringComparer.OrdinalIgnoreCase);

                fileSubPanels[id]  = fileSubPanel;
                fileCheckBoxes[id] = fileCbList;

                bool? packInitialState;
                if (!selected.Contains(id))
                    packInitialState = false;
                else if (isCached && initialExclusions.Count > 0)
                    packInitialState = null;
                else
                    packInitialState = true;

                var packCb = new CheckBox
                {
                    IsThreeState = isCached && shaderFiles.Count > 0,
                    IsChecked    = packInitialState,
                    Margin       = new Thickness(0, 2, 0, 2),
                };

                // Card content: name + status, description, what it also selects, then the shader list link
                var innerPanel = new StackPanel { Spacing = 3 };
                innerPanel.Children.Add(MakeCardTitle(displayName, isCached ? L("Downloaded") : L("Downloads on deploy"), good: isCached));
                if (!string.IsNullOrEmpty(description))
                    innerPanel.Children.Add(MakeCardDescription(description));
                var requiredNames = shaderPackService.GetRequiredPacks(id)
                    .Select(r => packs.FirstOrDefault(p => p.Id.Equals(r, StringComparison.OrdinalIgnoreCase)).DisplayName ?? r)
                    .ToList();
                if (requiredNames.Count > 0)
                    innerPanel.Children.Add(new TextBlock
                    {
                        Text         = L("Also selects {0}", string.Join(", ", requiredNames)),
                        FontSize     = 11,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground   = Brush(ResourceKeys.TextSecondaryBrush),
                        Opacity      = 0.8,
                    });

                var repoUrl = shaderPackService.GetPackRepoUrl(id);
                var hasExpand = isCached && shaderFiles.Count > 0;
                if (hasExpand || repoUrl != null)
                {
                    var linksRow = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing     = 14,
                        Margin      = new Thickness(0, 2, 0, 0),
                    };

                    if (hasExpand)
                    {
                        var expandBtn = MakeExpandButton(shaderFiles.Count);
                        ToolTipService.SetToolTip(expandBtn, L("Show or hide the shader files in this pack."));
                        expandButtons[id] = expandBtn;
                        linksRow.Children.Add(expandBtn);

                        expandBtn.Click += (s, ev) =>
                        {
                            EnsureFilesMaterialized(capturedId);
                            var isExpanded = fileSubPanels[capturedId].Visibility == Visibility.Visible;
                            fileSubPanels[capturedId].Visibility = isExpanded
                                ? Visibility.Collapsed
                                : Visibility.Visible;
                            SetExpanded(expandBtn, !isExpanded);
                        };
                    }

                    if (repoUrl != null)
                        linksRow.Children.Add(MakeDetailsButton(repoUrl));

                    innerPanel.Children.Add(linksRow);
                }

                packCb.Content = innerPanel;

                // ── Wire pack-level checkbox handlers ─────────────────────────
                bool packCbInitializing = false;

                packCb.Checked += (s, ev) =>
                {
                    if (packCbInitializing || profileLoading) return;

                    var required = shaderPackService.GetRequiredPacks(capturedId);
                    foreach (var reqId in required)
                    {
                        var depBox = checkBoxes.FirstOrDefault(c =>
                            c.Id.Equals(reqId, StringComparison.OrdinalIgnoreCase)).Box;
                        if (depBox is { IsEnabled: true } && depBox.IsChecked != true)
                            depBox.IsChecked = true;
                    }

                    pendingExclusions.Remove(capturedId);
                    if (fileCheckBoxes.TryGetValue(capturedId, out var fcList) && fcList.Count > 0)
                    {
                        foreach (var (_, fcb) in fcList)
                            fcb.IsChecked = true;
                    }
                };

                packCb.Unchecked += (s, ev) =>
                {
                    if (packCbInitializing || profileLoading) return;
                    pendingExclusions.Remove(capturedId);
                    if (fileCheckBoxes.TryGetValue(capturedId, out var fcList) && fcList.Count > 0)
                    {
                        foreach (var (_, fcb) in fcList)
                            fcb.IsChecked = false;
                    }
                    if (expandButtons.TryGetValue(capturedId, out var eb))
                    {
                        if (fileSubPanels.TryGetValue(capturedId, out var sp))
                        {
                            sp.Visibility = Visibility.Collapsed;
                            SetExpanded(eb, false);
                        }
                    }
                };

                checkBoxes.Add((id, packCb));
                packRows.Add((id, displayName, packCb, fileSubPanel));
                categoryPackIds.Add(id);
                categoryGrid.Children.Add(MakePackCard(packCb, hasExpand ? fileSubPanel : null, lockedIds.Contains(id)));

                // Register lazy builder for this pack's per-file checkboxes
                if (hasExpand)
                {
                    var capturedPackCb     = packCb;
                    var capturedFileCbList = fileCbList;
                    var capturedSubPanel   = fileSubPanel;
                    var capturedFiles      = shaderFiles;
                    var isLockedPack       = lockedIds.Contains(id);

                    materializeFiles[id] = () =>
                    {
                        var packState = capturedPackCb.IsChecked;
                        var excl = pendingExclusions.TryGetValue(capturedId, out var pe)
                            ? pe
                            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                        foreach (var fileName in capturedFiles)
                        {
                            var capturedFileName = fileName;
                            var fileCb = new CheckBox
                            {
                                Content   = new TextBlock
                                {
                                    Text       = fileName,
                                    FontSize   = 12,
                                    Foreground = Brush(ResourceKeys.TextPrimaryBrush),
                                },
                                Margin    = new Thickness(0, 1, 0, 1),
                                IsChecked = packState == true || (packState == null && !excl.Contains(fileName)),
                                IsEnabled = !isLockedPack,
                            };

                            fileCb.Checked += (s, ev) =>
                            {
                                if (profileLoading) return;
                                packCbInitializing = true;
                                UpdatePackTriState(capturedPackCb, capturedFileCbList);
                                packCbInitializing = false;

                                var incMap = includeMapTask.IsCompletedSuccessfully ? includeMapTask.Result : null;
                                if (incMap != null)
                                    AutoSelectDependencies(capturedFileName, capturedId,
                                        incMap, checkBoxes, fileCheckBoxes, cachedPackFiles,
                                        EnsureFilesMaterialized, uncachedPackOwnership, shaderPackService);
                            };

                            fileCb.Unchecked += (s, ev) =>
                            {
                                if (profileLoading) return;
                                packCbInitializing = true;
                                UpdatePackTriState(capturedPackCb, capturedFileCbList);
                                packCbInitializing = false;
                            };

                            capturedFileCbList.Add((fileName, fileCb));
                            capturedSubPanel.Children.Add(fileCb);
                        }
                    };
                }
            }
        }

        // If no Extra group existed (all packs are Essential/Recommended), inject Custom at the end
        BuildCustomShaderSection();

        // The global packs of a "Global + Select" game: ticked, not changeable (their files neither)
        foreach (var (id, box) in checkBoxes)
        {
            if (!IsLocked(id)) continue;
            box.IsEnabled = false;
            if (fileCheckBoxes.TryGetValue(id, out var lockedFiles))
                foreach (var (_, fcb) in lockedFiles)
                    fcb.IsEnabled = false;
        }

        // "N selected" on each category heading and at the top, kept up to date in O(P)
        var checkBoxById = new Dictionary<string, CheckBox>(checkBoxes.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (id, box) in checkBoxes) checkBoxById[id] = box;
        var packRowById = new Dictionary<string, CheckBox>(packRows.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (id, _, packCb, _) in packRows) packRowById[id] = packCb;

        void UpdateSelectionCounts()
        {
            if (profileLoading) return;
            foreach (var (category, header, ids) in categoryHeaders)
            {
                int on = 0;
                foreach (var pid in ids)
                    if (checkBoxById.TryGetValue(pid, out var b) && b.IsChecked != false) on++;
                header.Text = HeadingText(category, on, ids.Count);
            }
            int total = 0;
            foreach (var (_, box) in checkBoxes)
                if (box.IsChecked != false) total++;
            selectionSummary.Text = total == 0 ? L("Nothing selected yet. Tick the packs you want.")
                : Plural(total, "1 selected", "{0} selected");
        }
        foreach (var (_, box) in checkBoxes)
        {
            box.Checked       += (_, _) => UpdateSelectionCounts();
            box.Unchecked     += (_, _) => UpdateSelectionCounts();
            box.Indeterminate += (_, _) => UpdateSelectionCounts();
        }
        deselectAllBtn.Click += (s, ev) =>
        {
            profileLoading = true;
            try
            {
                foreach (var (id, box) in checkBoxes)
                    if (!IsLocked(id))
                    {
                        box.IsChecked = false;
                        pendingExclusions.Remove(id);
                    }
                foreach (var (id, fcList) in fileCheckBoxes)
                    if (!IsLocked(id))
                        foreach (var (_, fcb) in fcList)
                            fcb.IsChecked = false;
                foreach (var (pid, sp) in fileSubPanels)
                {
                    sp.Visibility = Visibility.Collapsed;
                    if (expandButtons.TryGetValue(pid, out var eb))
                        SetExpanded(eb, false);
                }
                allExpanded = false;
                expandAllBtn.Content = L("Expand All");
            }
            finally { profileLoading = false; }
            UpdateSelectionCounts();
        };
        UpdateSelectionCounts();

        var packScrollViewer = new ScrollViewer
        {
            Content                     = panel,
            MaxHeight                   = Math.Max(420, xamlRoot.Size.Height - 280), // as tall as the window allows
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding                     = new Thickness(0, 0, 12, 0),
        };

        // ── Wire search box filter (debounced 120 ms so rapid typing doesn't toggle hundreds of CheckBoxes per keystroke) ──
        void ApplyShaderSearch()
        {
            var query = searchBox.Text.Trim();
            bool hasQuery = !string.IsNullOrEmpty(query);

            foreach (var (id, displayName, packCb, fileSub) in packRows)
            {
                if (!hasQuery)
                {
                    packCb.Visibility  = Visibility.Visible;
                    // Restore all file row visibilities
                    if (fileCheckBoxes.TryGetValue(id, out var allFc))
                        foreach (var (_, fileCb) in allFc)
                            fileCb.Visibility = Visibility.Visible;
                    continue;
                }

                // Match pack name
                bool nameMatch = displayName.Contains(query, StringComparison.OrdinalIgnoreCase);

                // Match any individual shader file name (check raw string lists first so we only materialize matching packs)
                bool fileMatch = false;
                if (!nameMatch)
                {
                    if (fileCheckBoxes.TryGetValue(id, out var fcList) && fcList.Count > 0)
                    {
                        fileMatch = fcList.Any(fc => fc.File.Contains(query, StringComparison.OrdinalIgnoreCase));
                    }
                    else if (cachedPackFiles.TryGetValue(id, out var rawFiles) && rawFiles.Count > 0)
                    {
                        fileMatch = rawFiles.Any(f => f.Contains(query, StringComparison.OrdinalIgnoreCase));
                        if (fileMatch) EnsureFilesMaterialized(id);
                    }

                    // Hide individual file rows that don't match the query
                    if (fileMatch && fileCheckBoxes.TryGetValue(id, out var matList))
                    {
                        foreach (var (file, fileCb) in matList)
                            fileCb.Visibility = file.Contains(query, StringComparison.OrdinalIgnoreCase)
                                ? Visibility.Visible : Visibility.Collapsed;
                    }
                }
                else if (nameMatch && fileCheckBoxes.TryGetValue(id, out var allFcList) && allFcList.Count > 0)
                {
                    // Pack name matched — show all file rows
                    foreach (var (_, fileCb) in allFcList)
                        fileCb.Visibility = Visibility.Visible;
                }

                bool match = nameMatch || fileMatch;
                packCb.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                // Collapse sub-panel for non-matching packs
                if (!match && fileSubPanels.TryGetValue(id, out var hideSp))
                    hideSp.Visibility = Visibility.Collapsed;
                // If filtering by file, expand the sub-panel so matching files are visible
                if (fileMatch && !nameMatch && fileSubPanels.TryGetValue(id, out var sp))
                {
                    sp.Visibility = Visibility.Visible;
                    if (expandButtons.TryGetValue(id, out var eb))
                        SetExpanded(eb, true);
                }
            }

            // Show/hide category headers based on whether any pack in that category is visible
            foreach (var (_, header, packIds) in categoryHeaders)
            {
                bool anyVisible = false;
                foreach (var pid in packIds)
                    if (packRowById.TryGetValue(pid, out var cb) && cb.Visibility == Visibility.Visible) { anyVisible = true; break; }
                header.Visibility = anyVisible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        DispatcherTimer? shaderSearchTimer = null;
        searchBox.TextChanged += (s, ev) =>
        {
            VisualStateManager.GoToState(searchBox, "ButtonVisible", true);
            if (string.IsNullOrEmpty(searchBox.Text))
            {
                shaderSearchTimer?.Stop();
                ApplyShaderSearch();
                return;
            }
            if (shaderSearchTimer == null)
            {
                shaderSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                shaderSearchTimer.Tick += (_, _) => { shaderSearchTimer.Stop(); ApplyShaderSearch(); };
            }
            shaderSearchTimer.Stop();
            shaderSearchTimer.Start();
        };

        // Enter key unfocuses the search box without moving cursor elsewhere
        searchBox.KeyDown += (s, ev) =>
        {
            if (ev.Key == Windows.System.VirtualKey.Enter)
            {
                ev.Handled = true;
                // Move focus to the scroll viewer to deselect search box without side effects
                packScrollViewer.Focus(FocusState.Programmatic);
            }
        };

        // ── Profile state ─────────────────────────────────────────────────────
        var profiles        = ShaderProfileService.Load();
        int activeProfileIdx = -1;

        // ── Profile panel (right column, 200px) ──────────────────────────────
        var profilePanel = new StackPanel
        {
            Width   = 200,
            Spacing = 4,
            Margin  = new Thickness(8, 0, 0, 0),
        };

        // Header
        profilePanel.Children.Add(new TextBlock
        {
            Text       = L("Profiles"),
            FontSize   = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Brush(ResourceKeys.TextPrimaryBrush),
            Margin     = new Thickness(0, 0, 0, 4),
        });

        // Profile list scroll area
        var profileListPanel = new StackPanel { Spacing = 2 };
        var profileListScroll = new ScrollViewer
        {
            Content                     = profileListPanel,
            MaxHeight                   = 300,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        profilePanel.Children.Add(profileListScroll);

        // Inline rename TextBox for new profile (hidden until "New" is clicked)
        var newProfileBox = new TextBox
        {
            PlaceholderText = L("Profile name"),
            FontSize        = 12,
            Margin          = new Thickness(0, 2, 0, 2),
            Visibility      = Visibility.Collapsed,
        };

        // Status label for export confirmation
        var exportStatusLabel = new TextBlock
        {
            Text       = "",
            FontSize   = 11,
            Foreground = Brush(ResourceKeys.AccentGreenBrush),
            Visibility = Visibility.Collapsed,
            Margin     = new Thickness(0, 2, 0, 0),
        };

        // ── Helper: collect current selection from checkboxes ─────────────────
        List<string> CollectCurrentPackIds()
        {
            var result = new List<string>();
            foreach (var (id, box) in checkBoxes)
                if (box.IsChecked != false)
                    result.Add(id);
            return result;
        }

        Dictionary<string, List<string>> CollectCurrentExclusions()
        {
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, box) in checkBoxes)
            {
                if (box.IsChecked == false) continue;
                var excl = GetPackExclusions(id, box);
                if (excl.Count > 0)
                    result[id] = excl;
            }
            return result;
        }

        // ── Helper: apply a profile's selection to the left panel ─────────────
        void ApplyProfileToPanel(ShaderProfile profile)
        {
            profileLoading = true;
            try
            {
                var profileSelected = new HashSet<string>(
                    profile.SelectedPacks, StringComparer.OrdinalIgnoreCase);

                foreach (var (id, box) in checkBoxes)
                {
                    if (IsLocked(id)) continue;
                    bool isLegacyCustomSelected = ShaderPackService.IsCustomFilePackId(id)
                        && profileSelected.Contains(customId);
                    bool isSelected = profileSelected.Contains(id) || isLegacyCustomSelected;

                    // Determine file-level state
                    if (!isSelected)
                    {
                        box.IsChecked = false;
                        pendingExclusions.Remove(id);
                        if (fileCheckBoxes.TryGetValue(id, out var fcList2) && fcList2.Count > 0)
                            foreach (var (_, fcb) in fcList2)
                                fcb.IsChecked = false;
                        // Collapse sub-panel
                        if (fileSubPanels.TryGetValue(id, out var sp2))
                            sp2.Visibility = Visibility.Collapsed;
                        if (expandButtons.TryGetValue(id, out var eb2))
                            SetExpanded(eb2, false);
                    }
                    else
                    {
                        // Apply file exclusions
                        HashSet<string>? excl = null;
                        if (profile.FileExclusions.TryGetValue(id, out var exclList))
                            excl = new HashSet<string>(exclList, StringComparer.OrdinalIgnoreCase);
                        if (isLegacyCustomSelected
                            && profile.FileExclusions.TryGetValue(customId, out var legacyExclList))
                        {
                            excl ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            excl.UnionWith(legacyExclList);
                        }

                        if (fileCheckBoxes.TryGetValue(id, out var fcList) && fcList.Count > 0)
                        {
                            foreach (var (fileName, fcb) in fcList)
                                fcb.IsChecked = excl == null || !excl.Contains(fileName);

                            int checkedCount = fcList.Count(fc => fc.Box.IsChecked == true);
                            if (checkedCount == fcList.Count)
                                box.IsChecked = true;
                            else if (checkedCount == 0)
                                box.IsChecked = false;
                            else
                                box.IsChecked = null;
                        }
                        else if (cachedPackFiles.TryGetValue(id, out var rawFiles) && rawFiles.Count > 0)
                        {
                            if (excl != null && excl.Count > 0)
                            {
                                pendingExclusions[id] = excl;
                                int checkedCount = rawFiles.Count(f => !excl.Contains(f));
                                box.IsChecked = checkedCount == rawFiles.Count ? true : checkedCount == 0 ? false : null;
                            }
                            else
                            {
                                pendingExclusions.Remove(id);
                                box.IsChecked = true;
                            }
                        }
                        else
                        {
                            pendingExclusions.Remove(id);
                            box.IsChecked = true;
                        }
                    }
                }
            }
            finally
            {
                profileLoading = false;
            }
            UpdateSelectionCounts();
        }

        // ── Helper: rebuild the profile list rows ─────────────────────────────
        Action? rebuildProfileList = null;

        rebuildProfileList = () =>
        {
            profileListPanel.Children.Clear();

            for (int i = 0; i < profiles.Count; i++)
            {
                var capturedIdx = i;
                var prof        = profiles[i];
                bool isActive   = capturedIdx == activeProfileIdx;

                var rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // rowPanel kept for backwards compat with rename swap logic — hosted inside col 0
                var rowPanel = new StackPanel { Orientation = Orientation.Horizontal };
                Grid.SetColumn(rowPanel, 0);
                rowGrid.Children.Add(rowPanel);

                var rowBorder = new Border
                {
                    Background      = isActive ? Brush(ResourceKeys.AccentTealBgBrush) : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderBrush     = isActive ? Brush(ResourceKeys.AccentTealBorderBrush) : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(isActive ? 1 : 0),
                    CornerRadius    = new CornerRadius(4),
                    Margin          = new Thickness(0, 1, 0, 1),
                    Child           = rowGrid,
                };

                // Name button — loads the profile
                var nameBtn = new Button
                {
                    Content             = prof.Name,
                    FontSize            = 12,
                    Padding             = new Thickness(6, 3, 6, 3),
                    Background          = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness     = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    MinWidth            = 0,
                };
                ToolTipService.SetToolTip(nameBtn, L("Load this profile's shader selection."));
                int nameBtnWidth = context == PopupContext.Global ? 120 : 170;

                nameBtn.Click += (s, ev) =>
                {
                    activeProfileIdx = capturedIdx;
                    ApplyProfileToPanel(profiles[capturedIdx]);
                    rebuildProfileList!();
                    CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Loaded profile '{profiles[capturedIdx].Name}'");
                };

                rowPanel.Children.Add(nameBtn);

                // Pencil rename button — Global context only
                if (context == PopupContext.Global)
                {
                    var editBtn = new Button
                    {
                        Content           = "✎",
                        FontSize          = 11,
                        Padding           = new Thickness(4, 2, 4, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                        Opacity           = 0.6,
                    };
                    ToolTipService.SetToolTip(editBtn, L("Rename profile."));
                    editBtn.Click += (s, ev) =>
                    {
                        // Replace name button with inline TextBox in the row
                        var renameBox = new TextBox
                        {
                            Text      = profiles[capturedIdx].Name,
                            FontSize  = 12,
                            HorizontalAlignment = HorizontalAlignment.Stretch,
                            Padding   = new Thickness(4, 2, 4, 2),
                            VerticalAlignment = VerticalAlignment.Center,
                        };

                        // Swap name button out, TextBox in
                        int nameBtnIndex = rowPanel.Children.IndexOf(nameBtn);
                        rowPanel.Children.RemoveAt(nameBtnIndex);
                        rowPanel.Children.Insert(nameBtnIndex, renameBox);
                        editBtn.IsEnabled = false;

                        void CommitRename()
                        {
                            var newName = renameBox.Text.Trim();
                            if (!string.IsNullOrEmpty(newName))
                            {
                                profiles[capturedIdx].Name = newName;
                                ShaderProfileService.Save(profiles);
                                CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Renamed profile to '{newName}'");
                            }
                            rebuildProfileList!();
                        }

                        renameBox.KeyDown += (rs, re) =>
                        {
                            if (re.Key == Windows.System.VirtualKey.Enter) CommitRename();
                            else if (re.Key == Windows.System.VirtualKey.Escape) rebuildProfileList!();
                        };
                        renameBox.LostFocus += (rs, re) => CommitRename();

                        renameBox.Focus(FocusState.Programmatic);
                        renameBox.SelectAll();
                    };
                    // Pencil and X go in grid cols 1 and 2 — pins them to the right edge
                    Grid.SetColumn(editBtn, 1);
                    editBtn.VerticalAlignment = VerticalAlignment.Center;
                    rowGrid.Children.Add(editBtn);

                    // Delete button
                    var delBtn = new Button
                    {
                        Content           = "X",
                        FontSize          = 10,
                        Padding           = new Thickness(4, 2, 4, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    // Inline confirm (this list lives inside a ContentDialog, so no second dialog):
                    // first click arms the button, a second click deletes. Moving the pointer away
                    // or leaving the button disarms it, so doing nothing means Cancel.
                    var delTip = L("Delete this profile.");
                    bool delArmed = false;
                    ToolTipService.SetToolTip(delBtn, delTip);
                    void DisarmDelete()
                    {
                        if (!delArmed) return;
                        delArmed = false;
                        delBtn.Content = "X";
                        delBtn.ClearValue(Control.ForegroundProperty);
                        ToolTipService.SetToolTip(delBtn, delTip);
                    }
                    delBtn.PointerExited += (s, ev) => DisarmDelete();
                    delBtn.LostFocus     += (s, ev) => DisarmDelete();
                    delBtn.Click += (s, ev) =>
                    {
                        if (!delArmed)
                        {
                            delArmed = true;
                            delBtn.Content    = L("Delete?");
                            delBtn.Foreground = Brush(ResourceKeys.AccentRedBrush);
                            ToolTipService.SetToolTip(delBtn, L("Click again to delete this profile."));
                            return;
                        }
                        CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Deleted profile '{profiles[capturedIdx].Name}'");
                        profiles.RemoveAt(capturedIdx);
                        if (activeProfileIdx == capturedIdx)
                            activeProfileIdx = -1;
                        else if (activeProfileIdx > capturedIdx)
                            activeProfileIdx--;
                        ShaderProfileService.Save(profiles);
                        rebuildProfileList!();
                    };
                    Grid.SetColumn(delBtn, 2);
                    rowGrid.Children.Add(delBtn);
                }

                profileListPanel.Children.Add(rowBorder);
            }
        };

        rebuildProfileList();

        // ── Buttons (Global context only) ─────────────────────────────────────
        if (context == PopupContext.Global)
        {
            // Save button
            var saveBtn = new Button
            {
                Content  = L("Save"),
                FontSize = 12,
                Padding  = new Thickness(8, 4, 8, 4),
                Margin   = new Thickness(0, 6, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            saveBtn.Click += (s, ev) =>
            {
                var packIds  = CollectCurrentPackIds();
                var excls    = CollectCurrentExclusions();

                if (activeProfileIdx >= 0 && activeProfileIdx < profiles.Count)
                {
                    // Overwrite active profile
                    profiles[activeProfileIdx].SelectedPacks  = packIds;
                    profiles[activeProfileIdx].FileExclusions = excls;
                    CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Updated profile '{profiles[activeProfileIdx].Name}'");
                }
                else
                {
                    // Create new "Profile N"
                    int n = profiles.Count + 1;
                    while (profiles.Any(p => p.Name.Equals($"Profile {n}", StringComparison.OrdinalIgnoreCase)))
                        n++;
                    var newProf = new ShaderProfile
                    {
                        Name           = $"Profile {n}",
                        SelectedPacks  = packIds,
                        FileExclusions = excls,
                    };
                    profiles.Add(newProf);
                    activeProfileIdx = profiles.Count - 1;
                    CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Created profile '{newProf.Name}'");
                }

                ShaderProfileService.Save(profiles);
                rebuildProfileList!();
            };
            profilePanel.Children.Add(saveBtn);
            ToolTipService.SetToolTip(saveBtn, L("Save the current shader selection into the highlighted profile. If no profile is selected, a new one is created automatically."));
            var newBtn = new Button
            {
                Content  = L("New"),
                FontSize = 12,
                Padding  = new Thickness(8, 4, 8, 4),
                Margin   = new Thickness(0, 2, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            newBtn.Click += (s, ev) =>
            {
                // Show the inline rename box pre-filled
                int n = profiles.Count + 1;
                while (profiles.Any(p => p.Name.Equals($"Profile {n}", StringComparison.OrdinalIgnoreCase)))
                    n++;
                newProfileBox.Text       = $"Profile {n}";
                newProfileBox.Visibility = Visibility.Visible;
                newProfileBox.Focus(FocusState.Programmatic);
                newProfileBox.SelectAll();
            };
            profilePanel.Children.Add(newBtn);
            ToolTipService.SetToolTip(newBtn, L("Create a new profile from the current shader selection. You'll be prompted to enter a name."));
            profilePanel.Children.Add(newProfileBox);

            // Confirm new profile on Enter or focus lost
            void ConfirmNewProfile()
            {
                if (newProfileBox.Visibility != Visibility.Visible) return;
                newProfileBox.Visibility = Visibility.Collapsed;

                var name = newProfileBox.Text.Trim();
                if (string.IsNullOrEmpty(name)) return;

                var packIds  = CollectCurrentPackIds();
                var excls    = CollectCurrentExclusions();

                var newProf = new ShaderProfile
                {
                    Name           = name,
                    SelectedPacks  = packIds,
                    FileExclusions = excls,
                };
                profiles.Add(newProf);
                activeProfileIdx = profiles.Count - 1;
                ShaderProfileService.Save(profiles);
                rebuildProfileList!();
                CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Created new profile '{name}'");
            }

            newProfileBox.KeyDown += (s, ev) =>
            {
                if (ev.Key == Windows.System.VirtualKey.Enter)
                    ConfirmNewProfile();
            };
            newProfileBox.LostFocus += (s, ev) => ConfirmNewProfile();

            // Separator
            profilePanel.Children.Add(new Border
            {
                Height          = 1,
                Margin          = new Thickness(0, 4, 0, 4),
                Background      = Brush(ResourceKeys.SurfaceOverlayBrush),
                Opacity         = 0.4,
            });

            // Export button
            var exportBtn = new Button
            {
                Content  = L("Export"),
                FontSize = 12,
                Padding  = new Thickness(8, 4, 8, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            exportBtn.Click += async (s, ev) =>
            {
                try
                {
                    var packIds = CollectCurrentPackIds();
                    // Build exclusions as HashSet<string> keyed by packId
                    var exclDict = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (id, box) in checkBoxes)
                    {
                        if (box.IsChecked == false) continue;
                        var excl = GetPackExclusions(id, box);
                        if (excl.Count > 0)
                            exclDict[id] = excl.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    }

                    var zipPath = ShaderProfileService.BuildExportZip(packIds, exclDict, shaderPackService,
                        activeProfileIdx >= 0 && activeProfileIdx < profiles.Count
                            ? profiles[activeProfileIdx]
                            : new ShaderProfile { Name = "Exported Profile", SelectedPacks = packIds, FileExclusions = exclDict.ToDictionary(k => k.Key, k => k.Value.ToList()) });
                    var storageFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(zipPath);
                    var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    dp.SetStorageItems(new[] { storageFile });
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);

                    CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Exported shaders zip to clipboard: {zipPath}");

                    exportStatusLabel.Text       = L("Copied to clipboard");
                    exportStatusLabel.Visibility = Visibility.Visible;

                    // Clear after 3 seconds
                    var timer = new Microsoft.UI.Xaml.DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(3),
                    };
                    timer.Tick += (t, _) =>
                    {
                        timer.Stop();
                        exportStatusLabel.Text       = "";
                        exportStatusLabel.Visibility = Visibility.Collapsed;
                    };
                    timer.Start();
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Export failed: {ex.Message}");
                }
            };
            profilePanel.Children.Add(exportBtn);
            ToolTipService.SetToolTip(exportBtn, L("Zip the currently selected shader files and copy the archive to your clipboard. Paste directly into Discord to share."));
            profilePanel.Children.Add(exportStatusLabel);

            // Import button
            var importBtn = new Button
            {
                Content  = L("Import"),
                FontSize = 12,
                Padding  = new Thickness(8, 4, 8, 4),
                Margin   = new Thickness(0, 2, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTipService.SetToolTip(importBtn, L("Import a shader profile from a .zip archive exported by RHI."));

            var importStatusLabel = new TextBlock
            {
                Text       = "",
                FontSize   = 11,
                Foreground = Brush(ResourceKeys.AccentGreenBrush),
                Visibility = Visibility.Collapsed,
                Margin     = new Thickness(0, 2, 0, 0),
            };

            importBtn.Click += async (s, ev) =>
            {
                try
                {
                    // Win32 file picker — filter to zip files
                    // Get hwnd via WinRT interop from the XamlRoot
                    var hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(
                        xamlRoot.ContentIslandEnvironment.AppWindowId);
                    string? zipPath = await Task.Run(() =>
                    {
                        var ofn = new NativeInterop.OpenFileName();
                        ofn.structSize = System.Runtime.InteropServices.Marshal.SizeOf(ofn);
                        ofn.hwndOwner  = hwnd;
                        ofn.filter     = "ZIP Archives (*.zip)\0*.zip\0All Files (*.*)\0*.*\0";
                        ofn.file       = new string(new char[260]);
                        ofn.maxFile    = ofn.file.Length;
                        ofn.title      = L("Import Shader Profile");
                        ofn.flags      = 0x00080000 | 0x00001000; // OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST
                        return NativeInterop.GetOpenFileName(ref ofn) ? ofn.file.TrimEnd('\0') : null;
                    });
                    if (string.IsNullOrEmpty(zipPath)) return;

                    importBtn.IsEnabled = false;
                    importStatusLabel.Text       = L("Importing...");
                    importStatusLabel.Foreground = Brush(ResourceKeys.AccentGreenBrush);
                    importStatusLabel.Visibility = Visibility.Visible;

                    var result = await Task.Run(() => ShaderProfileService.ImportFromZip(zipPath, shaderPackService));

                    if (result == null)
                    {
                        importStatusLabel.Text       = L("Invalid archive — not an RHI shader profile.");
                        importStatusLabel.Foreground = Brush(ResourceKeys.AccentRedBrush);
                        importStatusLabel.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        var (importedProfile, extractedPackIds) = result.Value;

                        // Deduplicate name
                        var importName = importedProfile.Name;
                        int suffix = 1;
                        while (profiles.Any(p => p.Name.Equals(importName, StringComparison.OrdinalIgnoreCase)))
                            importName = $"{importedProfile.Name} ({suffix++})";
                        importedProfile.Name = importName;

                        profiles.Add(importedProfile);
                        activeProfileIdx = profiles.Count - 1;
                        ShaderProfileService.Save(profiles);
                        rebuildProfileList!();
                        ApplyProfileToPanel(importedProfile);

                        var msg = extractedPackIds.Count > 0
                            ? L("Imported — {0} pack(s) extracted from archive.", extractedPackIds.Count)
                            : L("Imported.");
                        importStatusLabel.Text       = msg;
                        importStatusLabel.Foreground = Brush(ResourceKeys.AccentGreenBrush);
                        importStatusLabel.Visibility = Visibility.Visible;
                        CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Imported profile '{importedProfile.Name}', extracted packs: [{string.Join(", ", extractedPackIds)}]");
                    }

                    // Clear status after 4 seconds
                    var timer = new Microsoft.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                    timer.Tick += (_, _) =>
                    {
                        timer.Stop();
                        importStatusLabel.Visibility = Visibility.Collapsed;
                        importBtn.IsEnabled = true;
                    };
                    timer.Start();
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Import failed: {ex.Message}");
                    importBtn.IsEnabled = true;
                }
            };

            profilePanel.Children.Add(importBtn);
            profilePanel.Children.Add(importStatusLabel);

            // ── Open Custom Folder button ──────────────────────────────────────
            profilePanel.Children.Add(new Border { Height = 1, Background = Brush(ResourceKeys.BorderDefaultBrush), Margin = new Thickness(0, 10, 0, 10) });
            var openCustomBtn = new Button
            {
                Content             = L("Open Custom Folder"),
                FontSize            = 12,
                Padding             = new Thickness(8, 4, 8, 4),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTipService.SetToolTip(openCustomBtn, L("Open your Custom shader folder — place .fx files in Shaders\\ and textures in Textures\\ to add them to the picker above."));
            openCustomBtn.Click += async (s, ev) =>
            {
                try
                {
                    Directory.CreateDirectory(ShaderPackService.CustomShadersDir);
                    Directory.CreateDirectory(ShaderPackService.CustomTexturesDir);
                    await Windows.System.Launcher.LaunchFolderPathAsync(ShaderPackService.CustomDir);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[ShaderPopupHelper] Failed to open Custom folder — {ex.Message}");
                }
            };
            profilePanel.Children.Add(openCustomBtn);
        }

        // ── Two-column layout grid ─────────────────────────────────────────────
        var contentGrid = new Grid();
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });

        // Vertical separator
        var separator = new Border
        {
            Width      = 1,
            Margin     = new Thickness(8, 0, 0, 0),
            Background = Brush(ResourceKeys.SurfaceOverlayBrush),
            Opacity    = 0.3,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        Grid.SetColumn(packScrollViewer, 0);
        Grid.SetColumn(separator, 1);
        Grid.SetColumn(profilePanel, 2);

        contentGrid.Children.Add(packScrollViewer);
        contentGrid.Children.Add(separator);
        contentGrid.Children.Add(profilePanel);

        var dlg = new ContentDialog
        {
            Title             = L("Select Shader Packs"),
            Content           = contentGrid,
            PrimaryButtonText = primaryButtonText,
            CloseButtonText   = L("Cancel"),
            XamlRoot          = xamlRoot,
            Background        = Brush(ResourceKeys.SurfaceOverlayBrush),
            RequestedTheme    = ElementTheme.Dark,
            MinWidth          = Math.Min(1180, Math.Max(600, xamlRoot.Size.Width - 80)),
        };
        // Wide and tall enough for two columns of pack cards (ContentDialog caps both unless raised)
        dlg.Resources["ContentDialogMaxWidth"] = Math.Min(1240.0, Math.Max(640, xamlRoot.Size.Width - 40));
        dlg.Resources["ContentDialogMaxHeight"] = Math.Max(500, xamlRoot.Size.Height - 40);

        var dialogResult = await DialogService.ShowSafeAsync(dlg);
        if (dialogResult != ContentDialogResult.Primary)
            return null;

        // ── Build confirmed selection and persist per-file exclusions ─────────
        // SetExcludedFiles calls _settingsLock.Wait() synchronously — offload to background
        // thread so the UI thread isn't blocked while the lock may be held by a download.
        var confirmed = new List<string>();
        var exclusionsToWrite = new List<(string Id, IEnumerable<string> Excluded)>();

        foreach (var (id, box) in checkBoxes)
        {
            if (box.IsChecked == false || IsLocked(id)) continue;
            confirmed.Add(id);

            var excludedFiles = GetPackExclusions(id, box);
            exclusionsToWrite.Add((id, excludedFiles));
            if (excludedFiles.Count > 0)
                CrashReporter.Log($"[ShaderPopupHelper.ShowAsync] Pack '{id}': {excludedFiles.Count} file(s) excluded");
        }

        // Write exclusions off the UI thread and await completion so immediate deployment reads the updated state.
        var capturedExclusions = exclusionsToWrite;
        await Task.Run(() =>
        {
            foreach (var (id, excluded) in capturedExclusions)
                shaderPackService.SetExcludedFiles(id, excluded);
        });

        return confirmed;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static void UpdatePackTriState(CheckBox packCb, List<(string File, CheckBox Box)> fileCbList)
    {
        if (fileCbList.Count == 0) return;
        int checkedCount = fileCbList.Count(fc => fc.Box.IsChecked == true);
        if (checkedCount == fileCbList.Count)
            packCb.IsChecked = true;
        else if (checkedCount == 0)
            packCb.IsChecked = false;
        else
            packCb.IsChecked = null;
    }

    private static void AutoSelectDependencies(
        string checkedFile,
        string ownerPackId,
        Dictionary<string, HashSet<string>> includeMap,
        List<(string Id, CheckBox Box)> checkBoxes,
        Dictionary<string, List<(string File, CheckBox Box)>> fileCheckBoxes,
        Dictionary<string, IReadOnlyList<string>> cachedPackFiles,
        Action<string> ensureFilesMaterialized,
        Dictionary<string, string> uncachedPackOwnership,
        IShaderPackService shaderPackService)
    {
        if (!includeMap.TryGetValue(checkedFile, out var deps)) return;

        foreach (var dep in deps)
        {
            string? depPackId = null;
            CheckBox? depFileCb = null;

            foreach (var (packId, fcList) in fileCheckBoxes)
            {
                // Never auto-select custom user files as dependencies — the user must select them explicitly.
                if (packId.StartsWith(ShaderPackService.CustomFilePackId, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (fcList.Count == 0 && cachedPackFiles.TryGetValue(packId, out var rawFiles)
                    && rawFiles.Any(f => f.Equals(dep, StringComparison.OrdinalIgnoreCase)))
                {
                    ensureFilesMaterialized(packId);
                }

                var match = fcList.FirstOrDefault(fc =>
                    fc.File.Equals(dep, StringComparison.OrdinalIgnoreCase));
                if (match.Box != null)
                {
                    depPackId  = packId;
                    depFileCb  = match.Box;
                    break;
                }
            }

            if (depPackId == null)
                uncachedPackOwnership.TryGetValue(dep, out depPackId);

            if (depPackId == null) continue;
            if (checkBoxes.Any(c => !c.Box.IsEnabled && c.Id.Equals(depPackId, StringComparison.OrdinalIgnoreCase))) continue; // a locked global pack

            var packBox = checkBoxes.FirstOrDefault(c =>
                c.Id.Equals(depPackId, StringComparison.OrdinalIgnoreCase)).Box;
            if (packBox != null && packBox.IsChecked != true)
                packBox.IsChecked = true;

            if (depFileCb != null && depFileCb.IsChecked != true)
                depFileCb.IsChecked = true;
        }
    }

    internal sealed record CustomFolderState(
        string FolderName,
        string FolderId,
        bool? PackChecked,
        List<(string RelativePath, string LeafName, bool IsChecked)> Files);

    /// <summary>
    /// Pure logic: groups custom files by top-level subfolder (or "General" for root files) and
    /// computes per-folder and per-file initial checkbox states from <paramref name="selected"/>
    /// and per-folder <paramref name="exclusionsByPackId"/>.
    /// </summary>
    internal static List<CustomFolderState> ComputeCustomFolderStates(
        IReadOnlyList<string> customFiles,
        IReadOnlySet<string> selected,
        IReadOnlyDictionary<string, HashSet<string>> exclusionsByPackId)
    {
        var folderGroups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var relPath in customFiles)
        {
            var folderName = ShaderPackService.GetCustomFolderName(relPath);
            if (!folderGroups.TryGetValue(folderName, out var list))
            {
                list = new List<string>();
                folderGroups[folderName] = list;
            }
            list.Add(relPath);
        }

        var customId = ShaderPackService.CustomFilePackId;
        bool legacyAllSelected = selected.Contains(customId);
        exclusionsByPackId.TryGetValue(customId, out var legacyExcl);

        var result = new List<CustomFolderState>(folderGroups.Count);
        foreach (var (folderName, folderFiles) in folderGroups.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var folderId = ShaderPackService.GetCustomFolderPackId(folderName);
            bool isFolderSelected = selected.Contains(folderId) || legacyAllSelected;

            exclusionsByPackId.TryGetValue(folderId, out var folderExcl);

            var files = new List<(string RelativePath, string LeafName, bool IsChecked)>(folderFiles.Count);
            foreach (var relPath in folderFiles)
            {
                var leafName = Path.GetFileName(relPath);
                bool isExcluded = (folderExcl != null && folderExcl.Contains(leafName))
                    || (legacyAllSelected && legacyExcl != null && legacyExcl.Contains(leafName));
                files.Add((relPath, leafName, isFolderSelected && !isExcluded));
            }

            bool anyChecked = files.Any(f => f.IsChecked);
            bool allChecked = files.All(f => f.IsChecked);
            bool? packChecked = !anyChecked ? false : allChecked ? true : null;

            result.Add(new CustomFolderState(folderName, folderId, packChecked, files));
        }

        return result;
    }

    /// <summary>
    /// Pure logic: computes the checkbox model for the popup.
    /// Returns one entry per available pack with its pre-checked state.
    /// </summary>
    internal static List<(string Id, bool IsChecked)> ComputeCheckboxModel(
        IReadOnlyList<(string Id, string DisplayName, ShaderPackService.PackCategory Category)> availablePacks,
        List<string>? currentSelection)
    {
        var sel   = new HashSet<string>(currentSelection ?? [], StringComparer.OrdinalIgnoreCase);
        var model = new List<(string Id, bool IsChecked)>(availablePacks.Count);
        foreach (var (id, _, _) in availablePacks)
            model.Add((id, sel.Contains(id)));
        return model;
    }

    /// <summary>Looks up a SolidColorBrush from the merged theme resource dictionaries.</summary>
    private static SolidColorBrush Brush(string key) =>
        (SolidColorBrush)Application.Current.Resources[key];
}
