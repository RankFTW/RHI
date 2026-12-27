using RenoDXCommander.Models;
using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

[Collection(SettingsFileCollection.Name)]
public class MassDeployTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly Dictionary<string, byte[]?> _originals = new();

    private void Seed(string file, string content)
    {
        Assert.StartsWith(TestEnvironment.DataDir, file, StringComparison.OrdinalIgnoreCase);
        _originals.Add(file, File.Exists(file) ? File.ReadAllBytes(file) : null);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    public void Dispose()
    {
        foreach (var (file, bytes) in _originals)
            if (bytes == null) File.Delete(file);
            else File.WriteAllBytes(file, bytes);
        _root.Delete(true);
    }

    private GameCardViewModel Card(string source) => new()
    {
        GameName = "Control", Source = source, InstallPath = _root.CreateSubdirectory(source).FullName,
        RsStatus = GameStatus.UpdateAvailable
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyCopiedFilesReachShaderResolver(bool reverse)
    {
        string[] presets = ["first.ini", "second.ini"];
        foreach (string file in presets) Seed(Path.Combine(PresetPopupHelper.PresetsDir, file), file);
        var full = Card("Steam");
        var partial = Card("GOG");
        var failed = Card("Epic");
        // A directory blocking the destination filename forces File.Copy to fail, even when elevated.
        Directory.CreateDirectory(Path.Combine(partial.InstallPath, presets[0]));
        foreach (string file in presets) Directory.CreateDirectory(Path.Combine(failed.InstallPath, file));
        var cards = new[] { full, partial, failed };
        if (reverse) Array.Reverse(cards);
        var batch = MassDeployHandler.CopyBatch(cards, presets);
        Assert.Equal((1, 1, 1), (batch.Full, batch.Partial, batch.Failed));
        var applied = new Dictionary<GameCardViewModel, string[]> { [failed] = ["unchanged"] };
        await batch.ApplyShadersAsync((card, paths) =>
        {
            applied[card] = paths.Select(File.ReadAllText).ToArray();
            return Task.CompletedTask;
        });
        Assert.Equal(presets, applied[full]);
        Assert.Equal(new[] { "second.ini" }, applied[partial]);
        Assert.Equal(new[] { "unchanged" }, applied[failed]);
        Assert.Empty(Directory.GetFiles(failed.InstallPath));
        var none = MassDeployHandler.CopyBatch([failed], presets);
        Assert.Empty(none.Copied);
        Assert.Equal(1, none.Failed);
    }

    [Fact]
    public void EligibilityHonoursStatusVisibilityFolderAndStoreLock()
    {
        Seed(AuxInstallService.RsIniPath, "[GENERAL]\nMarker=1");
        var current = Card("Steam");
        current.RsStatus = GameStatus.Installed;
        var outdated = Card("GOG");
        var locked = Card("Epic");
        var hidden = Card("Hidden");
        hidden.IsHidden = true;
        var luma = Card("Luma");
        luma.RsStatus = GameStatus.NotInstalled;
        luma.LumaStatus = GameStatus.Installed;
        luma.LumaMod = new LumaMod();
        Assert.True(luma.IsRsInstalled); // Broad UI status includes standalone Luma.
        var cards = new[] { outdated, current, hidden, luma, locked };
        foreach (var card in cards.Where(c => MassDeployHandler.EligibleForRsIni(c, (_, store) => store != "Epic")))
            AuxInstallService.RedeployReShadeIni(card.InstallPath, card.GameName, false, null, null, null);
        foreach (var c in cards)
            Assert.Equal(c == current || c == outdated, File.Exists(Path.Combine(c.InstallPath, "ReShade.ini")));
        Assert.True(MassDeployHandler.Eligible(hidden, hidden.RsStatus, preset: true));
        Assert.False(MassDeployHandler.Eligible(luma, luma.RsStatus, preset: true));
        Assert.True(MassDeployHandler.Eligible(locked, locked.RsStatus, preset: true));
        outdated.InstallPath = "";
        Assert.False(MassDeployHandler.Eligible(outdated, GameStatus.UpdateAvailable));
    }

    [Theory]
    [InlineData("Red Dead Redemption 2", true)]
    [InlineData("Red Dead Redemption 2", false)]
    [InlineData("Max Payne 3", true)]
    [InlineData("Max Payne 3", false)]
    [InlineData("Control", true)]
    [InlineData("Control", false)]
    public void RedeployMatchesInstallationForNewAndExistingIni(string name, bool vulkan)
    {
        Seed(AuxInstallService.RsIniPath, "[GENERAL]\nMarker=DX\n");
        Seed(AuxInstallService.RsVulkanIniPath, "[GENERAL]\nMarker=VK\n");
        Seed(AuxInstallService.RsRdr2IniPath, "[GENERAL]\nMarker=Dedicated\nPreprocessorDefinitions=VulkanOnly\n[INPUT]\nKeyOverlay=35,0,0,0\n");
        string single = Card("Single").InstallPath, bulk = Card("Bulk").InstallPath;
        string shots = Path.Combine(_root.FullName, name);
        const string overlay = "120,0,0,0", screenshot = "121,0,0,0";
        bool dedicated = name != "Control";
        foreach (bool existing in new[] { false, true })
        {
            if (existing)
                foreach (var dir in new[] { single, bulk })
                    File.WriteAllText(Path.Combine(dir, "ReShade.ini"), "[USER]\nPreserve=1\n[INPUT]\nKeyOverlay=1,0,0,0\n");
            if (vulkan) AuxInstallService.MergeRsVulkanIni(single, name, shots, overlay, screenshot);
            else AuxInstallService.MergeRsIni(single, shots, overlay, screenshot, name);
            AuxInstallService.RedeployReShadeIni(bulk, name, vulkan, shots, overlay, screenshot);
            var text = File.ReadAllText(Path.Combine(bulk, "ReShade.ini"));
            Assert.Equal(File.ReadAllText(Path.Combine(single, "ReShade.ini")), text);
            Assert.Contains("Marker=" + (dedicated ? "Dedicated" : vulkan ? "VK" : "DX"), text);
            Assert.Contains("KeyOverlay=" + (dedicated ? "35,0,0,0" : overlay), text);
            Assert.Contains("KeyScreenshot=" + screenshot, text);
            Assert.Contains("SavePath=" + shots, text);
            Assert.Equal(dedicated && vulkan, text.Contains("PreprocessorDefinitions="));
            if (existing) Assert.Contains("Preserve=1", text);
        }
    }
}
