using System.Text.Json;
using Rewind.Core.Services;

namespace Rewind.Core.Emulation;

/// <summary>One setting a core offers, as it declares it.</summary>
public sealed record CoreOption(string Key, string Title, string Help, string Category, string Default,
    IReadOnlyList<(string Value, string Label)> Choices)
{
    /// <summary>Reads the engine's text form (see SessionConfig in RewindCore.cpp).</summary>
    public static IReadOnlyList<CoreOption> Parse(string text)
        => text.Split('\x1e', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.Split('\x1f'))
            .Where(f => f.Length >= 6)
            .Select(f => new CoreOption(f[0], f[1], f[2], f[3], f[4], f[5].Split('\x1d', StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.Split('\x1c')).Select(c => (c[0], c.Length > 1 ? c[1] : c[0]))
                .Where(c => CanRun(c.Item1)).ToList()))
            .Where(o => o.Choices.Count > 1)
            .ToList();

    /// <summary>
    /// A core told to use Vulkan on a machine without it falls back, without a word, to drawing on the processor,
    /// so there the choice is neither offered nor passed on.
    /// </summary>
    public static bool CanRun(string value) => !value.Equals("vulkan", StringComparison.OrdinalIgnoreCase) || HasVulkan.Value;

    private static readonly Lazy<bool> HasVulkan = new(() =>
    {
        try { return Interop.NativeMethods.Rewind_HasVulkan(); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return false; }
    });

    public string LabelOf(string value) => Choices.FirstOrDefault(c => c.Value == value).Label ?? value;
}

/// <summary>A kind of controller a core can plug into the first port.</summary>
public sealed record ControllerKind(int Id, string Name)
{
    public static IReadOnlyList<ControllerKind> Parse(string text)
        => text.Split('\x1e', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('\x1f'))
            .Where(f => f.Length == 2).Select(f => new ControllerKind(int.Parse(f[0]), f[1])).ToList();
}

/// <summary>
/// What the user changed, for every game of a core or for one game; a game's choice wins. Keys starting with
/// "rewind_" are the app's own (picture, controller, cheats); the rest belong to the core.
/// </summary>
public static class OptionStore
{
    public const string Scaling = "rewind_scaling", Filter = "rewind_filter", Controller = "rewind_controller", Cheats = "rewind_cheats";

    private static readonly object Lock = new();
    private static Dictionary<string, Dictionary<string, string>>? _all;
    private static string FilePath => Path.Combine(SaveStore.Root, "options.json");

    public static string CoreScope(string coreKey) => "core:" + coreKey;
    public static string GameScope(string gameId) => "game:" + gameId;

    private static Dictionary<string, Dictionary<string, string>> All
    {
        get
        {
            if (_all is not null) return _all;
            try
            {
                if (SaveStore.Read(FilePath) is { } data) _all = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(data);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            return _all ??= new();
        }
    }

    public static string? Get(string scope, string key)
    {
        lock (Lock) return All.TryGetValue(scope, out var values) && values.TryGetValue(key, out var value) ? value : null;
    }

    public static int Count(string scope)
    {
        lock (Lock) return All.TryGetValue(scope, out var values) ? values.Count : 0;
    }

    /// <summary>A null value removes the choice.</summary>
    public static void Set(string scope, string key, string? value)
    {
        lock (Lock)
        {
            if (!All.TryGetValue(scope, out var values)) All[scope] = values = new();
            if (value is null) values.Remove(key);
            else values[key] = value;
            Save();
        }
    }

    public static void Clear(string scope)
    {
        lock (Lock)
        {
            if (All.Remove(scope)) Save();
        }
    }

    /// <summary>The choices in force for one game.</summary>
    public static Dictionary<string, string> Merged(string coreKey, string gameId)
    {
        lock (Lock)
        {
            var result = All.TryGetValue(CoreScope(coreKey), out var core) ? new Dictionary<string, string>(core) : new();
            if (All.TryGetValue(GameScope(gameId), out var game))
                foreach (var (key, value) in game) result[key] = value;
            return result;
        }
    }

    private static void Save()
    {
        try { SaveStore.Write(FilePath, JsonSerializer.SerializeToUtf8Bytes(_all)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // What a core declared, kept so that its settings can be shown without starting it.
    private static string DeclaredPath(string coreKey) => Path.Combine(SaveStore.Root, "options", coreKey + ".txt");

    public static void Remember(string coreKey, string declared)
    {
        if (declared.Length == 0) return;
        try { SaveStore.Write(DeclaredPath(coreKey), System.Text.Encoding.UTF8.GetBytes(declared)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The settings as last declared, without touching the core; safe while a game runs.</summary>
    public static IReadOnlyList<CoreOption> Remembered(string coreKey)
        => SaveStore.Read(DeclaredPath(coreKey)) is { } data ? CoreOption.Parse(System.Text.Encoding.UTF8.GetString(data))
            : Array.Empty<CoreOption>();

    /// <summary>The core's settings: remembered, or asked of the core itself. Call off the UI thread.</summary>
    public static IReadOnlyList<CoreOption> Declared(string coreKey, string corePath)
    {
        if (SaveStore.Read(DeclaredPath(coreKey)) is not { } data)
        {
            using var session = new EmulatorSession();
            var system = SaveStore.SystemFolder;
            session.SetDirectories(system, system);
            if (!session.LoadCore(corePath)) return Array.Empty<CoreOption>();
            var declared = session.Options;
            Remember(coreKey, declared);
            return CoreOption.Parse(declared);
        }
        return CoreOption.Parse(System.Text.Encoding.UTF8.GetString(data));
    }
}
