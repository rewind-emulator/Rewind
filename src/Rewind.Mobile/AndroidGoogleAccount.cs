using Android.Accounts;
using Android.OS;
using Rewind.Core.Sync;
using Account = Android.Accounts.Account;

namespace Rewind.Mobile;

/// <summary>
/// Signing in with a Google account that is on the phone. Google knows the app by its package name and signing
/// key (an "Android" client in the Google Cloud project), so there is no key or password to keep here.
/// </summary>
public sealed class AndroidGoogleAccount : ICloudAccount
{
    private const string Scope = "oauth2:https://www.googleapis.com/auth/drive.appdata";
    private const string Kind = "com.google";
    private const string Remembered = "google.account";

    private string _token = "";
    private DateTime _expires;
    private GoogleDriveStore? _store;

    public string Name => "Google Drive";
    public bool IsAvailable => true;
    public bool IsSignedIn => Preferences.Default.ContainsKey(Remembered);
    public ICloudStore Store => _store ??= new GoogleDriveStore(AccessTokenAsync);

    public async Task SignInAsync(CancellationToken cancel = default)
    {
        if (Platform.CurrentActivity is not MainActivity activity) throw new InvalidOperationException("Open Rewind to sign in.");
        var choose = OperatingSystem.IsAndroidVersionAtLeast(26)
            ? AccountManager.NewChooseAccountIntent(null, null, new[] { Kind }, null, null, null, null)
#pragma warning disable CA1422 // the only form before Android 8
            : AccountManager.NewChooseAccountIntent(null, null, new[] { Kind }, true, null, null, null, null);
#pragma warning restore CA1422
        var picked = await activity.StartForResultAsync(choose!);
        var name = picked?.GetStringExtra(AccountManager.KeyAccountName) ?? throw new System.OperationCanceledException("Sign-in was cancelled.");

        // Asks for the permission; only then is the account remembered.
        _token = await TokenAsync(name);
        _expires = DateTime.UtcNow.AddMinutes(30);
        Preferences.Default.Set(Remembered, name);
    }

    public void SignOut()
    {
        if (_token.Length > 0) Manager.InvalidateAuthToken(Kind, _token);
        _token = "";
        Preferences.Default.Remove(Remembered);
    }

    private static AccountManager Manager => AccountManager.Get(Android.App.Application.Context)!;

    private async Task<string> AccessTokenAsync(CancellationToken cancel)
    {
        if (_token.Length > 0 && DateTime.UtcNow < _expires) return _token;
        var name = Preferences.Default.Get(Remembered, "");
        if (name.Length == 0) throw new InvalidOperationException("Sign in with Google first.");

        // Android keeps the last token it handed out, which may be spent: throw it away and ask again.
        Manager.InvalidateAuthToken(Kind, _token.Length > 0 ? _token : await TokenAsync(name));
        _token = await TokenAsync(name);
        _expires = DateTime.UtcNow.AddMinutes(30);
        return _token;
    }

    // Android shows its own consent screen over the activity when the permission has not been given yet.
    private static async Task<string> TokenAsync(string name)
    {
        var future = await MainThread.InvokeOnMainThreadAsync(() =>
            Manager.GetAuthToken(new Account(name, Kind), Scope, null, Platform.CurrentActivity, null, null)!);
        var answer = await Task.Run(() => (Bundle?)future.Result); // waits, so not on the screen's thread
        return answer?.GetString(AccountManager.KeyAuthtoken)
            ?? throw new InvalidOperationException("Google refused the sign-in. Sign out and sign in again.");
    }
}
