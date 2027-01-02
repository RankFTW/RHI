using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Models;
using RHI.ManifestEditor.Json;
using RHI.ManifestEditor.Services;

namespace RHI.ManifestEditor.UI;

public sealed partial class MainWindow
{
    private bool TryLoadMods()
    {
        if (_manifest == null) return false;
        if (_mods != null) return true;
        try
        {
            _mods = new JsonDoc(File.Exists(ModsPath) ? File.ReadAllText(ModsPath) : "{}\r\n");
            return true;
        }
        catch (Exception ex) when (ex is JsonParseException or IOException or UnauthorizedAccessException)
        {
            _ = ShowMessageAsync("Couldn't open Recommended Mods", $"{ModsPath}\n\n{ex.Message}");
            return false;
        }
    }

    private FrameworkElement BuildMods(string game)
    {
        var group = Doc.Get(game);
        var page = Ui.V(12, Ui.T(game, 24, bold: true), Ui.T("Recommended Mods", 18, bold: true),
            Ui.Help("Save and Push apply only to recommended-mods.json. RHI hides this section when the game has no entries."));
        page.Margin = new Thickness(28, 24, 28, 24);
        if (!Doc.Root.IsObject || (group != null && !group.IsArray))
        {
            page.Children.Add(Ui.T("This file has an unexpected structure. Use Check to see the problem.", fg: Ui.Critical));
            return page;
        }
        page.Children.Add(Ui.Btn("Add mod", () => _ = EditModAsync(game, null, new()), accent: true));
        if (group?.Items == null) return page;
        foreach (var (index, item) in group.Items.Select((node, i) => (i, node)))
        {
            try
            {
                var mod = ModCatalogue.Read(Doc, item);
                var controls = Ui.H(8,
                    Ui.Btn("Edit", () => _ = EditModAsync(game, index, mod)),
                    Ui.Btn("Duplicate", () => _ = EditModAsync(game, null, mod with { Id = "" })),
                    Ui.Btn("Remove", () => _ = RemoveModAsync(game, index, mod.Name)));
                page.Children.Add(Ui.Card(Ui.V(10, ModPreview(mod),
                    Ui.Help($"{mod.Id} · {SourceLabel(mod.Source)} · {mod.Url}"),
                    mod.Validate() is string error ? Ui.T(error, fg: Ui.Critical) : null, controls)));
            }
            catch (JsonException ex)
            {
                page.Children.Add(Ui.Card(Ui.V(8, Ui.T(ex.Message, fg: Ui.Critical),
                    Ui.T(Doc.Raw(item)), Ui.Btn("Remove", () => _ = RemoveModAsync(game, index, "this entry")))));
            }
        }
        return page;
    }

    private static readonly string[] Sources = ["Manual", "Nexus", "GitHub", "GitHubNightly", "Direct"];

    private static string SourceLabel(string kind) => kind switch
    {
        "GitHubNightly" => "GitHub nightly",
        "Nexus" => "Nexus Mods",
        _ => kind
    };
    private static bool UsesRelease(string kind) => kind is "GitHub" or "GitHubNightly";

    private static UIElement ModPreview(RecommendedMod mod)
    {
        var actions = Ui.H(8, Ui.T("Mod page", 14, fg: Ui.AccentText));
        if (mod.Source == "Nexus")
        {
            actions.Children.Add(Ui.Pill("Install (Premium)", Ui.Secondary));
            actions.Children.Add(Ui.T("Download (browser)", 14, fg: Ui.AccentText));
        }
        else
        {
            if (!string.IsNullOrEmpty(mod.DownloadUrl)) actions.Children.Add(Ui.T("Download", 14, fg: Ui.AccentText));
            if (mod.Source != "Manual") actions.Children.Add(Ui.Pill("Install", Ui.Secondary));
        }
        var destination = mod.InstallBase == "GameRoot" ? "Game root" : "Selected folder";
        if (mod.InstallPath is not ("" or ".")) destination += "\\" + mod.InstallPath;
        return Ui.V(7, Ui.T(string.IsNullOrWhiteSpace(mod.Name) ? "Mod name" : mod.Name, 15, bold: true),
            string.IsNullOrEmpty(mod.Author) ? null : Ui.T(mod.Author, fg: Ui.Secondary),
            string.IsNullOrEmpty(mod.Description) ? null : Ui.T(mod.Description, fg: Ui.Secondary),
            string.IsNullOrEmpty(mod.Warning) ? null : Ui.T(mod.Warning, bold: true),
            string.IsNullOrEmpty(mod.Instructions) ? null : Ui.T(mod.Instructions, fg: Ui.Secondary),
            string.IsNullOrEmpty(mod.Version) ? null : Ui.T(mod.Version, fg: Ui.Secondary),
            actions,
            mod.Source == "Manual" ? null : Ui.Help($"{SourceLabel(mod.Source)} · Installs to {destination}"));
    }

    private async Task RemoveModAsync(string game, int index, string name)
    {
        if (!await Confirm("Remove recommendation?", $"Remove {name} from {game}? Users with this mod installed will lose access to its controls.", "Remove", danger: true)) return;
        Apply(() => Doc.EditItem(game, index, null));
        OpenGame(game);
    }

    private async Task EditModAsync(string game, int? index, RecommendedMod original)
    {
        var id = Ui.Box(original.Id, "example-mod");
        var name = Ui.Box(original.Name);
        var author = Ui.Box(original.Author);
        var description = Ui.Box(Ui.ForTextBox(original.Description ?? ""), multiline: true);
        var homepage = Ui.Box(original.Url, "https://");
        var source = new ComboBox { ItemsSource = Sources.Select(SourceLabel).ToArray(),
            SelectedIndex = Math.Max(0, Array.IndexOf(Sources, original.Source)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var installBase = new ComboBox { ItemsSource = new[] { "Selected folder", "Game root" },
            SelectedIndex = original.InstallBase == "GameRoot" ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var download = Ui.Box(original.DownloadUrl, "https://");
        var repo = Ui.Box(original.Repository, "owner/repository");
        var pattern = Ui.Box(original.AssetPattern, "*.zip");
        var version = Ui.Box(original.Version);
        var path = Ui.Box(original.InstallPath, ".");
        var root = Ui.Box(original.ArchiveRoot);
        var instructions = Ui.Box(Ui.ForTextBox(original.Instructions ?? ""), multiline: true);
        var warning = Ui.Box(Ui.ForTextBox(original.Warning ?? ""), multiline: true);
        var releaseHelp = Ui.Help("");
        var githubRows = Ui.V(10,
            Ui.Row("Repository", "Enter the owner and repository name.", repo),
            releaseHelp,
            Ui.Row("Release asset", "Match exactly one ZIP, e.g. Mod-x64-*.zip", pattern));
        var nexusHelp = Ui.Help("Enter the Nexus Mods page above, e.g. https://www.nexusmods.com/atomfall/mods/15. "
            + "Premium users with a personal API key can install and update the newest MAIN file in RHI. "
            + "Free users download in the browser. Supported archives include ZIP, 7z and RAR.");
        var downloadRow = Ui.Row("Download URL", "Optional for Manual and Nexus Mods (browser fallback). Direct requires a ZIP link.", download);
        var versionRow = Ui.Row("Version", "For Direct, change this when publishing an update.", version);
        var installRows = Ui.V(10,
            Ui.Row("Folder in archive", "Leave empty to use the whole archive.", root),
            Ui.Row("Install base", "Use Game root for packages laid out relative to the store’s top-level game folder.", installBase),
            Ui.Row("Install folder", "Enter a subfolder relative to the install base. Use . to install directly there.", path));
        var preview = new Border();
        var error = Ui.T("", 13, fg: Ui.Critical);
        var fields = Ui.V(10,
            Ui.Row("Mod name", null, name),
            Ui.Row("Stable ID", "Unique for this game. Keep it unchanged after publishing so RHI can track installs.", id),
            Ui.Row("Author", null, author),
            Ui.Row("Mod page", "The HTTPS homepage or Nexus Mods page.", homepage),
            Ui.Row("Description", "What does it improve?", description),
            Ui.Row("Download source", "Choose Manual to always open downloads in the browser.", source),
            nexusHelp, githubRows, downloadRow, versionRow, installRows,
            Ui.Row("Compatibility warning", null, warning),
            Ui.Row("Instructions", null, instructions),
            Ui.T("Preview", 16, bold: true), preview);
        var dialog = MakeDialog(index == null ? $"Add mod to {game}" : $"Edit mod for {game}",
            Ui.V(10, new ScrollViewer { Content = fields, MaxHeight = 560, Width = 780 }, error));
        dialog.PrimaryButtonText = index == null ? "Add" : "Apply";
        dialog.CloseButtonText = "Cancel";

        RecommendedMod Read()
        {
            var kind = Sources[Math.Max(0, source.SelectedIndex)];
            var release = UsesRelease(kind);
            return new()
            {
                Id = id.Text.Trim(), Name = name.Text.Trim(), Author = author.Text.Trim(),
                Url = homepage.Text.Trim(), Source = kind,
                DownloadUrl = release ? (UsesRelease(original.Source) ? original.DownloadUrl : "") : download.Text.Trim(),
                Version = kind switch
                {
                    "Nexus" => "",
                    "GitHub" or "GitHubNightly" => UsesRelease(original.Source) ? original.Version : "",
                    _ => version.Text.Trim()
                },
                Repository = release ? repo.Text.Trim() : "",
                AssetPattern = release ? pattern.Text.Trim() : "*.zip",
                InstallBase = kind != "Manual" && installBase.SelectedIndex == 1 ? "GameRoot" : "SelectedFolder",
                InstallPath = kind == "Manual" ? "." : path.Text.Trim(),
                ArchiveRoot = kind == "Manual" ? "" : root.Text.Trim(),
                Description = Ui.NormalizeNewlines(description.Text.Trim()),
                Warning = Ui.NormalizeNewlines(warning.Text.Trim()),
                Instructions = Ui.NormalizeNewlines(instructions.Text.Trim())
            };
        }

        void Refresh()
        {
            var mod = Read();
            var release = UsesRelease(mod.Source);
            releaseHelp.Text = mod.Source == "GitHubNightly"
                ? "RHI checks the newest prerelease tagged nightly-… and skips debug assets."
                : "RHI checks the latest stable release.";
            githubRows.Visibility = release ? Visibility.Visible : Visibility.Collapsed;
            nexusHelp.Visibility = mod.Source == "Nexus" ? Visibility.Visible : Visibility.Collapsed;
            downloadRow.Visibility = release ? Visibility.Collapsed : Visibility.Visible;
            versionRow.Visibility = release || mod.Source == "Nexus" ? Visibility.Collapsed : Visibility.Visible;
            installRows.Visibility = mod.Source == "Manual" ? Visibility.Collapsed : Visibility.Visible;
            preview.Child = Ui.Card(ModPreview(mod));
            error.Text = mod.Validate() ?? (Doc.Get(game)?.Items?.Where((_, i) => i != index)
                .Any(item => string.Equals(item.Get("id")?.Str, mod.Id, StringComparison.OrdinalIgnoreCase)) == true
                    ? "That ID is already in use for this game." : "");
            dialog.IsPrimaryButtonEnabled = error.Text.Length == 0;
        }
        source.SelectionChanged += (_, _) => Refresh();
        installBase.SelectionChanged += (_, _) => Refresh();
        foreach (var box in new[] { id, name, author, description, homepage, download, repo, pattern, version, path, root, instructions, warning })
            box.TextChanged += (_, _) => Refresh();
        Refresh();
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var edited = Read();
        if (index != null && edited == original) return;
        if (index != null && !string.Equals(original.Id, edited.Id, StringComparison.OrdinalIgnoreCase) &&
            !await Confirm("Change mod ID?", "RHI will treat this as a different mod. Existing installs may lose update tracking.", "Change ID", danger: true)) return;
        Apply(() => ModCatalogue.Write(Doc, game, index, edited));
        OpenGame(game);
    }
}
