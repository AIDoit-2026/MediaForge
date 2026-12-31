using MediaForge.Core.Configuration;
using MediaForge.Core.Conversion;
using MediaForge.Core.Ffmpeg;
using MediaForge.Core.Media;
using MediaForge.Core.Jobs;
using MediaForge.Infrastructure.Ffmpeg;
using MediaForge.Infrastructure.Output;
using Xunit.Sdk;

namespace MediaForge.IntegrationTests;

public sealed class RealFfmpegConversionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MediaForge.RealFfmpegTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Generated_sample_exercises_video_to_video_video_to_audio_and_audio_to_audio()
    {
        var toolDirectory = FindToolDirectory() ?? throw SkipException.ForSkip("A local ffmpeg/ffprobe toolset was not found.");
        Directory.CreateDirectory(_root);
        var ffmpegPath = Path.Combine(toolDirectory, "ffmpeg.exe");
        var ffprobePath = Path.Combine(toolDirectory, "ffprobe.exe");
        var process = new FfmpegProcessRunner();
        var toolset = new FfmpegToolset(toolDirectory, ffmpegPath, ffprobePath, FfmpegToolSource.ApplicationDirectory);
        var probe = new FfprobeMediaProbeService(toolset, process);
        var sampleDirectory = Path.Combine(_root, "媒体 sample 空格");
        Directory.CreateDirectory(sampleDirectory);
        var inputPath = Path.Combine(sampleDirectory, "生成 输入.mp4");

        var generated = await process.RunAsync(ffmpegPath,
        [
            "-hide_banner", "-y", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25",
            "-f", "lavfi", "-i", "sine=frequency=1000:sample_rate=48000", "-t", "1",
            "-metadata", "artist=MediaForge", "-metadata", "title=Generated sample", "-metadata", "album=Test collection",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", inputPath
        ]);
        Assert.Equal(0, generated.ExitCode);
        var input = await probe.ProbeAsync(inputPath);

        var silent = Assert.Single(BuiltInPresetCatalog.All, p => p.Parameters.Values.ContainsKey("command") &&
            p.Parameters.Values["command"] == PresetCommand.SilentHevc);
        var silentOutput = await ConvertAsync(input, "silent.mp4", ConversionProfileFactory.Create(silent.Parameters), ffmpegPath, probe, process);
        var stream = Assert.Single((await probe.ProbeAsync(silentOutput)).Streams);
        Assert.Equal("hevc", stream.Codec);
        Assert.Equal(320, stream.Width);
        Assert.Equal(180, stream.Height);

        var videoOutput = await ConvertAsync(input, "video-output.mp4", ConversionProfile.CreateDefault() with
        {
            Filters = new VideoFilterSettings(null, new FrameSize(160, 90), VideoRotation.None, null)
        }, ffmpegPath, probe, process);
        var videoInfo = await probe.ProbeAsync(videoOutput);
        Assert.Contains(videoInfo.Streams, stream => stream.Type == MediaStreamType.Video && stream.Width == 160 && stream.Height == 90);
        Assert.Contains(videoInfo.Streams, stream => stream.Type == MediaStreamType.Audio && stream.Codec == "aac");
        Assert.Equal("MediaForge", videoInfo.Metadata!["artist"]);
        Assert.Equal("Generated sample", videoInfo.Metadata["title"]);
        Assert.Equal("Test collection", videoInfo.Metadata["album"]);

        var audioOutput = await ConvertAsync(input, "audio-output.m4a", ConversionProfile.CreateDefault() with
        {
            OutputContainer = "m4a",
            Video = VideoEncodingSettings.Exclude
        }, ffmpegPath, probe, process);
        var audioInfo = await probe.ProbeAsync(audioOutput);
        Assert.DoesNotContain(audioInfo.Streams, stream => stream.Type == MediaStreamType.Video);
        Assert.Contains(audioInfo.Streams, stream => stream.Type == MediaStreamType.Audio && stream.Codec == "aac");

        var mp3Output = await ConvertAsync(audioInfo, "audio-output.mp3", ConversionProfile.CreateDefault() with
        {
            OutputContainer = "mp3",
            Video = VideoEncodingSettings.Exclude,
            Audio = new AudioEncodingSettings(StreamProcessingMode.Encode, "libmp3lame", 44100, 2, 128)
        }, ffmpegPath, probe, process);
        var mp3Info = await probe.ProbeAsync(mp3Output);
        Assert.DoesNotContain(mp3Info.Streams, stream => stream.Type == MediaStreamType.Video);
        Assert.Contains(mp3Info.Streams, stream => stream.Type == MediaStreamType.Audio && stream.Codec == "mp3");

        var wav = ConversionProfileFactory.Create(PresetCommand.Create("wav", "ffmpeg -i {input} -vn -c:a pcm_s16le {output}"));
        var wavOutput = await ConvertAsync(audioInfo, "source.wav", wav, ffmpegPath, probe, process);
        var wavInfo = await probe.ProbeAsync(wavOutput);
        var quieter = ConversionProfileFactory.Create(PresetCommand.Create("wav",
            "ffmpeg -i {input} -vn -c:a pcm_s16le {output}") with { VolumePercent = 50 });
        var quietPath = await ConvertAsync(wavInfo, "quiet.wav", quieter, ffmpegPath, probe, process);
        async Task<double> MeanDecibelsAsync(string path)
        {
            var measure = await process.RunAsync(ffmpegPath,
                ["-hide_banner", "-i", path, "-af", "volumedetect", "-f", "null", "-"]);
            Assert.Equal(0, measure.ExitCode);
            var match = System.Text.RegularExpressions.Regex.Match(measure.StandardError, @"mean_volume: (-?[0-9.]+) dB");
            Assert.True(match.Success, measure.StandardError);
            return double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }
        Assert.InRange(await MeanDecibelsAsync(wavOutput) - await MeanDecibelsAsync(quietPath), 5.8, 6.2);

        var ogg = Assert.Single(BuiltInPresetCatalog.All, p => p.Parameters.OutputContainer == "ogg");
        var oggProfile = ConversionProfileFactory.Create(ogg.Parameters);
        foreach (var source in new[] { mp3Info, wavInfo })
        {
            var converted = await ConvertAsync(source, Path.GetFileName(source.Path) + ".ogg", oggProfile, ffmpegPath, probe, process);
            var result = await probe.ProbeAsync(converted);
            Assert.Equal("ogg", result.Container);
            Assert.Equal("vorbis", Assert.Single(result.Streams).Codec);

            var queue = new ConversionQueueService();
            var first = queue.Add(source.Path, converted, ogg.Parameters);
            queue.Queue(first.Id);
            queue.Start(first.Id);
            queue.Complete(first.Id);
            var again = queue.Regenerate(first.Id, converted, ogg.Parameters with { VolumePercent = 25 }, source.Duration);
            queue.Start(again.Id);
            var regenerated = await ConvertAsync(source, Path.GetFileName(converted),
                ConversionProfileFactory.Create(again.Parameters), ffmpegPath, probe, process);
            Assert.NotEqual(converted, regenerated);
            queue.RecordCommittedOutput(again.Id, regenerated);
            queue.Complete(again.Id);
            Assert.Equal(regenerated, Assert.Single(queue.CreateDocument().Jobs).OutputPath);
            Assert.InRange(await MeanDecibelsAsync(converted) - await MeanDecibelsAsync(regenerated), 11.5, 12.5);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private async Task<string> ConvertAsync(
        MediaSourceInfo source,
        string outputFileName,
        ConversionProfile profile,
        string ffmpegPath,
        IMediaProbeService probe,
        IFfmpegProcessRunner process)
    {
        var outputPath = Path.Combine(_root, outputFileName);
        var temporaryPath = TemporaryOutputPathFactory.Create(outputPath, Guid.NewGuid());
        var plan = new FfmpegCommandBuilder().Build(new ConversionJobSpec(source, outputPath, temporaryPath, profile, DateTimeOffset.UtcNow));
        var result = await new FfmpegConversionRunner(process, new OutputFileCommitter()).RunAsync(
            ffmpegPath, plan, OutputConflictPolicy.AutoRename);

        Assert.True(result.Succeeded, result.StandardError);
        Assert.NotNull(result.OutputPath);
        var output = await probe.ProbeAsync(result.OutputPath!);
        Assert.NotEmpty(output.Streams);
        return result.OutputPath!;
    }

    private static string? FindToolDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ffmpeg", "ffmpeg.exe")) &&
                File.Exists(Path.Combine(directory.FullName, "ffmpeg", "ffprobe.exe")))
            {
                return Path.Combine(directory.FullName, "ffmpeg");
            }
        }
        return null;
    }
}
