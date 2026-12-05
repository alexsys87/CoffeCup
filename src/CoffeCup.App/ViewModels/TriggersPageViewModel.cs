using System.Runtime.CompilerServices;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Native;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

/// <summary>Automatic triggers: CPU, GPU, network traffic and running programs.</summary>
public sealed partial class TriggersPageViewModel : LocalizedViewModel
{
    private readonly DialogService _dialogs;
    private string _processesText;

    public TriggersPageViewModel(AwakeService awake, DialogService dialogs)
    {
        Awake = awake;
        _dialogs = dialogs;
        _processesText = string.Join(Environment.NewLine, T.Processes);
    }

    public AwakeService Awake { get; }

    public bool CpuEnabled { get => T.CpuEnabled; set => Set(() => T.CpuEnabled = value); }

    public int CpuPercent { get => T.CpuPercent; set => Set(() => T.CpuPercent = Math.Clamp(value, 1, 100)); }

    public bool GpuEnabled { get => T.GpuEnabled; set => Set(() => T.GpuEnabled = value); }

    public int GpuPercent { get => T.GpuPercent; set => Set(() => T.GpuPercent = Math.Clamp(value, 1, 100)); }

    public bool NetworkEnabled { get => T.NetworkEnabled; set => Set(() => T.NetworkEnabled = value); }

    public int NetworkKBps { get => T.NetworkKBps; set => Set(() => T.NetworkKBps = Math.Clamp(value, 1, 10_000_000)); }

    public bool AudioEnabled { get => T.AudioEnabled; set => Set(() => T.AudioEnabled = value); }

    public bool ProcessesEnabled { get => T.ProcessesEnabled; set => Set(() => T.ProcessesEnabled = value); }

    /// <summary>One rule per line (see <see cref="ProcessRule"/>); plain names may also be separated by commas.</summary>
    public string ProcessesText
    {
        get => _processesText;
        set
        {
            _processesText = value;
            Set(() => T.Processes = ProcessRule.SplitLines(value ?? string.Empty));
        }
    }

    public int SustainSeconds { get => T.SustainSeconds; set => Set(() => T.SustainSeconds = Math.Clamp(value, 0, 3600)); }

    public int LingerMinutes { get => T.LingerMinutes; set => Set(() => T.LingerMinutes = Math.Clamp(value, 0, 24 * 60)); }

    public string CpuHint => Loc.Format("Triggers_CpuHint", CpuPercent);

    public string GpuHint => Loc.Format("Triggers_GpuHint", GpuPercent);

    public string NetworkHint => Loc.Format("Triggers_NetworkHint", NetworkKBps);

    private TriggerSettings T => Awake.Config.Triggers;

    /// <summary>Lists running programs with their command lines and the window titles, to copy into a rule.</summary>
    [RelayCommand]
    private async Task ShowRunningProgramsAsync()
    {
        var (details, titles) = await Task.Run(() => (ProcessInspector.Details(null), ProcessInspector.WindowTitles()));
        var text = new StringBuilder();
        foreach (var p in details.Where(p => !string.IsNullOrWhiteSpace(p.CommandLine)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id))
        {
            text.Append(p.Name).Append("   ").AppendLine(p.CommandLine!.ReplaceLineEndings(" "));
        }

        var others = details.Where(p => string.IsNullOrWhiteSpace(p.CommandLine)).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (others.Count > 0)
        {
            text.AppendLine().AppendLine(Loc.Get("Triggers_RunningNoCommandLine")).AppendLine(string.Join(", ", others));
        }

        text.AppendLine().AppendLine(Loc.Get("Triggers_RunningWindows"));
        foreach (var title in titles.Distinct().Order(StringComparer.CurrentCultureIgnoreCase))
        {
            text.Append(ProcessRule.TitlePrefix).AppendLine(title);
        }

        await _dialogs.ShowTextAsync(Loc.Get("Triggers_RunningTitle"), Loc.Get("Triggers_RunningIntro"), text.ToString());
    }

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
