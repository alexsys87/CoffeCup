using CoffeCup.App.Native;
using static CoffeCup.App.Native.NativeMethods;

namespace CoffeCup.App.Services;

/// <summary>
/// Holds the "system/display required" state with SetThreadExecutionState(ES_CONTINUOUS ...).
/// The state belongs to the calling thread, so call it on the UI thread, which lives as long as the app.
/// Visible in "powercfg /requests".
/// </summary>
public sealed class PowerRequest
{
    private ExecutionState _current = ExecutionState.Continuous;

    public bool KeepsSystem => _current.HasFlag(ExecutionState.SystemRequired);

    public bool KeepsDisplay => _current.HasFlag(ExecutionState.DisplayRequired);

    public void Apply(bool keepSystem, bool keepDisplay)
    {
        var wanted = ExecutionState.Continuous;
        if (keepSystem)
        {
            wanted |= ExecutionState.SystemRequired;
        }

        if (keepSystem && keepDisplay)
        {
            wanted |= ExecutionState.DisplayRequired;
        }

        if (wanted != _current)
        {
            SetThreadExecutionState(wanted);
            _current = wanted;
        }
    }

    public void Release() => Apply(false, false);
}
