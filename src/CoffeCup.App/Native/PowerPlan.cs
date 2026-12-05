using System.Runtime.InteropServices;

namespace CoffeCup.App.Native;

/// <summary>
/// Reads and writes settings of the active power plan (powrprof), the same values as "Power Options" in the
/// Control Panel; no administrator rights are needed for them. Also reports what the hardware offers.
/// </summary>
internal static partial class PowerPlan
{
    /// <summary>SUB_BUTTONS / LIDACTION: 0 do nothing, 1 sleep, 2 hibernate, 3 shut down.</summary>
    public static readonly Guid ButtonsSubgroup = new("4f971e89-eebd-4455-a8de-9e59040e7347");
    public static readonly Guid LidAction = new("5ca83367-6e45-459f-a27b-476b1d01c936");

    /// <summary>SUB_SLEEP / RTCWAKE ("Allow wake timers"): 0 disable, 1 enable, 2 important wake timers only.</summary>
    public static readonly Guid SleepSubgroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    public static readonly Guid WakeTimers = new("bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d");

    /// <summary>GUID_LIDSWITCH_STATE_CHANGE for RegisterPowerSettingNotification: data 0 closed, 1 open.</summary>
    public static readonly Guid LidSwitchStateChange = new("ba3e0f4d-b817-4094-a2d1-d56379e6a0f3");

    public const int WmPowerBroadcast = 0x0218;
    public const int PbtPowerSettingChange = 0x8013;

    public static Guid? ActiveScheme()
    {
        if (PowerGetActiveScheme(0, out var pointer) != 0 || pointer == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    /// <summary>The value of a setting on AC power and on battery, or null when it cannot be read.</summary>
    public static (uint Ac, uint Dc)? Read(Guid scheme, Guid subgroup, Guid setting)
    {
        try
        {
            return PowerReadACValueIndex(0, ref scheme, ref subgroup, ref setting, out var ac) == 0
                && PowerReadDCValueIndex(0, ref scheme, ref subgroup, ref setting, out var dc) == 0
                    ? (ac, dc)
                    : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Writes both values and re-applies the plan when it is the active one (a change takes effect only then).</summary>
    public static bool Write(Guid scheme, Guid subgroup, Guid setting, uint ac, uint dc)
    {
        try
        {
            var ok = PowerWriteACValueIndex(0, ref scheme, ref subgroup, ref setting, ac) == 0
                & PowerWriteDCValueIndex(0, ref scheme, ref subgroup, ref setting, dc) == 0;
            if (ActiveScheme() == scheme)
            {
                PowerSetActiveScheme(0, ref scheme);
            }

            return ok;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Lid switch present; modern standby (S0 low power idle, "AoAc") instead of classic sleep.</summary>
    public static (bool LidPresent, bool ModernStandby) Capabilities()
    {
        // SYSTEM_POWER_CAPABILITIES is 76 bytes of BOOLEANs and a few structures; the buffer is larger to be safe.
        Span<byte> caps = stackalloc byte[256];
        try
        {
            unsafe
            {
                fixed (byte* p = caps)
                {
                    if (!GetPwrCapabilities(p))
                    {
                        return (false, false);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return (false, false);
        }

        // Offsets: LidPresent = 2, AoAc = 20.
        return (caps[2] != 0, caps[20] != 0);
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid scheme);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadACValueIndex(nint rootPowerKey, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadDCValueIndex(nint rootPowerKey, ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteACValueIndex(nint rootPowerKey, ref Guid scheme, ref Guid subgroup, ref Guid setting, uint value);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerWriteDCValueIndex(nint rootPowerKey, ref Guid scheme, ref Guid subgroup, ref Guid setting, uint value);

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static unsafe partial bool GetPwrCapabilities(byte* capabilities);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    // ----- Wake timers -----

    public const uint TimerAllAccess = 0x1F0003;
    public const int ErrorNotSupported = 50;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWaitableTimerEx(nint attributes, string? name, uint flags, uint access);

    /// <summary><paramref name="dueTime"/>: positive = absolute UTC FILETIME; <paramref name="resume"/> wakes the computer.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWaitableTimer(nint timer, ref long dueTime, int period, nint completionRoutine, nint argument, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CancelWaitableTimer(nint timer);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    // ----- Lid switch notifications -----

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint RegisterPowerSettingNotification(nint recipient, ref Guid powerSettingGuid, int flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterPowerSettingNotification(nint handle);
}
