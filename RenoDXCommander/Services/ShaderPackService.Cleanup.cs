using System.Collections.Concurrent;

namespace RenoDXCommander.Services;

public partial class ShaderPackService
{
    private static readonly ConcurrentDictionary<string, object> ShaderFolders = new(StringComparer.OrdinalIgnoreCase);
    private static object FolderGate(string gameDir) =>
        ShaderFolders.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDir)), _ => new object());

    private static void RemoveEmptyShaderDirs(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var name in new[] { "Shaders", "Textures" })
        {
            var path = Path.Combine(root, name);
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }
        if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
    }

    // Recursive deletion can erase the ownership marker before encountering a locked effect.
    private static void DeleteManagedContents(string root)
    {
        var marker = Path.Combine(root, ManagedMarkerFileName);
        if (!File.Exists(marker)) throw new IOException($"Missing ownership marker in {root}.");
        foreach (var file in Directory.GetFiles(root))
            if (!file.Equals(marker, StringComparison.OrdinalIgnoreCase)) File.Delete(file);
        foreach (var directory in Directory.GetDirectories(root)) Directory.Delete(directory, recursive: true);
        File.Delete(marker);
        try { Directory.Delete(root); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (Directory.Exists(root)) File.WriteAllText(marker, ManagedMarkerContent);
            throw;
        }
    }

    private ShaderSyncResult TurnShadersOff(string gameDir, Action? finishInstall)
    {
        var root = Path.Combine(gameDir, GameReShadeShaders);
        var original = Path.Combine(gameDir, GameReShadeOriginal);
        string? pending = null;
        bool restored = false;
        try
        {
            if (IsManagedByRdxc(gameDir))
            {
                if (finishInstall == null)
                    DeleteManagedContents(root);
                else
                {
                    // Keep the previous tree intact until the new proxy and record are durable.
                    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                        if (InstallFolderMover.TryOpenExclusiveError(file) is { } error) throw error;
                    var temp = root + ".rhi-off-" + Guid.NewGuid().ToString("N");
                    Directory.Move(root, temp);
                    pending = temp;
                }
            }
            if (Directory.Exists(original))
            {
                if (Directory.Exists(root)) throw new IOException("Cannot restore reshade-shaders-original over an existing user folder.");
                Directory.Move(original, root);
                restored = true;
            }
            finishInstall?.Invoke();
        }
        catch (Exception ex)
        {
            if (restored) Directory.Move(root, original);
            if (pending != null) Directory.Move(pending, root);
            if (ex is not (IOException or UnauthorizedAccessException)) throw;
            CrashReporter.Log($"[ShaderPackService.TurnShadersOff] {gameDir} — {ex.Message}");
            return ShaderSyncResult.Failed($"Could not finish shader cleanup: {ex.Message}");
        }
        if (pending != null)
        {
            try { DeleteManagedContents(pending); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { CrashReporter.Log($"[ShaderPackService.TurnShadersOff] Retained old folder {pending} — {ex.Message}"); }
        }
        return new ShaderSyncResult();
    }
}
