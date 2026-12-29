using MediaForge.Core.Configuration;

namespace MediaForge.Infrastructure.Configuration;

public sealed class PresetSelectionStore(IApplicationPaths paths, AtomicJsonFileStore json)
{
    private sealed record Selection(Guid? PresetId);
    private string FilePath => Path.Combine(paths.ConfigDirectory, "selected-preset.json");

    public async Task<PresetDocument?> RestoreAsync(IUserPresetStore presets, CancellationToken token = default)
    {
        if (!paths.CanPersist) return null;
        var saved = await json.ReadAsync(FilePath, () => new Selection(null), token);
        if (saved.Value.PresetId is not Guid id) return null;
        var match = (await presets.LoadAsync(token)).FirstOrDefault(p => p.Id == id);
        if (match is null) await SaveAsync(null);
        return match;
    }

    public Task SaveAsync(Guid? id) => paths.CanPersist
        ? json.WriteAsync(FilePath, new Selection(id))
        : Task.CompletedTask;
}
