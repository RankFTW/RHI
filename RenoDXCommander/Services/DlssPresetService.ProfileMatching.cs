using System.Runtime.InteropServices;
using NvAPIWrapper;
using NvAPIWrapper.DRS;
using RenoDXCommander.Models;

namespace RenoDXCommander.Services;

public partial class DlssPresetService
{
    // ── Private helpers ───────────────────────────────────────────────────────

    private uint GetPreset(string gameName, string installPath, uint settingId)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null)
            return 0;

        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.GetPreset] Lock timeout for '{gameName}' — NVAPI may be hung. Returning 0.");
            return 0;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return 0;

            var sessionHandle = GetHandlePtr(_session.Handle);
            var profileHandle = GetHandlePtr(profile.Handle);
            if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
            {
                var rawValue = GetSettingRawNvApi(sessionHandle, profileHandle, settingId);
                if (rawValue.HasValue)
                    return rawValue.Value;
            }

            return 0;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.GetPreset] Error for '{gameName}' — {ex.Message}");
            return 0;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private bool SetPreset(string gameName, string installPath, uint settingId, uint preset)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null)
            return false;

        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.SetPreset] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null)
            {
                if (!AutoCreateProfiles)
                {
                    CrashReporter.Log($"[DlssPresetService.SetPreset] No profile found for '{gameName}' (auto-create disabled)");
                    return false;
                }
                // Auto-create a profile for this game
                profile = CreateProfileForGame(gameName, installPath);
                if (profile == null)
                {
                    CrashReporter.Log($"[DlssPresetService.SetPreset] No profile found and could not create one for '{gameName}'");
                    return false;
                }
            }
            else if (AutoCreateProfiles && !string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                // Ensure the game's exe is registered in the profile's Applications list
                EnsureExeRegistered(profile, gameName, installPath);
            }

            profile.SetSetting(settingId, preset);
            _session.Save();

            CrashReporter.Log($"[DlssPresetService.SetPreset] Set 0x{settingId:X8}={preset} for '{gameName}'");
            return true;
        }
        catch (Exception ex)
        {
            // If SETTING_NOT_FOUND, try direct raw NVAPI call (bypasses NvAPIWrapper entirely)
            if (ex.Message.Contains("SETTING_NOT_FOUND"))
            {
                try
                {
                    var profile = FindProfile(gameName, installPath);
                    if (profile != null && _session != null)
                    {
                        // Get raw IntPtr handles from the NvAPIWrapper structs
                        var sessionHandle = GetHandlePtr(_session.Handle);
                        var profileHandle = GetHandlePtr(profile.Handle);
                        if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero)
                        {
                            if (SetSettingRawNvApi(sessionHandle, profileHandle, settingId, preset))
                                return true;
                        }
                    }
                }
                catch (Exception ex2)
                {
                    CrashReporter.Log($"[DlssPresetService.SetPreset] Raw NVAPI fallback failed for '{gameName}' — {ex2.Message}");
                }
            }
            CrashReporter.Log($"[DlssPresetService.SetPreset] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Deletes a setting from a game's profile so it inherits from the global/base profile.
    /// </summary>
    private bool DeletePreset(string gameName, string installPath, uint settingId)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null)
            return false;

        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.DeletePreset] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return false;

            bool deleted = true;
            bool needSave = false;
            try { profile.DeleteSetting(settingId); needSave = true; }
            catch (Exception) when (IsNotSetOnProfile(profile, settingId))
            {
                // Nothing to delete: the game already follows the global profile. Never write 0 (blocks inheritance).
            }
            catch (Exception) when (DeleteHiddenSetting(profile, settingId))
            {
                // NvAPIWrapper can't delete settings the driver hides; the raw call did
                needSave = true;
            }
            catch (Exception delEx)
            {
                CrashReporter.Log($"[DlssPresetService.DeletePreset] DeleteSetting 0x{settingId:X8} failed for '{gameName}' — {delEx.Message} (not writing 0 fallback)");
                deleted = false;
            }
            if (needSave)
            {
                _session.Save();
                CrashReporter.Log($"[DlssPresetService.DeletePreset] Deleted 0x{settingId:X8} for '{gameName}'");
            }
            return deleted;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.DeletePreset] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Writes multiple DWORD settings on a game's profile under one session lock and one <c>_session.Save()</c>.
    /// </summary>
    private bool SetPresetsBatch(string gameName, string installPath, ReadOnlySpan<(uint SettingId, uint Value)> settings)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null || settings.IsEmpty)
            return false;

        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.SetPresetsBatch] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null)
            {
                if (!AutoCreateProfiles)
                {
                    CrashReporter.Log($"[DlssPresetService.SetPresetsBatch] No profile found for '{gameName}' (auto-create disabled)");
                    return false;
                }
                profile = CreateProfileForGame(gameName, installPath);
                if (profile == null) return false;
            }
            else if (AutoCreateProfiles && !string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
            {
                EnsureExeRegistered(profile, gameName, installPath);
            }

            var sessionHandle = IntPtr.Zero;
            var profileHandle = IntPtr.Zero;
            bool allOk = true;
            bool anyWritten = false;

            for (int i = 0; i < settings.Length; i++)
            {
                var (settingId, value) = settings[i];
                try
                {
                    profile.SetSetting(settingId, value);
                    anyWritten = true;
                }
                catch (Exception ex) when (ex.Message.Contains("SETTING_NOT_FOUND"))
                {
                    if (sessionHandle == IntPtr.Zero)
                    {
                        sessionHandle = GetHandlePtr(_session.Handle);
                        profileHandle = GetHandlePtr(profile.Handle);
                    }
                    if (sessionHandle != IntPtr.Zero && profileHandle != IntPtr.Zero
                        && SetSettingRawNvApi(sessionHandle, profileHandle, settingId, value, save: false))
                    {
                        anyWritten = true;
                    }
                    else
                    {
                        allOk = false;
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DlssPresetService.SetPresetsBatch] Error 0x{settingId:X8} for '{gameName}' — {ex.Message}");
                    allOk = false;
                }
            }

            if (anyWritten)
                _session.Save();

            return allOk && anyWritten;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetPresetsBatch] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Deletes multiple settings from a game's profile under one session lock and one <c>_session.Save()</c>.
    /// </summary>
    private bool DeletePresetsBatch(string gameName, string installPath, ReadOnlySpan<uint> settingIds)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null || settingIds.IsEmpty)
            return false;

        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.DeletePresetsBatch] Lock timeout for '{gameName}' — NVAPI may be hung. Skipping.");
            return false;
        }
        try
        {
            var profile = FindProfile(gameName, installPath);
            if (profile == null) return false;

            bool allOk = true;
            bool needSave = false;
            for (int i = 0; i < settingIds.Length; i++)
            {
                var settingId = settingIds[i];
                try { profile.DeleteSetting(settingId); needSave = true; }
                catch (Exception) when (IsNotSetOnProfile(profile, settingId))
                {
                    // Nothing to delete (see DeletePreset)
                }
                catch (Exception) when (DeleteHiddenSetting(profile, settingId))
                {
                    // See DeletePreset
                    needSave = true;
                }
                catch (Exception delEx)
                {
                    CrashReporter.Log($"[DlssPresetService.DeletePresetsBatch] DeleteSetting 0x{settingId:X8} failed for '{gameName}' — {delEx.Message} (not writing 0 fallback)");
                    allOk = false;
                }
            }
            if (needSave)
                _session.Save();
            return allOk;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.DeletePresetsBatch] Error for '{gameName}' — {ex.Message}");
            return false;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// True when the driver could be asked and this profile has no value of its own for the setting (deleting then
    /// throws SETTING_NOT_FOUND). False when it has one, or when the profile can't be read. Caller holds _sessionLock.
    /// </summary>
    private bool IsNotSetOnProfile(DriverSettingsProfile profile, uint settingId)
    {
        EnsureNativeFunctions();
        if (_nativeGetSettingPtr == null || _session == null) return false;
        var sH = GetHandlePtr(_session.Handle);
        var pH = GetHandlePtr(profile.Handle);
        if (sH == IntPtr.Zero || pH == IntPtr.Zero) return false;
        return GetOwnSettingRawNvApi(sH, pH, settingId) == null;
    }

    /// <summary>Deletes a setting through the raw call that also reaches hidden ones. Doesn't save. Caller holds _sessionLock.</summary>
    private bool DeleteHiddenSetting(DriverSettingsProfile profile, uint settingId)
    {
        if (_session == null) return false;
        var sH = GetHandlePtr(_session.Handle);
        var pH = GetHandlePtr(profile.Handle);
        return sH != IntPtr.Zero && pH != IntPtr.Zero && DeleteSettingRawNvApi(sH, pH, settingId, save: false);
    }

    /// <summary>
    /// Core set without acquiring the session lock — caller must hold _sessionLock.
    /// Used by DeletePreset's fallback path to avoid re-entrant lock acquisition.
    /// </summary>
    private void SetPresetCore(DriverSettingsProfile profile, uint settingId, uint preset, string gameName, bool save = true)
    {
        try
        {
            profile.SetSetting(settingId, preset);
            if (save) _session?.Save();
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.SetPresetCore] Error 0x{settingId:X8} for '{gameName}' — {ex.Message}");
        }
    }

    // ── Persistent profile name cache ────────────────────────────────────────
    // Stores gameName → NVIDIA profile name across sessions so the expensive
    // recursive exe scan only runs once per game (cleared on Full Refresh).
    // null value = confirmed no profile found (also cached to avoid re-scanning).

    private static readonly string ProfileNameCachePath =
        RhiPaths.Combine("nvidia_profile_cache.json");

    private Dictionary<string, string?>? _persistentProfileNameCache;

    private void EnsurePersistentProfileCacheLoaded()
    {
        if (_persistentProfileNameCache != null) return;
        try
        {
            if (File.Exists(ProfileNameCachePath))
                _persistentProfileNameCache = System.Text.Json.JsonSerializer
                    .Deserialize<Dictionary<string, string?>>(File.ReadAllText(ProfileNameCachePath))
                    ?? new Dictionary<string, string?>();
            else
                _persistentProfileNameCache = new Dictionary<string, string?>();
        }
        catch
        {
            _persistentProfileNameCache = new Dictionary<string, string?>();
        }
    }

    private void SavePersistentProfileCache()
    {
        try
        {
            File.WriteAllText(ProfileNameCachePath,
                System.Text.Json.JsonSerializer.Serialize(_persistentProfileNameCache, SafeJsonFile.Indented));
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.SavePersistentProfileCache] Failed to write profile name cache — {ex.Message}"); }
    }

    // Changes to the profile caches asked for from outside. They need _sessionLock, which a profile scan or a driver call can
    // hold for seconds, and they come from the UI thread: they wait here, and the next lookup applies them before it reads
    // the caches, so none is lost and nobody waits.
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _cacheChanges = new();

    private void ChangeProfileCaches(Action change)
    {
        _cacheChanges.Enqueue(change);
        if (!_sessionLock.Wait(0)) return;
        try { ApplyCacheChanges(); }
        finally { _sessionLock.Release(); }
    }

    internal int WaitingCacheChangesForTests => _cacheChanges.Count;

    internal static async Task<IDisposable> HoldSessionLockForTestsAsync()
    {
        await _sessionLock.WaitAsync();
        return new LockHolder();
    }

    private sealed class LockHolder : IDisposable
    {
        public void Dispose() => _sessionLock.Release();
    }

    /// <summary>Caller holds _sessionLock.</summary>
    private void ApplyCacheChanges()
    {
        while (_cacheChanges.TryDequeue(out var change))
        {
            try { change(); }
            catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ApplyCacheChanges] {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    public void ClearProfileNameCache()
    {
        ChangeProfileCaches(() =>
        {
            _persistentProfileNameCache = new Dictionary<string, string?>();
            try { if (File.Exists(ProfileNameCachePath)) File.Delete(ProfileNameCachePath); } catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ClearProfileNameCache] Failed to delete profile name cache — {ex.Message}"); }
            CrashReporter.Log("[DlssPresetService.ClearProfileNameCache] Persistent profile name cache cleared");
        });
    }

    /// <summary>Full refresh of one game: its NVIDIA profile is looked up again.</summary>
    public void ForgetProfileName(string gameName)
    {
        ChangeProfileCaches(() =>
        {
            EnsurePersistentProfileCacheLoaded();
            _profileLookupCache.Remove(gameName);
            if (_persistentProfileNameCache!.Remove(gameName)) SavePersistentProfileCache();
        });
    }

    // ── Profile lookup ────────────────────────────────────────────────────────

    // ── Profiles whose names differ only in case (issue #180) ──────────────────
    // NVIDIA ships some games twice: "Final Fantasy VII Rebirth" (app ff7rebirth_.exe) and "FINAL FANTASY VII REBIRTH"
    // (app end/binaries/win64/ff7rebirth_.exe). _cachedProfiles is case-insensitive and keeps only the first, so RHI wrote
    // to the old profile while the driver (more specific, path-qualified app) and the NVIDIA App use the other one:
    // nothing RHI set reached the game. Lookups by name go through ProfileByName (exact case first), and a match with a
    // case twin is checked against the driver for the game's real exe path (ResolveCaseTwin).
    private Dictionary<string, DriverSettingsProfile>? _exactProfiles;
    private Dictionary<string, DriverSettingsProfile>? _normalizedProfiles;
    private HashSet<string>? _caseTwinNames;
    private object? _exactProfilesFor;

    /// <summary>
    /// Single-pass build of all profile lookup tables (<c>_cachedProfiles</c>, <c>_exactProfiles</c>,
    /// <c>_caseTwinNames</c>, <c>_normalizedProfiles</c>) from <c>_session.Profiles</c>.
    /// Eliminates the second full 4,000-profile enumeration previously performed by <see cref="EnsureExactProfiles"/>.
    /// </summary>
    private void PopulateProfileCachesFromSession()
    {
        if (_session == null) return;
        var profiles = _session.Profiles as IReadOnlyCollection<DriverSettingsProfile> ?? _session.Profiles.ToList();
        int capacity = profiles.Count;
        var ci = new Dictionary<string, DriverSettingsProfile>(capacity, StringComparer.OrdinalIgnoreCase);
        var exact = new Dictionary<string, DriverSettingsProfile>(capacity, StringComparer.Ordinal);
        var normalized = new Dictionary<string, DriverSettingsProfile>(capacity, StringComparer.Ordinal);
        var twins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in profiles)
        {
            if (!ci.TryAdd(p.Name, p))
                twins.Add(p.Name);
            exact.TryAdd(p.Name, p);
            normalized.TryAdd(NormalizeForMatch(p.Name), p);
        }
        _exactProfiles = exact;
        _normalizedProfiles = normalized;
        _caseTwinNames = twins;
        _exactProfilesFor = ci;
        _cachedProfiles = ci; // single atomic publish
        InvalidateProfileLookupCache();
        if (twins.Count > 0)
            CrashReporter.Log($"[DlssPresetService.PopulateProfileCachesFromSession] {twins.Count} profile name(s) exist in two spellings");
    }

    private void EnsureExactProfiles()
    {
        var map = _cachedProfiles;
        if (map == null || _session == null || ReferenceEquals(_exactProfilesFor, map)) return;
        var exact = new Dictionary<string, DriverSettingsProfile>(map.Count, StringComparer.Ordinal);
        var normalized = new Dictionary<string, DriverSettingsProfile>(map.Count, StringComparer.Ordinal);
        var twins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(map.Count, StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in _session.Profiles)
            {
                exact.TryAdd(p.Name, p);
                normalized.TryAdd(NormalizeForMatch(p.Name), p);
                if (!seen.Add(p.Name)) twins.Add(p.Name);
            }
        }
        catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.EnsureExactProfiles] {ex.Message}"); }
        _exactProfiles = exact;
        _normalizedProfiles = normalized;
        _caseTwinNames = twins;
        _exactProfilesFor = map;
        if (twins.Count > 0) CrashReporter.Log($"[DlssPresetService.EnsureExactProfiles] {twins.Count} profile name(s) exist in two spellings");
    }

    /// <summary>The profile with exactly this name, else the case-insensitive match (null when neither).</summary>
    private DriverSettingsProfile? ProfileByName(string name)
    {
        if (_cachedProfiles == null) return null;
        if (_cachedProfiles.TryGetValue(name, out var p) && string.Equals(p.Name, name, StringComparison.Ordinal)) return p;
        EnsureExactProfiles();
        return _exactProfiles != null && _exactProfiles.TryGetValue(name, out var e) ? e : p;
    }

    private bool HasCaseTwin(string profileName)
    {
        EnsureExactProfiles();
        return _caseTwinNames?.Contains(profileName) == true;
    }

    /// <summary>
    /// For a profile whose name exists in two spellings: the one the driver really uses for the game's exe, asked with
    /// the exe's full path (NvAPI_DRS_FindApplicationByName picks path-qualified entries first). Unchanged when the exe
    /// isn't found or the driver answers with neither.
    /// </summary>
    private DriverSettingsProfile ResolveCaseTwin(DriverSettingsProfile matched, string gameName, string installPath, CancellationToken ct)
    {
        if (_session == null || string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return matched;
        EnsureExactProfiles();
        var twins = _exactProfiles!.Values.Where(p => string.Equals(p.Name, matched.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var appFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in twins)
        {
            try { foreach (var a in t.Applications) appFiles.Add(Path.GetFileName(a.ApplicationName.Replace('/', '\\'))); }
            catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.ResolveCaseTwin] Applications of '{t.Name}': {ex.Message}"); }
        }
        if (appFiles.Count == 0) return matched;
        try
        {
            foreach (var file in Directory.EnumerateFiles(installPath, "*.exe", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                if (!appFiles.Contains(Path.GetFileName(file))) continue;
                var used = _session.FindApplicationProfile(file);
                if (used == null) continue;
                var pick = twins.FirstOrDefault(t => string.Equals(t.Name, used.Name, StringComparison.Ordinal));
                if (pick == null) continue;
                if (!ReferenceEquals(pick, matched))
                    CrashReporter.Log($"[DlssPresetService.ResolveCaseTwin] '{gameName}': the driver uses '{pick.Name}' for '{file}', not '{matched.Name}'");
                return pick;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                    or NvAPIWrapper.Native.Exceptions.NVIDIAApiException)
        {
            CrashReporter.Log($"[DlssPresetService.ResolveCaseTwin] '{gameName}': {ex.Message}");
        }
        return matched;
    }

    /// <summary>
    /// Finds the NVIDIA driver profile for a game by matching title or exe names.
    /// Checks the persistent on-disk cache before doing the expensive exe scan.
    /// <paramref name="exes"/> = the folder's exes when they were already listed (<see cref="ListExesIfNeeded"/>).
    /// </summary>
    private DriverSettingsProfile? FindProfile(string gameName, string installPath,
        CancellationToken ct = default, IReadOnlyList<string>? exes = null)
    {
        ApplyCacheChanges();
        if (_cachedProfiles == null) return null;

        // Check the in-memory per-session lookup cache first
        if (_profileLookupCache.TryGetValue(gameName, out var cached))
            return cached;

        // A manifest profile override wins over the persistent cache, so overrides added
        // after a game was first matched (and cached to the wrong profile) still take effect.
        EnsurePersistentProfileCacheLoaded();
        if (_profileNameOverrides != null
            && _profileNameOverrides.TryGetValue(gameName, out var overrideName)
            && ProfileByName(overrideName) is { } overrideProfile)
        {
            if (!string.Equals(_persistentProfileNameCache!.GetValueOrDefault(gameName), overrideProfile.Name, StringComparison.Ordinal))
            {
                CrashReporter.Log($"[DlssPresetService.FindProfile] Override matched: '{gameName}' → profile '{overrideName}' (was '{_persistentProfileNameCache!.GetValueOrDefault(gameName) ?? "(none)"}')");
                _persistentProfileNameCache![gameName] = overrideProfile.Name;
                SavePersistentProfileCache();
            }
            _profileLookupCache[gameName] = overrideProfile;
            return overrideProfile;
        }

        // Check the persistent across-session name cache. A name that exists in two spellings is matched again:
        // older versions cached whichever twin the case-insensitive map held (issue #180).
        if (_persistentProfileNameCache!.TryGetValue(gameName, out var cachedProfileName)
            && (cachedProfileName == null || !HasCaseTwin(cachedProfileName)))
        {
            // null = confirmed miss (no profile exists for this game)
            var profile = cachedProfileName != null ? ProfileByName(cachedProfileName) : null;
            _profileLookupCache[gameName] = profile;
            return profile;
        }

        // Cache miss — run the full matching logic
        var result = FindProfileUncached(gameName, installPath, ct, exes);
        // Two profiles with the same name in different case: use the one the driver uses for the game's exe
        if (result != null && HasCaseTwin(result.Name) && _profileNameOverrides?.ContainsKey(gameName) != true)
            result = ResolveCaseTwin(result, gameName, installPath, ct);

        // Only persist and cache when not cancelled — a partial scan result would be a false negative
        if (!ct.IsCancellationRequested)
        {
            _persistentProfileNameCache[gameName] = result?.Name;
            SavePersistentProfileCache();
            _profileLookupCache[gameName] = result;
        }

        return result;
    }

    /// <summary>
    /// The actual profile matching logic — called once per game per install, result is cached.
    /// </summary>
    private DriverSettingsProfile? FindProfileUncached(string gameName, string installPath,
        CancellationToken ct = default, IReadOnlyList<string>? exes = null)
    {
        if (_cachedProfiles == null) return null;

        // Check manifest profile name override first (handles cases like "Dead Space" → "Dead Space (Remake)")
        if (_profileNameOverrides != null
            && _profileNameOverrides.TryGetValue(gameName, out var overrideName)
            && ProfileByName(overrideName) is { } overrideProfile)
        {
            CrashReporter.Log($"[DlssPresetService.FindProfile] Override matched: '{gameName}' → profile '{overrideName}'");
            return overrideProfile;
        }
        else if (_profileNameOverrides != null && _profileNameOverrides.TryGetValue(gameName, out var missedName))
        {
            CrashReporter.Log($"[DlssPresetService.FindProfile] Override '{gameName}' → '{missedName}' NOT FOUND in cached profiles");
        }

        // Try exact title match first (exact case wins over another spelling)
        if (ProfileByName(gameName) is { } exactProfile)
            return exactProfile;

        // Try fuzzy title match early via pre-indexed O(1) normalized map (strip special characters like ™, ®, colons)
        var normalizedGameName = NormalizeForMatch(gameName);
        if (_normalizedProfiles != null && _normalizedProfiles.TryGetValue(normalizedGameName, out var normProfile))
            return normProfile;

        // Try manifest launch exe override — O(1) driver hash lookup via NvAPI_DRS_FindApplicationByName
        if (_launchExeOverrides != null && _launchExeOverrides.TryGetValue(gameName, out var overrideExe) && !string.IsNullOrEmpty(overrideExe))
        {
            var exeName = Path.GetFileName(overrideExe);
            if (_session != null)
            {
                try
                {
                    var found = _session.FindApplicationProfile(exeName);
                    if (found != null)
                    {
                        var resolved = ProfileByName(found.Name) ?? found;
                        CrashReporter.Log($"[DlssPresetService.FindProfile] Matched profile '{resolved.Name}' via manifest launchExeOverride '{exeName}'");
                        return resolved;
                    }
                }
                catch (Exception ex)
                {
                    CrashReporter.Log($"[DlssPresetService.FindProfile] FindApplicationProfile failed for override '{exeName}' — {ex.Message}");
                }
            }
        }

        // Try matching by exe names in the install path (recursive to handle subdirectories)
        if (!string.IsNullOrEmpty(installPath) && Directory.Exists(installPath))
        {
            try
            {
                var exeFiles = new List<(string FullPath, string FileName)>();
                var seenExeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in exes ?? EnumerateFilesSafe(installPath, "*.exe", ct))
                {
                    ct.ThrowIfCancellationRequested();
                    var fn = Path.GetFileName(file);
                    if (IsExcludedFromProfileMatch(fn)) continue;
                    exeFiles.Add((file, fn));
                    seenExeNames.Add(fn);
                }

                // O(E) driver hash lookups via NvAPI_DRS_FindApplicationByName instead of O(4,000+ profiles × apps)
                if (_session != null)
                {
                    foreach (var (fullPath, fn) in exeFiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var found = _session.FindApplicationProfile(fullPath)
                                     ?? _session.FindApplicationProfile(fn);
                            if (found != null)
                            {
                                var resolved = ProfileByName(found.Name) ?? found;
                                CrashReporter.Log($"[DlssPresetService.FindProfile] Matched profile '{resolved.Name}' via app '{fn}'");
                                return resolved;
                            }
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) when (ex is NvAPIWrapper.Native.Exceptions.NVIDIAApiException or InvalidOperationException)
                        {
                            // Driver returns PROFILE_NOT_FOUND / APPLICATION_NOT_FOUND as an exception on some builds; continue
                        }
                    }
                }

                // Try matching profile NAME against exe names (custom profiles named after the exe)
                foreach (var exeName in seenExeNames)
                {
                    if (_cachedProfiles.TryGetValue(exeName, out var exeProfile))
                    {
                        CrashReporter.Log($"[DlssPresetService.FindProfile] Matched profile '{exeProfile.Name}' via profile name == exe name");
                        return exeProfile;
                    }
                }

                CrashReporter.Log($"[DlssPresetService.FindProfile] No profile matched any exe in '{installPath}'");
            }
            catch (OperationCanceledException)
            {
                CrashReporter.Log($"[DlssPresetService.FindProfile] Exe scan cancelled for '{gameName}'");
                throw; // propagate so FindProfile doesn't cache a false null
            }
            catch (Exception ex)
            {
                CrashReporter.Log($"[DlssPresetService.FindProfile] Error scanning '{installPath}' — {ex.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the raw IntPtr directly from NvAPIWrapper handle structs (no reflection, no boxing).
    /// </summary>
    private static IntPtr GetHandlePtr(NvAPIWrapper.Native.DRS.Structures.DRSSessionHandle handle)
        => handle.MemoryAddress;

    private static IntPtr GetHandlePtr(NvAPIWrapper.Native.DRS.Structures.DRSProfileHandle handle)
        => handle.MemoryAddress;

    /// <summary>
    /// Normalizes a string for fuzzy matching by removing special characters and lowercasing.
    /// </summary>
    private static string NormalizeForMatch(string input)
    {
        var sb = new System.Text.StringBuilder(input.Length);
        foreach (var c in input)
        {
            if (char.IsLetterOrDigit(c) || c == ' ')
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Creates a new NVIDIA driver profile for a game that doesn't have one.
    /// Uses the largest exe in the install path as the application name.
    /// </summary>
    private DriverSettingsProfile? CreateProfileForGame(string gameName, string installPath)
    {
        if (_session == null || _cachedProfiles == null) return null;
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return null;

        DriverSettingsProfile? created = null; // set while the new profile has no application yet
        try
        {
            // Use manifest launchExeOverride if available — avoids picking wrong exe (e.g. a diag/launcher)
            string? gameExe = null;
            if (_launchExeOverrides != null && _launchExeOverrides.TryGetValue(gameName, out var overrideExePath)
                && !string.IsNullOrEmpty(overrideExePath))
            {
                var overrideExeName = Path.GetFileName(overrideExePath);
                if (!string.IsNullOrEmpty(overrideExeName))
                {
                    gameExe = overrideExeName;
                    CrashReporter.Log($"[DlssPresetService.CreateProfileForGame] Using manifest launchExeOverride '{gameExe}' for '{gameName}'");
                }
            }

            // Fall back to largest exe if no override
            if (string.IsNullOrEmpty(gameExe))
            {
                // Find the game exe (largest exe, excluding known non-game names)
                try { gameExe = Path.GetFileName(CustomGameExeScorer.FindLargestGameExe(installPath)); }
                catch (Exception ex) { CrashReporter.Log($"[DlssPresetService.CreateProfileForGame] Failed to enumerate exes in '{installPath}' — {ex.Message}"); }
            }

            if (string.IsNullOrEmpty(gameExe)) return null;

            // Sanitize profile name — NVIDIA doesn't accept commas in profile names
            var profileName = gameName.Replace(",", "");

            // Create the profile
            var profile = DriverSettingsProfile.CreateProfile(_session, profileName, null);
            created = profile;

            // Add the exe as an application (falls back to <folder>/<exe> if bare exe is already in another profile)
            var registeredExe = RegisterProfileApplication(profile, gameExe, installPath, profileName);
            created = null; // complete: from here on it's a normal profile

            _session.Save();

            // Cache the new profile under both the sanitized name and original game name
            _cachedProfiles.TryAdd(profileName, profile);
            _exactProfiles?.TryAdd(profileName, profile);
            _normalizedProfiles?.TryAdd(NormalizeForMatch(profileName), profile);
            _profileLookupCache[gameName] = profile; // Map original game name to the profile

            // Update persistent cache with the new profile name
            EnsurePersistentProfileCacheLoaded();
            _persistentProfileNameCache![gameName] = profileName;
            SavePersistentProfileCache();

            CrashReporter.Log($"[DlssPresetService.CreateProfileForGame] Created profile '{gameName}' with app '{registeredExe}'");
            ProfilesCreatedCount++;
            return profile;
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.CreateProfileForGame] Failed for '{gameName}' — {ex.Message}");
            // An empty profile (adding the exe failed) would be saved by the next Save() and block every
            // later attempt with a duplicate name: take it out of the session again
            if (created != null)
            {
                try { created.Delete(); CrashReporter.Log($"[DlssPresetService.CreateProfileForGame] Removed the empty profile for '{gameName}'"); }
                catch (Exception delEx) { CrashReporter.Log($"[DlssPresetService.CreateProfileForGame] Couldn't remove the empty profile for '{gameName}' — {delEx.Message}"); }
            }
            return null;
        }
    }

    /// <summary>
    /// The exes in the game's folder and its sub-folders when the next lookup has to go through them, else null. Holds
    /// _sessionLock only to find that out, not while it reads the disk: on a slow drive that takes seconds, and every other
    /// driver read would give up waiting and show defaults.
    /// </summary>
    private List<string>? ListExesIfNeeded(string gameName, string installPath, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(installPath) || !_sessionLock.Wait(millisecondsTimeout: 5_000)) return null;
        try
        {
            ApplyCacheChanges();
            if (_profileLookupCache.ContainsKey(gameName)) return null;
            EnsurePersistentProfileCacheLoaded();
            if (_persistentProfileNameCache!.TryGetValue(gameName, out var known) && (known == null || !HasCaseTwin(known))) return null;
            if (_profileNameOverrides?.TryGetValue(gameName, out var forced) == true && ProfileByName(forced) != null) return null;
            if (ProfileByName(gameName) != null || _normalizedProfiles?.ContainsKey(NormalizeForMatch(gameName)) == true) return null;
        }
        finally
        {
            _sessionLock.Release();
        }
        return Directory.Exists(installPath) ? EnumerateFilesSafe(installPath, "*.exe", ct).ToList() : null;
    }

    /// <summary>
    /// Pre-warms the in-memory profile lookup cache for a game using a cancellable exe scan.
    /// Call this once before a batch of Get*/Set* calls on the same game so all subsequent
    /// calls hit the in-memory cache and never run the expensive recursive exe scan.
    /// If the scan is cancelled (CancellationToken fires), the cache is left unpopulated and
    /// the next Get* call will return a safe default (no freeze — the cache miss path returns null).
    /// </summary>
    public void PrimeProfileCache(string gameName, string installPath, CancellationToken ct = default)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return;
        try
        {
            var exes = ListExesIfNeeded(gameName, installPath, ct);
            if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
            {
                CrashReporter.Log($"[DlssPresetService.PrimeProfileCache] Lock timeout for '{gameName}'");
                return;
            }
            try { FindProfile(gameName, installPath, ct, exes); }
            finally { _sessionLock.Release(); }
        }
        catch (OperationCanceledException)
        {
            CrashReporter.Log($"[DlssPresetService.PrimeProfileCache] Cancelled for '{gameName}' — exe scan took too long, driver settings will show defaults");
        }
    }

    /// <summary>
    /// Public method: creates a profile for the game if one doesn't exist. Returns true if created.
    /// </summary>
    public bool EnsureProfileExists(string gameName, string installPath)
    {
        if (!_isSupported || _session == null || _cachedProfiles == null) return false;
        var exes = ListExesIfNeeded(gameName, installPath, CancellationToken.None);
        if (!_sessionLock.Wait(millisecondsTimeout: 5_000))
        {
            CrashReporter.Log($"[DlssPresetService.EnsureProfileExists] Lock timeout for '{gameName}'");
            return false;
        }
        try
        {
            if (FindProfile(gameName, installPath, exes: exes) != null) return false; // already exists
            return CreateProfileForGame(gameName, installPath) != null;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Ensures the game's exe is registered in the profile's Applications list.
    /// If no exe from the install path is found in the profile, adds the largest exe.
    /// This is needed because NVIDIA applies settings based on the Applications list,
    /// not the profile name — a profile matched by title without the exe registered won't work.
    /// </summary>
    private void EnsureExeRegistered(DriverSettingsProfile profile, string gameName, string installPath)
    {
        try
        {
            // Get exe names from install path
            var exeFiles = new List<string>();
            try
            {
                exeFiles = Directory.GetFiles(installPath, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(e => !CustomGameExeScorer.IsNeverGameExe(e))
                    .Where(e => !Path.GetFileName(e).Contains(" - copy", StringComparison.OrdinalIgnoreCase)
                             && !Path.GetFileName(e).Contains(" copy", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            catch { return; }

            if (exeFiles.Count == 0) return;

            // Check if any exe is already registered (normalizing path-qualified entries like end/binaries/win64/game.exe)
            var registeredApps = profile.Applications.Select(a => a.ApplicationName).ToList();
            foreach (var exe in exeFiles)
            {
                if (ProfileContainsExe(registeredApps, Path.GetFileName(exe)))
                    return; // Already registered
            }

            // Not registered — add the largest exe (falls back to <folder>/<exe> if bare exe is owned by another profile)
            var gameExe = exeFiles.OrderByDescending(e => new FileInfo(e).Length).Select(Path.GetFileName).FirstOrDefault();
            if (string.IsNullOrEmpty(gameExe)) return;

            var registeredExe = RegisterProfileApplication(profile, gameExe, installPath, gameName);
            _session?.Save();
            CrashReporter.Log($"[DlssPresetService.EnsureExeRegistered] Added '{registeredExe}' to profile '{profile.Name}' for '{gameName}'");
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DlssPresetService.EnsureExeRegistered] Failed for '{gameName}' — {ex.Message}");
        }
    }

    /// <summary>
    /// Registers <paramref name="gameExe"/> on <paramref name="profile"/>. If NVAPI rejects the bare
    /// filename with <c>NVAPI_EXECUTABLE_ALREADY_IN_USE</c> (e.g. Tales from the Borderlands'
    /// <c>Borderlands.exe</c> colliding with the built-in Borderlands profile), retries with a
    /// path-qualified <c>&lt;parentFolder&gt;/&lt;exe&gt;</c> entry which NVIDIA prioritizes over bare exe matches.
    /// </summary>
    private static string RegisterProfileApplication(DriverSettingsProfile profile, string gameExe, string installPath, string friendlyName)
    {
        try
        {
            ProfileApplication.CreateApplication(profile, gameExe, friendlyName, "", Array.Empty<string>(), false, "");
            return gameExe;
        }
        catch (Exception ex) when (ex.Message.Contains("EXECUTABLE_ALREADY_IN_USE", StringComparison.OrdinalIgnoreCase))
        {
            var folder = Path.GetFileName(installPath.TrimEnd('\\', '/'));
            if (string.IsNullOrWhiteSpace(folder)) throw;
            var qualified = $"{folder}/{gameExe}".ToLowerInvariant();
            ProfileApplication.CreateApplication(profile, qualified, friendlyName, "", Array.Empty<string>(), false, "");
            return qualified;
        }
    }

    /// <summary>
    /// Checks whether a DRS profile's registered application entries already match <paramref name="exeName"/>,
    /// normalizing both forward-slash and backslash path-qualified entries to their filename.
    /// </summary>
    internal static bool ProfileContainsExe(IEnumerable<string> registeredApps, string exeName)
    {
        var target = Path.GetFileName(exeName.Replace('/', '\\'));
        if (string.IsNullOrEmpty(target)) return false;
        foreach (var app in registeredApps)
        {
            if (string.IsNullOrEmpty(app)) continue;
            var normalized = Path.GetFileName(app.Replace('/', '\\'));
            if (string.Equals(normalized, target, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Per-directory BFS file walk that skips reparse points and logs inaccessible subfolders
    /// instead of aborting the entire scan.
    /// </summary>
    internal static IEnumerable<string> EnumerateFilesSafe(string rootDir, string searchPattern, CancellationToken ct)
    {
        var queue = new Queue<string>();
        queue.Enqueue(rootDir);
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = queue.Dequeue();
            string[] files;
            try
            {
                files = Directory.GetFiles(dir, searchPattern);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                CrashReporter.Log($"[DlssPresetService.EnumerateFilesSafe] Skipping files in '{dir}' — {ex.Message}");
                files = Array.Empty<string>();
            }
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                yield return file;
            }

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                CrashReporter.Log($"[DlssPresetService.EnumerateFilesSafe] Skipping subdirectories in '{dir}' — {ex.Message}");
                continue;
            }
            foreach (var sub in subDirs)
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                        continue;
                    queue.Enqueue(sub);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    CrashReporter.Log($"[DlssPresetService.EnumerateFilesSafe] Skipping '{sub}' — {ex.Message}");
                }
            }
        }
    }
}

