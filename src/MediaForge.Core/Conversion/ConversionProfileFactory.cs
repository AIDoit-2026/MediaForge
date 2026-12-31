using System.Globalization;
using MediaForge.Core.Configuration;

namespace MediaForge.Core.Conversion;

/// <summary>Central mapping from a persisted parameter snapshot to an executable conversion profile.</summary>
public static class ConversionProfileFactory
{
    public static ConversionProfile Create(ConversionParameterSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var profile = CreateBase(snapshot);
        if (profile.Audio.Mode != StreamProcessingMode.Encode) return profile;
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.VolumePercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.VolumePercent, 300);
        return profile with { VolumePercent = snapshot.VolumePercent };
    }

    private static ConversionProfile CreateBase(ConversionParameterSnapshot snapshot)
    {
        var container = snapshot.OutputContainer;
        var isAudioOnly = IsAudioOnlyContainer(container);
        var values = snapshot.Values;

        if (values.TryGetValue("command", out var command))
        {
            var options = PresetCommand.Parse(command);
            var excludeVideo = isAudioOnly || options.ContainsKey("-vn");
            if (isAudioOnly && !options.ContainsKey("-vn")) throw new FormatException("音频格式请使用 -vn");
            var mapped = new Dictionary<string, string>();
            if (options.TryGetValue("-c:v", out var v) && v != "copy") mapped["videoEncoder"] = v;
            if (options.TryGetValue("-c:a", out var a) && a != "copy") mapped["audioEncoder"] = a;
            if (options.TryGetValue("-crf", out var crf)) mapped["crf"] = crf;
            if (options.TryGetValue("-b:v", out var rate))
            {
                mapped["qualityMode"] = "bitrate";
                mapped["videoBitrateKbps"] = rate[..^1];
            }
            if (options.TryGetValue("-b:a", out var bitrate)) mapped["audioBitrateKbps"] = bitrate[..^1];
            if (!excludeVideo) options.TryAdd("-c:v", "copy");
            if (!options.ContainsKey("-an")) options.TryAdd("-c:a", "copy");
            var filters = VideoFilterSettings.None;
            if (options.TryGetValue("-vf", out var scale))
            {
                var dimensions = scale[6..].Split(':');
                filters = filters with { Scale = new FrameSize(int.Parse(dimensions[0]), int.Parse(dimensions[1])) };
            }
            return new ConversionProfile(container,
                excludeVideo ? VideoEncodingSettings.Exclude : CreateVideoSettings(mapped) with { Preset = options.GetValueOrDefault("-preset") },
                options.ContainsKey("-an") ? AudioEncodingSettings.Exclude : CreateAudioSettings(mapped, isAudioOnly),
                filters, null, null)
            {
                CommandOptions = options.SelectMany(pair => pair.Value == "" ? new[] { pair.Key } : new[] { pair.Key, pair.Value }).ToArray()
            };
        }

        var video = isAudioOnly || TryGetValue(values, "videoMode") == "none"
            ? VideoEncodingSettings.Exclude
            : CreateVideoSettings(values);

        var audio = CreateAudioSettings(values, isAudioOnly);
        return new ConversionProfile(container, video, audio, VideoFilterSettings.None, null, null);
    }

    private static VideoEncodingSettings CreateVideoSettings(IReadOnlyDictionary<string, string> values)
    {
        var encoder = TryGetValue(values, "videoEncoder");
        if (TryGetValue(values, "videoMode") == "copy" || string.IsNullOrWhiteSpace(encoder))
        {
            return VideoEncodingSettings.Copy;
        }

        var qualityMode = TryGetValue(values, "qualityMode") == "bitrate"
            ? VideoQualityMode.TargetBitrate
            : VideoQualityMode.ConstantQuality;
        var constantQuality = TryGetValue(values, "crf") is { } crf && int.TryParse(crf, NumberStyles.Integer, CultureInfo.InvariantCulture, out var crfValue)
            ? crfValue
            : (int?)null;
        var bitrate = TryGetValue(values, "videoBitrateKbps") is { } bitrateKbps &&
            int.TryParse(bitrateKbps, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bitrateValue)
            ? bitrateValue
            : (int?)null;
        return new VideoEncodingSettings(
            StreamProcessingMode.Encode,
            encoder,
            qualityMode,
            ConstantQuality: qualityMode == VideoQualityMode.ConstantQuality ? constantQuality ?? 23 : null,
            BitrateKbps: qualityMode == VideoQualityMode.TargetBitrate ? bitrate : null,
            Preset: null,
            TwoPass: false);
    }

    private static AudioEncodingSettings CreateAudioSettings(IReadOnlyDictionary<string, string> values, bool isAudioOnly)
    {
        // Audio-only containers have no video stream to encode, so the audio stream carries
        // the conversion; treat a missing audioEncoder as a copy rather than silence.
        var encoder = TryGetValue(values, "audioEncoder");
        if (isAudioOnly && string.IsNullOrWhiteSpace(encoder))
        {
            return AudioEncodingSettings.Copy;
        }

        if (TryGetValue(values, "audioMode") == "copy" || string.IsNullOrWhiteSpace(encoder))
        {
            return AudioEncodingSettings.Copy;
        }

        var bitrate = TryGetValue(values, "audioBitrateKbps") is { } bitrateKbps &&
            int.TryParse(bitrateKbps, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bitrateValue)
            ? bitrateValue
            : (int?)null;
        return new AudioEncodingSettings(StreamProcessingMode.Encode, encoder, null, null, bitrate);
    }

    private static string? TryGetValue(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : null;

    private static bool IsAudioOnlyContainer(string container) => container is "mp3" or "m4a" or "flac" or "wav" or "ogg" or "opus";
}
