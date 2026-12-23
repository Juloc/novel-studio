namespace NovelStudio.Speaker;

/// <summary>worker/ travels inside the program and is written to disk once per version.</summary>
public static class WorkerFiles
{
    /// <summary>The folder of the files of this version; an older one is removed.</summary>
    public static string Write(Folders folders, string version)
    {
        var target = Path.Combine(folders.Worker, version);
        Directory.CreateDirectory(target);
        var assembly = typeof(WorkerFiles).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("worker/", StringComparison.Ordinal)))
        {
            using var from = assembly.GetManifestResourceStream(name)!;
            using var to = File.Create(Path.Combine(target, name["worker/".Length..]));
            from.CopyTo(to);
        }
        foreach (var other in Directory.GetDirectories(folders.Worker).Where(d => Path.GetFileName(d) != version))
        {
            try { Directory.Delete(other, true); }
            catch (IOException) { /* still in use: next time */ }
            catch (UnauthorizedAccessException) { }
        }
        return target;
    }
}
