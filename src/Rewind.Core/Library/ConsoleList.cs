using Rewind.Core.Services;
using Rewind.Core.Emulation;
using Rewind.Core.Updates;

namespace Rewind.Core.Library;

/// <summary>A console that can be played, with the core that plays it.</summary>
public sealed record ConsoleEntry(string Maker, string System, string Color, CoreComponent Core)
{
    /// <summary>The core's name, what else it plays (its settings are shared) and how much was changed.</summary>
    public string Detail
    {
        get
        {
            var others = Core.Systems.Where(s => s != System).ToList();
            var changed = OptionStore.Count(OptionStore.CoreScope(Core.Key));
            return Core.Name
                + (others.Count > 0 ? " · " + L.F("shared with {0}", string.Join(", ", others)) : "")
                + (changed > 0 ? " · " + L.F("{0} changed", changed) : "");
        }
    }
}

public static class ConsoleList
{
    private static readonly string[] Makers = { "Nintendo", "Sony", "Sega", "Microsoft", "Atari" };
    private static readonly string[] Sega = { "Master System", "SG-1000", "Genesis", "Sega CD", "32X", "Game Gear", "Saturn", "Dreamcast" };

    public static string Maker(string system)
        => system.StartsWith("Atari", StringComparison.Ordinal) ? "Atari"
            : system.StartsWith("PlayStation", StringComparison.Ordinal) || system == "PSP" ? "Sony"
            : system.StartsWith("Xbox", StringComparison.Ordinal) ? "Microsoft"
            : Sega.Contains(system) ? "Sega" : "Nintendo";

    /// <summary>By maker, and within one from the oldest console to the newest.</summary>
    public static IReadOnlyList<ConsoleEntry> Playable(IEnumerable<Component> components)
    {
        var cores = components.OfType<CoreComponent>().ToList();
        return GameSystems.All
            .Select(s => (System: s, Core: cores.FirstOrDefault(c => c.Systems.Contains(s.Name))))
            .Where(x => x.Core is not null)
            .Select(x => new ConsoleEntry(Maker(x.System.Name), x.System.Name, x.System.Color, x.Core!))
            .OrderBy(e => Array.IndexOf(Makers, e.Maker))
            .ToList();
    }
}
