using System.Runtime.CompilerServices;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

/// <summary>Automatic triggers: CPU, GPU, network traffic and running programs.</summary>
public sealed class TriggersPageViewModel : LocalizedViewModel
{
    private static readonly char[] Separators = ['\r', '\n', ',', ';'];
    private string _processesText;

    public TriggersPageViewModel(AwakeService awake)
    {
        Awake = awake;
        _processesText = string.Join(Environment.NewLine, T.Processes);
    }

    public AwakeService Awake { get; }

    public bool CpuEnabled { get => T.CpuEnabled; set => Set(() => T.CpuEnabled = value); }

    public int CpuPercent { get => T.CpuPercent; set => Set(() => T.CpuPercent = Math.Clamp(value, 1, 100)); }

    public bool GpuEnabled { get => T.GpuEnabled; set => Set(() => T.GpuEnabled = value); }

    public int GpuPercent { get => T.GpuPercent; set => Set(() => T.GpuPercent = Math.Clamp(value, 1, 100)); }

    public bool NetworkEnabled { get => T.NetworkEnabled; set => Set(() => T.NetworkEnabled = value); }

    public int NetworkKBps { get => T.NetworkKBps; set => Set(() => T.NetworkKBps = Math.Clamp(value, 1, 10_000_000)); }

    public bool ProcessesEnabled { get => T.ProcessesEnabled; set => Set(() => T.ProcessesEnabled = value); }

    /// <summary>One process name per line (or separated by commas).</summary>
    public string ProcessesText
    {
        get => _processesText;
        set
        {
            _processesText = value;
            Set(() => T.Processes = value
                .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(AwakeEngine.NormalizeProcessName)
                .Where(n => n.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList());
        }
    }

    public int SustainSeconds { get => T.SustainSeconds; set => Set(() => T.SustainSeconds = Math.Clamp(value, 0, 3600)); }

    public int LingerMinutes { get => T.LingerMinutes; set => Set(() => T.LingerMinutes = Math.Clamp(value, 0, 24 * 60)); }

    public string CpuHint => Loc.Format("Triggers_CpuHint", CpuPercent);

    public string GpuHint => Loc.Format("Triggers_GpuHint", GpuPercent);

    public string NetworkHint => Loc.Format("Triggers_NetworkHint", NetworkKBps);

    private TriggerSettings T => Awake.Config.Triggers;

    private void Set(Action apply, [CallerMemberName] string? name = null)
    {
        apply();
        Awake.ConfigChanged();
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(CpuHint));
        OnPropertyChanged(nameof(GpuHint));
        OnPropertyChanged(nameof(NetworkHint));
    }
}
