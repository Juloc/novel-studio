using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace NovelStudio.Speaker;

/// <summary>DPAPI: only this Windows user can read what it locks.</summary>
internal sealed class UserProtector : IProtector
{
    private static readonly byte[] Purpose = "Novel Studio speaking program"u8.ToArray();

    public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] locked) => ProtectedData.Unprotect(locked, Purpose, DataProtectionScope.CurrentUser);
}

internal sealed class Pc : IMachine
{
    public async Task<long> CardMemoryAsync(CancellationToken ct)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"), "--query-gpu=memory.total --format=csv,noheader,nounits")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        };
        try
        {
            using var process = Process.Start(start)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            var output = await process.StandardOutput.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => long.TryParse(l, out var mib) ? mib : 0).DefaultIfEmpty().Max();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception || (e is OperationCanceledException && !ct.IsCancellationRequested)) { return 0; }
    }

    public long FreeBytes(string folder) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;

    public bool HasRuntime() => new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" }.All(f => File.Exists(Path.Combine(Environment.SystemDirectory, f)));
}

/// <summary>What the program puts into Windows for this user, without administrator rights. With a data folder of a test nothing of it is touched.</summary>
internal sealed class Installation(Folders folders, bool test, Texts texts)
{
    private const string Id = "NovelStudioSpeaker";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Id;

    private string Name => texts.German ? "Novel Studio Sprechprogramm" : "Novel Studio Speaker";

    private static IEnumerable<string> Shortcuts => new[] { "Novel Studio Sprechprogramm.lnk", "Novel Studio Speaker.lnk" }
        .Select(n => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), n));

    public void Register(string version)
    {
        if (test) return;
        using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            key.SetValue("DisplayName", Name);
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", "Novel Studio");
            key.SetValue("InstallLocation", folders.Install);
            key.SetValue("DisplayIcon", folders.Exe);
            key.SetValue("UninstallString", $"\"{folders.Exe}\" --uninstall");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
        }
        foreach (var old in Shortcuts) File.Delete(old);
        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"));
    }

    // the shell's own object for .lnk files
    private void CreateShortcut(string file)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        var shell = Activator.CreateInstance(type)!;
        var link = type.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, [file])!;
        link.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, link, [folders.Exe]);
        link.GetType().InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, link, [folders.Install]);
        link.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
    }

    public bool Autostart
    {
        get
        {
            if (test) return _testAutostart;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Id) is not null;
        }
        set
        {
            if (test)
            {
                _testAutostart = value;
                return;
            }
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Id, $"\"{folders.Exe}\" --background");
            else key.DeleteValue(Id, false);
        }
    }

    private bool _testAutostart;

    /// <summary>Everything the program made. Its own file is running, so a small command removes it a moment later.</summary>
    public void Remove()
    {
        if (!test)
        {
            Autostart = false;
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            foreach (var shortcut in Shortcuts) File.Delete(shortcut);
        }
        folders.RemoveData();
        var files = string.Join(' ', new[] { folders.Exe, folders.Exe + ".old" }.Select(f => $"\"{f}\""));
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c ping -n 4 127.0.0.1 >nul & del /f /q {files} & rmdir \"{folders.Install}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
        });
    }
}

/// <summary>One instance per data folder; a second start tells the first what it wants.</summary>
internal sealed class Instance : IDisposable
{
    private readonly string _name;
    private readonly Mutex _mutex;
    private bool _owned;

    public Instance(Folders folders)
    {
        _name = "NovelStudioSpeaker-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folders.Data.ToUpperInvariant())))[..16];
        _mutex = new Mutex(false, @"Local\" + _name);
    }

    public bool Take(TimeSpan patience)
    {
        try { return _owned = _mutex.WaitOne(patience); }
        catch (AbandonedMutexException) { return _owned = true; }
    }

    public void Listen(Action<string> told) => _ = Task.Run(async () =>
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe);
                if (await reader.ReadLineAsync() is { } line) told(line);
            }
            catch (IOException) { await Task.Delay(500); }
        }
    });

    public bool Tell(string message)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(message);
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose()
    {
        // called early when the program hands over to another one, and again at the end
        if (_owned) _mutex.ReleaseMutex();
        _owned = false;
        _mutex.Dispose();
    }
}

internal static partial class Native
{
    [DllImport("dwmapi")]
    public static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(nint icon);

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PrintWindow(nint window, nint hdc, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(nint window, out Rect rect);

    [DllImport("dwmapi")]
    public static extern int DwmGetWindowAttribute(nint window, int attribute, out Rect value, int size);

    public static bool SystemIsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    public static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
