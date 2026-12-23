using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NovelStudio.Speaker;

public sealed record Command(string File, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment, string? Folder = null);

/// <summary>Runs a program and gives each line it writes; the exit code. A cancel ends it with all it started.</summary>
public interface IProcesses
{
    Task<int> RunAsync(Command command, Action<string> line, CancellationToken ct);
}

public sealed class Processes : IProcesses, IDisposable
{
    // closing the job (also by the system when the program is killed) ends every child
    private readonly JobObject? _job = OperatingSystem.IsWindows() ? JobObject.Create() : null;

    public async Task<int> RunAsync(Command command, Action<string> line, CancellationToken ct)
    {
        var start = new ProcessStartInfo(command.File)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = command.Folder ?? Path.GetDirectoryName(command.File) ?? "",
        };
        foreach (var argument in command.Arguments) start.ArgumentList.Add(argument);
        // nothing of the person's own Python or pip settings, and no key that happens to be there
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("PYTHON", StringComparison.OrdinalIgnoreCase) || k.StartsWith("PIP_", StringComparison.OrdinalIgnoreCase)
                     || k.StartsWith("HF_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("NOVEL_STUDIO_", StringComparison.OrdinalIgnoreCase)).ToList())
            start.Environment.Remove(name);
        foreach (var (name, value) in command.Environment) start.Environment[name] = value;

        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) line(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) line(e.Data); };
        process.Start();
        if (OperatingSystem.IsWindows()) _job!.Add(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* it just ended */ }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        return process.ExitCode;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) _job!.Dispose();
    }
}

/// <summary>A Windows job object that ends its processes when its last handle is closed.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed partial class JobObject : IDisposable
{
    private readonly Microsoft.Win32.SafeHandles.SafeFileHandle _handle;

    private JobObject(Microsoft.Win32.SafeHandles.SafeFileHandle handle) => _handle = handle;

    public static JobObject Create()
    {
        var handle = CreateJobObjectW(0, 0);
        if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception();
        var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 } };       // kill on close
        if (!SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>())) throw new System.ComponentModel.Win32Exception();
        return new JobObject(handle);
    }

    public void Add(Process process)
    {
        if (!AssignProcessToJobObject(_handle, process.SafeHandle) && !process.HasExited) throw new System.ComponentModel.Win32Exception();
    }

    public void Dispose() => _handle.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadTransfers, WriteTransfers, OtherTransfers;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateJobObjectW(nint attributes, nint name);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(Microsoft.Win32.SafeHandles.SafeFileHandle job, int kind, ref ExtendedLimits information, uint length);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(Microsoft.Win32.SafeHandles.SafeFileHandle job, Microsoft.Win32.SafeHandles.SafeProcessHandle process);
}
