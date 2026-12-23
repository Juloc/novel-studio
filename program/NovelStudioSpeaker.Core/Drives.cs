using System.Security.AccessControl;
using System.Security.Principal;

namespace NovelStudio.Speaker;

/// <summary>A fixed drive: <c>E:\</c> and its free bytes.</summary>
public sealed record Drive(string Root, long Free);

public sealed record DriveItem(string Root, string Label, bool Selectable);

/// <summary>The choice of the drive for the large part (about 15 GB).</summary>
public static class Drives
{
    /// <summary>The list as it is offered and the one chosen already: the one with the most space that has enough.</summary>
    public static (IReadOnlyList<DriveItem> Items, string? Chosen) Offer(Texts texts, IEnumerable<Drive> drives)
    {
        var sorted = drives.OrderBy(d => d.Root, StringComparer.OrdinalIgnoreCase).ToList();
        var items = sorted.Select(d => new DriveItem(d.Root, texts.DriveLabel(d.Root.TrimEnd('\\', '/'), d.Free), d.Free >= Setup.NeededBytes)).ToList();
        return (items, sorted.Where(d => d.Free >= Setup.NeededBytes).MaxBy(d => d.Free)?.Root);
    }

    /// <summary>Beside the small data on its own drive, else a folder of its own at the top of the chosen drive.</summary>
    public static string LargeFolder(string dataFolder, string root) =>
        string.Equals(Path.GetPathRoot(dataFolder), root, StringComparison.OrdinalIgnoreCase) ? dataFolder : Path.Combine(root, "NovelStudioSpeaker");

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
        if (!Same(directory.GetAccessControl(AccessControlSections.Access), rules)) directory.SetAccessControl(rules);
    }

    // protected against the folder above, and the same rules in any order
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static bool Same(DirectorySecurity a, DirectorySecurity b)
    {
        static HashSet<string> Of(DirectorySecurity s) => s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(r => $"{r.IdentityReference.Value} {r.FileSystemRights} {r.InheritanceFlags} {r.PropagationFlags} {r.AccessControlType} {r.IsInherited}").ToHashSet();
        return a.AreAccessRulesProtected && b.AreAccessRulesProtected && Of(a).SetEquals(Of(b));
    }
}
