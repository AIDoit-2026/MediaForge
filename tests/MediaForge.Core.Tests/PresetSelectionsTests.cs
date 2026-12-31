using MediaForge.Core.Conversion;

namespace MediaForge.Core.Tests;

public sealed class PresetSelectionsTests
{
    [Fact]
    public void Legacy_preset_volume_is_ignored_and_cannot_be_saved_again()
    {
        const string command = "ffmpeg -i {input} -vn -c:a libvorbis -af volume=0.7 {output}";
        var legacy = new MediaForge.Core.Configuration.ConversionParameterSnapshot("ogg",
            new Dictionary<string, string> { ["command"] = command });
        Assert.DoesNotContain("-af", PresetCommand.Format(PresetCommand.WithoutVolume(legacy)));
        Assert.Throws<FormatException>(() => PresetCommand.Create("ogg", command));
    }

    [Theory]
    [InlineData("-c:a copy -af volume=1.2")]
    [InlineData("-an -af volume=1.2")]
    [InlineData("-c:a aac -af volume=3.01")]
    [InlineData("-c:a aac -af volume=1,areverse")]
    public void Invalid_volume_is_rejected(string options) =>
        Assert.Throws<FormatException>(() => PresetCommand.Parse("ffmpeg -i {input} " + options + " {output}"));

    [Theory]
    [InlineData("libmp3lame")]
    [InlineData("pcm_s16le")]
    [InlineData("copy")]
    public void Ogg_defaults_to_vorbis_and_can_switch_to_opus(string encoder)
    {
        Assert.Contains("ogg", PresetCommand.Formats);
        var state = new PresetSelections($"ffmpeg -i {{input}} -vn -c:a {encoder} {{output}}");
        state.SelectFormat(ConversionOptionCatalog.FindFormat("ogg"));
        Assert.Equal("libvorbis", state.Audio);
        Assert.Equal("none", state.Video);
        state.SelectAudio("libopus");
        state.Set("-b:a", "128k");
        var profile = ConversionProfileFactory.Create(PresetCommand.Create("ogg", state.Command));
        Assert.Equal("libopus", profile.Audio.Encoder);
        Assert.Equal(128, profile.Audio.BitrateKbps);
    }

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
