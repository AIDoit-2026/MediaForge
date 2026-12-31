namespace MediaForge.Core.Configuration;

public static class BuiltInPresetCatalog
{
    public static IReadOnlyList<PresetDocument> All { get; } =
    [
        new PresetDocument(
            PresetDocument.CurrentSchemaVersion,
            Guid.Parse("0f1a55e6-4412-4ef7-a2fe-03d6d3483a01"),
            "YouTube 1080p",
            new ConversionParameterSnapshot("mp4", new Dictionary<string, string>
            {
                ["videoEncoder"] = "libx264",
                ["audioEncoder"] = "aac",
                ["resolution"] = "1920x1080",
                ["qualityMode"] = "crf",
                ["crf"] = "23"
            })),
        new PresetDocument(
            PresetDocument.CurrentSchemaVersion,
            Guid.Parse("8cdb5221-4c1d-414a-bca1-fb77ef82f902"),
            "High Quality Archive",
            new ConversionParameterSnapshot("mkv", new Dictionary<string, string>
            {
                ["videoEncoder"] = "libx265",
                ["audioEncoder"] = "flac",
                ["qualityMode"] = "crf",
                ["crf"] = "18"
            })),
        new PresetDocument(
            PresetDocument.CurrentSchemaVersion,
            Guid.Parse("ffd81d8f-c822-4ba0-b018-51e17770cc03"),
            "Audio Only",
            new ConversionParameterSnapshot("m4a", new Dictionary<string, string>
            {
                ["videoMode"] = "none",
                ["audioEncoder"] = "aac",
                ["audioBitrateKbps"] = "192"
            })),
        new PresetDocument(
            PresetDocument.CurrentSchemaVersion,
            Guid.Parse("4a97e7f4-2e87-4ebf-95bb-f7f2cb0fb6a4"),
            "MP3 Audio",
            new ConversionParameterSnapshot("mp3", new Dictionary<string, string>
            {
                ["videoMode"] = "none",
                ["audioEncoder"] = "libmp3lame",
                ["audioBitrateKbps"] = "192"
            })),
        new PresetDocument(
            PresetDocument.CurrentSchemaVersion,
            Guid.Parse("ea80f4a8-fb35-488c-883b-bd670ab48927"),
            "H.265 压缩（原分辨率、无音轨）",
            Conversion.PresetCommand.Create("mp4", Conversion.PresetCommand.SilentHevc)),
        new PresetDocument(
            PresetDocument.CurrentSchemaVersion,
            Guid.Parse("8c45d42c-41b1-44a7-b975-a068552eaf1b"),
            "OGG 音频（Vorbis）",
            Conversion.PresetCommand.Create("ogg", "ffmpeg -i {input} -vn -c:a libvorbis {output}"))
    ];

    public static PresetDocument? Find(Guid id) => All.FirstOrDefault(preset => preset.Id == id);
}
