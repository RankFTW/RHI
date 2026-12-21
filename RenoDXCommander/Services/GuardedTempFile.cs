namespace RenoDXCommander.Services;

/// <summary>
/// A temp file that an elevated program is about to read (a script, a task definition). It goes into a folder with a
/// random name and is held open for reading, so no other program can change, replace or delete it while the UAC
/// prompt is up. Dispose once the elevated program has finished; that deletes the folder.
/// </summary>
internal sealed class GuardedTempFile : IDisposable
{
    private readonly string _dir;
    private readonly FileStream _hold;

    public string Path { get; }

    public GuardedTempFile(string fileName, byte[] content)
    {
        _dir = Directory.CreateTempSubdirectory("RHI_").FullName;
        Path = System.IO.Path.Combine(_dir, fileName);
        FileStream? hold = null;
        try
        {
            File.WriteAllBytes(Path, content);
            hold = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            // The file was closed for a moment between writing and holding it: check it's still ours
            var held = new byte[content.Length];
            hold.ReadExactly(held);
            if (hold.Length != content.Length || !held.AsSpan().SequenceEqual(content))
                throw new IOException($"'{fileName}' was changed by another program.");
            _hold = hold;
        }
        catch
        {
            hold?.Dispose();
            DeleteFolder();
            throw;
        }
    }

    public void Dispose()
    {
        _hold.Dispose();
        DeleteFolder();
    }

    private void DeleteFolder()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashReporter.Log($"[GuardedTempFile] Temp folder left behind — {ex.Message}");
        }
    }
}
