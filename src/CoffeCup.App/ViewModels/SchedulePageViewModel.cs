using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CoffeCup.App.Localization;
using CoffeCup.App.Services;
using CoffeCup.Core.Awake;

namespace CoffeCup.App.ViewModels;

/// <summary>Weekly schedule: one keep-awake window per day, Monday first.</summary>
public sealed partial class SchedulePageViewModel : LocalizedViewModel
{
    private static readonly DayOfWeek[] Order =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    private readonly AwakeService _awake;

    public SchedulePageViewModel(AwakeService awake)
    {
        _awake = awake;
        Days = new ObservableCollection<DayRowViewModel>(Order.Select(d => new DayRowViewModel(d, awake)));
        awake.StateChanged += (_, _) => OnPropertyChanged(nameof(StateText));
    }

    public ObservableCollection<DayRowViewModel> Days { get; }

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

    /// <summary>Copies Monday's window to the other days.</summary>
    [RelayCommand]
    private void CopyMonday()
    {
        var monday = _awake.Config.Schedule[DayOfWeek.Monday];
        Preset(_ => monday.Enabled, monday.Start, monday.End);
    }

    private void Preset(Func<DayOfWeek, bool> enabled, TimeSpan start, TimeSpan end)
    {
        foreach (var day in Order)
        {
            var rule = _awake.Config.Schedule[day];
            rule.Enabled = enabled(day);
            rule.Start = start;
            rule.End = end;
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
    }

    public DayOfWeek Day { get; }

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

            return Rule.Start == Rule.End
                ? Loc.Get("Schedule_AllDay")
                : Rule.End < Rule.Start ? Loc.Get("Schedule_Overnight") : string.Empty;
        }
    }

    private DaySchedule Rule => _awake.Config.Schedule[Day];

    public void Reload()
    {
        _startText = TimeText.Format(Rule.Start);
        _endText = TimeText.Format(Rule.End);
        OnPropertyChanged(string.Empty);
    }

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
