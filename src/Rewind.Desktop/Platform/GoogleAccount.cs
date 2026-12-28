using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rewind.Core.Services;
using Rewind.Core.Sync;

namespace Rewind.Desktop.Platform;

/// <summary>
/// Sign in with Google in the user's own browser (OAuth for installed apps, with PKCE). Rewind never sees
/// the password; it keeps a token, encrypted for this Windows user, that only opens its own hidden folder.
/// </summary>
public sealed class GoogleAccount : ICloudAccount
{
    private const string Scope = "https://www.googleapis.com/auth/drive.appdata";
    private const string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";

    private readonly HttpClient _http;
    private readonly string _tokenPath;
    private readonly Action<string> _openBrowser;
    private readonly (string Id, string Secret)? _client;
    private string _accessToken = "";
    private DateTime _expires;

    /// <param name="clientFile">The JSON file of the "Desktop app" OAuth client from Google Cloud.</param>
    public GoogleAccount(string? clientFile = null, string? tokenPath = null, HttpMessageHandler? handler = null,
        Action<string>? openBrowser = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _tokenPath = tokenPath ?? Path.Combine(SaveStore.Root, "google.token");
        _openBrowser = openBrowser ?? (url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
        _client = ReadClient(clientFile
            ?? new[] { AppContext.BaseDirectory, SaveStore.Root }.Select(f => Path.Combine(f, "google-client.json")).FirstOrDefault(File.Exists));
        Store = new GoogleDriveStore(AccessTokenAsync, handler);
    }

    public string Name => "Google Drive";
    public bool IsAvailable => _client is not null;
    public bool IsSignedIn => IsAvailable && File.Exists(_tokenPath);
    public ICloudStore Store { get; }

    private static (string, string)? ReadClient(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var installed = json.RootElement.GetProperty("installed");
            return (installed.GetProperty("client_id").GetString()!, installed.GetProperty("client_secret").GetString()!);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IOException) { return null; }
    }

    public async Task SignInAsync(CancellationToken cancel = default)
    {
        var (id, secret) = _client ?? throw new InvalidOperationException("Google sign-in is not set up in this build.");

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
            _openBrowser($"{AuthorizeUrl}?client_id={Uri.EscapeDataString(id)}&redirect_uri={Uri.EscapeDataString(redirect)}"
                + $"&response_type=code&scope={Uri.EscapeDataString(Scope)}&access_type=offline&prompt=consent&state={state}"
                + $"&code_challenge={Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}&code_challenge_method=S256");

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromMinutes(3));
            var code = await ReceiveCodeAsync(listener, state, limit.Token);

            var token = await TokenAsync(new()
            {
                ["client_id"] = id, ["client_secret"] = secret, ["code"] = code, ["code_verifier"] = verifier,
                ["grant_type"] = "authorization_code", ["redirect_uri"] = redirect,
            }, cancel);
            var refresh = token.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
            if (refresh is null) throw new InvalidOperationException("Google did not return a lasting sign-in.");
            Directory.CreateDirectory(Path.GetDirectoryName(_tokenPath)!);
            SaveToken(Protect(Encoding.UTF8.GetBytes(refresh), true));
        }
        finally { listener.Stop(); }
    }

    private void SaveToken(byte[] data)
    {
        if (!OperatingSystem.IsWindows())
        {
            // The permissions are set before anything secret is in the file.
            File.WriteAllBytes(_tokenPath, []);
            File.SetUnixFileMode(_tokenPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        File.WriteAllBytes(_tokenPath, data);
    }

    public void SignOut()
    {
        File.Delete(_tokenPath);
        _accessToken = "";
    }

    // The browser comes back to this computer with the code. Other requests (a favicon) are ignored.
    private static async Task<string> ReceiveCodeAsync(TcpListener listener, string state, CancellationToken cancel)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancel);
            await using var stream = client.GetStream();
            var request = await new StreamReader(stream, Encoding.ASCII).ReadLineAsync(cancel);
            var target = request?.Split(' ') is { Length: > 1 } parts ? parts[1] : "";
            var query = target.Contains('?')
                ? target[(target.IndexOf('?') + 1)..].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]))
                : new Dictionary<string, string>();
            var ours = query.GetValueOrDefault("state") == state;

            var text = !ours ? "Not found" : query.ContainsKey("code") ? "Signed in. You can close this tab and return to Rewind."
                : "Sign-in was cancelled. You can close this tab.";
            var response = $"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/plain; charset=utf-8\r\n"
                + $"Content-Length: {Encoding.UTF8.GetByteCount(text)}\r\nConnection: close\r\n\r\n{text}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response), cancel);

            if (!ours) continue;
            return query.GetValueOrDefault("code") ?? throw new OperationCanceledException("Sign-in was cancelled.");
        }
    }

    private async Task<string> AccessTokenAsync(CancellationToken cancel)
    {
        if (_accessToken.Length > 0 && DateTime.UtcNow < _expires) return _accessToken;
        if (!IsSignedIn) throw new InvalidOperationException("Sign in with Google first.");

        var (id, secret) = _client!.Value;
        var token = await TokenAsync(new()
        {
            ["client_id"] = id, ["client_secret"] = secret, ["grant_type"] = "refresh_token",
            ["refresh_token"] = Encoding.UTF8.GetString(Protect(File.ReadAllBytes(_tokenPath), false)),
        }, cancel);
        _expires = DateTime.UtcNow.AddSeconds(token.GetProperty("expires_in").GetInt32() - 60);
        return _accessToken = token.GetProperty("access_token").GetString()!;
    }

    private async Task<JsonElement> TokenAsync(Dictionary<string, string> form, CancellationToken cancel)
    {
        using var response = await _http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), cancel);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Google refused the sign-in. Sign out and sign in again.");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return json.RootElement.Clone();
    }

    private static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // Windows data protection: only this user on this computer can read the token back.
    private static byte[] Protect(byte[] data, bool encrypt)
    {
        // Only Windows has this; elsewhere the file is readable by its owner alone (see SaveToken).
        if (!OperatingSystem.IsWindows()) return data;

        var input = new Blob { Length = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
        var output = default(Blob);
        try
        {
            Marshal.Copy(data, 0, input.Data, data.Length);
            var ok = encrypt
                ? CryptProtectData(ref input, null, 0, 0, 0, 1, ref output)
                : CryptUnprotectData(ref input, 0, 0, 0, 0, 1, ref output);
            if (!ok) throw new CryptographicException("Windows could not protect the sign-in token.");
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != 0) LocalFree(output.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Length; public nint Data; }

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptProtectData(ref Blob input, string? description, nint entropy, nint reserved, nint prompt, int flags, ref Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, nint description, nint entropy, nint reserved, nint prompt, int flags, ref Blob output);

    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
