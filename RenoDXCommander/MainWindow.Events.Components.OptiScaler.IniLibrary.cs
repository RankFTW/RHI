// MainWindow.Events.Components.OptiScaler.IniLibrary.cs — "Save ini..." and "Load saved ini..." in the
// OptiScaler cog's footer. Saved inis live in OsIniLibrary (any number, named by the user); loading one
// makes it the game's OptiScaler.ini and remembers it, so a reinstall or update puts it back.
// Both use flyouts: a second dialog can't open over the cog.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>Shown in the cog's status line after it reopens (e.g. after loading a saved ini).</summary>
    private string? _osCogNotice;

    private Button BuildOsSaveIniButton(OsCogContext ctx, string? iniPath, Action<string, bool> showStatus)
    {
        var card = ctx.Card;
        var btn = CogDialog.StyledButton(L("Save ini..."), CogButtonKind.Secondary);
        ToolTipService.SetToolTip(btn,
            L("Save this game's OptiScaler.ini under a name of your choice. Load it into any game with Load saved ini."));

        var nameBox = CogDialog.MakeTextBox("", L("Name, for example F5 super ini"));
        nameBox.MaxLength = OsIniLibrary.MaxNameLength;
        var note = MakeOsFooterNote("");
        var saveBtn = CogDialog.StyledButton(L("Save"), CogButtonKind.Primary, compact: true);
        var panel = new StackPanel { Spacing = 8, Width = 300 };
        panel.Children.Add(new TextBlock
        {
            Text = L("Save this game's OptiScaler.ini as:"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
        });
        panel.Children.Add(nameBox);
        panel.Children.Add(note);
        panel.Children.Add(saveBtn);
        var flyout = new Flyout { Content = panel };
        btn.Flyout = flyout;

        void ShowNote(string text, bool error)
        {
            note.Text = text;
            note.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.TextTertiaryBrush);
        }

        flyout.Opening += (_, _) =>
        {
            nameBox.Text = ViewModel.GetOsIniProfile(card.GameName, ctx.Store) ?? "";
            ShowNote("", false);
        };
        nameBox.TextChanged += (_, _) =>
        {
            var name = OsIniLibrary.CleanName(nameBox.Text);
            ShowNote(name != null && OsIniLibrary.Exists(name) ? L("Replaces your saved ini \"{0}\".", name) : "", false);
        };

        async Task SaveAsync()
        {
            try
            {
                var name = OsIniLibrary.CleanName(nameBox.Text);
                if (name == null) { ShowNote(L("Type a name first."), true); return; }
                if (iniPath == null || !File.Exists(iniPath)) { ShowNote(L("This game has no OptiScaler.ini to save."), true); return; }
                bool replaced = OsIniLibrary.Exists(name);
                await Task.Run(() => OsIniLibrary.Save(name, iniPath));
                // The game now matches the saved ini, so a reinstall puts it back
                ViewModel.SetOsIniProfile(card.GameName, name, ctx.Store);
                flyout.Hide();
                showStatus(replaced ? L("Saved ini \"{0}\" replaced.", name) : L("Saved as \"{0}\". Load it into any game with Load saved ini.", name), true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                CrashReporter.Log($"[MainWindow.BuildOsSaveIniButton] Save failed — {ex.Message}");
                ShowNote(L("Couldn't save: {0}", ex.Message), true);
            }
        }

        saveBtn.Click += (_, _) => UIFactory.Safe(async () => await SaveAsync());
        nameBox.KeyDown += (_, e) => UIFactory.Safe(async () => {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await SaveAsync();
        });
        return btn;
    }

    private Button BuildOsLoadIniButton(OsCogContext ctx, Action<string, bool> showStatus)
    {
        var card = ctx.Card;
        var store = ctx.Store;
        var btn = CogDialog.StyledButton(L("Load saved ini..."), CogButtonKind.Secondary);
        ToolTipService.SetToolTip(btn,
            L("Use one of your saved inis as this game's OptiScaler.ini. RHI remembers it and puts it back after a reinstall or update."));

        var panel = new StackPanel { Spacing = 8, Width = 320 };
        var flyout = new Flyout { Content = panel };
        btn.Flyout = flyout;

        void Fill()
        {
            panel.Children.Clear();
            var names = OsIniLibrary.List();
            var note = MakeOsFooterNote("");

            void ShowNote(string text, bool error)
            {
                note.Text = text;
                note.Foreground = UIFactory.Brush(error ? ResourceKeys.AccentRedBrush : ResourceKeys.TextTertiaryBrush);
            }

            var addBtn = CogDialog.StyledButton(L("Add from file..."), CogButtonKind.Secondary, compact: true);
            ToolTipService.SetToolTip(addBtn, L("Add an OptiScaler.ini from anywhere on your PC (a build's own ini, one shared on Discord, ...) to your saved inis."));
            addBtn.Click += async (_, _) =>
            {
                try
                {
                    var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                    var file = await Task.Run(() =>
                    {
                        var ofn = new NativeInterop.OpenFileName();
                        ofn.structSize = System.Runtime.InteropServices.Marshal.SizeOf(ofn);
                        ofn.hwndOwner = hwnd;
                        ofn.filter = L("INI files (*.ini)") + "\0*.ini\0" + L("All Files (*.*)") + "\0*.*\0";
                        ofn.file = new string(new char[260]);
                        ofn.maxFile = ofn.file.Length;
                        ofn.title = L("Add an OptiScaler.ini");
                        ofn.flags = 0x00080000 | 0x00001000; // OFN_EXPLORER | OFN_FILEMUSTEXIST
                        return NativeInterop.GetOpenFileName(ref ofn) ? ofn.file.TrimEnd('\0') : null;
                    });
                    if (string.IsNullOrEmpty(file)) return;
                    var name = OsIniLibrary.SuggestName(file);
                    await Task.Run(() => OsIniLibrary.Save(name, file));
                    Fill();
                    flyout.ShowAt(btn);
                    showStatus(L("Added \"{0}\" to your saved inis.", name), true);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[MainWindow.BuildOsLoadIniButton] Add from file failed — {ex.Message}");
                    ShowNote(L("Couldn't add the file: {0}", ex.Message), true);
                }
            };

            var folderBtn = CogDialog.StyledButton(L("Open folder"), CogButtonKind.Secondary, compact: true);
            ToolTipService.SetToolTip(folderBtn, L("Open the folder your saved inis are kept in. You can rename or copy them there too."));
            folderBtn.Click += async (_, _) =>
            {
                try
                {
                    Directory.CreateDirectory(OsIniLibrary.Dir);
                    await Windows.System.Launcher.LaunchFolderPathAsync(OsIniLibrary.Dir);
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[MainWindow.BuildOsLoadIniButton] Open folder failed — {ex.Message}");
                    ShowNote(L("Couldn't open the folder: {0}", ex.Message), true);
                }
            };

            if (names.Count == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = L("No saved inis yet. Save one from a game with Save ini, or add one from a file."),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                });
                var emptyRow = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
                emptyRow.Children.Add(addBtn);
                emptyRow.Children.Add(folderBtn);
                panel.Children.Add(emptyRow);
                panel.Children.Add(note);
                return;
            }

            var current = ViewModel.GetOsIniProfile(card.GameName, store);
            var combo = CogDialog.MakeCombo(names, Math.Max(0, names.FindIndex(n => n.Equals(current, StringComparison.OrdinalIgnoreCase))));
            combo.HorizontalAlignment = HorizontalAlignment.Stretch;

            var useBtn = CogDialog.StyledButton(L("Use for this game"), CogButtonKind.Primary, compact: true);
            useBtn.Click += (_, _) => UIFactory.Safe(async () => {
                if (combo.SelectedItem is not string name || string.IsNullOrEmpty(card.InstallPath)) return;
                var gameDir = card.InstallPath;
                var err = await Task.Run(() => OsIniLibrary.Deploy(name, gameDir, ViewModel.Settings.OsHotkey));
                if (err != null) { ShowNote(L("Couldn't load it: {0}", err), true); return; }

                ViewModel.SetOsIniProfile(card.GameName, name, store);
                // Edits applied to the old ini don't belong to this one
                ViewModel.SetOsIniEdits(card.GameName, null, store);
                SyncOsFgSettingsFromIni(card.GameName, store, gameDir);
                CrashReporter.Log($"[MainWindow.BuildOsLoadIniButton] '{card.GameName}' now uses saved ini '{name}'");
                flyout.Hide();
                _osCogNotice = L("Loaded \"{0}\" as this game's OptiScaler.ini. It's put back after a reinstall or update.", name);
                ReopenOsCog(ctx); // every setting above now reads the new ini
            });

            // Deleting asks for a second click
            var deleteBtn = CogDialog.StyledButton(L("Delete"), CogButtonKind.Danger, compact: true);
            bool armed = false;
            deleteBtn.Click += (_, _) => UIFactory.Safe(async () => {
                if (combo.SelectedItem is not string name) return;
                if (!armed)
                {
                    armed = true;
                    deleteBtn.Content = L("Click again to delete");
                    ShowNote(L("Delete \"{0}\" from your saved inis? Games already using it keep their OptiScaler.ini.", name), false);
                    return;
                }
                try
                {
                    await Task.Run(() => OsIniLibrary.Delete(name));
                    if (name.Equals(ViewModel.GetOsIniProfile(card.GameName, store), StringComparison.OrdinalIgnoreCase))
                        ViewModel.SetOsIniProfile(card.GameName, null, store);
                    showStatus(L("Deleted saved ini \"{0}\".", name), true);
                    Fill();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    CrashReporter.Log($"[MainWindow.BuildOsLoadIniButton] Delete failed — {ex.Message}");
                    ShowNote(L("Couldn't delete it: {0}", ex.Message), true);
                }
            });
            combo.SelectionChanged += (_, _) =>
            {
                armed = false;
                deleteBtn.Content = L("Delete");
                ShowNote("", false);
            };

            panel.Children.Add(new TextBlock
            {
                Text = L("Use a saved ini as this game's OptiScaler.ini. The current one is backed up first."),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
            });
            panel.Children.Add(combo);
            var row = new Controls.WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
            row.Children.Add(useBtn);
            row.Children.Add(deleteBtn);
            row.Children.Add(addBtn);
            row.Children.Add(folderBtn);
            panel.Children.Add(row);
            panel.Children.Add(note);
        }

        flyout.Opening += (_, _) => Fill();
        return btn;
    }

    /// <summary>The Frame Generation dropdowns keep their own saved values; match them to the game's ini.</summary>
    private void SyncOsFgSettingsFromIni(string gameName, string store, string gameDir)
    {
        try
        {
            var settings = OsIniEditor.ParseFile(Path.Combine(gameDir, OptiScalerService.IniFileName));
            string? Val(string key) => settings.FirstOrDefault(s =>
                s.Section.Equals("FrameGen", StringComparison.OrdinalIgnoreCase) && s.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;
            ViewModel.SetOsFgInput(gameName, string.IsNullOrEmpty(Val("FGInput")) ? "auto" : Val("FGInput")!, store);
            ViewModel.SetOsFgOutput(gameName, string.IsNullOrEmpty(Val("FGOutput")) ? "auto" : Val("FGOutput")!, store);
            var nvngx = Val("FGNvngxReplacement");
            ViewModel.SetOsFgNvngxReplacement(gameName,
                string.IsNullOrEmpty(nvngx) || nvngx.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "None" : nvngx, store);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[MainWindow.SyncOsFgSettingsFromIni] Failed — {ex.Message}");
        }
    }
}
