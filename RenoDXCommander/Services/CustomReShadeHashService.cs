// CustomReShadeHashService.cs — Detects when custom ReShade DLLs in the Custom folder
// have been updated by the user and triggers redeployment to all games using them.

using System.Security.Cryptography;
using System.Text.Json;
using RenoDXCommander.Models;
using RenoDXCommander.ViewModels;

namespace RenoDXCommander.Services;

/// <summary>
/// Tracks SHA256 hashes of custom ReShade DLLs in the Custom\ReShade folder.
/// On check, compares current hashes against stored state and redeploys changed DLLs
/// to all games using the Custom RS channel (DX → file copy, Vulkan → CopyFileWithElevation).
/// </summary>
public class CustomReShadeHashService
{
    private static readonly string HashFilePath = Path.Combine(
        DlssStreamlineService.RsCustomDir, "custom_reshade_hashes.json");

    /// <summary>Entries in the hash file for builds not yet in the Vulkan layer ('|' can't be in a file name).</summary>
    private const string LayerPendingPrefix = "layer|";

    private readonly IGameNameService _gameNameService;
    private readonly ICrashReporter _crashReporter;

    /// <summary>DLL + hash already tried for the Vulkan layer in this session (see CheckAndRedeploy).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _layerAttempts = new(StringComparer.OrdinalIgnoreCase);

    public CustomReShadeHashService(IGameNameService gameNameService, ICrashReporter crashReporter)
    {
        _gameNameService = gameNameService;
        _crashReporter = crashReporter;
    }

    /// <summary>
    /// Ensures the hash file exists. If missing, creates it with current hashes (no redeploy).
    /// Call on app startup to establish the baseline.
    /// </summary>
    public void EnsureInitialized()
    {
        if (File.Exists(HashFilePath)) return;

        var customDir = DlssStreamlineService.RsCustomDir;
        if (!Directory.Exists(customDir)) return;

        var dllFiles = Directory.GetFiles(customDir, "*.dll");
        if (dllFiles.Length == 0) return;

        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dllPath in dllFiles)
        {
            var filename = Path.GetFileName(dllPath);
            hashes[filename] = ComputeSha256(dllPath);
        }

        SaveHashes(hashes);
        _crashReporter.Log($"[CustomReShadeHashService] Initialized hash file with {hashes.Count} DLL(s)");
    }

    /// <summary>
    /// Checks all DLLs in the Custom\ReShade folder for changes and redeploys where needed.
    /// Returns the number of games redeployed to. Only a check the user started (<paramref name="userStarted"/>: Refresh)
    /// may ask for administrator rights, which the shared Vulkan layer needs. <paramref name="layerWaiting"/> gets the
    /// Vulkan games whose layer wasn't replaced because RHI has no administrator rights.
    /// </summary>
    public int CheckAndRedeploy(IReadOnlyList<GameCardViewModel> allCards, bool userStarted, Action<IReadOnlyList<GameCardViewModel>>? layerWaiting = null)
    {
        var customDir = DlssStreamlineService.RsCustomDir;
        if (!Directory.Exists(customDir)) return 0;

        var dllFiles = Directory.GetFiles(customDir, "*.dll");
        if (dllFiles.Length == 0) return 0;

        // Load stored hashes
        var storedHashes = LoadHashes();

        // Compute current hashes
        var currentHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dllPath in dllFiles)
        {
            var filename = Path.GetFileName(dllPath);
            currentHashes[filename] = ComputeSha256(dllPath);
        }

        // Find changed files
        var changedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (filename, hash) in currentHashes)
        {
            if (!storedHashes.TryGetValue(filename, out var storedHash) || !string.Equals(hash, storedHash, StringComparison.Ordinal))
            {
                changedFiles.Add(filename);
            }
        }

        // DLLs already copied to the DirectX games whose Vulkan layer copy is still to be done
        var layerPending = currentHashes.Keys.Where(f => storedHashes.ContainsKey(LayerPendingPrefix + f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (changedFiles.Count == 0 && layerPending.Count == 0) return 0;

        if (changedFiles.Count > 0) _crashReporter.Log($"[CustomReShadeHashService] {changedFiles.Count} custom DLL(s) changed: {string.Join(", ", changedFiles)}");

        int redeployCount = 0;
        // DLLs whose copy failed somewhere (game running): their old hash is kept so the next check retries
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Find all games using Custom channel and determine which custom DLL they use
        var customGames = GetCustomChannelGames(allCards);

        bool layerDone = false; // one layer for every Vulkan game
        foreach (var (card, selectedDll) in customGames)
        {
            if (!changedFiles.Contains(selectedDll) && !(card.RequiresVulkanInstall && layerPending.Contains(selectedDll))) continue;
            if (string.IsNullOrEmpty(card.InstallPath)) continue;

            var sourcePath = AuxInstallService.GetCustomReShadePathForFile(selectedDll);
            if (!File.Exists(sourcePath)) continue;

            if (card.RequiresVulkanInstall)
            {
                // Vulkan: update the global layer
                if (layerDone || VulkanLayerService.Is32BitDll(sourcePath)) continue;
                layerDone = true;
                if (!VulkanLayerService.CustomLayerDiffers(sourcePath)) continue; // no layer, or it has this build
                bool isAdmin = VulkanLayerService.IsRunningAsAdmin();
                bool gameRunning = allCards.Any(c => c.RequiresVulkanInstall && c.IsRunning && !AuxInstallService.HasBridgeReShade(c.InstallPath));
                // Without admin rights each build is tried once per session: a declined prompt must not come back at every Refresh
                if (MayReplaceLayer(isAdmin, userStarted, gameRunning)
                    && (isAdmin || _layerAttempts.TryAdd($"{selectedDll}|{currentHashes[selectedDll]}", true)))
                {
                    try
                    {
                        if (VulkanLayerService.CopyCustomToLayer(sourcePath)) redeployCount++;
                        _crashReporter.Log($"[CustomReShadeHashService] Redeployed '{selectedDll}' to Vulkan layer");
                        continue;
                    }
                    catch (Exception ex)
                    {
                        _crashReporter.Log($"[CustomReShadeHashService] Failed to redeploy Vulkan layer — {ex.Message}");
                    }
                }
                // Remembered apart from the DLL's own hash, so the DirectX games aren't copied to again
                currentHashes[LayerPendingPrefix + selectedDll] = currentHashes[selectedDll];
                _crashReporter.Log($"[CustomReShadeHashService] '{selectedDll}' still has to go into the Vulkan layer (admin={isAdmin}, Refresh={userStarted}, Vulkan game running={gameRunning})");
                if (!isAdmin) layerWaiting?.Invoke(customGames.Where(g => g.card.RequiresVulkanInstall).Select(g => g.card).ToList());
            }
            else
            {
                // DX: copy directly to the game's install path
                try
                {
                    var record = card.RsRecord;
                    if (record == null) continue;

                    var destPath = FileHelper.SafeCombine(card.InstallPath, record.InstalledAs);
                    // Never re-create a ReShade DLL the user removed by hand
                    if (destPath == null || !File.Exists(destPath)) continue;
                    File.Copy(sourcePath, destPath, overwrite: true);
                    redeployCount++;
                    _crashReporter.Log($"[CustomReShadeHashService] Redeployed '{selectedDll}' to '{card.GameName}'");
                }
                catch (Exception ex)
                {
                    failed.Add(selectedDll);
                    _crashReporter.Log($"[CustomReShadeHashService] Failed to redeploy to '{card.GameName}' — {ex.Message}");
                }
            }
        }

        // Save the new hashes, except for DLLs that failed to copy somewhere: those keep their old hash
        // (or none), so the next check sees them as changed and tries again
        foreach (var f in failed)
            if (storedHashes.TryGetValue(f, out var old)) currentHashes[f] = old; else currentHashes.Remove(f);
        if (failed.Count > 0)
            _crashReporter.Log($"[CustomReShadeHashService] Will retry next check: {string.Join(", ", failed)}");
        SaveHashes(currentHashes);
        _crashReporter.Log($"[CustomReShadeHashService] Hashes updated. Redeployed to {redeployCount} game(s).");

        return redeployCount;
    }

    /// <summary>
    /// The layer needs administrator rights: without them only a check the user started may ask. A running Vulkan game
    /// holds the layer DLL open, so the copy would fail.
    /// </summary>
    internal static bool MayReplaceLayer(bool isAdmin, bool userStarted, bool vulkanGameRunning) =>
        !vulkanGameRunning && (isAdmin || userStarted);

    /// <summary>
    /// Returns all games on Custom channel paired with the DLL filename they use.
    /// </summary>
    private List<(GameCardViewModel card, string dllFilename)> GetCustomChannelGames(IReadOnlyList<GameCardViewModel> allCards)
    {
        var results = new List<(GameCardViewModel, string)>();
        var selections = _gameNameService.CustomReShadeSelection;

        foreach (var card in allCards)
        {
            if (card.RsStatus == GameStatus.NotInstalled) continue;
            if (card.IsHidden) continue; // hidden games are left alone

            if (!IsOnCustomChannel(card, _gameNameService.ReShadeChannelOverrides)) continue;

            // Determine which DLL this game uses — try composite key first, fall back to name-only
            string dllFilename;
            var compositeKey = GameKey.FromCard(card.GameName, card.Source).ToKey();
            if (selections.TryGetValue(compositeKey, out var selected) && !string.IsNullOrEmpty(selected))
            {
                dllFilename = selected;
            }
            else if (selections.TryGetValue(card.GameName, out selected) && !string.IsNullOrEmpty(selected))
            {
                dllFilename = selected;
            }
            else
            {
                // Fallback: use ReShade64.dll or ReShade32.dll based on bitness
                dllFilename = card.Is32Bit ? AuxInstallService.RsStaged32 : AuxInstallService.RsStaged64;
            }

            results.Add((card, dllFilename));
        }

        return results;
    }

    /// <summary>
    /// True when the game runs the user's own ReShade DLL. A Vulkan game has no install record (the layer is shared),
    /// so its saved channel decides.
    /// </summary>
    internal static bool IsOnCustomChannel(GameCardViewModel card, IReadOnlyDictionary<string, string> channelOverrides)
    {
        string? channel = card.RsRecord?.Channel;
        if (card.RequiresVulkanInstall
            && !channelOverrides.TryGetValue(GameKey.FromCard(card.GameName, card.Source ?? "").ToKey(), out channel))
            channelOverrides.TryGetValue(card.GameName, out channel); // older settings
        return string.Equals(channel, AuxInstallService.ChannelCustom, StringComparison.OrdinalIgnoreCase)
            && !AuxInstallService.HasBridgeReShade(card.InstallPath);
    }

    private static Dictionary<string, string> LoadHashes()
    {
        if (!File.Exists(HashFilePath)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var json = File.ReadAllText(HashFilePath);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                ?? new(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static void SaveHashes(Dictionary<string, string> hashes)
    {
        try
        {
            var dir = Path.GetDirectoryName(HashFilePath);
            if (dir != null) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(hashes, new JsonSerializerOptions { WriteIndented = true });
            FileHelper.WriteAllTextAtomic(HashFilePath, json, "CustomReShadeHashService.SaveHashes");
        }
        catch (Exception ex) { CrashReporter.Log($"[CustomReShadeHashService.SaveHashes] Failed to save hash file — {ex.Message}"); }
    }

    private static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }
}
