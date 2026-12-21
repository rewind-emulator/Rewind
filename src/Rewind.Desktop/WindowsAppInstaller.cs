using System.Diagnostics;
using Microsoft.Win32;
using Rewind.Core.Updates;

namespace Rewind.Desktop;

/// <summary>Runs the downloaded setup over this copy of Rewind. Adapted from xemu-manager.</summary>
public sealed class WindowsAppInstaller : IAppInstaller
{
    // The AppId in installer/Rewind.iss
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{3E0B7C52-91D4-4A8E-B6F3-5C1A9D27E4B8}_is1";

    private readonly Action _quit;

    public WindowsAppInstaller(Action quit) => _quit = quit;

    public void Start(string installerPath)
    {
        var home = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var start = new ProcessStartInfo(installerPath) { UseShellExecute = false };
        foreach (var argument in new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/relaunch=1", "/DIR=" + home })
            start.ArgumentList.Add(argument);

        // A copy that was unzipped rather than installed: update its files, leave this computer alone.
        if (!IsInstalledHere(home)) start.ArgumentList.Add("/portable=1");

        Process.Start(start);
        _quit();
    }

    private static bool IsInstalledHere(string home)
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") is string location
            && Path.TrimEndingDirectorySeparator(location).Equals(home, StringComparison.OrdinalIgnoreCase);
    }
}
