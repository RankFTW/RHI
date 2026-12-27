namespace RenoDXCommander.Services;

/// <summary>Tracks the text actually displayed by a notes editor. WinUI can normalize
/// line endings and deliver TextChanged after a programmatic assignment.</summary>
internal sealed class JournalNoteEditor(string key, string displayedText)
{
    public string Key { get; } = key;
    private string _baseline = displayedText;

    public bool HasEdits(string text) => text != _baseline;

    public void Save(string text, Action<string, string> write)
    {
        if (!HasEdits(text)) return;
        write(Key, text);
        _baseline = text;
    }
}
