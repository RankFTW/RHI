using RenoDXCommander.Models;
using RenoDXCommander.Services;

namespace RenoDXCommander.ViewModels;

public partial class MainViewModel
{
    internal static void CaptureUpdateFlags(GameCardViewModel c, Dictionary<string, string> updateSnapshot)
    {
        var compositeKey = GameKey.FromCard(c.GameName, c.Source).ToKey();
        var flags = new List<string>();
        if (c.Status == GameStatus.UpdateAvailable && !c.IsExternalOnly) flags.Add("RDX");
        if (c.RsStatus == GameStatus.UpdateAvailable) flags.Add("RS");
        if (c.UlStatus == GameStatus.UpdateAvailable) flags.Add("UL");
        if (c.DcStatus == GameStatus.UpdateAvailable) flags.Add("DC");
        if (c.OsStatus == GameStatus.UpdateAvailable) flags.Add("OS");
        if (c.RefStatus == GameStatus.UpdateAvailable) flags.Add("REF");
        if (c.DxvkStatus == GameStatus.UpdateAvailable) flags.Add("DXVK");
        if (c.LumaStatus == GameStatus.UpdateAvailable) flags.Add("LUMA");
        if (c.DofFixStatus == GameStatus.UpdateAvailable) flags.Add("DOF");
        if (flags.Count > 0) updateSnapshot[compositeKey] = string.Join(",", flags);
    }

    internal static void RestoreUpdateFlags(GameCardViewModel card, IReadOnlyDictionary<string, string>? snapshot,
        Func<GameCardViewModel, bool> isUlPinned, bool cached = false)
    {
        if (snapshot == null || !snapshot.TryGetValue(GameKey.FromCard(card.GameName, card.Source).ToKey(), out var flags))
            return;

        foreach (var flag in flags.Split(',', StringSplitOptions.TrimEntries))
        {
            switch (flag)
            {
                case "RDX" when card.Status == GameStatus.Installed && !card.IsExternalOnly && !card.ExcludeFromUpdateAllRenoDx:
                    card.Status = GameStatus.UpdateAvailable;
                    break;
                case "RS" when card.RsStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllReShade:
                    card.RsStatus = GameStatus.UpdateAvailable;
                    break;
                case "UL" when card.UlStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllUl && !isUlPinned(card):
                    card.UlStatus = GameStatus.UpdateAvailable;
                    break;
                case "DC" when card.DcStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllDc:
                    card.DcStatus = GameStatus.UpdateAvailable;
                    break;
                case "OS" when card.OsStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllOs:
                    card.OsStatus = GameStatus.UpdateAvailable;
                    break;
                case "REF" when card.RefStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllRef:
                    card.RefStatus = GameStatus.UpdateAvailable;
                    break;
                case "DXVK" when card.DxvkStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllDxvk:
                    card.DxvkStatus = GameStatus.UpdateAvailable;
                    break;
                // Cached Luma records without a known Nexus file need a fresh check.
                case "LUMA" when card.LumaStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllLuma
                    && (!cached || card.LumaRecord?.NexusFileId != null):
                    card.LumaStatus = GameStatus.UpdateAvailable;
                    break;
                case "DOF" when card.DofFixStatus == GameStatus.Installed && !card.ExcludeFromUpdateAllDofFix:
                    card.DofFixStatus = GameStatus.UpdateAvailable;
                    break;
            }
        }
    }
}
