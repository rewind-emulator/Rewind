using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Rewind.Core.Services;

namespace Rewind.Desktop;

public sealed class FolderPicker : IFolderPicker
{
    private readonly TopLevel _owner;

    public FolderPicker(TopLevel owner) => _owner = owner;

    public async Task<string?> PickFolderAsync()
    {
        var picked = await _owner.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Choose a folder with games" });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }
}
