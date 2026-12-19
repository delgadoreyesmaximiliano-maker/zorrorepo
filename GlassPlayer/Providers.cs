using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GlassPlayer;

public record Track(string Id, string Title, string Artist, string? Art, string Uri, int DurationMs, bool Explicit)
{
    public string DurationText => TimeSpan.FromMilliseconds(DurationMs).ToString(@"m\:ss");
}

public record Playlist(string Id, string Title, string Uri);

record SpotifyDevice(string Id, string Name, string Type, bool Active, bool SupportsVolume, int? Volume);

static class Config
{
    public static string? ClientId()
    {
        var environment = Environment.GetEnvironmentVariable("SPOTIFY_CLIENT_ID");
        if (!string.IsNullOrWhiteSpace(environment)) return environment.Trim();
        try
        {
            using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config.json")));
            var id = config.RootElement.GetProperty("SPOTIFY_CLIENT_ID").GetString()?.Trim();
            return string.IsNullOrEmpty(id) ? null : id;
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}

// Adaptado de GlassPlayer, bajo GPL-3.0. Consulta el README para la atribución.
class Spotify
{
    const string Redirect = "http://127.0.0.1:5543/callback";
    const string Scopes = "streaming user-read-email user-read-private user-read-playback-state user-modify-playback-state playlist-read-private playlist-read-collaborative user-library-read";
    const string Api = "https://api.spotify.com";
    static readonly HttpClient DefaultHttp = new() { Timeout = TimeSpan.FromSeconds(20) };
    readonly HttpClient http;
    readonly string? id = Config.ClientId();
    readonly SemaphoreSlim sessionLock = new(1);
    readonly string tokenFile;
    string? access, refresh;
    DateTime expires;
    string? deviceId;
    bool useWeb;
    bool supportsVolume = true;

    public Spotify(HttpClient? http = null)
    {
        this.http = http ?? DefaultHttp;
        tokenFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sintonia",
            $"spotify-{(id is not null && id.All(char.IsAsciiLetterOrDigit) ? id : "sin-configurar")}.bin");
    }

    public WebPlayer? Web { get; set; }
    public bool UsesIntegratedPlayer => useWeb;
    public bool SupportsVolume => supportsVolume;
    public bool Enabled => id is not null && id.All(char.IsAsciiLetterOrDigit);
    public bool SignedIn => Enabled && (refresh is not null || File.Exists(tokenFile));

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    string? LoadRefresh()
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(tokenFile), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is IOException or CryptographicException) { return null; }
    }

    public async Task<string> GetTokenAsync(bool interactive = false)
    {
        await sessionLock.WaitAsync();
        try
        {
            if (!Enabled) throw new InvalidOperationException("Configura tu Client ID de Spotify en config.json.");
            if (access is not null && DateTime.UtcNow < expires) return access;
            refresh ??= LoadRefresh();
            if (refresh is not null)
            {
                if (await ExchangeAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }))
                    return access!;
                refresh = null;
                File.Delete(tokenFile);
            }
            if (!interactive) throw new InvalidOperationException("Conecta tu cuenta de Spotify en Ajustes.");
            await LoginAsync();
            return access!;
        }
        finally { sessionLock.Release(); }
    }

    async Task<bool> ExchangeAsync(Dictionary<string, string> form)
    {
        form["client_id"] = id!;
        using var body = new FormUrlEncodedContent(form);
        using var response = await http.PostAsync("https://accounts.spotify.com/api/token", body);
        if (response.StatusCode == HttpStatusCode.BadRequest) return false;
        if (!response.IsSuccessStatusCode) throw Failure(response);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = json.RootElement;
        var token = data.GetProperty("access_token").GetString()!;
        if (Text(data, "refresh_token") is { } newRefresh)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(tokenFile)!);
            File.WriteAllBytes(tokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(newRefresh), null, DataProtectionScope.CurrentUser));
            refresh = newRefresh;
        }
        expires = DateTime.UtcNow.AddSeconds(data.GetProperty("expires_in").GetInt32() - 30);
        access = token;
        return true;
    }

    async Task LoginAsync()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        using var listener = new HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:5543/");
        listener.Start();
        OpenUrl("https://accounts.spotify.com/authorize" +
            $"?client_id={id}&response_type=code&redirect_uri={Uri.EscapeDataString(Redirect)}" +
            $"&scope={Uri.EscapeDataString(Scopes)}&code_challenge_method=S256&code_challenge={challenge}&state={state}");

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        while (true)
        {
            HttpListenerContext callback;
            try { callback = await listener.GetContextAsync().WaitAsync(timeout.Token); }
            catch (OperationCanceledException) { throw new TimeoutException("El inicio de sesión de Spotify tardó demasiado."); }
            if (callback.Request.Url?.AbsolutePath != "/callback")
            {
                callback.Response.StatusCode = 404;
                callback.Response.Close();
                continue;
            }

            var query = callback.Request.QueryString;
            bool valid = query["state"] == state;
            bool connected = false;
            try
            {
                if (valid && query["code"] is { Length: > 0 } code)
                    connected = await ExchangeAsync(new() {
                        ["grant_type"] = "authorization_code", ["code"] = code,
                        ["redirect_uri"] = Redirect, ["code_verifier"] = verifier,
                    });
            }
            finally
            {
                string message = connected ? "Spotify conectado. Puedes volver a Sintonía." : "La conexión con Sintonía no se completó.";
                callback.Response.StatusCode = connected ? 200 : 400;
                callback.Response.ContentType = "text/plain; charset=utf-8";
                var bytes = Encoding.UTF8.GetBytes(message);
                callback.Response.Close(bytes, willBlock: false);
            }
            if (!valid) continue;
            if (!connected) throw new InvalidOperationException("Spotify no autorizó el inicio de sesión. Revisa la configuración de tu app.");
            return;
        }
    }

    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    public async Task SignOutAsync()
    {
        await sessionLock.WaitAsync();
        try
        {
            File.Delete(tokenFile);
            access = refresh = deviceId = null;
            useWeb = false;
            supportsVolume = true;
        }
        finally { sessionLock.Release(); }
    }

    static string? Text(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    static InvalidOperationException Failure(HttpResponseMessage response) => new(response.StatusCode switch
    {
        HttpStatusCode.Unauthorized => "Spotify rechazó la sesión. Desconecta la cuenta y vuelve a conectarla.",
        HttpStatusCode.Forbidden => "Spotify denegó la operación. Revisa Premium, los permisos y el acceso de la cuenta a la app.",
        HttpStatusCode.TooManyRequests => "Spotify limitó las solicitudes. Espera un momento antes de reintentar.",
        _ => $"Spotify devolvió un error ({(int)response.StatusCode}).",
    });

    async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, Api + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync());
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return await http.SendAsync(request);
    }

    async Task<JsonElement> ReadAsync(string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path);
        if (!response.IsSuccessStatusCode) throw Failure(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    static Track? ParseTrack(JsonElement track)
    {
        if (Text(track, "id") is not { } id || Text(track, "name") is not { } title || Text(track, "uri") is not { } uri ||
            !uri.StartsWith("spotify:track:", StringComparison.Ordinal) ||
            (track.TryGetProperty("is_playable", out var playable) && playable.ValueKind == JsonValueKind.False))
            return null;

        string artist = track.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array
            ? string.Join(", ", artists.EnumerateArray().Select(a => Text(a, "name")).Where(a => a is not null)) : "";
        string? art = track.TryGetProperty("album", out var album) && album.ValueKind == JsonValueKind.Object &&
            album.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array && images.GetArrayLength() > 0
            ? Text(images[0], "url") : null;
        int duration = track.TryGetProperty("duration_ms", out var milliseconds) && milliseconds.TryGetInt32(out var parsed) ? parsed : 0;
        bool explicitTrack = track.TryGetProperty("explicit", out var flag) && flag.ValueKind == JsonValueKind.True;
        return new Track(id, title, artist, art, uri, duration, explicitTrack);
    }

    public async Task<List<Track>> SearchAsync(string query)
    {
        var data = await ReadAsync($"/v1/search?type=track&limit=10&q={Uri.EscapeDataString(query)}");
        return data.GetProperty("tracks").GetProperty("items").EnumerateArray()
            .Select(ParseTrack).OfType<Track>().ToList();
    }

    async Task<List<T>> ReadPagesAsync<T>(string path, Func<JsonElement, T?> parse) where T : class
    {
        List<T> result = [];
        var visited = new HashSet<string>();
        while (visited.Add(path))
        {
            var data = await ReadAsync(path);
            result.AddRange(data.GetProperty("items").EnumerateArray().Select(parse).OfType<T>());
            if (!Uri.TryCreate(Text(data, "next"), UriKind.Absolute, out var next) ||
                next.Scheme != Uri.UriSchemeHttps || next.Host != "api.spotify.com" || !next.IsDefaultPort)
                break;
            path = next.PathAndQuery;
        }
        return result;
    }

    public Task<List<Playlist>> PlaylistsAsync() => ReadPagesAsync("/v1/me/playlists?limit=50", item =>
        Text(item, "id") is { } id && Text(item, "name") is { } name && Text(item, "uri") is { } uri
            ? new Playlist(id, name, uri) : null);

    static Track? ParseEntry(JsonElement entry) =>
        entry.ValueKind == JsonValueKind.Object &&
        (entry.TryGetProperty("item", out var track) || entry.TryGetProperty("track", out track))
            ? ParseTrack(track) : null;

    public Task<List<Track>> SavedAsync() => ReadPagesAsync("/v1/me/tracks?limit=50", ParseEntry);

    public Task<List<Track>> PlaylistAsync(string id) =>
        ReadPagesAsync($"/v1/playlists/{Uri.EscapeDataString(id)}/items?limit=50", ParseEntry);

    public async Task<Track?> TrackAsync(string uri)
    {
        var id = uri.Split(':').Last();
        return ParseTrack(await ReadAsync($"/v1/tracks/{Uri.EscapeDataString(id)}"));
    }

    public async Task<List<SpotifyDevice>> AvailableDevicesAsync()
    {
        var data = await ReadAsync("/v1/me/player/devices");
        List<SpotifyDevice> devices = [];
        foreach (var item in data.GetProperty("devices").EnumerateArray())
        {
            if (Text(item, "id") is not { Length: > 0 } found || found == Web?.DeviceId ||
                (item.TryGetProperty("is_restricted", out var restricted) && restricted.ValueKind == JsonValueKind.True)) continue;

            var active = item.TryGetProperty("is_active", out var isActive) && isActive.ValueKind == JsonValueKind.True;
            var supportsVolume = !item.TryGetProperty("supports_volume", out var supported) || supported.ValueKind != JsonValueKind.False;
            int? volume = item.TryGetProperty("volume_percent", out var level) && level.ValueKind == JsonValueKind.Number &&
                level.TryGetInt32(out var parsedVolume) ? parsedVolume : null;
            devices.Add(new(found, Text(item, "name") ?? "Spotify Connect", Text(item, "type") ?? "", active, supportsVolume, volume));
        }
        return devices;
    }

    public async Task<string> PlayAsync(object context, bool allowDesktop, SpotifyDevice? output)
    {
        if (output is not null) return await PlayOnConnectAsync(output, context);

        if (Web is not null)
        {
            var local = await Web.WaitReadyAsync(TimeSpan.FromSeconds(10));
            if (local is not null)
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    using var response = await SendAsync(HttpMethod.Put, $"/v1/me/player/play?device_id={Uri.EscapeDataString(local)}", context);
                    if (response.IsSuccessStatusCode)
                    {
                        SetDevice(local, integrated: true, volumeSupported: true);
                        return "Sintonía";
                    }
                    if (response.StatusCode != HttpStatusCode.NotFound) throw Failure(response);
                    await Task.Delay(500);
                }
            }
        }

        if (!allowDesktop)
            throw new InvalidOperationException(Web?.Error ?? "El reproductor integrado no está disponible. Revisa WebView2 o activa Spotify de escritorio en Ajustes.");

        var desktop = (await AvailableDevicesAsync()).FirstOrDefault(device => device.Type == "Computer" && device.Active);
        if (desktop is null)
            throw new InvalidOperationException("Abre Spotify de escritorio y reproduce una canción para activar ese dispositivo.");
        return await PlayOnConnectAsync(desktop, context);
    }

    async Task<string> PlayOnConnectAsync(SpotifyDevice device, object context)
    {
        using var response = await SendAsync(HttpMethod.Put, $"/v1/me/player/play?device_id={Uri.EscapeDataString(device.Id)}", context);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException("Spotify no encuentra esa salida. Abre Spotify en el dispositivo y actualiza la lista en Ajustes.");
        if (!response.IsSuccessStatusCode) throw Failure(response);

        SetDevice(device.Id, integrated: false, volumeSupported: device.SupportsVolume);
        return device.Name;
    }

    public async Task TransferAsync(SpotifyDevice? output, bool play)
    {
        var target = output?.Id ?? (Web is not null ? await Web.WaitReadyAsync(TimeSpan.FromSeconds(10)) : null);
        if (target is null) throw new InvalidOperationException(Web?.Error ?? "El reproductor integrado no está disponible.");

        using var response = await SendAsync(HttpMethod.Put, "/v1/me/player", new { device_ids = new[] { target }, play });
        if (!response.IsSuccessStatusCode) throw Failure(response);
        SetDevice(target, integrated: output is null, volumeSupported: output?.SupportsVolume ?? true);
    }

    void SetDevice(string id, bool integrated, bool volumeSupported)
    {
        deviceId = id;
        useWeb = integrated;
        supportsVolume = volumeSupported;
    }

    Task CommandAsync(string path, string sdk, HttpMethod? method = null, object? body = null)
        => useWeb ? Web!.CallAsync(sdk) : RemoteCommandAsync(path, method ?? HttpMethod.Put, body);

    async Task RemoteCommandAsync(string path, HttpMethod method, object? body)
    {
        if (deviceId is null) return;
        var separator = path.Contains('?') ? "&" : "?";
        using var response = await SendAsync(method, $"/v1/me/player/{path}{separator}device_id={Uri.EscapeDataString(deviceId)}", body);
        if (!response.IsSuccessStatusCode) throw Failure(response);
    }

    public Task PauseAsync() => CommandAsync("pause", "pause()");
    public Task ResumeAsync() => CommandAsync("play", "resume()");
    public Task NextAsync() => CommandAsync("next", "nextTrack()", HttpMethod.Post);
    public Task PreviousAsync() => CommandAsync("previous", "previousTrack()", HttpMethod.Post);
    public Task SeekAsync(int ms) => CommandAsync($"seek?position_ms={ms}", $"seek({ms})");
    public Task VolumeAsync(int percent) =>
        CommandAsync($"volume?volume_percent={percent}", $"setVolume({(percent / 100.0).ToString(CultureInfo.InvariantCulture)})");

    public async Task<(bool Playing, int Progress, int Duration, string? Uri)?> StateAsync()
    {
        if (useWeb) return Web?.Current();
        using var response = await SendAsync(HttpMethod.Get, "/v1/me/player");
        if (response.StatusCode == HttpStatusCode.NoContent) return null;
        if (!response.IsSuccessStatusCode) throw Failure(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = json.RootElement;
        if (Text(data.GetProperty("device"), "id") != deviceId ||
            !data.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Object)
            return null;
        return (data.GetProperty("is_playing").GetBoolean(), data.GetProperty("progress_ms").GetInt32(),
            item.GetProperty("duration_ms").GetInt32(), Text(item, "uri"));
    }
}
