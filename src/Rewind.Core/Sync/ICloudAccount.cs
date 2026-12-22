namespace Rewind.Core.Sync;

/// <summary>The user's cloud storage. Signing in differs between desktop and phones, so each app supplies it.</summary>
public interface ICloudAccount
{
    string Name { get; }
    /// <summary>False when this build of Rewind was not given the keys it needs to offer sign-in.</summary>
    bool IsAvailable { get; }
    bool IsSignedIn { get; }
    Task SignInAsync(CancellationToken cancel = default);
    void SignOut();
    ICloudStore Store { get; }
}
