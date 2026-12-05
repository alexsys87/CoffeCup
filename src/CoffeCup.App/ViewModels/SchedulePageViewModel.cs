using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

/// <summary>Weekly schedule: keep-awake windows per day (Monday first), days off and the wake timer.</summary>
public sealed partial class SchedulePageViewModel : LocalizedViewModel
{
    private static readonly DayOfWeek[] Order =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    private readonly AwakeService _awake;

    public SchedulePageViewModel(AwakeService awake, WakeTimerService wake)
    {
        _awake = awake;
        Wake = wake;
        Days = new ObservableCollection<DayRowViewModel>(Order.Select(d => new DayRowViewModel(d, awake)));
        DaysOff = new ObservableCollection<DayOffRowViewModel>(awake.Config.Schedule.Exceptions.Select(e => new DayOffRowViewModel(e, awake, RemoveDayOff)));
        awake.StateChanged += (_, _) => OnPropertyChanged(nameof(StateText));
    }

    public ObservableCollection<DayRowViewModel> Days { get; }

    public ObservableCollection<DayOffRowViewModel> DaysOff { get; }

    public WakeTimerService Wake { get; }

    public bool WakeToStart
    {
        get => _awake.Config.Schedule.WakeToStart;
        set
        {
            _awake.Config.Schedule.WakeToStart = value;
            _awake.ConfigChanged();
            OnPropertyChanged();
        }
    }

    public string ModernStandbyText => Wake.ModernStandby ? Loc.Get("Wake_ModernStandby") : string.Empty;

    [RelayCommand]
    private void AllowWakeTimers() => Wake.AllowWakeTimers();

    /// <summary>A new range of days off: tomorrow, one day.</summary>
    [RelayCommand]
    private void AddDayOff()
    {
        var date = DateOnly.FromDateTime(DateTime.Today.AddDays(1));
        var range = new DayOffRange { From = date, To = date };
        _awake.Config.Schedule.Exceptions.Add(range);
        _awake.ConfigChanged();
        DaysOff.Add(new DayOffRowViewModel(range, _awake, RemoveDayOff));
    }

    /// <summary>Removes the ranges that ended before today.</summary>
    [RelayCommand]
    private void RemovePastDaysOff()
    {
        foreach (var row in DaysOff.Where(r => r.IsPast).ToList())
        {
            RemoveDayOff(row);
        }
    }

    private void RemoveDayOff(DayOffRowViewModel row)
    {
        _awake.Config.Schedule.Exceptions.Remove(row.Range);
        _awake.ConfigChanged();
        DaysOff.Remove(row);
    }

    public bool Enabled
    {
        get => _awake.Config.Schedule.Enabled;
        set
        {
            _awake.Config.Schedule.Enabled = value;
            _awake.ConfigChanged();
            OnPropertyChanged();
            OnPropertyChanged(nameof(StateText));
        }
    }

    public string StateText => !Enabled
        ? Loc.Get("Schedule_StateOff")
        : ScheduleEvaluator.IsActive(_awake.Config.Schedule, DateTime.Now)
            ? Loc.Get("Schedule_StateActive")
            : Loc.Get("Schedule_StateInactive");

    /// <summary>Preset: Monday–Friday 09:00–18:00, weekend off.</summary>
    [RelayCommand]
    private void Workdays() => Preset(d => d is not (DayOfWeek.Saturday or DayOfWeek.Sunday), new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0));

    /// <summary>Preset: every night 22:00–07:00.</summary>
    [RelayCommand]
    private void Nights() => Preset(_ => true, new TimeSpan(22, 0, 0), new TimeSpan(7, 0, 0));

    /// <summary>Preset: all day, every day.</summary>
    [RelayCommand]
    private void Always() => Preset(_ => true, TimeSpan.Zero, TimeSpan.Zero);

    /// <summary>Copies Monday's windows to the other days.</summary>
    [RelayCommand]
    private void CopyMonday()
    {
        var monday = _awake.Config.Schedule[DayOfWeek.Monday];
        Preset(_ => monday.Enabled, monday.Start, monday.End, monday.Extra);
    }

    private void Preset(Func<DayOfWeek, bool> enabled, TimeSpan start, TimeSpan end, IReadOnlyList<TimeWindow>? extra = null)
    {
        var windows = extra?.Select(w => new TimeWindow { Start = w.Start, End = w.End }).ToList() ?? [];
        foreach (var day in Order)
        {
            var rule = _awake.Config.Schedule[day];
            rule.Enabled = enabled(day);
            rule.Start = start;
            rule.End = end;
            rule.Extra = windows.Select(w => new TimeWindow { Start = w.Start, End = w.End }).ToList();
        }

        _awake.Config.Schedule.Enabled = true;
        _awake.ConfigChanged();
        foreach (var row in Days)
        {
            row.Reload();
        }

        OnPropertyChanged(string.Empty);
    }
}

/// <summary>One day of the schedule.</summary>
public sealed partial class DayRowViewModel : LocalizedViewModel
{
    private readonly AwakeService _awake;
    private string _startText;
    private string _endText;

    public DayRowViewModel(DayOfWeek day, AwakeService awake)
    {
        Day = day;
        _awake = awake;
        _startText = TimeText.Format(Rule.Start);
        _endText = TimeText.Format(Rule.End);
        Extra = new ObservableCollection<WindowRowViewModel>(Rule.Extra.Select(CreateRow));
    }

    public DayOfWeek Day { get; }

    /// <summary>Windows after the first one.</summary>
    public ObservableCollection<WindowRowViewModel> Extra { get; }

    public string DayName
    {
        get
        {
            var name = Loc.Instance.Culture.DateTimeFormat.GetDayName(Day);
            return name.Length > 0 ? char.ToUpper(name[0], Loc.Instance.Culture) + name[1..] : name;
        }
    }

    public bool Enabled
    {
        get => Rule.Enabled;
        set
        {
            Rule.Enabled = value;
            _awake.ConfigChanged();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
            foreach (var row in Extra)
            {
                row.Refresh();
            }
        }
    }

    public string StartText
    {
        get => _startText;
        set => SetTime(ref _startText, value, t => Rule.Start = t);
    }

    public string EndText
    {
        get => _endText;
        set => SetTime(ref _endText, value, t => Rule.End = t);
    }

    public bool HasError => !TimeText.TryParse(_startText, out _) || !TimeText.TryParse(_endText, out _);

    /// <summary>"all day", "until 07:00 of the next day", or an error.</summary>
    public string Summary
    {
        get
        {
            if (HasError)
            {
                return Loc.Get("Schedule_BadTime");
            }

            if (!Rule.Enabled)
            {
                return Loc.Get("Schedule_DayOff");
            }

            return WindowSummary(Rule.Start, Rule.End);
        }
    }

    private DaySchedule Rule => _awake.Config.Schedule[Day];

    /// <summary>"all day", "until the next day" or nothing.</summary>
    public static string WindowSummary(TimeSpan start, TimeSpan end) => start == end
        ? Loc.Get("Schedule_AllDay")
        : end < start ? Loc.Get("Schedule_Overnight") : string.Empty;

    public void Reload()
    {
        _startText = TimeText.Format(Rule.Start);
        _endText = TimeText.Format(Rule.End);
        Extra.Clear();
        foreach (var window in Rule.Extra)
        {
            Extra.Add(CreateRow(window));
        }

        OnPropertyChanged(string.Empty);
    }

    /// <summary>Adds a window an hour after the last one ends, four hours long.</summary>
    [RelayCommand]
    private void AddWindow()
    {
        var lastEnd = Rule.Extra.Count > 0 ? Rule.Extra[^1].End : Rule.End;
        var start = TimeSpan.FromHours((lastEnd.TotalHours + 1) % 24);
        var window = new TimeWindow { Start = start, End = TimeSpan.FromHours((start.TotalHours + 4) % 24) };
        Rule.Extra.Add(window);
        Rule.Enabled = true;
        _awake.ConfigChanged();
        Extra.Add(CreateRow(window));
        OnPropertyChanged(string.Empty);
    }

    private WindowRowViewModel CreateRow(TimeWindow window) => new(window, _awake, () => Rule.Enabled, row =>
    {
        Rule.Extra.Remove(row.Window);
        _awake.ConfigChanged();
        Extra.Remove(row);
    });

    private void SetTime(ref string field, string value, Action<TimeSpan> apply)
    {
        field = value;
        if (TimeText.TryParse(value, out var time))
        {
            apply(time);
            _awake.ConfigChanged();
        }

        OnPropertyChanged(string.Empty);
    }
}

/// <summary>An extra window of a day.</summary>
public sealed partial class WindowRowViewModel : LocalizedViewModel
{
    private readonly AwakeService _awake;
    private readonly Func<bool> _dayEnabled;
    private readonly Action<WindowRowViewModel> _remove;
    private string _startText;
    private string _endText;

    public WindowRowViewModel(TimeWindow window, AwakeService awake, Func<bool> dayEnabled, Action<WindowRowViewModel> remove)
    {
        Window = window;
        _awake = awake;
        _dayEnabled = dayEnabled;
        _remove = remove;
        _startText = TimeText.Format(window.Start);
        _endText = TimeText.Format(window.End);
    }

    public TimeWindow Window { get; }

    public bool Enabled => _dayEnabled();

    public string StartText
    {
        get => _startText;
        set => SetTime(ref _startText, value, t => Window.Start = t);
    }

    public string EndText
    {
        get => _endText;
        set => SetTime(ref _endText, value, t => Window.End = t);
    }

    public string Summary => !TimeText.TryParse(_startText, out _) || !TimeText.TryParse(_endText, out _)
        ? Loc.Get("Schedule_BadTime")
        : DayRowViewModel.WindowSummary(Window.Start, Window.End);

    public void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private void Remove() => _remove(this);

    private void SetTime(ref string field, string value, Action<TimeSpan> apply)
    {
        field = value;
        if (TimeText.TryParse(value, out var time))
        {
            apply(time);
            _awake.ConfigChanged();
        }

        OnPropertyChanged(string.Empty);
    }
}

/// <summary>A range of days off: from, to (both included).</summary>
public sealed partial class DayOffRowViewModel : LocalizedViewModel
{
    private readonly AwakeService _awake;
    private readonly Action<DayOffRowViewModel> _remove;

    public DayOffRowViewModel(DayOffRange range, AwakeService awake, Action<DayOffRowViewModel> remove)
    {
        Range = range;
        _awake = awake;
        _remove = remove;
    }

    public DayOffRange Range { get; }

    public DateTime? From
    {
        get => Range.From.ToDateTime(TimeOnly.MinValue);
        set
        {
            if (value is { } date)
            {
                Range.From = DateOnly.FromDateTime(date);
                if (Range.To < Range.From)
                {
                    Range.To = Range.From;
                }

                Changed();
            }
        }
    }

    public DateTime? To
    {
        get => Range.To.ToDateTime(TimeOnly.MinValue);
        set
        {
            if (value is { } date)
            {
                Range.To = DateOnly.FromDateTime(date);
                if (Range.From > Range.To)
                {
                    Range.From = Range.To;
                }

                Changed();
            }
        }
    }

    public bool IsPast => Range.To < DateOnly.FromDateTime(DateTime.Today);

    /// <summary>"3 days" or "passed".</summary>
    public string Summary => IsPast
        ? Loc.Get("DayOff_Past")
        : Loc.Format("DayOff_Days", Range.To.DayNumber - Range.From.DayNumber + 1);

    [RelayCommand]
    private void Remove() => _remove(this);

    private void Changed()
    {
        _awake.ConfigChanged();
        OnPropertyChanged(string.Empty);
    }
}
