using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WheelWizard.Shared.Processes;

/// <summary>
/// Programs that only work for the launcher, such as a compiler, with everything they start themselves. Windows ends them together with the
/// launcher, also when it crashes or is ended in the Task Manager. On other systems they go on until they are done.
/// </summary>
public sealed class HelperProcesses : IDisposable
{
    // Windows calls such a group a job. With this limit it ends once nobody has it open anymore, and only the launcher ever does
    private const int ExtendedLimits = 9;
    private const uint KillOnClose = 0x2000;

    private readonly SafeFileHandle? _job;

    public HelperProcesses()
    {
        if (!OperatingSystem.IsWindows())
            return;
        _job = CreateJobObjectW(IntPtr.Zero, null);
        SetInformationJobObject(_job, ExtendedLimits, new Limits { Flags = KillOnClose }, Marshal.SizeOf<Limits>());
    }

    /// <summary>To be called right after the program's start: what it has started before then isn't in the group.</summary>
    public void Add(Process process)
    {
        if (_job is not null)
            AssignProcessToJobObject(_job, process.SafeHandle);
    }

    /// <summary>
    /// Ends them all at once, on Windows. <see cref="Process.Kill(bool)"/> goes from one program to those it has started, and there it leaves some behind now
    /// and then when they are many: compilers that go on until their files are done.
    /// </summary>
    public void EndAll()
    {
        if (_job is not null)
            TerminateJobObject(_job, 1);
    }

    public void Dispose() => _job?.Dispose();

    /// <summary><c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c> of 64-bit Windows, of which only the flags are used.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct Limits
    {
        [FieldOffset(16)]
        public uint Flags;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr security, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, in Limits limits, int size);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);
}
