using Avalonia.Controls;

namespace Rewind.Desktop.Views;

public partial class CloudSyncView : UserControl
{
    public CloudSyncView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => (DataContext as Rewind.Core.ViewModels.CloudSyncViewModel)?.RefreshSavesCommand.Execute(null);
    }
}
