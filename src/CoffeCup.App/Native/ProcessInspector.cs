using System.Diagnostics;
using System.Runtime.InteropServices;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.Native;

/// <summary>
/// Reads what the "running programs" rules need beyond process names: command lines (only of processes
/// whose name a rule asks for) and titles of visible windows. Processes of other users or elevated ones
/// cannot be read without admin rights; they simply have no command line.
/// </summary>
internal static partial class ProcessInspector
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    /// <summary>Running processes with command lines; <paramref name="names"/> null means every process.</summary>
    public static List<ProcessDetail> Details(IReadOnlySet<string>? names)
    {
        var result = new List<ProcessDetail>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    var name = p.ProcessName;
                    if (names is null || names.Contains(name))
                    {
                        result.Add(new ProcessDetail(name, p.Id, CommandLine(p.Id)));
                    }
                }
                catch (InvalidOperationException)
                {
                    // Exited meanwhile.
                }
            }
        }

        return result;
    }

    /// <summary>Command line of a process (Windows 8.1+), or null when it cannot be read.</summary>
    public static string? CommandLine(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            var status = NtQueryInformationProcess(handle, ProcessCommandLineInformation, 0, 0, out var length);
            if (status != StatusInfoLengthMismatch || length <= 0 || length > 1 << 20)
            {
                return null;
            }

            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, length, out _) != 0)
                {
                    return null;
                }

                // The buffer starts with a UNICODE_STRING that points into the same buffer.
                var chars = Marshal.ReadInt16(buffer) / 2;
                var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                return chars > 0 && text != 0 ? Marshal.PtrToStringUni(text, chars) : string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Titles of visible top-level windows that have one.</summary>
    public static unsafe List<string> WindowTitles()
    {
        var titles = new List<string>();
        var handle = GCHandle.Alloc(titles);
        try
        {
            EnumWindows(&CollectTitle, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return titles;
    }

    [UnmanagedCallersOnly]
    private static unsafe int CollectTitle(nint hwnd, nint state)
    {
        if (IsWindowVisible(hwnd))
        {
            var buffer = stackalloc char[512];
            var length = GetWindowText(hwnd, buffer, 512);
            if (length > 0 && GCHandle.FromIntPtr(state).Target is List<string> titles)
            {
                titles.Add(new string(buffer, 0, length));
            }
        }

        return 1;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(nint process, int infoClass, nint info, int length, out int returnLength);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static unsafe partial int GetWindowText(nint hwnd, char* text, int maxCount);
}
