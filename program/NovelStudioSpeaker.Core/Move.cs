using System.Security.Cryptography;

namespace NovelStudio.Speaker;

/// <summary>
/// "Verschieben": the large part goes into another folder. What is planned is written into the settings first, so whatever breaks it off,
/// the next start puts the old folder back together (or, once the new one is whole, finishes removing the old one).
/// </summary>
public static class FolderMove
{
    private static readonly string[] Parts = ["python", "models", "cache"];

    public static bool SameDrive(string a, string b) => string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public static long Size(string folder) => Parts.Select(p => Path.Combine(folder, p)).Where(Directory.Exists)
        .Sum(p => new DirectoryInfo(p).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length));

    /// <summary>The target has been claimed already. On the same drive the folders are renamed, else copied, checked, then the old ones deleted.</summary>
    public static async Task RunAsync(Settings settings, string file, string from, string to, bool made, bool sameDrive, Action<long, long> progress, CancellationToken ct)
    {
        (settings.MoveFrom, settings.MoveTo, settings.MoveDone) = (from, to, false);
        settings.Save(file);
        try
        {
            if (sameDrive)
                foreach (var part in Parts.Where(p => Directory.Exists(Path.Combine(from, p))))
                {
                    ct.ThrowIfCancellationRequested();
                    var target = Path.Combine(to, part);
                    if (Directory.Exists(target)) Directory.Delete(target, true);
                    await RenameAsync(Path.Combine(from, part), target, ct);
                }
            else await CopyAsync(from, to, progress, ct);
            (settings.Large, settings.MadeFolder, settings.MoveDone) = (to, made, true);
            settings.Save(file);
        }
        finally { Recover(settings, file); }
    }

    // a program that was just ended (or a virus scanner) can hold its folder for a few seconds
    private static async Task RenameAsync(string source, string target, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, target);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20)
            {
                await Task.Delay(500, ct);
            }
        }
    }

    /// <summary>Ends a move that was broken off. While the old folder cannot be reached, nothing is done and the plan stays.</summary>
    public static void Recover(Settings settings, string file)
    {
        if (settings.MoveFrom is not { } from || settings.MoveTo is not { } to) return;
        if (settings.MoveDone)
        {
            // never the folder that is in use
            try
            {
                if (!string.Equals(from, settings.Large, StringComparison.OrdinalIgnoreCase)) FolderRules.Remove(from);
            }
            // the move itself is done: what still holds the old folder is cleared away at a later start
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        }
        else
        {
            if (!Directory.Exists(from)) return;
            foreach (var part in Parts)
            {
                string old = Path.Combine(from, part), moved = Path.Combine(to, part);
                if (!Directory.Exists(moved)) continue;
                if (Directory.Exists(old)) Directory.Delete(moved, true);       // a copy that was not finished
                else Directory.Move(moved, old);
            }
            if (FolderRules.IsOurs(to)) FolderRules.Remove(to);
        }
        (settings.MoveFrom, settings.MoveTo, settings.MoveDone) = (null, null, false);
        settings.Save(file);
    }

    private static async Task CopyAsync(string from, string to, Action<long, long> progress, CancellationToken ct)
    {
        var files = Parts.Select(p => new DirectoryInfo(Path.Combine(from, p))).Where(d => d.Exists)
            .SelectMany(d => d.EnumerateFiles("*", SearchOption.AllDirectories)).ToList();
        var total = files.Sum(f => f.Length);
        long done = 0;
        var buffer = new byte[1 << 20];
        foreach (var source in files)
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, source.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var read = source.OpenRead())
            await using (var write = File.Create(target))
                for (int n; (n = await read.ReadAsync(buffer, ct)) > 0;)
                {
                    hash.AppendData(buffer, 0, n);
                    await write.WriteAsync(buffer.AsMemory(0, n), ct);
                    progress(done += n, total);
                }
            if (!string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), await Downloader.HashAsync(target, ct), StringComparison.Ordinal))
                throw new IOException("a copy is not like its file: " + source.Name);
        }
    }
}
