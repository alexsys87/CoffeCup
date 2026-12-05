using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;
using CoffeCup.Core.Diagnostics;
using CoffeCup.Core.History;
using Wpf.Ui.Controls;

namespace CoffeCup.App.ViewModels;

/// <summary>History of the last days ("why did it not sleep") and the check of other programs' power requests.</summary>
public sealed partial class HistoryPageViewModel : LocalizedViewModel
{
    private readonly HistoryService _history;
    private readonly DialogService _dialogs;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private PowerCheckResult? _check;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckRequestsCommand))]
    private bool _isChecking;

    public HistoryPageViewModel(HistoryService history, DialogService dialogs)
    {
        _history = history;
        _dialogs = dialogs;
        history.Changed += (_, _) => Refresh();
        _timer.Tick += (_, _) => Refresh();
    }

    public IReadOnlyList<HistoryDayViewModel> Days { get; private set; } = [];

    public bool IsEmpty => Days.Count == 0;

    public string TodayText { get; private set; } = string.Empty;

    public string WeekText { get; private set; } = string.Empty;

    public IReadOnlyList<PowerRequestViewModel> Requests { get; private set; } = [];

    public string CheckStatus => _check switch
    {
        null => string.Empty,
        { Status: PowerCheckStatus.Cancelled } => Loc.Get("Diag_Cancelled"),
        { Status: PowerCheckStatus.Failed } => Loc.Get("Diag_Failed"),
        { Requests.Count: 0 } => Loc.Get("Diag_NoRequests"),
        _ when Requests.All(r => r.IsOwn) => Loc.Get("Diag_OnlyOwn"),
        _ => Loc.Format("Diag_Found", Requests.Count(r => !r.IsOwn)),
    };

    public bool HasOutput => _check is { Output.Length: > 0 };

    /// <summary>The page is visible: refresh now and every 30 s (the current period keeps growing).</summary>
    public void Activate()
    {
        Refresh();
        _timer.Start();
    }

    public void Deactivate() => _timer.Stop();

    protected override void OnCultureChanged()
    {
        Refresh();
        Requests = _check?.Requests.Select(r => new PowerRequestViewModel(r)).ToList() ?? [];
        base.OnCultureChanged();
    }

    private void Refresh()
    {
        var now = DateTimeOffset.Now;
        var entries = _history.History.Entries;
        var today = new DateTimeOffset(now.Date, now.Offset);
        TodayText = Loc.Format("History_Today", Formatting.Duration(AwakeHistory.AwakeWithin(entries, today, now)));
        WeekText = Loc.Format("History_Week", Formatting.Duration(AwakeHistory.AwakeWithin(entries, now - AwakeHistory.KeepFor, now)));
        Days = entries
            .GroupBy(e => e.Start.ToLocalTime().Date)
            .OrderByDescending(g => g.Key)
            .Select(g => new HistoryDayViewModel(g.Key, g.OrderByDescending(e => e.Start).ToList()))
            .ToList();
        OnPropertyChanged(nameof(Days));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(TodayText));
        OnPropertyChanged(nameof(WeekText));
    }

    [RelayCommand]
    private async Task ClearAsync()
    {
        if (await _dialogs.ConfirmAsync(Loc.Get("History_ClearTitle"), Loc.Get("History_ClearMessage"), Loc.Get("History_Clear"), destructive: true))
        {
            _history.Clear();
        }
    }

    private bool CanCheckRequests() => !IsChecking;

    [RelayCommand(CanExecute = nameof(CanCheckRequests))]
    private async Task CheckRequestsAsync()
    {
        IsChecking = true;
        try
        {
            _check = await PowerDiagnostics.CheckAsync();
            Requests = _check.Requests.Select(r => new PowerRequestViewModel(r)).ToList();
        }
        finally
        {
            IsChecking = false;
            OnPropertyChanged(nameof(Requests));
            OnPropertyChanged(nameof(CheckStatus));
            OnPropertyChanged(nameof(HasOutput));
        }
    }

    [RelayCommand]
    private Task ShowOutputAsync() => _dialogs.ShowTextAsync("powercfg /requests", Loc.Get("Diag_OutputIntro"), _check?.Output ?? string.Empty);
}

/// <summary>One day of the history, newest period first.</summary>
public sealed class HistoryDayViewModel
{
    public HistoryDayViewModel(DateTime day, IReadOnlyList<HistoryEntry> entries)
    {
        var awake = entries.Where(e => e.Kind == HistoryKind.Awake).Aggregate(TimeSpan.Zero, (sum, e) => sum + e.Duration);
        Header = day.ToString("dddd, d MMMM", Loc.Instance.Culture) + " · " + Loc.Format("History_DayAwake", Formatting.Duration(awake));
        Items = entries.Select(e => new HistoryItemViewModel(e)).ToList();
    }

    public string Header { get; }

    public IReadOnlyList<HistoryItemViewModel> Items { get; }
}

public sealed class HistoryItemViewModel
{
    public HistoryItemViewModel(HistoryEntry entry)
    {
        var culture = Loc.Instance.Culture;
        var start = entry.Start.ToLocalTime();
        var end = entry.End.ToLocalTime();
        var endText = end.Date == start.Date ? end.ToString("t", culture) : end.ToString("ddd t", culture);
        TimeText = $"{start.ToString("t", culture)} – {endText}";
        DurationText = Formatting.Duration(entry.Duration);
        IsSleep = entry.Kind == HistoryKind.Sleep;
        Icon = IsSleep ? SymbolRegular.WeatherMoon24 : SymbolRegular.DrinkCoffee24;
        Text = IsSleep
            ? Loc.Get("History_Slept")
            : string.Join(", ", entry.Reasons.Select(r => r == AwakeReason.Process ? Loc.Format("Reason_Process", entry.Detail ?? "?") : Loc.Get($"Reason_{r}")));
    }

    public string TimeText { get; }

    public string DurationText { get; }

    public string Text { get; }

    public bool IsSleep { get; }

    public SymbolRegular Icon { get; }
}

public sealed class PowerRequestViewModel
{
    public PowerRequestViewModel(PowerRequestEntry request)
    {
        Name = request.Name;
        Path = request.Path;
        Reason = request.Reason;
        var key = "Diag_Category_" + request.Category;
        var category = Loc.Instance[key];
        Category = category == $"[{key}]" ? request.Category : category;
        Type = request.Type;
        IsOwn = request.Name.StartsWith("CoffeCup", StringComparison.OrdinalIgnoreCase);
    }

    public string Name { get; }

    public string Path { get; }

    public string Reason { get; }

    public string Category { get; }

    public string Type { get; }

    /// <summary>CoffeCup's own request (shown, but not counted as "someone else").</summary>
    public bool IsOwn { get; }
}
