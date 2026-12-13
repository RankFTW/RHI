using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

// Update dialogs, patch notes, DC removal warning, and legacy cleanup workflows.
public partial class DialogService
{
    private bool _checkingForAppUpdate;

    internal async Task ShowStartupDialogsAsync()
    {
        await ShowPatchNotesIfNewVersionAsync();
        if (_window.IsShuttingDown) return;
        await ShowMotdIfNewAsync();
        if (_window.IsShuttingDown) return;
        await ShowGitHubTokenNoticeIfNeededAsync(); // a token GitHub rejected during startup (or the dev demo)
        if (_window.IsShuttingDown) return;
        await CheckForAppUpdateAsync();
    }

    private async Task WaitForXamlRootAsync()
    {
        while (_window.Content.XamlRoot == null)
            await Task.Delay(200, _window.LifetimeToken);
        _window.LifetimeToken.ThrowIfCancellationRequested();
    }

    // ── Auto-Update Dialogs ─────────────────────────────────────────────────────

    /// <summary>
    /// Checks for and installs the latest stable release, ignoring betas.
    /// Used by the "Back to stable" button shown in Settings when the user is on a beta.
    /// </summary>
    public async Task BackToStableAsync()
    {
        try
        {
            await WaitForXamlRootAsync();
            var updateInfo = await _updateService.FetchStableReleaseAsync();
            if (updateInfo == null)
            {
                CrashReporter.Log("[DialogService.BackToStableAsync] No stable release found");
                var dlg = new ContentDialog
                {
                    Title           = L("Already on stable"),
                    Content         = new TextBlock { Text = L("No stable release was found — you may already be on the latest."), TextWrapping = TextWrapping.Wrap },
                    CloseButtonText = L("OK"),
                    XamlRoot        = _window.Content.XamlRoot,
                    Background      = Brush(ResourceKeys.SurfaceRaisedBrush),
                    RequestedTheme  = ElementTheme.Dark,
                };
                await DialogService.ShowSafeAsync(dlg);
                return;
            }
            await DownloadAndInstallUpdateAsync(updateInfo);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.BackToStableAsync] Error — {ex.Message}");
        }
    }

    public async Task CheckForAppUpdateAsync()
    {
        if (_checkingForAppUpdate || _window.IsShuttingDown) return;
        _checkingForAppUpdate = true;
        try
        {
            if (ViewModel.SkipUpdateCheck)
            {
                CrashReporter.Log("[DialogService.CheckForAppUpdateAsync] Update check skipped (disabled in settings)");
                return;
            }

            // Wait until the XamlRoot is available (window needs to be fully loaded for dialogs)
            await WaitForXamlRootAsync();

            var updateInfo = await _updateService.CheckForUpdateAsync(ViewModel.BetaOptIn);
            if (updateInfo == null) return; // up to date or check failed

            if (!_window.IsShuttingDown) await ShowUpdateDialogAsync(updateInfo);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.CheckForAppUpdateAsync] Update check error — {ex.Message}");
        }
        finally { _checkingForAppUpdate = false; }
    }

    /// <summary>
    /// Checks for an app update and returns the result — null means up to date or check failed.
    /// Used by the version button to show a "no update" dialog when appropriate.
    /// </summary>
    public async Task<UpdateInfo?> CheckForUpdateAndReturnAsync(bool betaOptIn)
    {
        try
        {
            await WaitForXamlRootAsync();
            return await _updateService.CheckForUpdateAsync(betaOptIn);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.CheckForUpdateAndReturnAsync] Error — {ex.Message}");
            return null;
        }
    }

    public async Task ShowUpdateDialogAsync(UpdateInfo updateInfo)
    {
        var dlg = new ContentDialog
        {
            Title   = L("🔄 Update Available"),
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Foreground   = Brush(ResourceKeys.TextSecondaryBrush),
                        FontSize     = 14,
                        Text         = L("A new version of RHI is available!\n\n" +
                                       "Installed:  v{0}\n" +
                                       "Available:  v{1}\n\n" +
                                       "Would you like to update now?", updateInfo.CurrentDisplayVersion ?? AppVersionInfo.Display, updateInfo.DisplayVersion ?? updateInfo.RemoteVersion.ToString()),
                    },
                },
            },
            PrimaryButtonText   = L("Update Now"),
            CloseButtonText     = L("Later"),
            XamlRoot            = _window.Content.XamlRoot,
            Background          = Brush(ResourceKeys.SurfaceRaisedBrush),
            RequestedTheme      = ElementTheme.Dark,
        };

        var result = await DialogService.ShowSafeAsync(dlg);
        if (result != ContentDialogResult.Primary) return; // user chose "Later"

        // User chose "Update Now" — show downloading dialog
        await DownloadAndInstallUpdateAsync(updateInfo);
    }

    public async Task DownloadAndInstallUpdateAsync(UpdateInfo updateInfo)
    {
        // Create a non-dismissable progress dialog
        var progressText = new TextBlock
        {
            Text         = L("Starting download..."),
            TextWrapping = TextWrapping.Wrap,
            Foreground   = Brush(ResourceKeys.TextSecondaryBrush),
            FontSize     = 13,
        };
        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value   = 0,
            Height  = 6,
            IsIndeterminate = false,
        };
        var downloadDlg = new ContentDialog
        {
            Title   = L("⬇ Downloading Update"),
            Content = new StackPanel
            {
                Spacing = 12,
                Children = { progressText, progressBar },
            },
            XamlRoot   = _window.Content.XamlRoot,
            Background = Brush(ResourceKeys.SurfaceRaisedBrush),
            RequestedTheme = ElementTheme.Dark,
            // No buttons — dialog will be closed programmatically when download completes
        };

        await using var progressSession = await ShowProgressAsync(downloadDlg);
        if (progressSession == null) return;

        bool finished = false; // a late progress report must not replace the result's text
        var progress = new Progress<(string msg, double pct)>(p =>
        {
            _dispatcherQueue.TryEnqueue(() =>
            {
                if (_window.IsShuttingDown || finished) return;
                progressText.Text = p.msg;
                progressBar.Value = p.pct;
            });
        });

        var download = await _updateService.DownloadInstallerAsync(
            updateInfo.DownloadUrl, progress, _window.LifetimeToken);
        finished = true;
        if (_window.IsShuttingDown) return;

        if (!download.Ok)
        {
            // Nothing to install — update dialog to say why, with the release page and a Close button
            progressText.Text = download.Problem switch
            {
                InstallerProblem.NoChecksum => L("RHI couldn't get this update's checksum from GitHub, so it wasn't installed. Please try again later or download it from GitHub."),
                InstallerProblem.ChecksumMismatch => L("The downloaded file doesn't match the one on GitHub, so RHI deleted it and nothing was installed. Please try again later or download it from GitHub."),
                _ => L("❌ Download failed. Please try again later or download manually from GitHub."),
            };
            progressBar.Value = 0;
            var page = UpdateService.ReleasePageUrl(updateInfo.DownloadUrl);
            if (page.Length > 0)
            {
                downloadDlg.PrimaryButtonText = L("Open GitHub page");
                downloadDlg.PrimaryButtonClick += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(page));
            }
            downloadDlg.CloseButtonText = L("Close");
            await progressSession.Completion;
            return;
        }

        // Close the progress dialog
        await progressSession.DisposeAsync();

        // Launch installer and close RDXC
        if (!_window.IsShuttingDown)
            _updateService.LaunchInstallerAndExit(download.Path!, _window.RequestExit);
    }

    // ── Patch Notes Dialogs ─────────────────────────────────────────────────────

    public async Task ShowPatchNotesIfNewVersionAsync()
    {
        try
        {
            // Wait until XamlRoot is ready
            await WaitForXamlRootAsync();

            // Wait for UI to settle and any update dialog to finish
            await Task.Delay(1500, _window.LifetimeToken);

            // Full version incl. beta / 4th number, so each beta and each hotfix shows its notes once
            var versionStr = AppVersionInfo.Current.ToTagString();
            var markerFile = Path.Combine(PatchNotesDir, $"PatchNotes-{versionStr}.txt");

            // Clean up markers from older versions (one there = this start follows an update, not a fresh install)
            bool updatedFromOlder = false;
            try
            {
                Directory.CreateDirectory(PatchNotesDir);
                foreach (var old in Directory.EnumerateFiles(PatchNotesDir, "PatchNotes-*.txt"))
                {
                    if (!old.Equals(markerFile, StringComparison.OrdinalIgnoreCase))
                    {
                        updatedFromOlder = true;
                        try { File.Delete(old); } catch (Exception ex) { CrashReporter.Log($"[DialogService.ShowPatchNotesIfNewVersionAsync] Failed to delete old marker '{old}' — {ex.Message}"); }
                    }
                }
            }
            catch (Exception ex) { CrashReporter.Log($"[DialogService.ShowPatchNotesIfNewVersionAsync] Failed to clean up old patch note markers — {ex.Message}"); }

            // Keep a copy of the notes this version shipped with; the one from the version before becomes the
            // baseline for "Changed since ..." (PatchNotesChanges)
            RotatePatchNotesSnapshot(versionStr);

            // If marker exists, this version's notes have already been shown
            if (File.Exists(markerFile)) return;

            // Write the marker file FIRST — ensures we never show again
            try
            {
                Directory.CreateDirectory(PatchNotesDir);
                File.WriteAllText(markerFile, $"Patch notes shown for v{versionStr}");
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DialogService.ShowPatchNotesIfNewVersionAsync] Failed to write patch notes marker — {ex.Message}");
            }

            // Updates install silently now (issue #76): say plainly that it worked
            if (updatedFromOlder && !_window.IsShuttingDown)
                _window.ShowStatusBarMessage(L("Updated to RHI {0}.", AppVersionInfo.Display), TimeSpan.FromSeconds(20));

            if (!_window.IsShuttingDown) await ShowPatchNotesDialogAsync();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.ShowPatchNotesIfNewVersionAsync] Patch notes check error — {ex.Message}");
        }
    }

    private const double PatchNotesFontMin = 10, PatchNotesFontMax = 20;

    // Copies of RHI_PatchNotes.md in %LocalAppData%\RHI: the version RHI last ran (Seen) and the one before it (Previous).
    // Each .version file holds the version's tag string ("2.9.6-beta.2").
    private const string SeenNotesFile = "PatchNotesSeen.md", SeenVersionFile = "PatchNotesSeen.version";
    private const string PreviousNotesFile = "PatchNotesPrevious.md", PreviousVersionFile = "PatchNotesPrevious.version";

    /// <summary>
    /// On the first start of a new version: the saved copy of the last version's notes becomes "Previous" and this
    /// version's notes are saved as "Seen". Does nothing when Seen is already this version.
    /// </summary>
    private static void RotatePatchNotesSnapshot(string currentTag)
    {
        try
        {
            var seen = Path.Combine(PatchNotesDir, SeenNotesFile);
            var seenVersion = Path.Combine(PatchNotesDir, SeenVersionFile);
            string? seenTag = File.Exists(seenVersion) ? File.ReadAllText(seenVersion).Trim() : null;
            if (seenTag == currentTag && File.Exists(seen)) return;

            if (!string.IsNullOrEmpty(seenTag) && File.Exists(seen))
            {
                File.Copy(seen, Path.Combine(PatchNotesDir, PreviousNotesFile), overwrite: true);
                File.WriteAllText(Path.Combine(PatchNotesDir, PreviousVersionFile), seenTag);
            }
            var notes = AppPaths.InExeDir("RHI_PatchNotes.md");
            if (File.Exists(notes))
            {
                File.Copy(notes, seen, overwrite: true);
                File.WriteAllText(seenVersion, currentTag);
            }
            CrashReporter.Log($"[DialogService.RotatePatchNotesSnapshot] Saved notes for {currentTag} (previous: {seenTag ?? "none"})");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DialogService.RotatePatchNotesSnapshot] Failed — {ex.Message}");
        }
    }

    /// <summary>
    /// "Changed since 2.9.6 beta 2" for this version's notes: lines added or reworded since the version the user had
    /// before, when that version's notes had a section for this version number. Betas only (user decision: not on a
    /// full release). Null when there's nothing to show.
    /// Returns the heading of the section it belongs to.
    /// </summary>
    private static (string Heading, string Block)? BuildChangedSinceBlock()
    {
        try
        {
            var previous = Path.Combine(PatchNotesDir, PreviousNotesFile);
            var previousVersion = Path.Combine(PatchNotesDir, PreviousVersionFile);
            var notes = AppPaths.InExeDir("RHI_PatchNotes.md");
            if (!File.Exists(previous) || !File.Exists(previousVersion) || !File.Exists(notes)) return null;
            if (!RdxcVersion.TryParse(File.ReadAllText(previousVersion).Trim(), out var before)) return null;
            var current = AppVersionInfo.Current;
            // Betas only: a full release shows just its notes, even to someone coming from one of its betas
            if (!current.IsBeta) return null;
            if (!(before < current)) return null;

            var now = PatchNotesChanges.FindSection(File.ReadAllText(notes), current.NumberString);
            var then = PatchNotesChanges.FindSection(File.ReadAllText(previous), current.NumberString);
            if (now == null || then == null) return null;
            var block = PatchNotesChanges.BuildBlock(
                PatchNotesChanges.NewLines(then.Value.Body, now.Value.Body), before.ToDisplayString());
            return block == null ? null : (now.Value.Heading, block);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[DialogService.BuildChangedSinceBlock] Failed — {ex.Message}");
            return null;
        }
    }

    public async Task ShowPatchNotesDialogAsync()
    {
        var (preamble, sections) = MainViewModel.GetPatchNoteSections();
        var changedSince = BuildChangedSinceBlock();
        // The search box sits in the left column (not a row across the top), so the notes get its height
        const double bodyHeight = 530;
        const double cardWidth = 640, navWidth = 160, layoutGap = 14; // strip 30 + gaps + nav + card must fit the dialog's ~870 px
        var settings = ViewModel.Settings;

        var markdown = new CommunityToolkit.WinUI.Controls.MarkdownTextBlock
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Foreground = TabsTheme.B(TabsTheme.TextControl),
            FontSize = Math.Clamp(settings.PatchNotesFontSize, PatchNotesFontMin, PatchNotesFontMax),
            UseEmphasisExtras = true,
            UseListExtras = true,
            UseTaskLists = true,
        };

        TabsTheme.StyleMarkdown(markdown);
        // Heading sizes follow the text size (+ / - buttons); the defaults are for 12 px text
        var themes = markdown.Config.Themes;
        double[] baseHeadings = { themes.H1FontSize, themes.H2FontSize, themes.H3FontSize, themes.H4FontSize, themes.H5FontSize, themes.H6FontSize };
        void ScaleHeadings(double size)
        {
            double f = size / 12.0;
            themes.H1FontSize = baseHeadings[0] * f; themes.H2FontSize = baseHeadings[1] * f; themes.H3FontSize = baseHeadings[2] * f;
            themes.H4FontSize = baseHeadings[3] * f; themes.H5FontSize = baseHeadings[4] * f; themes.H6FontSize = baseHeadings[5] * f;
        }
        ScaleHeadings(markdown.FontSize);
        var markdownContainer = new Grid { RequestedTheme = ElementTheme.Dark };
        markdownContainer.Children.Add(markdown);

        var scrollViewer = new ScrollViewer
        {
            Height = bodyHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = markdownContainer,
            Padding = new Thickness(0, 0, 16, 0),
        };
        var card = TabsTheme.MakeCard(scrollViewer, 0);
        card.Padding = new Thickness(20, 16, 4, 16);
        card.Width = cardWidth;

        // Version list down the left: click one to show its notes. One version at a time keeps
        // the Markdown small (the file has dozens of versions). The search box above narrows the
        // list to versions that mention the text and shows every matching line on the right.
        var navList = new StackPanel { Spacing = 2 };
        var navItems = new List<(Border Item, TextBlock Label, TextBlock Count, Button Button)>();
        int selected = -1;

        void Highlight(int index)
        {
            selected = index;
            for (int i = 0; i < navItems.Count; i++)
            {
                bool on = i == index;
                // A controller starts on the selected version when the window opens (MainWindow.Controller.Popups)
                navItems[i].Button.Tag = on ? "PadStart" : null;
                navItems[i].Item.Background = on ? TabsTheme.B("#1A2336") : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                navItems[i].Item.BorderBrush = on ? TabsTheme.B("#2A3D63") : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                navItems[i].Label.Foreground = TabsTheme.B(on ? "#A9C6FF" : TabsTheme.TextSecondary);
                navItems[i].Label.FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            }
        }

        void ShowVersion(int index)
        {
            if (index < 0 || index >= sections.Count) return;
            Highlight(index);
            var body = sections[index].Body;
            // What changed since the version the user had before, above this version's full notes
            if (changedSince is { } cs && sections[index].Version == cs.Heading)
                body = PatchNotesChanges.InsertBlock(body, cs.Block);
            // The text above the first version (GitHub token tip, supported mods note) shows above every version
            markdown.Text = preamble.Length > 0 ? preamble + "\n\n---\n\n" + body : body;
            scrollViewer.ChangeView(null, 0, null, true);
        }

        // Lines of a version that contain the search text, with the ### heading they sit under
        static List<string> MatchingLines(string body, string query)
        {
            var result = new List<string>();
            string? heading = null;
            bool headingShown = false;
            foreach (var raw in body.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("## ")) continue;
                if (trimmed.StartsWith("### ")) { heading = trimmed[4..].Trim(); headingShown = false; continue; }
                if (trimmed.Length == 0 || !trimmed.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                if (heading != null && !headingShown) { result.Add($"**{heading}**"); headingShown = true; }
                result.Add("- " + trimmed.TrimStart('-', '*', ' '));
            }
            return result;
        }

        string activeQuery = ""; // the search the right side is showing results for ("" = none)

        void ApplySearch(string query)
        {
            query = query.Trim();
            activeQuery = query;
            if (query.Length == 0)
            {
                foreach (var n in navItems) { n.Button.Visibility = Visibility.Visible; n.Count.Text = ""; }
                ShowVersion(selected >= 0 ? selected : 0);
                return;
            }

            var sb = new System.Text.StringBuilder();
            int versionsHit = 0, linesHit = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                var lines = MatchingLines(sections[i].Body, query);
                navItems[i].Button.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                int hits = lines.Count(l => l.StartsWith("- "));
                navItems[i].Count.Text = hits > 0 ? hits.ToString() : "";
                if (lines.Count == 0) continue;
                versionsHit++;
                linesHit += hits;
                if (linesHit <= 400) // keep the results page a sensible size
                {
                    sb.Append("## ").Append(sections[i].Version).Append("\n\n");
                    foreach (var l in lines) sb.Append(l).Append("\n\n");
                }
            }
            Highlight(-1);
            markdown.Text = versionsHit == 0
                ? L("Nothing in the patch notes mentions \"{0}\".", query)
                : L("**{0}** {1} in **{2}** {3}. Click a version on the left to read all of it.", linesHit, linesHit == 1 ? L("matching line") : L("matching lines"),
                    versionsHit, versionsHit == 1 ? L("version") : L("versions")) + "\n\n" + sb;
            scrollViewer.ChangeView(null, 0, null, true);
        }

        for (int i = 0; i < sections.Count; i++)
        {
            var label = new TextBlock
            {
                Text = sections[i].Version,
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var count = new TextBlock
            {
                FontSize = 11,
                Foreground = TabsTheme.B(TabsTheme.TextMuted),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new Grid { ColumnSpacing = 6 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(label);
            Grid.SetColumn(count, 1);
            row.Children.Add(count);
            var item = new Border
            {
                Height = 32,
                Padding = new Thickness(12, 0, 8, 0),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = row,
            };
            int idx = i;
            TabsTheme.UseHandCursor(item);
            item.PointerEntered += (s, e) => { if (idx != selected) item.Background = TabsTheme.B(TabsTheme.RowHover); };
            item.PointerExited += (s, e) => { if (idx != selected) item.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); };
            // A see-through Button around the row so a controller (or the keyboard) can focus it;
            // moving onto a version with either shows it, a click shows it as before
            var button = new Button
            {
                Content = item,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                CornerRadius = item.CornerRadius,
            };
            var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            foreach (var key in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed",
                                        "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
                TabsTheme.SetResource(button.Resources, key, clear);
            button.Click += (s, e) => { if (idx != selected) ShowVersion(idx); };
            button.GotFocus += (s, e) =>
            {
                // While searching, focus moving onto a version (Tab, arrows, or WinUI moving it when the list
                // narrows) must not swap the results for that version's notes: only a click / A does that
                if (activeQuery.Length > 0) return;
                if (button.FocusState == FocusState.Keyboard && idx != selected) ShowVersion(idx);
            };
            navItems.Add((item, label, count, button));
            navList.Children.Add(button);
        }

        // Search box (compact, top of the left column): 250 ms after typing stops, Esc clears
        var search = new TextBox { PlaceholderText = L("Search notes"), Margin = new Thickness(0, 0, 10, 10) };
        TabsTheme.StyleInput(search);
        ToolTipService.SetToolTip(search, L("Search every version's notes (e.g. OptiScaler, crash, Vulkan)"));
        var searchTimer = search.DispatcherQueue.CreateTimer();
        searchTimer.Interval = TimeSpan.FromMilliseconds(250);
        searchTimer.IsRepeating = false;
        searchTimer.Tick += (t, o) => ApplySearch(search.Text);
        search.TextChanged += (s, e) => { searchTimer.Stop(); searchTimer.Start(); };
        search.KeyDown += (s, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape && search.Text.Length > 0)
            {
                search.Text = "";
                e.Handled = true; // clear the search, don't close the dialog
            }
            else if (e.Key == Windows.System.VirtualKey.Enter)
            {
                searchTimer.Stop();
                ApplySearch(search.Text);
                e.Handled = true;
            }
        };

        var navHeading = TabsTheme.SectionHeading(L("Versions"));
        navHeading.FontSize = 11;
        navHeading.Margin = new Thickness(12, 2, 0, 8);
        var navPanel = new Grid { Width = navWidth, Height = bodyHeight + 32 };
        navPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        navPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        navPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        navPanel.Children.Add(search);
        Grid.SetRow(navHeading, 1);
        navPanel.Children.Add(navHeading);
        var navScroll = new ScrollViewer
        {
            Content = navList,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 10, 0),
        };
        Grid.SetRow(navScroll, 2);
        navPanel.Children.Add(navScroll);

        // Thin strip on the far left: hide / show the versions + search, and the text size (all saved)
        Button StripButton(object content, string tip)
        {
            var b = new Button { Width = 30, Padding = new Thickness(0), Content = content };
            TabsTheme.Apply(b, TabsTheme.IconButton, height: 30, fontSize: 15);
            ToolTipService.SetToolTip(b, tip);
            return b;
        }
        var toggleIcon = new FontIcon { Glyph = "", FontSize = 12 };
        var toggleNav = StripButton(toggleIcon, L("Hide the versions and search"));
        var bigger = StripButton("+", L("Bigger text"));
        var smaller = StripButton("−", L("Smaller text"));
        var strip = new StackPanel { Spacing = 6 };
        strip.Children.Add(toggleNav);
        strip.Children.Add(bigger);
        strip.Children.Add(smaller);

        void ApplyNavHidden(bool hidden)
        {
            navPanel.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
            card.Width = hidden ? cardWidth + navWidth + layoutGap : cardWidth;
            toggleIcon.Glyph = hidden ? "" : "";
            ToolTipService.SetToolTip(toggleNav, hidden ? L("Show the versions and search") : L("Hide the versions and search"));
        }
        toggleNav.Click += (s, e) =>
        {
            settings.PatchNotesNavHidden = !settings.PatchNotesNavHidden;
            ApplyNavHidden(settings.PatchNotesNavHidden);
            ViewModel.SaveSettingsPublic();
        };

        void SetTextSize(double size)
        {
            size = Math.Clamp(size, PatchNotesFontMin, PatchNotesFontMax);
            bigger.IsEnabled = size < PatchNotesFontMax;
            smaller.IsEnabled = size > PatchNotesFontMin;
            if (Math.Abs(size - markdown.FontSize) < 0.01) return;
            markdown.FontSize = size;
            ScaleHeadings(size);
            // The Markdown is rendered when its text is set, so set it again to apply the new size
            var text = markdown.Text;
            markdown.Text = "";
            markdown.Text = text;
            settings.PatchNotesFontSize = size;
            ViewModel.SaveSettingsPublic();
        }
        bigger.Click += (s, e) => SetTextSize(markdown.FontSize + 1);
        smaller.Click += (s, e) => SetTextSize(markdown.FontSize - 1);
        bigger.IsEnabled = markdown.FontSize < PatchNotesFontMax;
        smaller.IsEnabled = markdown.FontSize > PatchNotesFontMin;

        var layout = new Grid { ColumnSpacing = layoutGap };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.Children.Add(strip);
        Grid.SetColumn(navPanel, 1);
        layout.Children.Add(navPanel);
        Grid.SetColumn(card, 2);
        layout.Children.Add(card);
        ApplyNavHidden(settings.PatchNotesNavHidden);

        if (sections.Count > 0) ShowVersion(0);
        else markdown.Text = L("No patch notes available.");

        var dlg = new ContentDialog
        {
            Title              = CogDialog.MakeDialogTitle(L("What's New"),
                                     L("Patch notes for every RHI version. Pick one on the left, or search them all.")),
            Content            = sections.Count > 1 ? layout : card,
            CloseButtonText    = L("Close"),
            XamlRoot           = _window.Content.XamlRoot,
            RequestedTheme     = ElementTheme.Dark,
        };
        CogDialog.ApplyDialogLook(dlg, 920);

        await DialogService.ShowSafeAsync(dlg);
    }

    // ── MOTD Dialog ─────────────────────────────────────────────────────────────

    public async Task ShowMotdIfNewAsync()
    {
        try
        {
            // Wait until XamlRoot is ready
            await WaitForXamlRootAsync();

            // Wait for UI to settle and other startup dialogs to finish
            await Task.Delay(2000, _window.LifetimeToken);

            var motd = await Services.MotdService.CheckAsync(ViewModel.HttpClient);
            if (motd == null) return;

            if (!_window.IsShuttingDown) await ShowMotdContentAsync(motd);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.ShowMotdIfNewAsync] MOTD check error — {ex.Message}");
        }
    }

    public async Task ShowMotdDialogAsync()
    {
        try
        {
            var motd = await Services.MotdService.FetchAsync(ViewModel.HttpClient);
            if (motd == null) return;
            await ShowMotdContentAsync(motd);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DialogService.ShowMotdDialogAsync] Failed — {ex.Message}");
        }
    }

    private async Task ShowMotdContentAsync(string motd)
    {
        // Markdown, so [text](url) and bare URLs are clickable. A single line break stays a line
        // break (Markdown would join the lines), so plain-text messages look as they always did.
        var text = string.Join("\n", motd.Replace("\r", "").Split('\n')
            .Select(l => l.Length == 0 ? l : l.TrimEnd() + "  "));
        var markdown = new CommunityToolkit.WinUI.Controls.MarkdownTextBlock
        {
            Text = text,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Foreground = Brush(ResourceKeys.TextSecondaryBrush),
            FontSize = 13,
            UseEmphasisExtras = true,
            UseListExtras = true,
            UseAutoLinks = true,
        };
        markdown.Foreground = TabsTheme.B(TabsTheme.TextControl);
        TabsTheme.StyleMarkdown(markdown);
        var markdownContainer = new Grid { RequestedTheme = ElementTheme.Dark };
        markdownContainer.Children.Add(markdown);

        // The message in a card with a blue accent bar down its left edge
        var bar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(2),
            Background = TabsTheme.B(TabsTheme.Accent),
        };
        var scroll = new ScrollViewer
        {
            Content = markdownContainer,
            MaxHeight = 400,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(0, 0, 12, 0),
        };
        var inner = new Grid { ColumnSpacing = 14 };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.Children.Add(bar);
        Grid.SetColumn(scroll, 1);
        inner.Children.Add(scroll);
        var card = TabsTheme.MakeCard(inner, 0);
        card.Padding = new Thickness(16, 16, 4, 16);
        card.Width = 520;

        var dlg = new ContentDialog
        {
            Title = CogDialog.MakeDialogTitle(L("Message from RHI"), L("News and notices from RankFTW")),
            Content = card,
            CloseButtonText = L("OK"),
            XamlRoot = _window.Content.XamlRoot,
            RequestedTheme = ElementTheme.Dark,
        };
        CogDialog.ApplyDialogLook(dlg, 620);
        await DialogService.ShowSafeAsync(dlg);
    }
}
