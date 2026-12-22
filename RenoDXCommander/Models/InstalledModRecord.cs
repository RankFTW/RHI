namespace RenoDXCommander.Models;

public class InstalledModRecord
{
    public string GameName { get; set; } = "";
    public string InstallPath { get; set; } = "";
    /// <summary>Store/platform where this game is installed (Steam, Xbox, Epic, etc.).</summary>
    public string Store { get; set; } = "";
    public string AddonFileName { get; set; } = "";
    public string? FileHash { get; set; }
    public DateTime InstalledAt { get; set; }
    public string? SnapshotUrl { get; set; }
    /// <summary>Last-Modified header from the snapshot at time of last check.</summary>
    public DateTime? SnapshotLastModified { get; set; }
    /// <summary>
    /// Content-Length of the remote snapshot recorded at install time.
    /// CheckForUpdateAsync compares current remote Content-Length against this — stable
    /// across relaunches regardless of local file copy or filesystem behaviour.
    /// </summary>
    public long? RemoteFileSize { get; set; }

    /// <summary>
    /// Whether Engine.ini HDR settings are enabled for this game.
    /// Only relevant for UE-Extended games. Default true (deploy on install/update).
    /// Set to false when user disables via the RenoDX cog dialog.
    /// </summary>
    public bool EngineIniHdr { get; set; } = true;

    /// <summary>
    /// Whether Engine.ini r.LUT.UpdateEveryFrame=1 is enabled for this game.
    /// Applies to all Unreal Engine games with RenoDX. Default true.
    /// Set to false when user disables via the RenoDX cog dialog.
    /// </summary>
    public bool EngineIniLut { get; set; } = true;

    /// <summary>
    /// Nexus Mods file_id that was installed, for accurate update detection.
    /// Null for mods installed before Nexus integration or via drag-drop.
    /// </summary>
    public int? NexusFileId { get; set; }

    /// <summary>
    /// Version that was installed before this install replaced it.
    /// Populated transiently at install time for the UpdateLog — not persisted to JSON.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PreviousVersion { get; set; }

    /// <summary>
    /// The add-on this install replaced, when its file couldn't be deleted (in use). Set at install time for the
    /// message shown to the user — not persisted to JSON.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LeftoverAddon { get; set; }

    /// <summary>
    /// The name the add-on this install replaced was renamed to, when RHI hadn't downloaded it (ReShade doesn't load
    /// it under that name). Set at install time for the message shown to the user — not persisted to JSON.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? KeptAddon { get; set; }

    /// <summary>
    /// RHI downloaded this add-on itself. False for one the user dropped on RHI or put in the folder by hand: those
    /// records have no hash, and the file may be the user's only copy.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool DownloadedByRhi => NexusFileId != null || (SnapshotUrl != null && FileHash != null);
}
