using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>Signing in to the user's cloud storage, syncing now, and choosing between two changed saves.</summary>
public sealed class CloudSyncPanel : VerticalStackLayout
{
    private readonly CloudSyncViewModel _sync;

    public CloudSyncPanel(CloudSyncViewModel sync)
    {
        _sync = sync;
        Spacing = 10;
        void Changed(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(Show);
        Loaded += (_, _) => { _sync.PropertyChanged += Changed; Show(); _sync.RefreshSavesCommand.Execute(null); };
        Unloaded += (_, _) => _sync.PropertyChanged -= Changed;
        Show();
    }

    private void Show()
    {
        Clear();
        Add(new Label { Text = _sync.ProviderName, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text });
        Note(L.T("Sign in once on each device. Rewind keeps your saves and save states in its own hidden folder and cannot see your other files."));
        if (_sync.CanSignIn) Add(Make("Sign in with Google", () => _sync.SignInCommand.Execute(null)));
        if (_sync.IsOn)
        {
            var now = Make("Sync now", () => _sync.SyncNowCommand.Execute(null));
            now.IsEnabled = _sync.CanSync;
            Add(now);
            Add(Make("Sign out", () => _sync.SignOutCommand.Execute(null)));
        }
        Add(new Label { Text = _sync.StatusText, TextColor = Theme.Text, FontSize = 13 });
        if (_sync.IsSyncing)
        {
            Add(new ProgressBar { Progress = _sync.Progress, ProgressColor = Theme.Accent });
            Note(_sync.ProgressText);
        }
        if (_sync.SavesText.Length > 0) Add(new Label { Text = _sync.SavesText, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text });
        foreach (var save in _sync.Saves)
        {
            Add(new Label { Text = $"{save.Mark}  {save.Title}", TextColor = Theme.Text });
            Note(save.Detail);
        }
        Note(L.T("Saves are fetched before a game starts and sent after you leave it. Xbox and Xbox 360 saves are not synced yet."));

        foreach (var conflict in _sync.Conflicts)
        {
            Add(new Label { Text = conflict.GameTitle, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text });
            Note($"{L.T("This device")}: {conflict.LocalInfo}\n{L.T("Cloud")}: {conflict.CloudInfo}");
            Add(Make("Keep this device", () => _sync.KeepThisCommand.Execute(conflict)));
            Add(Make("Keep cloud", () => _sync.KeepCloudCommand.Execute(conflict)));
        }
    }

    private void Note(string text) => Add(new Label { Text = text, FontSize = 12, TextColor = Theme.Muted });

    private static Button Make(string text, Action action)
    {
        var button = Theme.MakeButton(text);
        button.Clicked += (_, _) => action();
        return button;
    }
}
