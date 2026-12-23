using System.Security.AccessControl;
using System.Security.Principal;

namespace NovelStudio.Speaker;

/// <summary>A fixed drive: <c>E:\</c> and its free bytes.</summary>
public sealed record Drive(string Root, long Free);

public enum FolderRefusal { None, TooSmall, NotFixed, SystemFolder, TooLong, OtherFiles }

/// <summary>Where the large part would go for a chosen folder, and why not. <see cref="Made"/>: the folder is not there yet.</summary>
public sealed record FolderPlan(string Path, long Free, long Size, FolderRefusal Refusal, bool Made)
{
    public bool Ok => Refusal == FolderRefusal.None;
}

/// <summary>
/// The rules of the folder for the large part (docs/PROGRAM.md). An empty folder, or one that is already ours, is used itself; in any
/// other one a folder of our own is made inside, so the rights of a folder with other people's files are never changed and it is never
/// deleted.
/// </summary>
public sealed class FolderRules(Func<string, (bool Fixed, long Free, long Size)?> volume, IReadOnlyList<string> forbidden, IReadOnlyList<string> special)
{
    public const string Name = "Novel Studio Stimmen", MarkerName = "novel-studio-speaker.folder", Legacy = "NovelStudioSpeaker";
    /// <summary>The longest file of the libraries lies about 150 characters below the folder; Windows stops at 260.</summary>
    public const int MostLength = 100;
    /// <summary>The large part, in the end.</summary>
    public const long FinalBytes = 15_000_000_000;

    private static readonly string[] Parts = ["python", "models", "cache"];

    /// <summary>The rules on this PC: the fixed drives, not the folders of Windows or of programs, never the person's own places themselves.</summary>
    public static FolderRules Windows(string install)
    {
        static string Of(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var local = Of(Environment.SpecialFolder.LocalApplicationData);
        var profile = Of(Environment.SpecialFolder.UserProfile);
        return new FolderRules(root =>
            {
                try
                {
                    var drive = new DriveInfo(root);
                    return drive.IsReady ? (drive.DriveType == DriveType.Fixed, drive.AvailableFreeSpace, drive.TotalSize) : null;
                }
                catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
            },
            [Of(Environment.SpecialFolder.Windows), Of(Environment.SpecialFolder.ProgramFiles), Of(Environment.SpecialFolder.ProgramFilesX86),
                Of(Environment.SpecialFolder.CommonApplicationData), Path.Combine(local, "Programs"), install],
            [profile, Of(Environment.SpecialFolder.DesktopDirectory), Of(Environment.SpecialFolder.MyDocuments), Of(Environment.SpecialFolder.MyMusic),
                Of(Environment.SpecialFolder.MyPictures), Of(Environment.SpecialFolder.MyVideos), Path.Combine(profile, "Downloads"), local,
                Of(Environment.SpecialFolder.ApplicationData)]);
    }

    /// <summary>The folder offered first: on the fixed drive with the most free space.</summary>
    public static string? Suggest(IEnumerable<Drive> drives) => drives.MaxBy(d => d.Free) is { } most ? Path.Combine(most.Root, Name) : null;

    private static string Trim(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Same(string a, string b) => string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);

    private static bool Under(string path, string folder) => folder.Length > 0 && (Same(path, folder)
        || Trim(path).StartsWith(Path.TrimEndingDirectorySeparator(Trim(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    private static bool Empty(string folder) => !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any();

    /// <summary>Made by the program: it has the marker, or it is the folder of an older version that holds nothing else.</summary>
    public static bool IsOurs(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        if (File.Exists(Path.Combine(folder, MarkerName))) return true;
        return Path.GetFileName(Trim(folder)).Equals(Legacy, StringComparison.OrdinalIgnoreCase) && !Empty(folder)
            && Directory.EnumerateFileSystemEntries(folder).All(e => Directory.Exists(e) && Parts.Contains(Path.GetFileName(e), StringComparer.OrdinalIgnoreCase));
    }

    /// <param name="needed">The free bytes the folder's drive must have.</param>
    /// <param name="current">The folder the large part is in now: nothing inside it or around it is taken.</param>
    public FolderPlan Plan(string chosen, long needed = Setup.NeededBytes, string? current = null)
    {
        FolderPlan Refused(string path, FolderRefusal why, long free = 0, long size = 0) => new(path, free, size, why, false);
        try
        {
            // a network path, told before anything reads it as a path of this system
            if (chosen.StartsWith(@"\\", StringComparison.Ordinal)) return Refused(chosen, FolderRefusal.NotFixed);
            var full = Trim(chosen);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return Refused(full, FolderRefusal.NotFixed);
            // a link is judged by where it leads
            var real = !Same(full, root) && Directory.Exists(full) && new DirectoryInfo(full).ResolveLinkTarget(true) is { } target ? Trim(target.FullName) : full;
            if (forbidden.Any(f => Under(real, f))) return Refused(full, FolderRefusal.SystemFolder);
            if (volume(Path.GetPathRoot(real)!) is not { Fixed: true } drive) return Refused(full, FolderRefusal.NotFixed);
            var itself = IsOurs(full) || (current is not null && Same(full, current))
                || (Empty(full) && !Same(full, root) && !special.Any(s => s.Length > 0 && Same(real, s)));
            var path = itself ? full : Path.Combine(full, Name);
            if (File.Exists(path) || File.Exists(full) || (!itself && !Empty(path) && !IsOurs(path))) return Refused(path, FolderRefusal.OtherFiles, drive.Free, drive.Size);
            if (current is not null && !Same(path, current) && (Under(path, current) || Under(current, path))) return Refused(path, FolderRefusal.OtherFiles, drive.Free, drive.Size);
            if (path.Length > MostLength) return Refused(path, FolderRefusal.TooLong, drive.Free, drive.Size);
            if (drive.Free < needed) return Refused(path, FolderRefusal.TooSmall, drive.Free, drive.Size);
            return new FolderPlan(path, drive.Free, drive.Size, FolderRefusal.None, !Directory.Exists(path));
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return Refused(chosen, FolderRefusal.OtherFiles); }
    }

    /// <summary>
    /// Makes the folder ready to be used: nothing is done to a folder that holds other files (<paramref name="trusted"/> is the folder
    /// an older version chose), then <paramref name="protect"/> sets its rights, and the marker says it is ours.
    /// </summary>
    public static void Claim(string folder, bool trusted, bool made, Action<string> protect)
    {
        if (!trusted && !IsOurs(folder) && !Empty(folder)) throw new UnauthorizedAccessException("the folder holds other files");
        var there = Directory.Exists(folder);
        protect(folder);
        var marker = Path.Combine(folder, MarkerName);
        if (!File.Exists(marker)) File.WriteAllText(marker, made || !there || (trusted && Path.GetFileName(Trim(folder)).Equals(Legacy, StringComparison.OrdinalIgnoreCase)) ? "made" : "found");
    }

    /// <summary>Whether the folder itself may go when it is empty.</summary>
    public static bool WasMade(string folder)
    {
        var marker = Path.Combine(folder, MarkerName);
        return File.Exists(marker) ? File.ReadAllText(marker) == "made" : Path.GetFileName(Trim(folder)).Equals(Legacy, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Removes the large part's own things, and the folder when the program made it and nothing else is in it.</summary>
    public static void Remove(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var made = WasMade(folder);
        foreach (var part in Parts.Select(p => Path.Combine(folder, p)))
            if (Directory.Exists(part)) Directory.Delete(part, true);
        File.Delete(Path.Combine(folder, MarkerName));
        if (!made || !Empty(folder)) return;
        try { Directory.Delete(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.WriteAllText(Path.Combine(folder, MarkerName), "made");       // so a later try knows it may go
            throw;
        }
    }

    /// <summary>
    /// A folder outside the profile may be changed by this user, the system and administrators only (Python is run from it). One that
    /// somebody else made is not used.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Protect(string folder)
    {
        var user = WindowsIdentity.GetCurrent().User!;
        SecurityIdentifier system = new(WellKnownSidType.LocalSystemSid, null), administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(true, false);
        foreach (var who in new[] { user, system, administrators })
            rules.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var directory = new DirectoryInfo(folder);
        if (!directory.Exists)
        {
            directory.Create(rules);
            return;
        }
        var owner = directory.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
        if (!user.Equals(owner) && !administrators.Equals(owner) && !system.Equals(owner)) throw new UnauthorizedAccessException("the folder belongs to somebody else");
        // setting them again would touch every file below (some ten thousand, 11 seconds) at each start
        if (!SameRules(directory.GetAccessControl(AccessControlSections.Access), rules)) directory.SetAccessControl(rules);
    }

    // protected against the folder above, and the same rules in any order
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static bool SameRules(DirectorySecurity a, DirectorySecurity b)
    {
        static HashSet<string> Of(DirectorySecurity s) => s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(r => $"{r.IdentityReference.Value} {r.FileSystemRights} {r.InheritanceFlags} {r.PropagationFlags} {r.AccessControlType} {r.IsInherited}").ToHashSet();
        return a.AreAccessRulesProtected && b.AreAccessRulesProtected && Of(a).SetEquals(Of(b));
    }
}
