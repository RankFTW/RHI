using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using static RenoDXCommander.Services.Localization;

namespace RenoDXCommander.Services;

internal sealed record StickSettings(bool Enabled = true, string Shape = "circle",
    double Left = 0, double LeftBuffer = 0, double Right = 0, double RightBuffer = 0)
{
    internal bool Valid => Shape is "circle" or "square" or "cross"
        && Left is >= 0 and <= 100 && Right is >= 0 and <= 100
        && LeftBuffer is >= 0 and <= 100 && RightBuffer is >= 0 and <= 100;
}

internal sealed record StickProfile(string Dll, bool Is32Bit, StickSettings Settings, string Hash);

/// <summary>The game-local profile moves with the game. Never adopt a foreign proxy or its .original.</summary>
internal static class AntiDeadzoneService
{
    internal const string Name = "Anti-Deadzone";
    internal const string Ini = "RHI.AntiDeadzone.ini";
    internal static readonly string[] Names = ["xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll", "dinput8.dll", "version.dll"];
    private static readonly Lock Gate = new();

    internal static string Suggest(string dir)
    {
        var exe = new PeHeaderService().FindGameExe(dir);
        return exe == null ? Names[0] : GraphicsApiDetector.ImportedXInput(exe) ?? Names[0];
    }

    internal static byte[] Binary(string dll, bool x86)
    {
        string file = dll is "xinput1_3.dll" or "xinput1_4.dll" ? "xinput.dll" : dll;
        using var resource = typeof(AntiDeadzoneService).Assembly.GetManifestResourceStream(
            $"RHI.AntiDeadzone.{(x86 ? "x86" : "x64")}.{file}") ?? throw new InvalidDataException(file);
        using var output = new MemoryStream();
        resource.CopyTo(output);
        return output.ToArray();
    }

    private static void CheckFolder(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir) || !Directory.Exists(dir))
            throw new IOException(L("No install path. Pick the game folder first."));
        if (XboxPaths.IsWindowsApps(Path.GetFullPath(dir)))
            throw new IOException(L("RHI can't write into Game Pass / Microsoft Store (WindowsApps) folders."));
    }

    private static IOException Conflict(string name) =>
        new(L("RHI cannot safely replace or remove {0}. Check the game folder for another mod or backup.", name));

    private static bool Plain(string path) => File.Exists(path) &&
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;

    internal static StickProfile? Read(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return null;
        string ini = Path.Combine(dir, Ini);
        if (!File.Exists(ini)) return null;
        if (!Plain(ini) || new FileInfo(ini).Length > 4096) throw Conflict(Ini);
        using var stream = new FileStream(ini, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(stream);
        if (reader.ReadLine() != "[AntiDeadzone]") throw Conflict(Ini);
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var pair = line.Split('=', 2);
            if (pair.Length != 2 || !map.TryAdd(pair[0], pair[1])) throw Conflict(Ini);
        }
        string Get(string key) => map.TryGetValue(key, out var v) ? v : throw Conflict(Ini);
        double Number(string key) => double.TryParse(Get(key), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var n) ? n : throw Conflict(Ini);
        string dll = Get("RhiProxy");
        var settings = new StickSettings(Get("Enabled") == "1", Get("Shape"), Number("LeftAntiDeadzone"),
            Number("LeftBuffer"), Number("RightAntiDeadzone"), Number("RightBuffer"));
        if (map.Count != 9 || Get("RhiSha256").Length != 64 || !Names.Contains(dll) || !settings.Valid || Get("Enabled") is not ("1" or "0")
            || Get("Bits") is not ("32" or "64")) throw Conflict(Ini);
        return new(dll, Get("Bits") == "32", settings, Get("RhiSha256"));
    }

    internal static StickProfile? Detect(string? dir)
    {
        try { return Read(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[AntiDeadzoneService.Detect] {ex.Message}");
            return null;
        }
    }

    private static void Write(string dir, StickProfile p, bool replace)
    {
        var s = p.Settings;
        if (!s.Valid) throw Conflict(Ini);
        var path = Path.Combine(dir, Ini);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            string[] lines =
            [
                "[AntiDeadzone]", $"RhiProxy={p.Dll}", $"RhiSha256={p.Hash}",
                $"Bits={(p.Is32Bit ? 32 : 64)}", $"Enabled={(s.Enabled ? 1 : 0)}", $"Shape={s.Shape}",
                FormattableString.Invariant($"LeftAntiDeadzone={s.Left:0.###}"),
                FormattableString.Invariant($"LeftBuffer={s.LeftBuffer:0.###}"),
                FormattableString.Invariant($"RightAntiDeadzone={s.Right:0.###}"),
                FormattableString.Invariant($"RightBuffer={s.RightBuffer:0.###}"),
            ];
            File.WriteAllLines(temp, lines, Encoding.ASCII);
            File.Move(temp, path, replace);
        }
        finally { File.Delete(temp); }
    }

    internal static StickProfile Install(string dir, string dll, bool x86, StickSettings settings)
    {
        lock (Gate)
        {
            CheckFolder(dir);
            if (!Names.Contains(dll) || !settings.Valid) throw Conflict(dll);
            var proxy = Path.Combine(dir, dll);
            foreach (var path in new[] { proxy, proxy + ".original", Path.Combine(dir, Ini) })
                if (Path.Exists(path)) throw Conflict(Path.GetFileName(path));
            byte[] data = Binary(dll, x86);
            var profile = new StickProfile(dll, x86, settings, Convert.ToHexString(SHA256.HashData(data)));
            using (new FileStream(proxy + ".original", FileMode.CreateNew, FileAccess.Write)) { }
            bool created = false;
            try
            {
                using (var file = new FileStream(proxy, FileMode.CreateNew, FileAccess.Write))
                {
                    created = true;
                    file.Write(data);
                }
                Write(dir, profile, false);
                return profile;
            }
            catch
            {
                if (created) File.Delete(proxy);
                File.Delete(proxy + ".original");
                throw;
            }
        }
    }

    internal static StickProfile Save(string dir, Func<StickSettings, StickSettings> change)
    {
        lock (Gate)
        {
            CheckFolder(dir);
            var current = Read(dir) ?? throw Conflict(Ini);
            var next = current with { Settings = change(current.Settings) };
            Write(dir, next, true);
            return next;
        }
    }

    internal static bool Owns(string dir, StickProfile profile)
    {
        string? path = FileHelper.SafeCombine(dir, profile.Dll);
        if (path == null || !Names.Contains(profile.Dll) || !Plain(path) || !Plain(path + ".original")
            || new FileInfo(path + ".original").Length != 0) return false;
        // Match the installed build even after RHI ships a newer proxy.
        if (System.Diagnostics.FileVersionInfo.GetVersionInfo(path).InternalName != "RHI.AntiDeadzone") return false;
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file)) == profile.Hash;
    }

    internal static void Remove(string dir)
    {
        lock (Gate)
        {
            CheckFolder(dir);
            if (Read(dir) is not { } p) return;
            var proxy = FileHelper.SafeCombine(dir, p.Dll) ?? throw Conflict(Ini);
            var marker = proxy + ".original";
            if (!Plain(marker) || new FileInfo(marker).Length != 0) throw Conflict(p.Dll);
            if (Path.Exists(proxy))
            {
                if (!Owns(dir, p)) throw Conflict(p.Dll);
                File.Delete(proxy);
            }
            File.Delete(Path.Combine(dir, Ini));
            File.Delete(marker);
        }
    }
}
