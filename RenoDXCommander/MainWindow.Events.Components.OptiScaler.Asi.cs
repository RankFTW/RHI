// MainWindow.Events.Components.OptiScaler.Asi.cs — "Load OptiScaler as ASI" cell of the OptiScaler cog.
// Same idea as "Load ReShade as ASI": RHI renames OptiScaler to OptiScaler.asi; an ASI loader has to load it.

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander;

public sealed partial class MainWindow
{
    /// <summary>
    /// The Off / On cell. On renames OptiScaler to OptiScaler.asi and greys out <paramref name="dllCombo"/>;
    /// Off goes back to the default DLL name. Warns when no ASI loader is installed in the game.
    /// </summary>
    private OsCell BuildOsAsiCell(CogDialog cog, GameCardViewModel card, ComboBox dllCombo, DetailPanelBuilder dp)
    {
        var asiName = OptiScalerService.AsiName;
        ComboBox? asiCombo = null;
        bool reverting = false;
        asiCombo = CogDialog.MakeCombo(new[] { "Off", "On" }, ViewModel.GetOsAsiMode(card.GameName) ? 1 : 0);
        asiCombo.SelectionChanged += (_, _) =>
        {
            if (reverting || asiCombo.SelectedIndex < 0) return;
            _ = ApplyAsync(asiCombo.SelectedIndex == 1);
        };

        async Task ApplyAsync(bool on)
        {
            try
            {
                cog.ClearStatus();
                asiCombo.IsEnabled = false;
                var error = await ViewModel.SetOsAsiModeAsync(card, on);
                if (error != null)
                {
                    cog.SetError(error);
                    reverting = true;
                    asiCombo.SelectedIndex = on ? 0 : 1;
                    reverting = false;
                    return;
                }

                (dllCombo.Tag as Action)?.Invoke(); // shows the new name, greyed out while On
                card.NotifyAll();
                dp.UpdateDetailComponentRows(card);
                dp.QueueOverridesRebuild(card.GameName);

                bool installed = card.IsOsInstalled;
                if (!on)
                {
                    cog.SetSuccess(installed ? $"OptiScaler is back to {card.OsInstalledFile}." : "OptiScaler will be installed under its normal DLL name.");
                    return;
                }

                var done = installed ? $"OptiScaler is now {asiName}." : $"OptiScaler will be installed as {asiName}.";
                if (string.IsNullOrEmpty(ViewModel.GetUalInstalledAs(card.GameName, card.Source ?? "")))
                    cog.SetError(done + " No ASI loader is installed in this game, so OptiScaler won't load until you install one (ASI Loader in Extras).");
                else if (ViewModel.GetRsAsiMode(card.GameName, card.Source ?? ""))
                    cog.SetError(done + " ReShade is also loaded as ASI. If OptiScaler or ReShade misbehaves, turn one of them back to a DLL name.");
                else
                    cog.SetSuccess(done);
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[MainWindow.BuildOsAsiCell] ASI mode change failed — {ex}");
                cog.SetError($"Couldn't change Load as ASI: {ex.Message}");
            }
            finally
            {
                asiCombo.IsEnabled = true;
            }
        }

        return new OsCell("Load as ASI",
            $"On renames OptiScaler to {asiName} so an ASI loader (such as ASI Loader in Extras) loads it. "
            + "RHI doesn't install a loader for you. Installs and updates keep the name, and the DLL name is greyed out while this is on. "
            + "Off goes back to the default DLL name.",
            asiCombo, Ungated: true);
    }
}
