using MediaForge.Core.Configuration;
using MediaForge.Infrastructure.Configuration;

namespace MediaForge.IntegrationTests;

public sealed class UserPresetStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MediaForge.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Selection_survives_restart_and_rename_without_jobs_and_clears_on_delete_or_default()
    {
        var paths = new Paths(_root, canPersist: true);
        var presets = new UserPresetStore(paths, new AtomicJsonFileStore());
        var preset = presets.Create("Mobile", ConversionParameterSnapshot.CreateDefault());
        await presets.SaveAsync(preset);
        var selection = new PresetSelectionStore(paths, new AtomicJsonFileStore());
        await selection.SaveAsync(preset.Id);
        await presets.RenameAsync(preset, "Renamed");
        var restored = new PresetSelectionStore(paths, new AtomicJsonFileStore());
        Assert.Equal("Renamed", (await restored.RestoreAsync(presets))!.Name);
        await restored.SaveAsync(null);
        Assert.Null(await selection.RestoreAsync(presets));
        await restored.SaveAsync(preset.Id);
        await presets.DeleteAsync(preset.Id);
        Assert.Null(await restored.RestoreAsync(presets));
        await presets.SaveAsync(preset);
        Assert.Null(await restored.RestoreAsync(presets));
    }

    [Fact]
    public async Task Editing_legacy_preset_saves_plain_command_and_preserves_identity()
    {
        var paths = new Paths(_root, canPersist: true);
        var store = new UserPresetStore(paths, new AtomicJsonFileStore());
        var original = store.Create("原尺寸", ConversionParameterSnapshot.CreateDefault());
        await store.SaveAsync(original);
        var parameters = Core.Conversion.PresetCommand.Create("mp4", Core.Conversion.PresetCommand.SilentHevc);
        await store.SaveAsync(original with { Parameters = parameters });
        var path = Assert.Single(Directory.GetFiles(Path.Combine(paths.BaseDirectory, "Presents")));
        Assert.EndsWith(".mp4.ffmpeg", path);
        Assert.Equal(Core.Conversion.PresetCommand.SilentHevc, File.ReadAllLines(path)[1]);
        var preset = Assert.Single(await store.LoadAsync());
        Assert.Equal(original.Id, preset.Id);
        Assert.Equal(original.Name, preset.Name);
        Assert.Equal(parameters.Values["command"], preset.Parameters.Values["command"]);
        await store.RenameAsync(preset, "新名称");
        Assert.Equal("新名称", Assert.Single(await store.LoadAsync()).Name);
        await store.DeleteAsync(original.Id);
        Assert.Empty(await store.LoadAsync());
    }

    [Fact]
    public async Task Create_save_as_rename_and_delete_manage_independent_preset_files()
    {
        var paths = new Paths(_root, canPersist: true);
        var store = new UserPresetStore(paths, new AtomicJsonFileStore());
        var first = store.Create("  Archive  ", ConversionParameterSnapshot.CreateDefault());

        await store.SaveAsync(first);
        var copy = await store.SaveAsAsync(first, "Mobile");
        var renamed = await store.RenameAsync(first, "Archive lossless");
        var loaded = await store.LoadAsync();

        Assert.Equal("Archive lossless", renamed.Name);
        Assert.Equal("Archive", first.Name);
        Assert.NotEqual(first.Id, copy.Id);
        Assert.Equal([renamed.Id, copy.Id], loaded.Select(preset => preset.Id));
        Assert.Equal([renamed.Name, copy.Name], loaded.Select(preset => preset.Name));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(paths.BaseDirectory, "Presents"), "*.json").Length);
        Assert.Contains(Directory.GetFiles(Path.Combine(paths.BaseDirectory, "Presents")), path => Path.GetFileName(path).StartsWith("Archive-lossless-", StringComparison.Ordinal));
        Assert.Contains(Directory.GetFiles(Path.Combine(paths.BaseDirectory, "Presents")), path => Path.GetFileName(path).StartsWith("Mobile-", StringComparison.Ordinal));

        await store.DeleteAsync(copy.Id);

        var remaining = Assert.Single(await store.LoadAsync());
        Assert.Equal(renamed.Id, remaining.Id);
        Assert.Equal(renamed.Name, remaining.Name);
    }

    [Fact]
    public async Task Load_migrates_a_legacy_schema_zero_document()
    {
        var paths = new Paths(_root, canPersist: true);
        var json = new AtomicJsonFileStore();
        var legacy = new PresetDocument(0, Guid.NewGuid(), "Legacy", ConversionParameterSnapshot.CreateDefault());
        await json.WriteAsync(Path.Combine(paths.BaseDirectory, "Presents", $"{legacy.Id:N}.json"), legacy);

        var loaded = await new UserPresetStore(paths, json).LoadAsync();

        Assert.Equal(PresetDocument.CurrentSchemaVersion, Assert.Single(loaded).SchemaVersion);
    }

    [Fact]
    public async Task Temporary_session_keeps_user_presets_in_memory_only()
    {
        var paths = new Paths(_root, canPersist: false);
        var store = new UserPresetStore(paths, new AtomicJsonFileStore());
        var preset = store.Create("Draft", ConversionParameterSnapshot.CreateDefault());

        await store.SaveAsync(preset);

        Assert.Empty(await store.LoadAsync());
        Assert.False(Directory.Exists(paths.ConfigDirectory));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class Paths(string root, bool canPersist) : IApplicationPaths
    {
        public string BaseDirectory => root;
        public string ConfigDirectory => Path.Combine(root, "config");
        public bool CanPersist => canPersist;
        public string? PersistenceWarningCode => null;
    }
}
