using Rewind.Core.Emulation;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile;

public partial class MainPage : ContentPage
{
    public MainPage(MainViewModel main)
    {
        InitializeComponent();
        BindingContext = main.CurrentPage; // the library, the same view-model the desktop shows
        Engine.Text = CheckEngine();
    }

    // Proves the native bridge is in the package and loads on this processor.
    private static string CheckEngine()
    {
        try
        {
            using var session = new EmulatorSession();
            return "Engine ready";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return $"Engine missing: {e.Message}";
        }
    }
}
