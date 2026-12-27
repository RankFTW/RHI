using RenoDXCommander.Services;
using Xunit;

namespace RenoDXCommander.Tests;

public class JournalNoteEditorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExternalEditSurvivesHiddenEditorAndShutdown(bool reopen)
    {
        string journal = "A";
        var editor = new JournalNoteEditor("Game|Steam", journal);
        void Save(string key, string text) => journal = text;

        editor.Save("A", Save); // close
        journal = "B"; // Spotlight or game-notes
        editor.Save("A", Save); // delayed event, shutdown or rebuild
        Assert.Equal("B", journal);
        if (reopen)
        {
            var next = new JournalNoteEditor("Game|Steam", journal);
            Assert.False(next.HasEdits("B"));
            next.Save("B", (_, _) => Assert.Fail("Programmatic refresh must not save"));
        }
    }

    [Theory]
    [InlineData("last keystroke")]
    [InlineData("")]
    public void CloseBeforeDebounceSavesEditExactlyOnce(string edit)
    {
        var editor = new JournalNoteEditor("Game|Epic", "initial");
        var writes = new List<(string Key, string Text)>();
        void Save(string key, string text) => writes.Add((key, text));

        Assert.True(editor.HasEdits(edit));
        editor.Save(edit, Save);
        editor.Save(edit, Save);
        Assert.Equal(("Game|Epic", edit), Assert.Single(writes));
    }

    [Fact]
    public void Journal_ExternalWriteWinsAfterPendingTextIsFlushed()
    {
        string key = $"Notes-{Guid.NewGuid():N}|Steam";
        try
        {
            GameJournalStore.SetNotes(key, "A");
            var editor = new JournalNoteEditor(key, GameJournalStore.GetNotes(key));
            editor.Save("local", GameJournalStore.SetNotes);
            Assert.Equal("local", GameJournalStore.GetNotes(key));
            GameJournalStore.SetNotes(key, "external");
            editor.Save("local", GameJournalStore.SetNotes);
            Assert.Equal("external", GameJournalStore.GetNotes(key));
            var reopened = new JournalNoteEditor(key, GameJournalStore.GetNotes(key));
            Assert.False(reopened.HasEdits("external"));
        }
        finally { GameJournalStore.SetNotes(key, ""); }
    }

    [Fact]
    public void FailedEditStaysDirtyAndRevertingToDisplayedTextIsClean()
    {
        var editor = new JournalNoteEditor("Game|Steam", "A");
        Assert.Throws<IOException>(() => editor.Save("B", (_, _) => throw new IOException()));
        Assert.True(editor.HasEdits("B"));
        Assert.False(editor.HasEdits("A"));
    }
}
