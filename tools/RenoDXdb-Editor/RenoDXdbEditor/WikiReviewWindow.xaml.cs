using System.Windows;

namespace RenoDXdbEditor;

/// <summary>
/// A single item for <see cref="WikiReviewWindow"/>: either a brand-new wiki mod
/// (<see cref="Existing"/> is null) or an existing DB mod whose wiki link(s) changed.
/// </summary>
public record WikiReviewItem(
    WikiMod      Wiki,
    GameMod?     Existing,
    List<string> ChangedFields);

/// <summary>
/// An accepted update to an existing DB entry.
/// </summary>
public record WikiModUpdate(
    GameMod Target,
    GameMod UpdatedValues);

/// <summary>
/// One-by-one review dialog for new mods and link changes found on the RenoDX wiki.
/// </summary>
public partial class WikiReviewWindow : Window
{
    // ── Input ─────────────────────────────────────────────────────────────────

    private readonly List<WikiReviewItem> _pending;

    // ── Output ────────────────────────────────────────────────────────────────

    /// <summary>New mods the user accepted. Ready to insert into _allMods.</summary>
    public List<GameMod> AcceptedMods { get; } = new();

    /// <summary>Existing mods whose link/field updates the user accepted.</summary>
    public List<WikiModUpdate> AcceptedUpdates { get; } = new();

    // ── State ─────────────────────────────────────────────────────────────────

    private int _index         = 0;
    private int _acceptedCount = 0;

    // ── Init ──────────────────────────────────────────────────────────────────

    public WikiReviewWindow(List<WikiReviewItem> items)
    {
        InitializeComponent();
        _pending = items;
        TotalCountLabel.Text = items.Count.ToString();
        ShowCurrent();
    }

    // ── Navigation ────────────────────────────────────────────────────────────

    private void ShowCurrent()
    {
        if (_index >= _pending.Count)
        {
            FinishReview();
            return;
        }

        var item = _pending[_index];
        var mod  = item.Wiki;
        var cur  = item.Existing;
        bool isUpdate = cur != null;

        Title = isUpdate ? "Wiki Link Update Review" : "Wiki New Mods Review";
        ProgressLabel.Text = isUpdate
            ? $"Link update {_index + 1} of {_pending.Count}"
            : $"New mod {_index + 1} of {_pending.Count}";
        SubLabel.Text = isUpdate
            ? $"Changed on wiki: {string.Join(", ", item.ChangedFields)}. Review and Accept to update, or Skip to keep the current DB entry."
            : "Review each new mod and choose to Accept or Skip it.";
        PositionLabel.Text = $"Item {_index + 1} / {_pending.Count}";

        RightPanelTitle.Text = isUpdate ? "Will update existing DB entry" : "Will be added as";
        AcceptBtn.Content    = isUpdate ? "Accept and Update" : "Accept and Add";

        // Left panel — read-only wiki view
        WikiName.Text          = mod.Name;
        WikiAuthor.Text        = mod.Author;
        WikiStatus.Text        = mod.Status;
        WikiSnapshotUrl.Text   = NoneIfEmpty(mod.SnapshotUrl);
        WikiSnapshotUrl32.Text = NoneIfEmpty(mod.SnapshotUrl32);
        WikiNexusUrl.Text      = NoneIfEmpty(mod.NexusUrl);
        WikiDiscordUrl.Text    = NoneIfEmpty(mod.DiscordUrl);
        WikiDiscussionUrl.Text = NoneIfEmpty(mod.DiscussionUrl);
        WikiNotes.Text         = NoneIfEmpty(mod.Notes);

        if (isUpdate && cur != null)
        {
            var lines = new List<string>();
            if (item.ChangedFields.Contains("Snapshot URL (64-bit)"))
                lines.Add($"Snapshot (64-bit): {NoneIfEmpty(cur.SnapshotUrl)}");
            if (item.ChangedFields.Contains("Snapshot URL (32-bit)"))
                lines.Add($"Snapshot (32-bit): {NoneIfEmpty(cur.SnapshotUrl32)}");
            if (item.ChangedFields.Contains("Nexus URL"))
                lines.Add($"Nexus: {NoneIfEmpty(cur.NexusUrl)}");
            if (item.ChangedFields.Contains("Discord URL"))
                lines.Add($"Discord: {NoneIfEmpty(cur.DiscordUrl)}");
            if (item.ChangedFields.Contains("Discussion URL"))
                lines.Add($"Discussion: {NoneIfEmpty(cur.DiscussionUrl)}");
            if (item.ChangedFields.Contains("Author"))
                lines.Add($"Author: {NoneIfEmpty(cur.Author)}");

            CurrentDbSummary.Text = string.Join("\n", lines);
            CurrentDbSummaryBorder.Visibility = Visibility.Visible;

            // Right panel — keep existing DB Name / Notes / non-blank links, apply wiki's updated links (and author if changed)
            DbNameBox.Text          = cur.Name;
            DbAuthorBox.Text        = !string.IsNullOrWhiteSpace(mod.Author) ? mod.Author : cur.Author;
            DbSnapshotUrlBox.Text   = !string.IsNullOrWhiteSpace(mod.SnapshotUrl)   ? mod.SnapshotUrl   : (cur.SnapshotUrl   ?? "");
            DbSnapshotUrl32Box.Text = !string.IsNullOrWhiteSpace(mod.SnapshotUrl32) ? mod.SnapshotUrl32 : (cur.SnapshotUrl32 ?? "");
            DbNexusUrlBox.Text      = !string.IsNullOrWhiteSpace(mod.NexusUrl)      ? mod.NexusUrl      : (cur.NexusUrl      ?? "");
            DbDiscordUrlBox.Text    = !string.IsNullOrWhiteSpace(mod.DiscordUrl)    ? mod.DiscordUrl    : (cur.DiscordUrl    ?? "");
            DbDiscussionUrlBox.Text = !string.IsNullOrWhiteSpace(mod.DiscussionUrl) ? mod.DiscussionUrl : (cur.DiscussionUrl ?? "");
            DbNotesBox.Text         = cur.Notes ?? mod.Notes ?? "";
        }
        else
        {
            CurrentDbSummaryBorder.Visibility = Visibility.Collapsed;

            // Right panel — pre-populated from wiki, editable before accepting
            DbNameBox.Text          = mod.Name;
            DbAuthorBox.Text        = mod.Author;
            DbSnapshotUrlBox.Text   = mod.SnapshotUrl   ?? "";
            DbSnapshotUrl32Box.Text = mod.SnapshotUrl32 ?? "";
            DbNexusUrlBox.Text      = mod.NexusUrl      ?? "";
            DbDiscordUrlBox.Text    = mod.DiscordUrl     ?? "";
            DbDiscussionUrlBox.Text = mod.DiscussionUrl  ?? "";
            DbNotesBox.Text         = mod.Notes          ?? "";
        }

        DbNameBox.Focus();
        DbNameBox.SelectAll();

        AcceptedCountLabel.Text = _acceptedCount.ToString();
    }

    // ── Button handlers ───────────────────────────────────────────────────────

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        var name = DbNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show("Name cannot be empty.", "Validation",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var item = _pending[_index];
        var built = new GameMod
        {
            Name          = name,
            Status        = item.Existing?.Status ?? "Done",
            Author        = DbAuthorBox.Text.Trim(),
            SnapshotUrl   = NullIfEmpty(DbSnapshotUrlBox.Text),
            SnapshotUrl32 = NullIfEmpty(DbSnapshotUrl32Box.Text),
            NexusUrl      = NullIfEmpty(DbNexusUrlBox.Text),
            DiscordUrl    = NullIfEmpty(DbDiscordUrlBox.Text),
            DiscussionUrl = NullIfEmpty(DbDiscussionUrlBox.Text),
            Notes         = NullIfEmpty(DbNotesBox.Text),
        };

        if (item.Existing != null)
            AcceptedUpdates.Add(new WikiModUpdate(item.Existing, built));
        else
            AcceptedMods.Add(built);

        _acceptedCount++;
        _index++;
        ShowCurrent();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        _index++;
        ShowCurrent();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        FinishReview();
    }

    // ── Completion ────────────────────────────────────────────────────────────

    private void FinishReview()
    {
        DialogResult = AcceptedMods.Count > 0 || AcceptedUpdates.Count > 0;
        Close();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string NoneIfEmpty(string? s)
        => string.IsNullOrWhiteSpace(s) ? "(none)" : s;

    private static string? NullIfEmpty(string s)
        => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
