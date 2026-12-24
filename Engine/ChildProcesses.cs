using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Husnexa.Engine;

/// <summary>
/// Ties every tool Husnexa starts to Husnexa itself: Windows ends them the moment this process
/// is gone, even after a crash, so no FFmpeg is ever left running (and writing) on its own.
/// </summary>
public static class ChildProcesses
{
    private const uint KillOnClose = 0x2000;      // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    private const int  ExtendedLimits = 9;        // JobObjectExtendedLimitInformation

    // Kept open for the life of the app; closing it is what ends the children.
    private static readonly IntPtr Job = Create();

    /// <summary>Adopts a process that was just started. Failing is harmless: it then behaves as before.</summary>
    public static void Adopt(Process process)
    {
        try { if (Job != IntPtr.Zero) AssignProcessToJobObject(Job, process.Handle); }
        catch { /* it already ended */ }
    }

    /// <summary>Ends every tool that is still running, at once.</summary>
    public static void EndAll()
    {
        if (Job != IntPtr.Zero) TerminateJobObject(Job, 1);
    }

    /// <summary>Kills a process and waits until it has let go of its files.</summary>
    public static async Task EndAsync(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(limit.Token);
        }
        catch { /* already gone, or Windows is slow to let go: the caller retries its delete */ }
    }

    private static IntPtr Create()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return job;

        var info = new ExtendedLimit { Basic = { LimitFlags = KillOnClose } };
        return SetInformationJobObject(job, ExtendedLimits, ref info, (uint)Marshal.SizeOf<ExtendedLimit>()) ? job : IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr security, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimit info, uint size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool TerminateJobObject(IntPtr job, uint exitCode);
}
