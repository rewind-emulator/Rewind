// Account file layout and encryption ported from Xenia Manager
// (github.com/xenia-manager/xenia-manager, BSD-3-Clause, see THIRD-PARTY-NOTICES.md).
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rewind.Desktop.Platform;

/// <summary>Xbox 360 games save under a user profile. This makes one so nobody has to.</summary>
public static class XeniaProfile
{
    private const string ConfigName = "xenia-canary.config.toml";
    private const int HmacLength = 16;
    private const int PayloadLength = 8 + 380; // random confounder + account data
    private const int GamertagOffset = HmacLength + 8 + 8; // within the file: after confounder and two flag words

    // The key every Xbox 360 account file is sealed with; Xenia itself ships it.
    private static readonly byte[] RetailKey =
        { 0xE1, 0xBC, 0x15, 0x9C, 0x73, 0xB1, 0xEA, 0xE9, 0xAB, 0x31, 0x70, 0xF3, 0xAD, 0x47, 0xEB, 0xF3 };

    /// <summary>Returns the id of the first profile in the folder, creating one when there is none.</summary>
    public static string Ensure(string xeniaFolder, string gamertag = "Rewind")
    {
        var content = Path.Combine(xeniaFolder, "content");
        Directory.CreateDirectory(content);
        var existing = Directory.GetDirectories(content)
            .Select(d => Path.GetFileName(d))
            .Where(id => Regex.IsMatch(id, "^E[0-9A-F]{15}$") || id == "B13EBABEBABEBABE")
            .Order()
            .FirstOrDefault(id => File.Exists(AccountPath(content, id)));
        if (existing is not null) return existing;

        // Offline ids start with E03.
        var xuid = (0xE03UL << 52 | (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue)).ToString("X16");
        var path = AccountPath(content, xuid);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Seal(gamertag));
        return xuid;
    }

    /// <summary>The argument that signs the profile in, unless the user's settings already choose one.</summary>
    public static string[] SignInArguments(string xeniaFolder, string xuid)
    {
        var config = Path.Combine(xeniaFolder, ConfigName);
        var chosen = File.Exists(config)
            && Regex.IsMatch(File.ReadAllText(config), @"^\s*logged_profile_slot_0_xuid\s*=\s*""[^""]+""", RegexOptions.Multiline);
        return chosen ? Array.Empty<string>() : new[] { "--logged_profile_slot_0_xuid=" + xuid };
    }

    private static string AccountPath(string content, string xuid)
        => Path.Combine(content, xuid, "FFFE07D1", "00010000", xuid, "Account");

    private static byte[] Seal(string gamertag)
    {
        // Everything but the name stays zero: no passcode, not an online account.
        var payload = new byte[PayloadLength];
        RandomNumberGenerator.Fill(payload.AsSpan(0, 8));
        Encoding.BigEndianUnicode.GetBytes(gamertag.AsSpan(0, Math.Min(gamertag.Length, 15)), payload.AsSpan(GamertagOffset - HmacLength));

        var hmac = HMACSHA1.HashData(RetailKey, payload)[..HmacLength];
        var file = new byte[HmacLength + PayloadLength];
        hmac.CopyTo(file, 0);
        Rc4(HMACSHA1.HashData(RetailKey, hmac)[..HmacLength], payload, file.AsSpan(HmacLength));
        return file;
    }

    private static void Rc4(byte[] key, ReadOnlySpan<byte> input, Span<byte> output)
    {
        var s = new byte[256];
        for (var i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
        }
        for (int k = 0, i = 0, j = 0; k < input.Length; k++)
        {
            i = (i + 1) & 0xFF;
            j = (j + s[i]) & 0xFF;
            (s[i], s[j]) = (s[j], s[i]);
            output[k] = (byte)(input[k] ^ s[(s[i] + s[j]) & 0xFF]);
        }
    }
}
