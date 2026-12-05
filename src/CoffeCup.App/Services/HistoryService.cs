using System.IO;
using System.Windows;
using System.Windows.Threading;
using CoffeCup.Core.History;
using Microsoft.Win32;

namespace CoffeCup.App.Services;

/// <summary>
/// Keeps <see cref="AwakeHistory"/> up to date from every evaluation of <see cref="AwakeService"/> and from
/// Windows sleep / wake events, and stores it in %LOCALAPPDATA%\CoffeCup\history.json.
/// </summary>
public sealed class HistoryService : IDisposable
{
    private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(5);

    private readonly AwakeService _awake;
    private readonly Dispatcher _dispatcher;
    private readonly string _path = Path.Combine(SettingsService.DataFolder, "history.json");
    private DateTimeOffset _savedAt = DateTimeOffset.MinValue;
    private bool _disposed;

    public HistoryService(AwakeService awake)
    {
        _awake = awake;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        History = new AwakeHistory(AwakeHistory.Load(_path));
        History.Prune(DateTimeOffset.Now);
        awake.StateChanged += OnStateChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    /// <summary>Raised on the UI thread when a period started or ended, or the history was cleared.</summary>
    public event EventHandler? Changed;

    public AwakeHistory History { get; }

    public void Clear()
    {
        History.Clear();
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ends the current period and saves (at exit).</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _awake.StateChanged -= OnStateChanged;
        History.Close();
        Save();
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        var now = DateTimeOffset.Now;
        if (History.Update(now, _awake.Decision))
        {
            History.Prune(now);
            Save();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        else if (now - _savedAt >= SaveInterval)
        {
            Save();
        }
    }

    /// <summary>Raised on a SystemEvents thread: handled synchronously so the file is written before the computer sleeps.</summary>
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is not (PowerModes.Suspend or PowerModes.Resume))
        {
            return;
        }

        _dispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            var now = DateTimeOffset.Now;
            if (e.Mode == PowerModes.Suspend)
            {
                History.Suspended(now);
            }
            else
            {
                History.Resumed(now);
            }

            Save();
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    private void Save()
    {
        History.Save(_path);
        _savedAt = DateTimeOffset.Now;
    }
}
