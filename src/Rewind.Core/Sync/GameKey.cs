using System.Security.Cryptography;
using System.Text;
using Rewind.Core.Models;

namespace Rewind.Core.Sync;

/// <summary>
/// The same game in another format (.zip, .iso, .chd, .cso …) has other bytes, and so another id. It keeps its
/// console and its file name, though: with those, devices find each other's saves.
/// </summary>
public static class GameKey
{
    /// <returns>Empty when the game has no file.</returns>
    public static string Of(GameItem game)
    {
        var name = Path.GetFileNameWithoutExtension(game.RomPath ?? "");
        // Spaces and punctuation differ between copies; letters and digits (with the region) do not.
        var plain = new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (plain.Length == 0) return "";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(game.System + "|" + plain));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    /// <summary>
    /// Which save in the cloud is this game's: the oldest of those that carry its id or its key, so that every
    /// device settles on the same one. Its own id when there is none.
    /// </summary>
    public static string CloudId(string id, string key, IReadOnlyDictionary<string, CloudSave> held) => held
        .Where(s => s.Key == id || (key.Length > 0 && s.Value.Game == key))
        .OrderBy(s => s.Value.Order)
        .Select(s => s.Key)
        .FirstOrDefault() ?? id;
}
