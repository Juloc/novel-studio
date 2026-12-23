namespace NovelStudio.Speaker;

/// <summary>Another version than the app carries is fetched, checked and put in the place of the program; only ever from the connected app.</summary>
public sealed class Updater(AppClient app, Folders folders, string version, string ownFile, Log log)
{
    private string Fetched => Path.Combine(folders.Cache, "update.exe");

    /// <summary>True when another program lies ready, checked by size and SHA-256.</summary>
    public async Task<bool> FetchAsync(string key, CancellationToken ct)
    {
        if (await app.ProgramAsync(key, ct) is not { } offer || offer.Version == version) return false;
        if (File.Exists(ownFile) && await Downloader.HashAsync(ownFile, ct) == offer.Sha256) return false;       // the same file under another name of a version
        if (File.Exists(Fetched) && await Downloader.HashAsync(Fetched, ct) == offer.Sha256) return true;
        Directory.CreateDirectory(folders.Cache);
        bool whole;
        await using (var into = File.Create(Fetched)) whole = await app.ProgramFileAsync(key, into, offer.Size, ct);
        if (!whole || await Downloader.HashAsync(Fetched, ct) != offer.Sha256)
        {
            File.Delete(Fetched);
            log.Write("the update does not match its hash and was thrown away");
            return false;
        }
        return true;
    }

    /// <summary>A running program cannot be written over but renamed: the old one steps aside, the new one takes its name.</summary>
    public void Apply()
    {
        var old = ownFile + ".old";
        File.Delete(old);
        File.Move(ownFile, old);
        try { File.Move(Fetched, ownFile); }
        catch (IOException)
        {
            File.Move(old, ownFile);
            throw;
        }
    }

    /// <summary>What an update left behind.</summary>
    public static void Tidy(string ownFile)
    {
        try { File.Delete(ownFile + ".old"); }
        catch (IOException) { /* the old one is still ending */ }
        catch (UnauthorizedAccessException) { }
    }
}
