// DetailPanelBuilder.Extras.Hidden.cs — hiding Extras components the user never uses, for every game ("Hide this
// component" in each ⚙, or right-click the row) and bringing them back ("Show hidden" at the top of Extras).

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using static RenoDXCommander.Services.Localization;
using RenoDXCommander.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RenoDXCommander;

/// <summary>Ids of the Extras rows. Saved in the HiddenExtras setting: never rename.</summary>
internal static class ExtraIds
{
    public const string AsiLoader = TuneExtraIds.AsiLoader;
    public const string OptiScaler = "OptiScaler";
    public const string UnityBridge = TuneExtraIds.UnityBridge;
    public const string Hsf = TuneExtraIds.Hsf;
    public const string RtxEncore = TuneExtraIds.RtxEncore;
    public const string DlssEnabler = TuneExtraIds.DlssEnabler;
    public const string UniversalMfg = TuneExtraIds.UniversalMfg;
    public const string MfgUnlock = TuneExtraIds.MfgUnlock;
    public const string Dlssg2030 = TuneExtraIds.Dlssg2030;
    public const string BfiPresenter = TuneExtraIds.BfiPresenter;
    public const string HdrBridge = TuneExtraIds.HdrBridge;
    public const string Dxvk = TuneExtraIds.Dxvk;
    public const string DgVoodoo = TuneExtraIds.DgVoodoo;
    public const string Gyro = "Gyro4All";
    public const string AntiDeadzone = TuneExtraIds.AntiDeadzone;
    public const string AnrStandalone = TuneExtraIds.AnrStandalone;
    public const string CustomDlls = "CustomDlls";
}

internal enum ExtraRowState { Shown, Hidden, ShownAsHidden }

public partial class DetailPanelBuilder
{
    /// <summary>"Show hidden" is on. Not saved: hidden components are out of sight again the next time RHI starts.</summary>
    private bool _showHiddenExtras;
    private int _hiddenExtraCount;
    private StackPanel? _extraRowsBody;
    private string? _pendingExtraGroup;

    /// <summary>A hidden component still shows where it's installed, so it can be updated, set up and removed.</summary>
    internal static ExtraRowState RowStateOf(bool hidden, bool installed, bool showHidden)
        => !hidden || installed ? ExtraRowState.Shown : showHidden ? ExtraRowState.ShownAsHidden : ExtraRowState.Hidden;

    internal static string ExtraLabel(string id) => id switch
    {
        ExtraIds.AsiLoader => "ASI Loader",
        ExtraIds.OptiScaler => "OptiScaler",
        ExtraIds.Gyro => "Gyro4All",
        ExtraIds.AntiDeadzone => AntiDeadzoneService.Name,
        ExtraIds.CustomDlls => L("Custom DLLs"),
        _ => TuneExtraLabel(id),
    };

    private void BeginExtraRows(StackPanel body)
    {
        _extraRowsBody = body;
        _pendingExtraGroup = null;
        _hiddenExtraCount = 0;
    }

    /// <summary>The rows added from here on belong under this separator, which is added with the first of them.</summary>
    private void BeginExtraGroup(string title) => _pendingExtraGroup = title;

    /// <summary>Builds one Extras row unless it doesn't apply to this game or the user hid the component.</summary>
    private void AddExtraRow(GameCardViewModel card, string id, bool applies, bool installed, Action<GameCardViewModel, StackPanel> build)
    {
        if (!applies || _extraRowsBody is not { } body) return;
        var state = RowStateOf(_window.ViewModel.Settings.HiddenExtras.Contains(id), installed, _showHiddenExtras);
        if (state != ExtraRowState.Shown) _hiddenExtraCount++;
        if (state == ExtraRowState.Hidden) return;

        if (_pendingExtraGroup is { } group)
        {
            body.Children.Add(MakeExtrasSeparator(group));
            _pendingExtraGroup = null;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int before = body.Children.Count;
        build(card, body);
        CrashReporter.Log($"[BuildExtrasSection] {id}: {sw.ElapsedMilliseconds}ms '{card.GameName}'");
        if (body.Children.Count <= before || body.Children[^1] is not Grid row) return;

        bool hidden = state == ExtraRowState.ShownAsHidden;
        if (hidden) MakeHiddenRow(row, id);
        row.Background ??= new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent); // so a right-click anywhere on the row counts
        var item = new MenuFlyoutItem { Text = hidden ? L("Show again") : L("Hide this component") };
        item.Click += (_, _) => SetExtraHidden(id, !hidden);
        row.ContextFlyout = new MenuFlyout { Items = { item } };
    }

    private void EndExtraRows()
    {
        if (_extraRowsBody is { Children.Count: 0 } body)
            body.Children.Add(new TextBlock
            {
                Text = L("You've hidden every component here."),
                FontSize = 13,
                Margin = new Thickness(0, 8, 0, 8),
                Foreground = UIFactory.Brush(ResourceKeys.TextSecondaryBrush),
            });
        _extraRowsBody = null;
    }

    /// <summary>A hidden component while "Show hidden" is on: its name, faded, and one button that brings it back.</summary>
    private void MakeHiddenRow(Grid row, string id)
    {
        foreach (var child in row.Children.OfType<FrameworkElement>().Where(c => Grid.GetColumn(c) != 0).ToList())
            row.Children.Remove(child);
        var show = new Button
        {
            Content = L("Show again"),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        ToolTipService.SetToolTip(show, L("Shows {0} in Extras again, for every game.", ExtraLabel(id)));
        show.Click += (_, _) => SetExtraHidden(id, false);
        Grid.SetColumn(show, 3);
        row.Children.Add(show);
        row.Opacity = 0.65;
    }

    /// <summary>"Show hidden (2)" / "Done", or null when no component of this game's list is hidden.</summary>
    private Button? MakeShowHiddenExtrasButton(GameCardViewModel card)
    {
        if (_hiddenExtraCount == 0) { _showHiddenExtras = false; return null; }
        var button = new Button { Content = _showHiddenExtras ? L("Done") : L("Show hidden ({0})", _hiddenExtraCount) };
        if (Layout.IsTabs) TabsTheme.Apply(button, TabsTheme.IconButton, height: 34, fontSize: 13);
        else
        {
            button.FontSize = 11;
            button.Padding = new Thickness(8, 2, 8, 2);
            button.Margin = new Thickness(12, 0, 0, 0);
            button.VerticalAlignment = VerticalAlignment.Center;
        }
        ToolTipService.SetToolTip(button, _showHiddenExtras
            ? L("Leaves the components you hid out of the list again.")
            : L("Lists the components you hid, so you can bring them back."));
        button.Click += (_, _) =>
        {
            _showHiddenExtras = !_showHiddenExtras;
            RequestExtrasRebuild(card);
        };
        return button;
    }

    /// <summary>Dev screenshot hook: shows the list with these ids hidden, without saving.</summary>
    internal void PreviewHiddenExtras(string ids, bool showHidden)
    {
        var set = _window.ViewModel.Settings.HiddenExtras;
        var before = set.ToList();
        set.Clear();
        set.UnionWith(ids.Split(',', StringSplitOptions.RemoveEmptyEntries));
        _showHiddenExtras = showHidden;
        if (_currentDetailCard is { } card) BuildExtrasSection(card);
        set.Clear();
        set.UnionWith(before);
    }

    private void SetExtraHidden(string id, bool hidden)
    {
        SaveExtraHidden(id, hidden);
        AnnounceExtraHidden(id, hidden);
    }

    private void SaveExtraHidden(string id, bool hidden)
    {
        var set = _window.ViewModel.Settings.HiddenExtras;
        if (hidden ? !set.Add(id) : !set.Remove(id)) return;
        _window.ViewModel.SaveSettingsPublic();
        CrashReporter.Log($"[DetailPanelBuilder.Extras] '{id}' {(hidden ? "hidden" : "shown again")}");
    }

    private void AnnounceExtraHidden(string id, bool hidden)
    {
        _window.ShowStatusBarMessage(hidden
            ? L("{0} is hidden from Extras. Bring it back with Show hidden, at the top of Extras.", ExtraLabel(id))
            : L("{0} shows in Extras again.", ExtraLabel(id)), TimeSpan.FromSeconds(8));
        if (_currentDetailCard is { } card) RequestExtrasRebuild(card);
    }

    /// <summary>
    /// The last setting of every Extras ⚙. Takes effect in the list when the ⚙ closes: in Tabs the settings sit under
    /// the component's row, so they would vanish with it.
    /// </summary>
    internal void AddHideExtraSection(CogDialog cog, string id)
    {
        bool before = _window.ViewModel.Settings.HiddenExtras.Contains(id);
        cog.AddSection(L("Extras list"));
        cog.AddCombo(L("Hide this component"),
            L("Leaves it out of Extras for every game. Where it's installed it still shows. Show hidden, at the top of Extras, brings it back."),
            new[] { L("No"), L("Yes") }, before ? 1 : 0, i => SaveExtraHidden(id, i == 1));
        cog.Closed += () =>
        {
            bool now = _window.ViewModel.Settings.HiddenExtras.Contains(id);
            if (now != before) AnnounceExtraHidden(id, now);
        };
    }
}
