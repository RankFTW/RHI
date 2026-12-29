// HsfService.FgEngine.cs: HSF's frame generation engine (HSF.ini [HSF] FgEngine): dlssg = NVIDIA's DLSS-G
// (default), xemfg = Intel's XeSS frame generation run inside DLSS-G (experimental; from the XeMFG test build,
// Nov 2026). HSF applies it at the next launch; its own menu (FG ENGINE) writes the same key. XeMFG needs Intel's
// libxess_fg.dll 1.3.1.78 and libxell.dll beside HSF.ini (test build) or in HSF_streamline\ (as releases will ship
// them). 3x to 6x needs no unlocker since HSF 0.12 (before, Universal MFG Unlocker on every RTX card).

namespace RenoDXCommander.Services;

public partial class HsfService
{
    public const string FgEngineKey = "FgEngine";
    public const string EngineDlssg = "dlssg";
    public const string EngineXeMfg = "xemfg";
    public const string EngineAnr   = "anr";
    internal static readonly string[] XeFgFiles = ["libxess_fg.dll", "libxell.dll"];

    private static readonly byte[] s_xemfgMarker = System.Text.Encoding.ASCII.GetBytes("FgEngine=xemfg");

    /// <summary>The game's HSF add-on (or 64-bit helper for 32-bit games) knows XeMFG. Cached by size + date.</summary>
    public static bool SupportsXeMfg(string installPath, bool is32Bit)
    {
        if (string.IsNullOrEmpty(installPath)) return false;
        var dir = AddonDir(installPath);
        return AddonContains(Path.Combine(dir, AddonFileFor(is32Bit)), s_xemfgMarker)
            || AddonContains(Path.Combine(dir, StreamlineFolder, HelperExe), s_xemfgMarker);
    }

    /// <summary>Intel's XeSS frame generation files are next to HSF.ini or in HSF_streamline\.</summary>
    public static bool HasXeFgFiles(string installPath)
    {
        var dir = AddonDir(installPath);
        return XeFgFiles.All(f => File.Exists(Path.Combine(dir, f)) || File.Exists(Path.Combine(dir, StreamlineFolder, f)));
    }

    /// <summary>The game's engine (dlssg when unset or unknown).</summary>
    public static string ReadFgEngine(string installPath)
    {
        try
        {
            var ini = IniPath(installPath);
            if (!File.Exists(ini)) return EngineDlssg;
            bool inHsf = false;
            foreach (var raw in File.ReadAllLines(ini))
            {
                var t = raw.Trim();
                if (t.StartsWith('[') && t.EndsWith(']')) { inHsf = t[1..^1].Trim().Equals("HSF", StringComparison.OrdinalIgnoreCase); continue; }
                int eq = t.IndexOf('=');
                if (inHsf && eq > 0 && t[..eq].Trim().Equals(FgEngineKey, StringComparison.OrdinalIgnoreCase))
                {
                    var val = t[(eq + 1)..].Trim();
                    if (val.Equals(EngineXeMfg, StringComparison.OrdinalIgnoreCase)) return EngineXeMfg;
                    if (val.Equals(EngineAnr, StringComparison.OrdinalIgnoreCase)) return EngineAnr;
                    return EngineDlssg;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return EngineDlssg;
    }

    /// <summary>Sets [HSF] FgEngine (one line; the rest of HSF.ini untouched). False if it couldn't be written.</summary>
    public bool WriteFgEngine(string installPath, string engine)
    {
        var ini = IniPath(installPath);
        try
        {
            var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
            IniSet(lines, "HSF", FgEngineKey, engine);
            File.WriteAllText(ini, string.Join("\r\n", lines) + "\r\n");
            _crashReporter.Log($"[HsfService.WriteFgEngine] {FgEngineKey}={engine} → '{ini}'");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashReporter.Log($"[HsfService.WriteFgEngine] '{ini}' — {ex.Message}");
            return false;
        }
    }
}
