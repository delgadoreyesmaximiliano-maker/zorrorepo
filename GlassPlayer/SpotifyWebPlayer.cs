using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace GlassPlayer;

record WebState(bool Paused, int Position, int Duration, string? Uri, DateTime At);

// Adaptado del reproductor WebView2 de GlassPlayer.
class WebPlayer : IDisposable
{
    const string PlayerUrl = "https://sintonia.local/player.html";
    readonly Grid host;
    readonly Spotify spotify;
    readonly WebView2 view = new() { Width = 2, Height = 2, Focusable = false, IsHitTestVisible = false };
    TaskCompletionSource<string?> ready = NewReady();
    bool started, disposed;
    WebState? last;

    public string? DeviceId { get; private set; }
    public string? Error { get; private set; }

    public WebPlayer(Grid host, Spotify spotify)
    {
        this.host = host;
        this.spotify = spotify;
        host.Children.Add(view);
    }

    static TaskCompletionSource<string?> NewReady() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    async Task StartAsync()
    {
        if (started || disposed) return;
        started = true;
        try
        {
            if (view.CoreWebView2 is null)
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sintonia");
                var site = Path.Combine(root, "site");
                Directory.CreateDirectory(site);
                File.WriteAllText(Path.Combine(site, "player.html"), Html);
                var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(root, "webview"),
                    new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
                if (disposed) return;
                await view.EnsureCoreWebView2Async(environment);
                if (disposed) return;
                var core = view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 no está disponible.");
                core.SetVirtualHostNameToFolderMapping("sintonia.local", site, CoreWebView2HostResourceAccessKind.Deny);
                core.NavigationStarting += (_, args) => args.Cancel = args.Uri is not (PlayerUrl or "about:blank");
                core.NewWindowRequested += (_, args) => args.Handled = true;
                core.WebMessageReceived += OnMessage;
            }
            view.CoreWebView2!.Navigate(PlayerUrl);
        }
        catch (Exception error)
        {
            if (disposed) return;
            Error = $"No se pudo iniciar Microsoft Edge WebView2. {error.Message}";
            ready.TrySetResult(null);
        }
    }

    public async Task<string?> WaitReadyAsync(TimeSpan timeout)
    {
        if (DeviceId is { } device && Error is null) return device;
        if (ready.Task.IsCompleted) Reset();
        await StartAsync();
        if (disposed) return null;
        try { return await ready.Task.WaitAsync(timeout); }
        catch (TimeoutException)
        {
            Error = "Spotify tardó demasiado en conectar el reproductor integrado.";
            ready.TrySetResult(null);
            return null;
        }
    }

    void Reset()
    {
        ready.TrySetResult(null);
        ready = NewReady();
        started = false;
        DeviceId = Error = null;
        last = null;
        view.CoreWebView2?.Navigate("about:blank");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ready.TrySetResult(null);
        if (view.CoreWebView2 is { } core) core.WebMessageReceived -= OnMessage;
        host.Children.Remove(view);
        view.Dispose();
    }

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != PlayerUrl || !started || disposed) return;
        var currentReady = ready;
        try
        {
            using var json = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var data = json.RootElement;
            switch (data.GetProperty("type").GetString())
            {
                case "need_token":
                    var token = await spotify.GetTokenAsync();
                    if (!disposed && ready == currentReady && view.CoreWebView2?.Source == PlayerUrl)
                        view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { token }));
                    break;
                case "ready":
                    DeviceId = data.GetProperty("device").GetString();
                    Error = null;
                    ready.TrySetResult(DeviceId);
                    break;
                case "offline":
                    DeviceId = null;
                    last = null;
                    ready = NewReady();
                    break;
                case "error":
                    Error = data.GetProperty("message").GetString();
                    last = null;
                    ready.TrySetResult(null);
                    break;
                case "state":
                    last = data.GetProperty("active").GetBoolean()
                        ? new WebState(data.GetProperty("paused").GetBoolean(), data.GetProperty("position").GetInt32(),
                            data.GetProperty("duration").GetInt32(), data.GetProperty("uri").GetString(), DateTime.UtcNow)
                        : null;
                    break;
            }
        }
        catch (Exception error)
        {
            if (ready == currentReady)
            {
                Error = error.Message;
                ready.TrySetResult(null);
            }
        }
    }

    public async Task CallAsync(string expression)
    {
        if (view.CoreWebView2?.Source == PlayerUrl)
            await view.CoreWebView2.ExecuteScriptAsync($"player.{expression}.catch(reportError)");
    }

    public (bool Playing, int Progress, int Duration, string? Uri)? Current()
    {
        if (last is not { } state) return null;
        int progress = state.Paused ? state.Position : state.Position + (int)(DateTime.UtcNow - state.At).TotalMilliseconds;
        return (!state.Paused, Math.Min(progress, state.Duration), state.Duration, state.Uri);
    }

    const string Html = """
<!doctype html><html lang="es"><head><meta charset="utf-8">
<meta name="referrer" content="no-referrer"><title>Sintonía</title></head><body>
<script>
let player, tokenCallback;
const post = message => window.chrome.webview.postMessage(JSON.stringify(message));
const reportError = error => post({type: 'error', message: error.message || 'Spotify no pudo reproducir esta canción.'});

window.chrome.webview.addEventListener('message', ({data}) => {
  if (data?.token && tokenCallback) {
    const callback = tokenCallback;
    tokenCallback = null;
    callback(data.token);
  }
});

window.onSpotifyWebPlaybackSDKReady = () => {
  player = new Spotify.Player({
    name: 'Sintonía',
    volume: 0.8,
    getOAuthToken: callback => { tokenCallback = callback; post({type: 'need_token'}); },
  });
  player.addListener('ready', ({device_id}) => post({type: 'ready', device: device_id}));
  player.addListener('not_ready', () => post({type: 'offline'}));
  for (const event of ['initialization_error', 'authentication_error', 'account_error', 'playback_error']) {
    player.addListener(event, reportError);
  }
  player.addListener('player_state_changed', state => {
    if (!state) return post({type: 'state', active: false});
    post({
      type: 'state', active: true, paused: state.paused, position: state.position,
      duration: state.duration, uri: state.track_window.current_track.uri,
    });
  });
  player.connect().catch(reportError);
};
</script>
<script src="https://sdk.scdn.co/spotify-player.js"></script>
</body></html>
""";
}
