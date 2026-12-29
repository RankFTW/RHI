using System.Security.Cryptography;
using System.Text.Json;

namespace RenoDXCommander.Services;

public partial class DgVoodooService
{
    private sealed record Journal(Receipt? Before, Receipt? After);
    private const string JournalFile = "journal.json";

    private static bool Matches(string path, string hash)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        return stream.Length <= PackageLimit
            && Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> Artifacts(Receipt? receipt)
    {
        if (receipt == null) return [];
        Validate(receipt);
        return new(receipt.Hashes) { [ReceiptFile] = Digest(JsonSerializer.SerializeToUtf8Bytes(receipt)) };
    }

    private static void RequireBytes(string file, string hash)
    {
        if (!Matches(file, hash))
            throw new InvalidOperationException($"Refusing to change a missing or modified file: {Path.GetFileName(file)}.");
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(bytes);
        output.Flush(flushToDisk: true);
    }

    private static string Scratch(string directory) => Path.Combine(directory, $".rhi-legacy-{Guid.NewGuid():N}.tmp");

    private static void CleanScratch(string scratch, Journal journal)
    {
        // Never recurse into an unexpected file or link. A failed cleanup must
        // not change the result of a transaction whose commit already succeeded.
        try
        {
            foreach (var (part, receipt) in new[] { ("old", journal.Before), ("new", journal.After) })
            {
                string sub = Path.Combine(scratch, part);
                if (!Directory.Exists(sub)) continue;
                GameFolder(sub);
                foreach (var (name, hash) in Artifacts(receipt))
                {
                    string path = GameFile(sub, name);
                    if (!File.Exists(path)) continue;
                    RequireBytes(path, hash);
                    File.Delete(path);
                }
                Directory.Delete(sub);
            }
            string log = GameFile(scratch, JournalFile);
            if (File.Exists(log))
            {
                RequireBytes(log, Digest(JsonSerializer.SerializeToUtf8Bytes(journal)));
                File.Delete(log);
            }
            Directory.Delete(scratch);
        }
        catch (Exception ex)
        {
            CrashReporter.Log($"[DgVoodooService.CleanScratch] Left '{scratch}' untouched after cleanup error: {ex.Message}");
        }
    }

    private static void Recover(string directory)
    {
        string pending = GameFolder(Path.Combine(directory, PendingFolder));
        var journal = ReadMetadata<Journal>(pending, JournalFile);
        var before = Artifacts(journal.Before);
        var after = Artifacts(journal.After);
        if (before.Count + after.Count == 0) throw new InvalidOperationException("Empty graphics wrapper transaction.");
        string backups = GameFolder(Path.Combine(pending, "old"));
        string staged = GameFolder(Path.Combine(pending, "new"));
        foreach (var name in before.Keys.Union(after.Keys).Reverse())
        {
            before.TryGetValue(name, out var oldHash);
            after.TryGetValue(name, out var newHash);
            if (oldHash == newHash) continue;
            string target = GameFile(directory, name);
            string backup = GameFile(backups, name);
            string source = GameFile(staged, name);
            // Only a missing staged file together with an exact hash can
            // identify a completed move. Never unlink a concurrent game edit.
            if (newHash != null && !File.Exists(source) && (oldHash == null || File.Exists(backup)))
            {
                RequireBytes(target, newHash);
                File.Move(target, source);
            }
            if (oldHash != null && File.Exists(backup))
            {
                RequireBytes(backup, oldHash);
                File.Move(backup, target);
            }
            if (oldHash != null) RequireBytes(target, oldHash);
        }

        string scratch = Scratch(directory);
        Directory.Move(pending, scratch);
        CleanScratch(scratch, journal);
    }

    // A directory rename publishes the complete rollback journal before any
    // game file changes. The reverse rename commits after all hashes match.
    private static void Transact(string directory, Receipt? prior, Receipt? next,
        Dictionary<string, byte[]> payload, CancellationToken token)
    {
        var before = Artifacts(prior);
        var after = Artifacts(next);
        var journal = new Journal(prior, next);
        string pending = Path.Combine(directory, PendingFolder);
        string scratch = Scratch(directory);
        if (next != null) payload.Add(ReceiptFile, JsonSerializer.SerializeToUtf8Bytes(next));
        Directory.CreateDirectory(scratch);
        try
        {
            Directory.CreateDirectory(Path.Combine(scratch, "old"));
            string staged = Directory.CreateDirectory(Path.Combine(scratch, "new")).FullName;
            foreach (var (name, hash) in after)
            {
                if (before.GetValueOrDefault(name) == hash) continue;
                token.ThrowIfCancellationRequested();
                Verify(payload[name], hash, name);
                WriteNew(GameFile(staged, name), payload[name]);
            }
            WriteNew(GameFile(scratch, JournalFile), JsonSerializer.SerializeToUtf8Bytes(journal));
            Directory.Move(scratch, pending);
        }
        catch
        {
            CleanScratch(scratch, journal);
            throw;
        }

        try
        {
            string backups = GameFolder(Path.Combine(pending, "old"));
            string staged = GameFolder(Path.Combine(pending, "new"));
            foreach (var name in before.Keys.Union(after.Keys))
            {
                token.ThrowIfCancellationRequested();
                before.TryGetValue(name, out var oldHash);
                after.TryGetValue(name, out var newHash);
                string target = GameFile(directory, name);
                if (oldHash != null) RequireBytes(target, oldHash);
                if (oldHash == newHash) continue;
                if (oldHash != null)
                {
                    string backup = GameFile(backups, name);
                    File.Move(target, backup);
                    RequireBytes(backup, oldHash);
                }
                if (newHash != null) File.Move(GameFile(staged, name), target);
            }
            foreach (var (name, hash) in after) RequireBytes(GameFile(directory, name), hash);
            token.ThrowIfCancellationRequested();
            Directory.Move(pending, scratch);
        }
        catch (Exception operation)
        {
            try { Recover(directory); }
            catch (Exception rollback)
            {
                throw new AggregateException("Graphics wrapper rollback was interrupted. Preserve the pending directory for recovery.",
                    operation, rollback);
            }
            throw;
        }
        CleanScratch(scratch, journal);
    }
}
