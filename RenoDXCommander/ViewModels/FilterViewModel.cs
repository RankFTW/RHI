using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RenoDXCommander.Collections;
using RenoDXCommander.Models;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.ViewModels;

/// <summary>
/// Owns game filtering, search, and filter count logic.
/// Extracted from MainViewModel per Requirement 1.2.
/// </summary>
public partial class FilterViewModel : ObservableObject
{
    private static readonly HashSet<string> ExclusiveFilters = new(StringComparer.OrdinalIgnoreCase)
        { "Detected", "Favourites", "Hidden", "Installed" };

    private static readonly HashSet<string> CombinableFilters = new(StringComparer.OrdinalIgnoreCase)
        { "Unreal", "Unity", "Other", "RenoDX", "Luma" };

    /// <summary>Game list order values (Settings.GameSortOrder), in the order the sort button cycles through.</summary>
    public static readonly string[] SortOrders = { "Name", "LastPlayed", "Platform" };

    /// <summary>
    /// Game list order: "Name" (A to Z), "LastPlayed" (newest first, never played after, A to Z) or "Platform" (store A to Z,
    /// games without a store last, A to Z within each). A search keeps best match first regardless.
    /// </summary>
    public string SortOrder { get; set; } = "Name";

    /// <summary>Last played time for the LastPlayed order (cached data only; it runs during filtering).</summary>
    /// <summary>The games shown now are in Last played order (a search shows the best match first instead).</summary>
    public bool SortedByLastPlayed { get; private set; }

    public Func<GameCardViewModel, DateTime?> LastPlayedLookup { get; set; } = Services.GameLastPlayed.Get;

    private readonly HashSet<string> _activeFilters = new(StringComparer.OrdinalIgnoreCase) { "Detected" };

    public IReadOnlySet<string> ActiveFilters => _activeFilters;

    /// <summary>
    /// Callback invoked after FilterMode is updated in SetFilter.
    /// MainViewModel sets this to trigger SaveNameMappings.
    /// </summary>
    public Action? FilterModeChanged { get; set; }

    /// <summary>
    /// Called immediately before the filter is applied — allows the UI to capture the current selection.
    /// </summary>
    public Action? PreFilterAction { get; set; }

    /// <summary>
    /// Callback invoked after CustomFilters list is modified (add/remove).
    /// MainViewModel sets this to trigger SaveNameMappings.
    /// </summary>
    public Action? CustomFiltersChanged { get; set; }

    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private string _filterMode = "Detected";
    [ObservableProperty] private ObservableCollection<CustomFilter> _customFilters = new();
    [ObservableProperty] private string? _activeCustomFilterName;
    [ObservableProperty] private bool _showHidden = false;
    [ObservableProperty] private int _totalGames;
    [ObservableProperty] private int _installedCount;
    [ObservableProperty] private int _hiddenCount;
    [ObservableProperty] private int _favouriteCount;

    /// <summary>
    /// The game collection shown in the list (its games, minus hidden ones), or null. Replaces the
    /// main filter while set: picking All / Installed / Favourites / Hidden or an engine chip clears it.
    /// </summary>
    [ObservableProperty] private string? _activeCollectionName;

    /// <summary>A collection's member keys ("GameName|Store") by name, null when it doesn't exist. Set by MainViewModel.</summary>
    public Func<string, IReadOnlySet<string>?>? CollectionMembers { get; set; }

    /// <summary>Optional extra searchable tags for installed Extras / unlocks / Tuned state (pure in-memory, set by MainViewModel).</summary>
    public Func<GameCardViewModel, IEnumerable<string>>? InstalledTagsLookup { get; set; }

    partial void OnSearchQueryChanged(string value)
    {
        ApplyFilter();
    }
    partial void OnShowHiddenChanged(bool value) => ApplyFilter();

    /// <summary>
    /// The backing list of all cards. Set by MainViewModel after card building.
    /// </summary>
    private IReadOnlyList<GameCardViewModel> _allCards = Array.Empty<GameCardViewModel>();

    /// <summary>
    /// The observable collection bound to the UI. Set by MainViewModel at startup.
    /// </summary>
    private BatchObservableCollection<GameCardViewModel>? _displayedGames;

    /// <summary>
    /// Initializes the FilterViewModel with the card collection and displayed games collection.
    /// Called by MainViewModel after construction.
    /// </summary>
    public void Initialize(BatchObservableCollection<GameCardViewModel> displayedGames)
    {
        _displayedGames = displayedGames;
    }

    /// <summary>
    /// Updates the backing card list reference. Called by MainViewModel whenever _allCards changes.
    /// </summary>
    public void SetAllCards(IReadOnlyList<GameCardViewModel> allCards)
    {
        _allCards = allCards;
    }

    [RelayCommand]
    public void SetFilter(string filter)
    {
        // Any main or engine filter replaces an active collection
        ActiveCollectionName = null;
        if (ExclusiveFilters.Contains(filter))
        {
            // Exclusive filter: clear everything, set just this one
            _activeFilters.Clear();
            _activeFilters.Add(filter);
            FilterMode = filter;
        }
        else if (CombinableFilters.Contains(filter))
        {
            // Remove any exclusive filter first
            _activeFilters.RemoveWhere(f => ExclusiveFilters.Contains(f));

            // Toggle the combinable filter
            if (!_activeFilters.Add(filter))
                _activeFilters.Remove(filter);

            // If nothing left, fall back to Detected
            if (_activeFilters.Count == 0)
            {
                _activeFilters.Add("Detected");
                FilterMode = "Detected";
            }
            else
            {
                FilterMode = string.Join(",", _activeFilters);
            }
        }
        ApplyFilter();
        FilterModeChanged?.Invoke();
    }

    /// <summary>
    /// Restores the filter mode from a persisted string value.
    /// Validates the input and falls back to "Detected" on any validation failure.
    /// </summary>
    public void RestoreFilterMode(string? persisted)
    {
        if (string.IsNullOrWhiteSpace(persisted))
        {
            RestoreDefault();
            return;
        }

        var tokens = persisted.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            RestoreDefault();
            return;
        }

        bool hasExclusive = false;
        bool hasCombinable = false;

        foreach (var token in tokens)
        {
            if (ExclusiveFilters.Contains(token))
                hasExclusive = true;
            else if (CombinableFilters.Contains(token))
                hasCombinable = true;
            else
            {
                // Unrecognised token
                RestoreDefault();
                return;
            }
        }

        // Mixed exclusive + combinable is invalid
        if (hasExclusive && hasCombinable)
        {
            RestoreDefault();
            return;
        }

        // More than one exclusive filter is invalid
        if (hasExclusive && tokens.Length > 1)
        {
            RestoreDefault();
            return;
        }

        _activeFilters.Clear();
        foreach (var token in tokens)
            _activeFilters.Add(token);

        FilterMode = string.Join(",", _activeFilters);
        ApplyFilter();
    }

    /// <summary>
    /// Shows a collection's games (null = back to All). The main filter goes back to All underneath,
    /// so clearing the collection shows every game; the search box and a custom filter still narrow it.
    /// </summary>
    public void ActivateCollection(string? name)
    {
        if (name != null && CollectionMembers?.Invoke(name) == null) name = null;
        _activeFilters.Clear();
        _activeFilters.Add("Detected");
        FilterMode = "Detected";
        ActiveCollectionName = name;
        ApplyFilter();
        FilterModeChanged?.Invoke();
    }

    /// <summary>A game shown while a collection is active: in it and not hidden (hidden games stay hidden).</summary>
    internal static bool MatchesCollection(GameCardViewModel card, IReadOnlySet<string> members)
        => !card.IsHidden && members.Contains(GameKey.FromCard(card.GameName, card.Source).ToKey());

    private void RestoreDefault()
    {
        _activeFilters.Clear();
        _activeFilters.Add("Detected");
        FilterMode = "Detected";
        ApplyFilter();
    }

    /// <summary>
    /// Adds a custom filter with the given name and query.
    /// Returns false if name is empty/whitespace or a duplicate (case-insensitive).
    /// </summary>
    public bool AddCustomFilter(string name, string query)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        if (CustomFilterNameExists(name))
            return false;

        CustomFilters.Add(new CustomFilter { Name = name, Query = query });
        CustomFiltersChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Removes a custom filter by name. If it was the active custom filter,
    /// resets to "Detected" filter and clears SearchQuery.
    /// </summary>
    public void RemoveCustomFilter(string name)
    {
        var filter = CustomFilters.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (filter == null) return;

        bool wasActive = ActiveCustomFilterName != null
            && ActiveCustomFilterName.Equals(name, StringComparison.OrdinalIgnoreCase);

        CustomFilters.Remove(filter);

        if (wasActive)
        {
            ActiveCustomFilterName = null;
            ApplyFilter();
        }

        CustomFiltersChanged?.Invoke();
    }

    /// <summary>
    /// Activates a custom filter chip: applies the stored query as a filter layer
    /// independent of the search box. Clicking the already-active filter deactivates it.
    /// </summary>
    public void ActivateCustomFilter(string name)
    {
        // Toggle: clicking the active filter deactivates it
        if (ActiveCustomFilterName != null
            && ActiveCustomFilterName.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            DeactivateCustomFilter();
            ApplyFilter();
            return;
        }

        var filter = CustomFilters.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (filter == null) return;

        ActiveCustomFilterName = filter.Name;
        ApplyFilter();
    }

    /// <summary>
    /// Deactivates the currently active custom filter chip.
    /// </summary>
    public void DeactivateCustomFilter()
    {
        ActiveCustomFilterName = null;
    }

    /// <summary>
    /// Returns true if a custom filter with the given name already exists (case-insensitive).
    /// </summary>
    public bool CustomFilterNameExists(string name)
    {
        return CustomFilters.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Letters and digits only, lower case: "F.E.A.R. 3" → "fear3", "Half-Life 2" → "halflife2".
    /// </summary>
    internal static string LettersAndDigits(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>
    /// Looser name matching, on top of the plain "contains" search (like Steam's library search):
    /// <list type="bullet">
    /// <item>punctuation and spaces ignored: "fear" finds F.E.A.R., "half life" finds Half-Life 2;</item>
    /// <item>Roman numerals as numbers: "gta 3" / "grand theft auto 3" find Grand Theft Auto III;</item>
    /// <item>initials: "gta", "ff7", "hl2"; three or more characters also match part of the initials ("mw4" finds
    /// Call of Duty: Modern Warfare 4);</item>
    /// <item>any word order: "batman lego" finds LEGO Batman (each typed word must match the name somewhere);</item>
    /// <item>typos: a typed word of 5+ letters can be 2 letters off a word in the name, 4 letters 1 off
    /// ("resident eviaa" finds Resident Evil). Each typed word is matched on its own.</item>
    /// </list>
    /// </summary>
    /// <summary>Pre-parsed query reused across every card in a single ApplyFilter pass.</summary>
    private readonly record struct PreparedQuery(string Raw, string Compact, List<string> RawTokens, List<string> LowerTokens)
    {
        public static PreparedQuery Create(string query)
        {
            var rawTokens = SplitWords(query);
            var lowerTokens = new List<string>(rawTokens.Count);
            foreach (var w in rawTokens) lowerTokens.Add(w.ToLowerInvariant());
            return new PreparedQuery(query, LettersAndDigits(query), rawTokens, lowerTokens);
        }
    }

    internal static bool NameMatchesLoosely(string gameName, string query)
        => NameMatchesLoosely(gameName, PreparedQuery.Create(query));

    private static bool NameMatchesLoosely(string gameName, in PreparedQuery pq)
    {
        var q = pq.Compact;
        if (q.Length < 2) return false;
        var f = s_searchForms.GetOrAdd(gameName, SearchForms);

        // The whole query as one piece
        if (f.Plain.Contains(q, StringComparison.Ordinal) || f.Numbered.Contains(q, StringComparison.Ordinal)
            || InitialsMatch(f, q))
            return true;

        // Word by word, any order: every typed word has to match
        if (pq.LowerTokens.Count == 0) return false;
        foreach (var t in pq.LowerTokens)
            if (!TokenMatches(f, t)) return false;
        return true;
    }

    /// <summary>Initials: two characters from the start ("re"); three or more anywhere ("mw4").</summary>
    private static bool InitialsMatch(SearchForm f, string q) => q.Length >= 3
        ? f.Initials.Contains(q, StringComparison.Ordinal) || f.RawInitials.Contains(q, StringComparison.Ordinal)
        : f.Initials.StartsWith(q, StringComparison.Ordinal) || f.RawInitials.StartsWith(q, StringComparison.Ordinal);

    /// <summary>One typed word against a name: part of it, its initials, or a near miss of one of its words.</summary>
    private static bool TokenMatches(SearchForm f, string t)
    {
        if (f.Plain.Contains(t, StringComparison.Ordinal) || f.Numbered.Contains(t, StringComparison.Ordinal))
            return true;
        if (t.Length >= 2 && InitialsMatch(f, t)) return true;

        int allowed = t.Length >= 5 ? 2 : t.Length == 4 ? 1 : 0;
        if (allowed == 0) return false;
        foreach (var w in f.Words)
        {
            if (Math.Abs(w.Length - t.Length) <= allowed && TypoDistance(t, w, allowed) <= allowed) return true;
            // Still typing: compare with the start of a longer word ("residnt" → "resident")
            if (w.Length > t.Length && TypoDistance(t, w[..t.Length], allowed) <= allowed) return true;
        }
        return false;
    }

    /// <summary>
    /// Letters changed, added, removed or swapped with a neighbour to turn <paramref name="a"/> into
    /// <paramref name="b"/> (optimal string alignment). Stops early past <paramref name="max"/> (returns max + 1).
    /// </summary>
    internal static int TypoDistance(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        int cols = b.Length + 1;
        // Stack-allocate row buffers for typical game words to avoid 3 heap arrays per comparison
        Span<int> prev2 = cols <= 64 ? stackalloc int[cols] : new int[cols];
        Span<int> prev  = cols <= 64 ? stackalloc int[cols] : new int[cols];
        Span<int> cur   = cols <= 64 ? stackalloc int[cols] : new int[cols];
        for (int j = 0; j < cols; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            int rowMin = cur[0];
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, prev2[j - 2] + 1);
                cur[j] = v;
                rowMin = Math.Min(rowMin, v);
            }
            if (rowMin > max) return max + 1;
            var tmp = prev2;
            prev2 = prev;
            prev = cur;
            cur = tmp;
        }
        return prev[b.Length];
    }

    /// <summary>A name's search forms, worked out once per name.</summary>
    internal sealed record SearchForm(string Plain, string Numbered, string Initials, string RawInitials, IReadOnlyList<string> Words, IReadOnlyList<string> RawWords);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SearchForm> s_searchForms = new();

    private static readonly System.Text.RegularExpressions.Regex RomanNumeral =
        new(@"^(X{0,3})(IX|IV|V?I{0,3})$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Words of a name or query: apostrophes join ("Marvel's"), every other non-letter / digit separates.</summary>
    private static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) current.Append(ch);
            else if (ch is '\'' or '’') continue;
            else if (current.Length > 0) { words.Add(current.ToString()); current.Clear(); }
        }
        if (current.Length > 0) words.Add(current.ToString());
        return words;
    }

    /// <summary>
    /// A name's search forms: letters + digits; the same with Roman numerals as numbers; initials with numbers
    /// ("gta3", "ff7"); initials with numerals as written ("gtaiii", "ffx"); its words (lower case, numerals as
    /// numbers) for typo matching.
    /// </summary>
    internal static SearchForm SearchForms(string name)
    {
        var words = SplitWords(name);
        var numbered = new System.Text.StringBuilder();
        var initials = new System.Text.StringBuilder();
        var rawInitials = new System.Text.StringBuilder();
        var lowerWords = new List<string>(words.Count);
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            bool digits = w.All(char.IsDigit);
            var number = digits ? w : RomanValue(w, isLast: i == words.Count - 1);
            numbered.Append(number ?? w.ToLowerInvariant());
            initials.Append(number ?? char.ToLowerInvariant(w[0]).ToString());
            rawInitials.Append(number != null ? w.ToLowerInvariant() : char.ToLowerInvariant(w[0]).ToString());
            lowerWords.Add(number ?? w.ToLowerInvariant());
        }
        return new SearchForm(LettersAndDigits(name), numbered.ToString(), initials.ToString(), rawInitials.ToString(), lowerWords, words);
    }

    /// <summary>
    /// "III" → "3" for a word written as a capital Roman numeral (I to XXXIX). A lone "I" only at the end of the
    /// name ("I Am Bread" isn't "1 Am Bread").
    /// </summary>
    private static string? RomanValue(string word, bool isLast)
    {
        if (word.Length == 0 || word != word.ToUpperInvariant() || !RomanNumeral.IsMatch(word)) return null;
        if (word == "I" && !isLast) return null;
        int total = 0;
        for (int i = 0; i < word.Length; i++)
        {
            int v = word[i] switch { 'I' => 1, 'V' => 5, 'X' => 10, _ => 0 };
            int next = i + 1 < word.Length ? word[i + 1] switch { 'I' => 1, 'V' => 5, 'X' => 10, _ => 0 } : 0;
            total += v < next ? -v : v;
        }
        return total > 0 ? total.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// The name matches the search properly: the whole name ("sifu" → Sifu, punctuation ignored), or every typed
    /// word is a whole word of the name ("clone" → Clone Hero, "resident evil 4"). When any shown game matches this
    /// way, games that only matched by a near miss or the middle of a word are dropped (Sifu no longer brings up
    /// PC Building Simulator); see <see cref="NameMatchesWordStarts(string, string)"/> for the ones that stay.
    /// </summary>
    internal static bool NameMatchesWholeWords(string gameName, string query)
        => NameMatchesWholeWords(gameName, PreparedQuery.Create(query));

    private static bool NameMatchesWholeWords(string gameName, in PreparedQuery pq)
    {
        var q = pq.Compact;
        if (q.Length == 0) return false;
        var f = s_searchForms.GetOrAdd(gameName, SearchForms);
        if (f.Plain == q || f.Numbered == q) return true;

        if (pq.RawTokens.Count == 0) return false;
        foreach (var t in pq.RawTokens)
        {
            bool found = false;
            foreach (var w in f.Words)
                if (w.Equals(t, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
            if (!found)
                foreach (var w in f.RawWords)
                    if (w.Equals(t, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    /// <summary>
    /// Every typed word starts a word of the name, or the name starts with the search: the user may still be typing it,
    /// so it stays listed beside whole-word matches ("star" → Starfield as well as Star Wars Outlaws).
    /// </summary>
    internal static bool NameMatchesWordStarts(string gameName, string query)
        => NameMatchesWordStarts(gameName, PreparedQuery.Create(query));

    private static bool NameMatchesWordStarts(string gameName, in PreparedQuery pq)
    {
        var q = pq.Compact;
        if (q.Length == 0) return false;
        var f = s_searchForms.GetOrAdd(gameName, SearchForms);
        if (f.Plain.StartsWith(q, StringComparison.Ordinal) || f.Numbered.StartsWith(q, StringComparison.Ordinal)) return true;

        if (pq.RawTokens.Count == 0) return false;
        foreach (var t in pq.RawTokens)
        {
            bool found = false;
            foreach (var w in f.Words)
                if (w.StartsWith(t, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
            if (!found)
                foreach (var w in f.RawWords)
                    if (w.StartsWith(t, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    internal static bool MatchesUniversalSearch(GameCardViewModel card, string query)
        => MatchesUniversalSearchStatic(card, PreparedQuery.Create(query));

    private static bool MatchesUniversalSearchStatic(GameCardViewModel card, in PreparedQuery pq)
    {
        return card.GameName.Contains(pq.Raw, StringComparison.OrdinalIgnoreCase)
            || NameMatchesLoosely(card.GameName, pq)
            || MatchesSearchOutsideName(card, pq.Compact, null);
    }

    private bool MatchesUniversalSearch(GameCardViewModel card, in PreparedQuery pq)
    {
        return card.GameName.Contains(pq.Raw, StringComparison.OrdinalIgnoreCase)
            || NameMatchesLoosely(card.GameName, pq)
            || MatchesSearchOutsideName(card, pq.Compact, InstalledTagsLookup);
    }

    /// <summary>
    /// How well a game's name matches the search, for ordering results (lower is better, like Steam):
    /// 0 the whole name, 1 the name starts with it, 2 whole words of the name, 3 part of the name,
    /// 4 the initials, 5 a near miss (typo, words in another order), 6 not the name (store, engine, mod…).
    /// </summary>
    internal static int NameRank(string gameName, string query)
        => NameRank(gameName, PreparedQuery.Create(query));

    private static int NameRank(string gameName, in PreparedQuery pq)
    {
        var q = pq.Compact;
        if (q.Length == 0) return 6;
        var f = s_searchForms.GetOrAdd(gameName, SearchForms);
        if (f.Plain == q || f.Numbered == q) return 0;
        if (f.Plain.StartsWith(q, StringComparison.Ordinal) || f.Numbered.StartsWith(q, StringComparison.Ordinal)) return 1;
        if (NameMatchesWholeWords(gameName, pq)) return 2;
        if (gameName.Contains(pq.Raw, StringComparison.OrdinalIgnoreCase)
            || f.Plain.Contains(q, StringComparison.Ordinal) || f.Numbered.Contains(q, StringComparison.Ordinal)) return 3;
        if (InitialsMatch(f, q)) return 4;
        return NameMatchesLoosely(gameName, pq) ? 5 : 6;
    }

    /// <summary>The search against everything except the game's name (maintainer, store, engine, API, mods…).</summary>
    private static bool MatchesSearchOutsideName(GameCardViewModel card, string q, Func<GameCardViewModel, IEnumerable<string>>? extraTags)
    {
        if (q.Length == 0) return false;
        if (TagMatches(card.Maintainer, q)
            || TagMatches(card.Source, q)
            || TagMatches(card.EngineHint, q)
            || TagMatches(card.GraphicsApi.ToString(), q)
            || TagMatches(card.GraphicsApiLabel, q)
            || card.DetectedApis.Any(a => TagMatches(a.ToString(), q))
            || FeatureMatches(card.Is32Bit ? "32-bit" : "64-bit", q)
            || (card.IsREEngineGame && (TagMatches("RE Engine", q) || TagMatches("RE Framework", q)))
            || TagMatches(card.Mod?.Name, q)
            || TagMatches(card.Mod?.Maintainer, q)
            || TagMatches(card.LumaMod?.Name, q)
            || TagMatches(card.LumaMod?.Author, q)
            || TagMatches(card.VulkanRenderingPath, q)
            || (card.HasUwFixUrl && TagMatches("UW Fix", q))
            || (card.HasUltraPlusUrl && TagMatches("Ultra+", q))
            || ((card.HasDlss || card.HasAnyDlssStreamline) && TagMatches("DLSS", q))
            || (card.HasDlssd && FeatureMatches("Ray Reconstruction", q))
            || (card.HasDlssg && FeatureMatches("Frame Generation", q))
            || (card.HasStreamline && TagMatches("Streamline", q))
            || (card.HasDlssnr && (FeatureMatches("Neural Rendering", q) || TagMatches("DLSS 5", q) || TagMatches("DLSS5", q)))
            || (card.IsOsInstalled && TagMatches("OptiScaler", q))
            || (card.IsRsInstalled && TagMatches("ReShade", q))
            || (card.IsRdxInstalled && TagMatches("RenoDX", q))
            || (card.IsLumaInstalled && TagMatches("Luma", q))
            || (card.IsUlInstalled && TagMatches("ReLimiter", q))
            || (card.IsDcInstalled && (TagMatches("Display Commander", q) || TagMatches("DC", q)))
            || (card.IsDofFixInstalled && (TagMatches("DOF Fix", q) || TagMatches("DOFFix", q)))
            || (card.IsRefInstalled && (TagMatches("RE Framework", q) || TagMatches("REFramework", q)))
            || (card.IsDxvkInstalled && TagMatches("DXVK", q))
            || (card.AntiDeadzoneDll != null && TagMatches("Anti-Deadzone", q))
            || (card.IsGyro4AllInstalled && TagMatches("Gyro4All", q))
            || (card.MfgAdaInstalled && (TagMatches("MFG Unlock", q) || TagMatches("MFG", q)))
            || (card.Rtx40MfgInstalled && (TagMatches("Universal MFG", q) || TagMatches("Universal MFG Unlocker", q) || TagMatches("RTX 40 MFG", q) || TagMatches("MFG", q))))
            return true;

        if (extraTags != null)
        {
            foreach (var tag in extraTags(card))
                if (FeatureMatches(tag, q)) return true;
        }
        return false;
    }

    /// <summary>
    /// A tag (store, engine, API, mod, author…) matches only on whole words, so the first letters of a game's name
    /// don't bring up every game on that store or engine ("st" isn't Steam, "un" isn't Unreal). Spaces and
    /// punctuation are ignored ("dx12", "32bit", "uw fix", "unreal engine"). <paramref name="q"/> is the search as
    /// <see cref="LettersAndDigits"/>.
    /// </summary>
    internal static bool TagMatches(string? tag, string q)
    {
        if (string.IsNullOrEmpty(tag) || q.Length == 0) return false;
        var words = s_tagWords.GetOrAdd(tag, t => SplitWords(t).Select(LettersAndDigits).Where(w => w.Length > 0).ToArray());
        for (int i = 0; i < words.Length; i++)
        {
            // A run of whole words starting here, joined: "unreal" + "engine" for "unreal engine"
            int len = 0;
            for (int j = i; j < words.Length; j++)
            {
                if (len + words[j].Length > q.Length
                    || string.CompareOrdinal(q, len, words[j], 0, words[j].Length) != 0) break;
                len += words[j].Length;
                if (len == q.Length) return true;
            }
        }
        return false;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> s_tagWords = new();

    /// <summary>A feature word RHI shows translated ("Tuned", "Frame Generation"): found by its English name and by
    /// its name in RHI's language.</summary>
    private static bool FeatureMatches(string english, string q)
    {
        if (TagMatches(english, q)) return true;
        var translated = L(english);
        return translated != english && TranslatedTagMatches(translated, q);
    }

    /// <summary>
    /// <see cref="TagMatches"/> for a translated tag: accents are optional ("optimise" finds "Optimisé"), and one to
    /// three letters only match the whole tag, so a small word inside it ("de" in "Reconstruction de Rayons") doesn't
    /// bring up every game with the feature.
    /// </summary>
    internal static bool TranslatedTagMatches(string translated, string q)
    {
        var tag = WithoutAccents(translated);
        var query = LettersAndDigits(WithoutAccents(q));
        return query.Length > 3 ? TagMatches(tag, query) : query.Length > 0 && LettersAndDigits(tag) == query;
    }

    private static string WithoutAccents(string s)
    {
        if (System.Text.Ascii.IsValid(s)) return s;
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s.Normalize(System.Text.NormalizationForm.FormD))
            if (char.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    public void ApplyFilter()
    {
        if (_displayedGames == null) return;

        // Notify UI to capture current selection before the list is rebuilt
        PreFilterAction?.Invoke();

        var query = SearchQuery.Trim();
        bool hasQuery = !string.IsNullOrEmpty(query);
        var preparedQuery = hasQuery ? PreparedQuery.Create(query) : default;
        var filters = _activeFilters;

        // If a custom filter is active, get its stored query for an additional filter pass
        string? customQuery = null;
        if (ActiveCustomFilterName is not null)
        {
            var active = CustomFilters.FirstOrDefault(
                f => f.Name.Equals(ActiveCustomFilterName, StringComparison.OrdinalIgnoreCase));
            customQuery = active?.Query?.Trim();
        }
        bool hasCustomQuery = !string.IsNullOrEmpty(customQuery);
        var preparedCustomQuery = hasCustomQuery ? PreparedQuery.Create(customQuery!) : default;

        // An active collection: its games only (looked up once, by "GameName|Store")
        IReadOnlySet<string>? collection = ActiveCollectionName is { } collectionName
            ? CollectionMembers?.Invoke(collectionName) : null;

        var filtered = _allCards.Where(c =>
        {
            // Search box match
            if (hasQuery && !MatchesUniversalSearch(c, preparedQuery))
                return false;

            // Custom filter match (independent of search box)
            if (hasCustomQuery && !MatchesUniversalSearch(c, preparedCustomQuery))
                return false;

            if (collection != null) return MatchesCollection(c, collection);

            // Hidden tab always shows hidden games regardless of the ShowHidden toggle
            if (filters.Contains("Hidden")) return c.IsHidden;

            // Favourites tab: show favourited games (even if hidden)
            if (filters.Contains("Favourites")) return c.IsFavourite;

            // Installed tab: show games with ReShade installed
            if (filters.Contains("Installed"))
            {
                bool rsInstalled = c.RsStatus == GameStatus.Installed || c.RsStatus == GameStatus.UpdateAvailable;
                return rsInstalled && !c.IsHidden;
            }

            // "Detected" (All Games): show everything except hidden
            if (filters.Contains("Detected"))
            {
                if (c.IsHidden) return false;
                return true;
            }

            // Combinable filters — match ANY active filter (OR logic)
            bool matched = false;

            if (filters.Contains("Unity"))
            {
                var isUnity = (!string.IsNullOrEmpty(c.EngineHint) && c.EngineHint.IndexOf("Unity", StringComparison.OrdinalIgnoreCase) >= 0)
                              || (c.Mod?.IsGenericUnity == true);
                if (isUnity) matched = true;
            }
            if (filters.Contains("Unreal"))
            {
                var isUnreal = (!string.IsNullOrEmpty(c.EngineHint) && c.EngineHint.IndexOf("Unreal", StringComparison.OrdinalIgnoreCase) >= 0)
                              || (c.Mod?.IsGenericUnreal == true);
                if (isUnreal) matched = true;
            }
            if (filters.Contains("Other"))
            {
                var isUnity = (!string.IsNullOrEmpty(c.EngineHint) && c.EngineHint.IndexOf("Unity", StringComparison.OrdinalIgnoreCase) >= 0)
                              || (c.Mod?.IsGenericUnity == true);
                var isUnreal = (!string.IsNullOrEmpty(c.EngineHint) && c.EngineHint.IndexOf("Unreal", StringComparison.OrdinalIgnoreCase) >= 0)
                              || (c.Mod?.IsGenericUnreal == true);
                if (!isUnity && !isUnreal) matched = true;
            }
            if (filters.Contains("Luma"))
            {
                if (c.LumaMod != null) matched = true;
            }
            if (filters.Contains("RenoDX"))
            {
                if (c.Mod != null) { matched = true; }
                else
                {
                    var isUnreal = !string.IsNullOrEmpty(c.EngineHint) && c.EngineHint.IndexOf("Unreal", StringComparison.OrdinalIgnoreCase) >= 0;
                    var isUnity  = !string.IsNullOrEmpty(c.EngineHint) && c.EngineHint.IndexOf("Unity", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isUnreal || isUnity) matched = true;
                    if (c.Status == GameStatus.Installed || c.Status == GameStatus.UpdateAvailable) matched = true;
                }
            }

            if (!matched) return false;
            return !c.IsHidden;
        }).OrderBy(c => c.GameName, StringComparer.OrdinalIgnoreCase).ToList();

        // A proper name match hides the near misses: games that only matched by a typo or the middle of a word.
        // Names with a word that starts with the search stay: "star" is also the start of Starfield.
        // Games found through something other than the name (engine, store, maintainer…) stay.
        if (hasQuery && filtered.Count > 0)
        {
            var wholeWordFlags = new bool[filtered.Count];
            bool anyWholeWord = false;
            for (int i = 0; i < filtered.Count; i++)
            {
                if (NameMatchesWholeWords(filtered[i].GameName, preparedQuery))
                {
                    wholeWordFlags[i] = true;
                    anyWholeWord = true;
                }
            }
            if (anyWholeWord)
            {
                var kept = new List<GameCardViewModel>(filtered.Count);
                for (int i = 0; i < filtered.Count; i++)
                {
                    if (wholeWordFlags[i] || NameMatchesWordStarts(filtered[i].GameName, preparedQuery)
                        || MatchesSearchOutsideName(filtered[i], preparedQuery.Compact, InstalledTagsLookup))
                        kept.Add(filtered[i]);
                }
                filtered = kept;
            }

            // Best match first (whole name, then starts with, whole words…), A to Z within each
            filtered = filtered.OrderBy(c => NameRank(c.GameName, preparedQuery)).ToList();
        }
        else filtered = SortGames(filtered, SortOrder, LastPlayedLookup);
        SortedByLastPlayed = !hasQuery && SortOrder == "LastPlayed";

        _displayedGames.ReplaceAll(filtered);
        UpdateCounts();
    }

    /// <summary>Orders an A-to-Z list by <paramref name="order"/> (stable, so A to Z stays within equal keys).</summary>
    public static List<GameCardViewModel> SortGames(List<GameCardViewModel> byName, string order, Func<GameCardViewModel, DateTime?> lastPlayed)
    {
        if (string.Equals(order, "LastPlayed", StringComparison.OrdinalIgnoreCase))
            return byName.OrderByDescending(c => lastPlayed(c) ?? DateTime.MinValue).ToList();
        if (string.Equals(order, "Platform", StringComparison.OrdinalIgnoreCase))
            return byName.OrderBy(c => string.IsNullOrWhiteSpace(c.Source) ? 1 : 0)
                         .ThenBy(c => c.Source ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        return byName;
    }

    public void UpdateCounts()
    {
        int installed = 0, hidden = 0, favourite = 0;
        foreach (var c in _allCards)
        {
            if (c.RsStatus == GameStatus.Installed || c.RsStatus == GameStatus.UpdateAvailable) installed++;
            if (c.IsHidden) hidden++;
            if (c.IsFavourite) favourite++;
        }
        InstalledCount = installed;
        HiddenCount    = hidden;
        FavouriteCount = favourite;
        TotalGames     = _displayedGames?.Count ?? 0;
    }
}
