using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Rewind.Core.Services;

namespace Rewind.Desktop;

public sealed class FolderPicker : IFolderPicker, IImagePicker
{
    private readonly TopLevel _owner;

    public FolderPicker(TopLevel owner) => _owner = owner;

    public async Task<string?> PickFolderAsync()
    {
        var picked = await _owner.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = L.T("Choose a folder with games") });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickImageAsync()
    {
        var picked = await _owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T("Choose a picture for this game"),
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(L.T("Pictures")) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" } } },
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }
}
