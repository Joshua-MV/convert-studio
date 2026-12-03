using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ConvertStudio.Core.Platform;

/// <summary>
/// A Windows Job Object configured with KILL_ON_JOB_CLOSE. Every FFmpeg process is assigned to it, so if
/// Convert Studio exits or crashes, Windows terminates any running conversions instead of leaving orphaned
/// encoders consuming CPU in the background.
/// </summary>
public sealed partial class ProcessJob : IDisposable
{
    private readonly nint _handle;

    public static ProcessJob Shared { get; } = new();

    private ProcessJob()
    {
        _handle = CreateJobObjectW(0, null);
        if (_handle == 0) return;

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE },
        };
        var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ptr, (uint)size);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>Adds the process to the job. Returns false if the OS refused (the process still runs).</summary>
    public bool TryAssign(Process process)
    {
        if (_handle == 0) return false;
        try { return AssignProcessToJobObject(_handle, process.Handle); }
        catch (InvalidOperationException) { return false; }
        catch (Win32Exception) { return false; }
    }

    public void Dispose()
    {
        if (_handle != 0) CloseHandle(_handle);
    }

    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;
    private const int JobObjectExtendedLimitInformation = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObjectW(nint lpJobAttributes, string? lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint hJob, int infoClass, nint lpInfo, uint cbInfoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}

/// <summary>Suspends and resumes a process. Used to pause a running conversion without losing progress.</summary>
public static partial class ProcessSuspension
{
    public static bool Suspend(Process process)
    {
        try { return NtSuspendProcess(process.Handle) == 0; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return false; }
    }

    public static bool Resume(Process process)
    {
        try { return NtResumeProcess(process.Handle) == 0; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return false; }
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtSuspendProcess(nint processHandle);

    [LibraryImport("ntdll.dll")]
    private static partial int NtResumeProcess(nint processHandle);
}
