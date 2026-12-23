using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile;

public partial class App : Application
{
    public App() => InitializeComponent();

    // Built here, on the UI thread, which the view-models expect.
    protected override Window CreateWindow(IActivationState? activationState)
        => new(new MainPage(new MainViewModel(AppSettings.Load(), new AndroidPlatformServices())));
}
