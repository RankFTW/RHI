// DgVoodooReShade.cs — ReShade beside dgVoodoo2. dgVoodoo2 takes d3d9.dll, so a ReShade that was there runs as
// dxgi.dll (on dgVoodoo2's DirectX 11 output) and goes back to the game's own name when dgVoodoo2 is removed.
// File work only: the callers update the ReShade record.

namespace RenoDXCommander.Services;

internal static class DgVoodooReShade
{
    private const string Dxgi = "dxgi.dll";

    /// <summary>
    /// True when deploying dgVoodoo2 would lose the ReShade at <paramref name="d3d9Path"/>: its <c>.original</c> already
    /// holds another file (the game's own, or a 0-byte sentinel), so the deploy makes no backup.
    /// </summary>
    internal static bool WouldBeLost(string d3d9Path, Func<string, bool> isReShade)
    {
        var original = d3d9Path + ".original";
        return File.Exists(d3d9Path) && File.Exists(original) && isReShade(d3d9Path) && !isReShade(original);
    }

    /// <summary>
    /// After dgVoodoo2 was removed: gets ReShade from dxgi.dll back to <paramref name="nativeName"/>, the name a normal
    /// install uses in this game. When removing dgVoodoo2 restored ReShade as d3d9.dll, the dxgi.dll copy is deleted;
    /// when the name is free, dxgi.dll is moved there. A file dxgi.dll had replaced goes back. Returns ReShade's new
    /// name, or null when it stays dxgi.dll (another file has the name, dgVoodoo2 couldn't be removed, or dxgi.dll is
    /// the game's normal name). Throws when a file can't be moved.
    /// </summary>
    internal static string? ReturnToNativeName(string installPath, string nativeName, Func<string, bool> isReShade)
    {
        var d3d9 = Path.Combine(installPath, DgVoodooService.D3D9Dll);
        var dxgi = Path.Combine(installPath, Dxgi);
        string newName;
        if (File.Exists(d3d9))
        {
            if (DgVoodooService.IsDgVoodooDll(d3d9) || !isReShade(d3d9)) return null;
            if (File.Exists(dxgi) && isReShade(dxgi)) File.Delete(dxgi);
            newName = "d3d9.dll";
        }
        else
        {
            bool native = nativeName.Equals("d3d9.dll", StringComparison.OrdinalIgnoreCase)
                       || nativeName.Equals("d3d8.dll", StringComparison.OrdinalIgnoreCase);
            var target = Path.Combine(installPath, nativeName);
            if (!native || File.Exists(target) || !File.Exists(dxgi) || !isReShade(dxgi)) return null;
            File.Move(dxgi, target);
            newName = nativeName;
        }

        if (!File.Exists(dxgi))
        {
            AuxInstallService.RestoreForeignDll(dxgi);
            var sentinel = dxgi + ".original";
            if (File.Exists(sentinel) && !AuxInstallService.HasRealBackup(dxgi)) File.Delete(sentinel);
        }
        return newName;
    }
}
