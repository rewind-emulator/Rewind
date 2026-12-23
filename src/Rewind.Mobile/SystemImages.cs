namespace Rewind.Mobile;

/// <summary>The console picture for a system name, or nothing when there is none.</summary>
public static class SystemImages
{
    public static ImageSource For(string system)
    {
        var name = new string(system.ToLowerInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        return ImageSource.FromStream(async cancel =>
        {
            try { return await FileSystem.OpenAppPackageFileAsync($"Systems/{name}.png"); }
            catch (IOException) { return Stream.Null; }
            catch (Java.IO.FileNotFoundException) { return Stream.Null; }
        });
    }
}
