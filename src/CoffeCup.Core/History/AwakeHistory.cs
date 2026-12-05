using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeCup.Core.Awake;

namespace CoffeCup.Core.History;

public enum HistoryKind
{
    /// <summary>CoffeCup kept the computer awake.</summary>
    Awake,

    /// <summary>Windows was asleep or hibernated.</summary>
    Sleep,
}

/// <summary>One period of the history; <see cref="Detail"/> is the matched process rule, if any.</summary>
public sealed record HistoryEntry(HistoryKind Kind, DateTimeOffset Start, DateTimeOffset End, IReadOnlyList<AwakeReason> Reasons, string? Detail = null)
{
    [JsonIgnore]
    public TimeSpan Duration => End - Start;
}

/// <summary>
/// "Why did the computer not sleep": periods kept awake with their reasons, and the periods Windows slept,
/// for the last <see cref="KeepFor"/>. Fed by every evaluation; not thread-safe (use it from the UI thread).
/// </summary>
public sealed class AwakeHistory
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);

    /// <summary>Evaluations come every few seconds; a longer pause means CoffeCup or the computer was not running.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(1);

    public const int MaxEntries = 5000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly List<HistoryEntry> _closed = [];
    private HistoryEntry? _open;
    private DateTimeOffset? _suspendedAt;

    public AwakeHistory(IEnumerable<HistoryEntry>? entries = null)
    {
        if (entries != null)
        {
            _closed.AddRange(entries.Where(e => e.End >= e.Start).OrderBy(e => e.Start));
        }
    }

    /// <summary>All periods, oldest first; the current awake period (if any) is the last one.</summary>
    public IReadOnlyList<HistoryEntry> Entries => _open is null ? _closed.ToList() : [.. _closed, _open];

    /// <summary>Records an evaluation. Returns true when a period started or ended (lists need refreshing).</summary>
    public bool Update(DateTimeOffset now, AwakeDecision decision)
    {
        if (!decision.KeepSystem)
        {
            return Close();
        }

        var detail = decision.Reasons.Contains(AwakeReason.Process) ? decision.Process : null;
        if (_open is { } open && now - open.End <= MaxGap && now >= open.End && open.Reasons.SequenceEqual(decision.Reasons) && open.Detail == detail)
        {
            _open = open with { End = now };
            return false;
        }

        Close();
        _open = new HistoryEntry(HistoryKind.Awake, now, now, decision.Reasons.ToList(), detail);
        return true;
    }

    /// <summary>Windows is going to sleep.</summary>
    public void Suspended(DateTimeOffset now)
    {
        Close();
        _suspendedAt = now;
    }

    /// <summary>Windows woke up; adds the sleep period if its start is known.</summary>
    public bool Resumed(DateTimeOffset now)
    {
        if (_suspendedAt is not { } since || now <= since)
        {
            _suspendedAt = null;
            return false;
        }

        _suspendedAt = null;
        Add(new HistoryEntry(HistoryKind.Sleep, since, now, []));
        return true;
    }

    /// <summary>Ends the current awake period (at exit, before saving for good).</summary>
    public bool Close()
    {
        if (_open is null)
        {
            return false;
        }

        // A single evaluation (a timer started and stopped at once) is not worth a line.
        if (_open.Duration > TimeSpan.Zero)
        {
            Add(_open);
        }

        _open = null;
        return true;
    }

    public void Clear()
    {
        _closed.Clear();
        _open = null;
    }

    /// <summary>Drops periods that ended before <see cref="KeepFor"/> and keeps at most <see cref="MaxEntries"/>.</summary>
    public void Prune(DateTimeOffset now)
    {
        _closed.RemoveAll(e => e.End < now - KeepFor);
        if (_closed.Count > MaxEntries)
        {
            _closed.RemoveRange(0, _closed.Count - MaxEntries);
        }
    }

    /// <summary>How long the computer was kept awake between <paramref name="from"/> and <paramref name="to"/>.</summary>
    public static TimeSpan AwakeWithin(IEnumerable<HistoryEntry> entries, DateTimeOffset from, DateTimeOffset to)
    {
        var total = TimeSpan.Zero;
        foreach (var e in entries)
        {
            if (e.Kind != HistoryKind.Awake)
            {
                continue;
            }

            var start = e.Start > from ? e.Start : from;
            var end = e.End < to ? e.End : to;
            if (end > start)
            {
                total += end - start;
            }
        }

        return total;
    }

    public static List<HistoryEntry> Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(path), Json) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Saves all periods (the open one as it is now). Written to a temporary file first, then moved.</summary>
    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Entries, Json));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The history is a convenience; failing to persist it must not break the app.
        }
    }

    private void Add(HistoryEntry entry)
    {
        _closed.Add(entry);
        if (_closed.Count > MaxEntries)
        {
            _closed.RemoveAt(0);
        }
    }
}
