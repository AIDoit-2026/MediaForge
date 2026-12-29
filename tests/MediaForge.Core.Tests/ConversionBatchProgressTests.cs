using MediaForge.Core.Configuration;
using MediaForge.Core.Jobs;

namespace MediaForge.Core.Tests;

public sealed class ConversionBatchProgressTests
{
    private readonly ConversionQueueService _queue = new();
    private readonly ConversionBatchProgress _progress = new();

    private Guid Add()
    {
        var job = _queue.Add("source.mp4", "out.mp4", ConversionParameterSnapshot.CreateDefault());
        _queue.Queue(job.Id);
        return job.Id;
    }

    private BatchResult? Refresh() => _progress.Update(_queue.GetSnapshot());

    [Fact]
    public void Queue_estimate_schedules_waiting_files_on_the_first_available_worker()
    {
        var a = Add();
        var b = Add();
        _queue.Start(a);
        _queue.Start(b);
        foreach (var seconds in new[] { 120, 30 })
        {
            var job = _queue.Add("pending.mp4", "out.mp4", ConversionParameterSnapshot.CreateDefault(), TimeSpan.FromSeconds(seconds));
            _queue.Queue(job.Id);
        }
        Refresh();
        Assert.Null(_progress.EstimateQueueRemaining(2));
        _progress.Report(a, 50, 1, TimeSpan.FromSeconds(10));
        _progress.Report(b, 25, 2, TimeSpan.FromSeconds(60));
        // 10 + 120 / 1.5 = 90 seconds; 60 + 30 / 1.5 = 80 seconds.
        Assert.Equal(TimeSpan.FromSeconds(90), _progress.EstimateQueueRemaining(2));
        Assert.Contains("队列剩余约 01:30", _progress.FormatTooltip("MediaForge", "剩余约 ", "队列剩余约 ", 2));
        var restored = new ConversionQueueService();
        restored.Restore(_queue.CreateDocument());
        Assert.Equal(TimeSpan.FromSeconds(30), restored.GetSnapshot().Jobs.Last().SourceDuration);
    }

    [Fact]
    public void Serial_estimate_includes_pending_duration_and_handles_unknown_duration()
    {
        var first = Add();
        _queue.Start(first);
        var next = _queue.Add("pending.mp4", "out.mp4", ConversionParameterSnapshot.CreateDefault(), TimeSpan.FromMinutes(4));
        _queue.Queue(next.Id);
        Refresh();
        _progress.Report(first, 25, 2, TimeSpan.FromMinutes(1));
        Assert.Equal(TimeSpan.FromMinutes(3), _progress.EstimateQueueRemaining(1));
        Add();
        Refresh();
        Assert.Null(_progress.EstimateQueueRemaining(1));
    }

    [Fact]
    public void Tooltip_refreshes_speed_and_eta_even_if_percentage_does_not_change()
    {
        var id = Add();
        _queue.Start(id);
        Refresh();
        Assert.True(_progress.Report(id, 42, 1.25, TimeSpan.FromSeconds(95)));
        var tip = _progress.FormatTooltip("MediaForge", "剩余约 ");
        Assert.Contains($"42% {1.25:F2}× 剩余约 01:35 source.mp4", tip);
        Assert.True(_progress.Report(id, 42, 0.5, TimeSpan.FromMinutes(75)));
        Assert.Contains($"{0.5:F2}× ETA 1:15:00", _progress.FormatTooltip("MediaForge", "ETA "));
        Assert.True(_progress.Report(id, null, 0, null));
        Assert.Contains("42% … ETA …", _progress.FormatTooltip("MediaForge", "ETA "));
        _queue.Complete(id);
        Refresh();
        Assert.Equal("MediaForge", _progress.FormatTooltip("MediaForge", "ETA "));
    }

    [Theory]
    [InlineData("剩余约 ")]
    [InlineData("ETA ")]
    public void Four_parallel_jobs_fit_the_shell_limit_with_long_filenames(string label)
    {
        for (int i = 0; i < 4; i++)
        {
            var job = _queue.Add(new string('长', 150) + ".mp4", "out.mp4", ConversionParameterSnapshot.CreateDefault());
            _queue.Queue(job.Id);
            _queue.Start(job.Id);
            Refresh();
            _progress.Report(job.Id, 100, 12.35, TimeSpan.FromHours(25 + i));
        }
        var tip = _progress.FormatTooltip("MediaForge · 100% overall · 0/4 finished", label);
        Assert.True(tip.Length <= 127);
        Assert.Contains("Queue ETA 28:00:00", tip);
        for (int i = 0; i < 4; i++)
            Assert.Contains($"100% {12.35:F2}× {label}{25 + i}:00:00", tip);
    }

    [Fact]
    public void Parallel_jobs_and_waiting_files_form_one_batch()
    {
        var first = Add();
        var second = Add();
        var last = Add();
        _queue.Start(first);
        _queue.Start(second);
        Assert.Null(Refresh());
        Assert.Equal(2, _progress.Running.Count);
        _progress.Report(first, 40);
        _progress.Report(second, 20);
        Assert.Equal(20, _progress.Overall);
        _queue.Complete(first);
        Assert.Null(Refresh());
        Assert.False(_progress.Report(first, 98));
        Assert.Equal(40, _progress.Overall);
        _queue.Fail(second);
        Assert.Null(Refresh());
        Assert.Equal(2, _progress.Finished);
        _queue.Start(last);
        _queue.Skip(last);
        Assert.Equal(new BatchResult(1, 1, 1, 0), Refresh());
        Assert.Equal(0, _progress.Total);
        Assert.Null(Refresh());
        _queue.Retry(second);
        _queue.Start(second);
        Assert.Null(Refresh());
        Assert.Null(_progress.Percentage(second));
        _queue.Complete(second);
        Assert.Equal(new BatchResult(1, 0, 0, 0), Refresh());
    }

    [Fact]
    public void Old_history_and_cleared_queue_do_not_send_notices()
    {
        var old = Add();
        _queue.Start(old);
        _queue.Complete(old);
        Assert.Null(Refresh());
        Add();
        Assert.Null(Refresh());
        Assert.Equal(1, _progress.Total);
        _queue.Clear();
        Assert.Null(Refresh());
        Assert.Equal(0, _progress.Total);
    }

    [Fact]
    public void Unknown_progress_and_interrupted_conversion_are_not_reported_as_success()
    {
        var id = Add();
        _queue.Start(id);
        Refresh();
        Assert.False(_progress.Report(id, null));
        Assert.Null(_progress.Percentage(id));
        _queue.Interrupt(id);
        Assert.Equal(new BatchResult(0, 0, 0, 1), Refresh());
        Assert.Null(Refresh());
    }
}
