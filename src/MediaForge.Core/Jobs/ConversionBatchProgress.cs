namespace MediaForge.Core.Jobs;

/// <summary>Tracks only jobs queued in the current batch. Calls are serialized by the UI dispatcher.</summary>
public sealed class ConversionBatchProgress
{
    private readonly HashSet<Guid> _ids = [];
    private readonly record struct Metrics(double? Percentage, double? Speed, TimeSpan? Remaining);
    private readonly Dictionary<Guid, Metrics> _metrics = [];
    private ConversionJobSnapshot[] _running = [];
    public IReadOnlyList<ConversionJobSnapshot> Running => _running;
    public int Total => _ids.Count;
    public int Finished { get; private set; }

    public double? Percentage(Guid id) => _metrics.GetValueOrDefault(id).Percentage;

    public double Overall => Total == 0 ? 0 :
        (100d * Finished + _running.Sum(job => Percentage(job.Id) ?? 0)) / Total;

    public bool Report(Guid id, double? percentage, double? speed = null, TimeSpan? remaining = null)
    {
        if (!_running.Any(job => job.Id == id)) return false;
        var previous = _metrics.GetValueOrDefault(id);
        var current = new Metrics(
            percentage is double value ? Math.Clamp(value, 0, 100) : previous.Percentage,
            speed is > 0 && double.IsFinite(speed.Value) ? speed : null,
            remaining);
        if (current == previous) return false;
        _metrics[id] = current;
        return true;
    }

    public string FormatTooltip(string heading, string remainingLabel)
    {
        // Shell_NotifyIcon reserves one of the 128 UTF-16 characters for the terminator.
        const int limit = 127;
        if (_running.Length == 0) return heading;
        var rows = new List<string>();
        foreach (var job in _running)
        {
            var data = _metrics.GetValueOrDefault(job.Id);
            var percent = data.Percentage is double p ? $"{Math.Floor(p)}%" : "…";
            var speed = data.Speed switch
            {
                null => "…", < 0.01 => "<0.01×", >= 1000 => "999+×",
                >= 100 => $"{data.Speed:F0}×", _ => $"{data.Speed:F2}×"
            };
            var eta = data.Remaining switch
            {
                null => "…",
                { TotalHours: >= 100 } => "99+h",
                { TotalHours: >= 1 } t => $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}",
                { } t => $"{t.Minutes:00}:{t.Seconds:00}"
            };
            rows.Add($"{percent} {speed} {remainingLabel}{eta}");
        }

        // Preserve every active job's metrics before allocating space to filenames.
        var used = rows.Sum(row => row.Length + 1);
        if (heading.Length + used + 3 * rows.Count > limit)
            heading = $"{Math.Floor(Overall)}% · {Finished}/{Total}";
        if (heading.Length + used > limit) heading = $"{Math.Floor(Overall)}%";
        var available = (limit - heading.Length - used) / rows.Count - 1;
        for (int i = 0; i < rows.Count && available > 0; i++)
        {
            var name = Path.GetFileName(_running[i].InputPath);
            if (name.Length > available)
            {
                var end = available - 1;
                if (end > 0 && char.IsHighSurrogate(name[end - 1])) end--;
                name = name[..end] + "…";
            }
            rows[i] += " " + name;
        }
        return heading + "\n" + string.Join("\n", rows);
    }

    public BatchResult? Update(ConversionQueueSnapshot snapshot)
    {
        var jobs = snapshot.Jobs.Where(job => _ids.Contains(job.Id) ||
            job.Status is ConversionJobStatus.Queued or ConversionJobStatus.Running).ToArray();
        _ids.Clear();
        foreach (var job in jobs) _ids.Add(job.Id);
        _running = jobs.Where(job => job.Status == ConversionJobStatus.Running).ToArray();
        foreach (var id in _metrics.Keys.Where(id => !_running.Any(job => job.Id == id)).ToArray())
            _metrics.Remove(id);

        Finished = jobs.Count(job => job.Status is ConversionJobStatus.Succeeded or ConversionJobStatus.Failed
            or ConversionJobStatus.Skipped or ConversionJobStatus.Interrupted);
        if (Total == 0 || Finished != Total) return null;

        _ids.Clear();
        Finished = 0;
        return new BatchResult(
            jobs.Count(job => job.Status == ConversionJobStatus.Succeeded),
            jobs.Count(job => job.Status == ConversionJobStatus.Failed),
            jobs.Count(job => job.Status == ConversionJobStatus.Skipped),
            jobs.Count(job => job.Status == ConversionJobStatus.Interrupted));
    }
}

public sealed record BatchResult(int Succeeded, int Failed, int Skipped, int Interrupted);
