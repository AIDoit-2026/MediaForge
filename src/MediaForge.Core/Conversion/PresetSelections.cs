namespace MediaForge.Core.Conversion;

public sealed class PresetSelections
{
    private readonly Dictionary<string, string> options;

    public PresetSelections(string command) => options = PresetCommand.Parse(command);

    public string Video => options.ContainsKey("-vn") ? "none" : Value("-c:v", "copy");
    public string Audio => options.ContainsKey("-an") ? "none" : Value("-c:a", "copy");
    public string Value(string key, string fallback = "") => options.GetValueOrDefault(key, fallback);

    public string Command => "ffmpeg -i {input} " + string.Join(" ",
        options.Select(pair => (pair.Key + " " + pair.Value).TrimEnd())) + " {output}";

    public void Set(string key, string value)
    {
        if (key == "-crf") options.Remove("-b:v");
        if (value == "") options.Remove(key);
        else options[key] = value;
    }

    public int VolumePercent
    {
        get => options.TryGetValue("-af", out var filter) ? PresetCommand.VolumePercent(filter) : 100;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 300);
            if (Audio is "none" or "copy") throw new InvalidOperationException("请先选择音频编码器");
            Set("-af", value == 100 ? "" : FormattableString.Invariant($"volume={value / 100m:0.##}"));
        }
    }

    public void SelectVideo(string value)
    {
        if (value is "none" or "copy")
            Remove("-crf", "-b:v", "-preset", "-vf", "-r", "-pix_fmt", "-profile:v", "-g", "-tune", "-tag:v");
        if (value == "none")
        {
            options.Remove("-c:v");
            options["-vn"] = "";
            if (Audio == "none") SelectAudio("copy");
        }
        else
        {
            options.Remove("-vn");
            options["-c:v"] = value;
        }
    }

    public void SelectAudio(string value)
    {
        if (value is "none" or "copy") Remove("-b:a", "-ar", "-ac", "-af");
        if (value is "flac" or "pcm_s16le" or "alac") options.Remove("-b:a");
        if (value == "none")
        {
            if (Video == "none") throw new FormatException("请至少保留视频或音频中的一项");
            options.Remove("-c:a");
            options["-an"] = "";
        }
        else
        {
            options.Remove("-an");
            options["-c:a"] = value;
        }
    }

    public void SelectFormat(ConversionFormatOption format)
    {
        if (format.VideoEncoders.Count == 0)
        {
            SelectVideo("none");
            if (Audio == "copy") SelectAudio(format.AudioEncoders[0]);
        }
        else if (Video is not ("none" or "copy") && !format.VideoEncoders.Contains(Video))
        {
            Remove("-preset", "-tune", "-profile:v", "-tag:v");
            SelectVideo(format.VideoEncoders[0]);
        }
        if (Audio != "none" && !format.AudioEncoders.Contains(Audio) && Audio != "copy")
            SelectAudio(format.AudioEncoders[0]);
        if (format.Id is not ("mp4" or "mov" or "m4a")) options.Remove("-movflags");
    }

    private void Remove(params string[] keys)
    {
        foreach (var key in keys) options.Remove(key);
    }
}
