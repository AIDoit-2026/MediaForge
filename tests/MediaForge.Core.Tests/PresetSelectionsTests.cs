using MediaForge.Core.Conversion;

namespace MediaForge.Core.Tests;

public sealed class PresetSelectionsTests
{
    [Fact]
    public void Changing_video_replaces_options_and_copy_clears_scale_and_quality()
    {
        var state = new PresetSelections(PresetCommand.SilentHevc);
        state.SelectVideo("libx264");
        state.Set("-vf", "scale=1920:1080");
        state.Set("-vf", "scale=1280:720");
        state.Set("-crf", "18");
        var options = PresetCommand.Parse(state.Command);
        Assert.Equal("libx264", options["-c:v"]);
        Assert.Equal("scale=1280:720", options["-vf"]);
        Assert.Equal("18", options["-crf"]);
        state.SelectVideo("copy");
        Assert.Equal("ffmpeg -i {input} -c:v copy -an {output}", state.Command);
    }

    [Fact]
    public void Audio_only_format_cannot_drop_both_streams()
    {
        var state = new PresetSelections(PresetCommand.SilentHevc);
        state.SelectFormat(ConversionOptionCatalog.FindFormat("mp3"));
        Assert.Equal("none", state.Video);
        Assert.Equal("libmp3lame", state.Audio);
        Assert.Throws<FormatException>(() => state.SelectAudio("none"));
        PresetCommand.Create("mp3", state.Command);
    }

    [Fact]
    public void Removing_audio_discards_previous_bitrate_and_preserves_custom_video_options()
    {
        var state = new PresetSelections("ffmpeg -i {input} -c:v libx265 -pix_fmt yuv420p -c:a aac -b:a 192k {output}");
        state.SelectAudio("none");
        Assert.Equal("ffmpeg -i {input} -c:v libx265 -pix_fmt yuv420p -an {output}", state.Command);
    }
}
