using System.IO;
using Microsoft.Win32;

namespace CoffeCup.App.Services;

/// <summary>"Start with Windows" via HKCU\...\Run (no admin rights needed).</summary>
public static class AutostartService
{
    public const string AutostartArgument = "--autostart";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CoffeCup";

    private static string Command => $"\"{Environment.ProcessPath}\" {AutostartArgument}";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, Command);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>Re-writes the entry if the program was moved to another folder.</summary>
    public static void Repair()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            if (key?.GetValue(ValueName) is string value && value != Command)
            {
                Set(true);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }
    }
}

/// <summary>
/// One instance per user; a second launch brings the running window to the front, or, with a command
/// (<c>--timer 90</c>), hands the command to the running copy over <see cref="CoffeCup.Core.Commands.CommandPipe"/>.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string Name = "CoffeCup-7C4E2A90-SingleInstance";
    private Mutex? _mutex;
    private EventWaitHandle? _event;
    private RegisteredWaitHandle? _registration;

    /// <param name="activateExisting">When another copy runs, ask it to show its window.</param>
    public bool TryAcquire(bool activateExisting = true)
    {
        _mutex = new Mutex(true, @"Local\" + Name, out var created);
        if (created)
        {
            _event = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + Name + "-Show");
            return true;
        }

        if (activateExisting)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(@"Local\" + Name + "-Show");
                ev.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                // The first instance is still starting up.
            }
        }

        _mutex.Dispose();
        _mutex = null;
        return false;
    }

    public void OnActivationRequested(Action action)
    {
        if (_event is null)
        {
            return;
        }

        _registration = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => action(), null, Timeout.Infinite, false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _event?.Dispose();
        if (_mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }

            _mutex.Dispose();
        }
    }
}
