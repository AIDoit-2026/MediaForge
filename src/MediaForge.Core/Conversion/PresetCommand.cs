using System.Globalization;
using System.Text.RegularExpressions;
using MediaForge.Core.Configuration;

namespace MediaForge.Core.Conversion;

public static class PresetCommand
{
    public static IReadOnlyList<string> Formats { get; } = ["mp4", "mkv", "mov", "webm", "mp3", "m4a", "wav", "flac", "ogg", "opus"];
    public const string SilentHevc = "ffmpeg -i {input} -c:v libx265 -crf 26 -preset medium -an {output}";

    public static string Format(ConversionParameterSnapshot snapshot)
    {
        if (snapshot.Values.TryGetValue("command", out var command)) return command;
        var profile = ConversionProfileFactory.Create(snapshot);
        var video = profile.Video;
        var audio = profile.Audio;
        var result = video.Mode == StreamProcessingMode.Exclude ? "-vn" : "-c:v " + (video.Encoder ?? "copy");
        if (video.ConstantQuality is int quality) result += $" -crf {quality}";
        if (video.BitrateKbps is int rate) result += $" -b:v {rate}k";
        if (video.Preset != null) result += $" -preset {video.Preset}";
        if (snapshot.Values.TryGetValue("resolution", out var size) && Regex.IsMatch(size, @"^\d+x\d+$"))
            result += " -vf scale=" + size.Replace('x', ':');
        result += audio.Mode == StreamProcessingMode.Exclude ? " -an" : " -c:a " + (audio.Encoder ?? "copy");
        if (audio.BitrateKbps is int bitrate) result += $" -b:a {bitrate}k";
        return $"ffmpeg -i {{input}} {result} {{output}}";
    }

    // Old preset files can contain a volume filter. Drop it in memory without rewriting the user's file.
    public static ConversionParameterSnapshot WithoutVolume(ConversionParameterSnapshot snapshot)
    {
        if (snapshot.VolumePercent != 100) snapshot = snapshot with { VolumePercent = 100 };
        if (!snapshot.Values.TryGetValue("command", out var command) || !command.Contains("-af")) return snapshot;
        var cleaned = Regex.Replace(command, @"(?<!\S)-af\s+volume=\S+\s+", "");
        return snapshot with { Values = new Dictionary<string, string>(snapshot.Values) { ["command"] = cleaned } };
    }

    public static ConversionParameterSnapshot Create(string container, string command)
    {
        if (!Formats.Contains(container)) throw new FormatException("不支持的输出格式");
        var snapshot = new ConversionParameterSnapshot(container, new Dictionary<string, string> { ["command"] = command.Trim() });
        if (ConversionProfileFactory.Create(snapshot).CommandOptions?.Contains("-af") == true)
            throw new FormatException("请在转换页调节音量，并移除命令中的 -af 参数");
        return snapshot;
    }

    public static int VolumePercent(string filter)
    {
        const string prefix = "volume=";
        if (!filter.StartsWith(prefix, StringComparison.Ordinal) ||
            !decimal.TryParse(filter.AsSpan(prefix.Length), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var multiplier) ||
            multiplier is < 0 or > 3 || decimal.Round(multiplier, 2) != multiplier)
            throw new FormatException("音量请使用 -af volume=0 到 3 的倍率，最多两位小数");
        return (int)(multiplier * 100);
    }

    public static Dictionary<string, string> Parse(string command)
    {
        var parts = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts[0].ToLowerInvariant() is "ffmpeg" or "ffmpeg.exe") parts = parts[1..];
        if (parts.Length < 4 || parts[0] != "-i" || parts[1] != "{input}" || parts[^1] != "{output}")
            throw new FormatException("请使用 ffmpeg -i {input} 参数 {output}");
        var options = new Dictionary<string, string>();
        for (var i = 2; i < parts.Length - 1; i++)
        {
            var key = parts[i];
            var value = key is "-an" or "-vn" ? "" : parts[++i];
            var valid = key switch
            {
                "-an" or "-vn" => true,
                "-c:v" or "-c:a" or "-preset" or "-pix_fmt" or "-profile:v" or "-tune" or "-tag:v" => Regex.IsMatch(value, "^[a-zA-Z0-9_]+$"),
                "-crf" => int.TryParse(value, out var quality) && quality is >= 0 and <= 63,
                "-b:a" or "-b:v" => Regex.IsMatch(value, "^[1-9][0-9]{0,6}k$"),
                "-af" => VolumePercent(value) >= 0,
                "-vf" => Regex.IsMatch(value, "^scale=[1-9][0-9]{0,4}:[1-9][0-9]{0,4}$"),
                "-r" or "-ar" or "-ac" or "-g" or "-threads" => Regex.IsMatch(value, "^[0-9]+([.][0-9]+)?$"),
                "-movflags" => value is "+faststart" or "faststart",
                _ => false
            };
            if (!valid || !options.TryAdd(key, value)) throw new FormatException($"不支持、重复或取值有误的参数 {key} {value}");
        }
        if (options.ContainsKey("-af") && (options.ContainsKey("-an") ||
            !options.TryGetValue("-c:a", out var encoder) || encoder == "copy"))
            throw new FormatException("调节音量需要选择音频编码器，不能直接复制或去除音轨");
        if (options.ContainsKey("-an") && options.ContainsKey("-vn")) throw new FormatException("请至少保留一种音视频流");
        if (options.ContainsKey("-crf") && options.ContainsKey("-b:v")) throw new FormatException("请选择 CRF 或视频码率");
        if (options.ContainsKey("-an") && options.Keys.Any(k => k is "-c:a" or "-b:a" or "-ar" or "-ac") ||
            options.ContainsKey("-vn") && options.ContainsKey("-c:v"))
            throw new FormatException("移除音轨或视频时，请删除对应的编码参数");
        if ((!options.TryGetValue("-c:v", out var v) || v == "copy") && options.Keys.Any(k => k is "-crf" or "-b:v" or "-vf" or "-preset" or "-r" or "-pix_fmt" or "-tune" or "-profile:v" or "-g"))
            throw new FormatException("请先选择视频编码器");
        if ((!options.TryGetValue("-c:a", out var a) || a == "copy") && options.Keys.Any(k => k is "-b:a" or "-ar" or "-ac"))
            throw new FormatException("请先选择音频编码器");
        return options;
    }

    public static string Describe(string command)
    {
        var args = Parse(command);
        string Codec(string key) => args.GetValueOrDefault(key, "copy") switch
        {
            "libx265" => "H.265 压缩", "libx264" => "H.264 压缩", "copy" => "直接复制",
            "libmp3lame" => "MP3", "libvorbis" => "Vorbis", "libopus" => "Opus", var codec => codec.ToUpperInvariant()
        };
        var labels = new List<string>();
        if (args.ContainsKey("-vn")) labels.Add("仅音频");
        else
        {
            labels.Add(Codec("-c:v"));
            labels.Add(args.TryGetValue("-vf", out var scale) ? scale[6..].Replace(':', '×') : "保留原分辨率");
            if (args.TryGetValue("-crf", out var crf)) labels.Add($"画质 CRF {crf}");
            if (args.TryGetValue("-preset", out var speed)) labels.Add(speed switch
            {
                "medium" => "中等速度", "fast" => "快速", "slow" => "慢速", _ => speed
            });
        }
        labels.Add(args.ContainsKey("-an") ? "去除音轨" : "音频 " + Codec("-c:a"));
        foreach (var (key, value) in args)
            if (key is not ("-vn" or "-an" or "-c:v" or "-c:a" or "-vf" or "-crf" or "-preset"))
                labels.Add(key switch { "-af" => $"音量 {VolumePercent(value)}%", "-b:a" => "音频码率 " + value, "-b:v" => "视频码率 " + value, _ => key + " " + value });
        return string.Join(" · ", labels);
    }
}
