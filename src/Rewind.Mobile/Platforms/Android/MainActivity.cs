using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Core.View;

namespace Rewind.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private const int PickRequest = 4201;
    private TaskCompletionSource<Intent?>? _result;
    private TaskCompletionSource? _back;

    /// <returns>What the other screen answered, or null if the user backed out.</returns>
    public Task<Intent?> StartForResultAsync(Intent intent)
    {
        _result?.TrySetResult(null);
        _result = new TaskCompletionSource<Intent?>();
        StartActivityForResult(intent, PickRequest);
        return _result.Task;
    }

    /// <summary>For screens that answer nothing: done when the user is back.</summary>
    public Task OpenAndWaitAsync(Intent intent)
    {
        _back?.TrySetResult();
        _back = new TaskCompletionSource();
        StartActivity(intent);
        return _back.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != PickRequest) return;
        _result?.TrySetResult(resultCode == Result.Ok ? data : null);
        _result = null;
    }

    // On its side the phone has little height: the status bar gives its row to the app.
    private void FitBars()
    {
        var bars = WindowCompat.GetInsetsController(Window!, Window!.DecorView)!;
        bars.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        if (Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Landscape)
            bars.Hide(WindowInsetsCompat.Type.StatusBars());
        else bars.Show(WindowInsetsCompat.Type.StatusBars());
    }

    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        FitBars();
    }

    protected override void OnResume()
    {
        base.OnResume();
        FitBars();
        _back?.TrySetResult();
        _back = null;
    }
}
