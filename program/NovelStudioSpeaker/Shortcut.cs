using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace NovelStudio.Speaker;

/// <summary>A .lnk file by the shell's own object (IShellLink), in the form that survives trimming.</summary>
internal static partial class Shortcut
{
    public static void Create(string file, string target, string workingFolder)
    {
        Guid shellLink = new("00021401-0000-0000-C000-000000000046"), unknown = new("00000000-0000-0000-C000-000000000046");
        Marshal.ThrowExceptionForHR(CoCreateInstance(in shellLink, 0, 1, in unknown, out var pointer));
        try
        {
            var made = new StrategyBasedComWrappers().GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.None);
            var link = (IShellLinkW)made;
            link.SetPath(target);
            link.SetWorkingDirectory(workingFolder);
            ((IPersistFile)made).Save(file, true);
        }
        finally { Marshal.Release(pointer); }
    }

    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid type, nint outer, int context, in Guid contract, out nint made);

    // the methods stand in the order of the interface; what is not used only holds its place
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(nint a, int b, nint c, int d);
        void GetIDList(nint a);
        void SetIDList(nint a);
        void GetDescription(nint a, int b);
        void SetDescription(string description);
        void GetWorkingDirectory(nint a, int b);
        void SetWorkingDirectory(string folder);
        void GetArguments(nint a, int b);
        void SetArguments(string arguments);
        void GetHotkey(nint a);
        void SetHotkey(short key);
        void GetShowCmd(nint a);
        void SetShowCmd(int show);
        void GetIconLocation(nint a, int b, nint c);
        void SetIconLocation(string file, int index);
        void SetRelativePath(string file, int reserved);
        void Resolve(nint window, int flags);
        void SetPath(string file);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        void GetClassID(nint a);
        [PreserveSig] int IsDirty();
        void Load(string file, int mode);
        void Save(string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
    }
}
