using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassPlayer;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    readonly AppSettings settings = AppSettings.Load();
    readonly Spotify spotify = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly DispatcherTimer seekDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly DispatcherTimer volumeDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    readonly Dictionary<string, Track> queue = new();
    DateTime scrubbedAt;
    DateTime lastPoll;
    int playbackVersion;
    string? displayedUri;
    bool updating, playing, polling, starting, connecting, libraryBusy, hasPlayback, closed;
    Track? nowPlaying;

    public MainWindow()
    {
        InitializeComponent();
        AutoplayToggle.IsChecked = settings.Autoplay;
        LaunchToggle.IsChecked = settings.LaunchSpotify;
        VolumeToggle.IsChecked = settings.RememberVolume;
        GameModeToggle.IsChecked = settings.GameMode;
        InitializeAppearance();
        ApplyGameMode();
        PopulateOutputs([]);
        if (settings.RememberVolume) Volume.Value = settings.Volume;

        RenderAccount();
        if (spotify.SignedIn) Status.Text = "Elige una playlist, abre tus guardadas o busca música.";
        seekDebounce.Tick += async (_, _) =>
        {
            seekDebounce.Stop();
            if (hasPlayback && !starting && !connecting) await RunCommandAsync(() => spotify.SeekAsync((int)(Seek.Value * 1000)));
        };
        volumeDebounce.Tick += async (_, _) =>
        {
            volumeDebounce.Stop();
            if (hasPlayback && !starting && !connecting && spotify.SupportsVolume)
                await RunCommandAsync(() => spotify.VolumeAsync((int)(Volume.Value * 100)));
        };
        timer.Tick += (_, _) => PollPlayback();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
        int dark = 1, round = 2;
        DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
        DwmSetWindowAttribute(hwnd, 33, ref round, 4);
        ApplyBackdrop(hwnd);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        UpdatePlaybackTimer();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        UpdatePlaybackTimer();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        UpdatePlaybackTimer();
        if (CanRefreshPlayback) PollPlayback();
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        timer.Stop();
        seekDebounce.Stop();
        volumeDebounce.Stop();
        settings.Volume = Volume.Value;
        settings.Save();
        ReleaseLocalPlayer();
        base.OnClosed(e);
    }

    async Task RunCommandAsync(Func<Task> command)
    {
        try { await command(); }
        catch (Exception error) when (!closed) { Status.Text = error.Message; }
        catch when (closed) { }
    }

    async void PollPlayback()
    {
        if (polling || starting || connecting || !CanRefreshPlayback) return;
        if (!spotify.UsesIntegratedPlayer && (DateTime.UtcNow - lastPoll).TotalMilliseconds < Math.Max(1500, timer.Interval.TotalMilliseconds)) return;
        polling = true;
        int version = playbackVersion;
        lastPoll = DateTime.UtcNow;
        try
        {
            var state = await spotify.StateAsync();
            if (!CanRefreshPlayback || connecting || starting || version != playbackVersion) return;
            if (state is not { } current)
            {
                SetPlaying(false);
                if (spotify.UsesIntegratedPlayer && spotify.Web?.Error is { } message) Status.Text = message;
                return;
            }

            SetPlaying(current.Playing);
            if (!Seek.IsMouseCaptureWithin && (DateTime.UtcNow - scrubbedAt).TotalSeconds > 1)
            {
                updating = true;
                Seek.Maximum = Math.Max(1, current.Duration / 1000.0);
                Seek.Value = current.Progress / 1000.0;
                Cur.Text = FormatTime(current.Progress);
                Dur.Text = FormatTime(current.Duration);
                updating = false;
            }

            if (current.Uri is { } uri && uri != displayedUri)
            {
                displayedUri = uri;
                var track = queue.GetValueOrDefault(uri);
                if (track is null && uri.StartsWith("spotify:track:", StringComparison.Ordinal))
                {
                    track = await spotify.TrackAsync(uri);
                    if (!closed && version == playbackVersion && track is not null) queue[uri] = track;
                }
                if (CanRefreshPlayback && !connecting && !starting && version == playbackVersion) ShowTrack(track);
            }
        }
        catch (Exception error) when (!closed) { Status.Text = error.Message; }
        catch when (closed) { }
        finally { polling = false; }
    }

    static string FormatTime(int ms) => $"{ms / 60_000}:{ms / 1000 % 60:00}";

    void ShowTrack(Track? track)
    {
        nowPlaying = track;
        TitleText.Text = track?.Title ?? "Elige qué escuchar";
        ArtistText.Text = track is null ? "" : track.Artist + (track.Explicit ? "  ·  Explícita" : "");
        OpenTrack.IsEnabled = track is not null;
        ArtBrush.ImageSource = null;
        Glow.Source = null;
        if (Uri.TryCreate(track?.Art, UriKind.Absolute, out var image) && image.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                var cover = new BitmapImage();
                cover.BeginInit();
                cover.UriSource = image;
                cover.DecodePixelWidth = 360;
                cover.EndInit();
                ArtBrush.ImageSource = cover;
            }
            catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException) { }
        }
        EmptyArtwork.Visibility = ArtBrush.ImageSource is null ? Visibility.Visible : Visibility.Collapsed;
        ApplyArtworkBackground();
    }

    void SetPlaying(bool active)
    {
        playing = active;
        PlayBtn.Content = active ? "\uE769" : "\uE768";
        PlayBtn.ToolTip = active ? "Pausar" : "Reproducir";
    }

    async Task LoadAsync<T>(Func<Task<List<T>>> load) where T : class
    {
        if (libraryBusy || connecting || !spotify.SignedIn)
        {
            if (!spotify.SignedIn) Status.Text = "Conecta tu cuenta Premium en Ajustes.";
            return;
        }
        libraryBusy = true;
        Status.Text = "Cargando…";
        try
        {
            var entries = await load();
            if (closed) return;
            List.ItemsSource = entries;
            if (entries.Count > 0) List.ScrollIntoView(entries[0]);
            Status.Text = entries.Count == 0 ? "No se encontraron resultados." : "Pulsa Intro o haz doble clic sobre un elemento.";
        }
        catch (Exception error) when (!closed) { Status.Text = error.Message; }
        catch when (closed) { }
        finally { libraryBusy = false; }
    }

    async void Playlists_Click(object sender, RoutedEventArgs e) => await LoadAsync(spotify.PlaylistsAsync);
    async void Saved_Click(object sender, RoutedEventArgs e) => await LoadAsync(spotify.SavedAsync);
    async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();
    async void Search_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) await SearchAsync(); }
    Task SearchAsync()
    {
        var query = SearchBox.Text.Trim();
        return query.Length == 0 ? Task.CompletedTask : LoadAsync(() => spotify.SearchAsync(query));
    }

    async void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element &&
            System.Windows.Controls.ItemsControl.ContainerFromElement(List, element) is not null)
            await OpenSelectionAsync();
    }

    async void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await OpenSelectionAsync();
        }
    }

    Task OpenSelectionAsync() => List.SelectedItem switch
    {
        Playlist playlist => LoadAsync(() => spotify.PlaylistAsync(playlist.Id)),
        Track track => PlayTrackAsync(track),
        _ => Task.CompletedTask,
    };

    Task PlayTrackAsync(Track track)
    {
        var tracks = List.Items.OfType<Track>().SkipWhile(item => item != track)
            .Take(settings.Autoplay ? 50 : 1).ToArray();
        return StartPlaybackAsync(new { uris = tracks.Select(item => item.Uri).ToArray() }, tracks);
    }

    async Task StartPlaybackAsync(object context, IReadOnlyList<Track> tracks)
    {
        if (starting || connecting || libraryBusy) return;
        starting = true;
        playbackVersion++;
        SetOutputControlsEnabled();
        Status.Text = "Conectando el reproductor…";
        try
        {
            if (selectedOutput is null) PrepareLocalPlayer();
            var device = await spotify.PlayAsync(context, settings.LaunchSpotify, selectedOutput);
            if (closed) return;
            queue.Clear();
            foreach (var track in tracks) queue[track.Uri] = track;
            ShowTrack(tracks.FirstOrDefault());
            displayedUri = nowPlaying?.Uri;
            hasPlayback = true;
            Volume.IsEnabled = spotify.SupportsVolume;
            SetPlaying(true);
            Status.Text = $"Reproduciendo en {device}";
            if (selectedOutput is null && spotify.SupportsVolume)
                await RunCommandAsync(() => spotify.VolumeAsync((int)(Volume.Value * 100)));
            UpdatePlaybackTimer();
        }
        catch (Exception error) when (!closed) { Status.Text = error.Message; }
        catch when (closed) { }
        finally
        {
            starting = false;
            if (!spotify.UsesIntegratedPlayer) ReleaseLocalPlayer();
            if (!closed) SetOutputControlsEnabled();
        }
    }

    async void PlaySelection_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is Playlist playlist)
        {
            await StartPlaybackAsync(new { context_uri = playlist.Uri }, []);
            return;
        }
        if (List.SelectedItem is Track track) await PlayTrackAsync(track);
    }

    async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (!connecting && !starting && hasPlayback)
        {
            await RunCommandAsync(playing ? spotify.PauseAsync : spotify.ResumeAsync);
            PollPlayback();
        }
    }

    async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (hasPlayback && !starting && !connecting) await RunCommandAsync(spotify.NextAsync);
    }

    async void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (hasPlayback && !starting && !connecting) await RunCommandAsync(spotify.PreviousAsync);
    }

    void OpenTrack_Click(object sender, RoutedEventArgs e)
    {
        if (nowPlaying is { } track) Spotify.OpenUrl($"https://open.spotify.com/track/{Uri.EscapeDataString(track.Id)}");
    }

    void OpenSelectionInSpotify_Click(object sender, RoutedEventArgs e)
    {
        var path = List.SelectedItem switch
        {
            Playlist playlist => $"playlist/{Uri.EscapeDataString(playlist.Id)}",
            Track track => $"track/{Uri.EscapeDataString(track.Id)}",
            _ => null,
        };
        if (path is not null) Spotify.OpenUrl($"https://open.spotify.com/{path}");
    }

    void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating && hasPlayback)
        {
            scrubbedAt = DateTime.UtcNow;
            Cur.Text = FormatTime((int)(e.NewValue * 1000));
            seekDebounce.Stop();
            seekDebounce.Start();
        }
    }

    void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating && hasPlayback && spotify.SupportsVolume)
        {
            volumeDebounce.Stop();
            volumeDebounce.Start();
        }
    }

    void RenderAccount()
    {
        SpotifyName.Text = "Spotify Premium";
        SpotifyDetail.Text = !spotify.Enabled
            ? "Agrega tu Client ID a config.json junto a Sintonia.exe y vuelve a abrir la app."
            : spotify.SignedIn ? "Cuenta conectada." : "Inicia sesión en el navegador con tu cuenta Premium.";
        SpotifyAction.Content = spotify.SignedIn ? "Desconectar" : "Conectar";
        SpotifyAction.IsEnabled = spotify.Enabled && !connecting;
        SetOutputControlsEnabled();
    }

    async void SpotifyAction_Click(object sender, RoutedEventArgs e)
    {
        if (connecting || starting || libraryBusy || loadingDevices) return;
        connecting = true;
        SpotifyAction.IsEnabled = false;
        SetOutputControlsEnabled();
        string? error = null;
        try
        {
            if (spotify.SignedIn)
            {
                if (hasPlayback) await RunCommandAsync(spotify.PauseAsync);
                await spotify.SignOutAsync();
                ReleaseLocalPlayer();
                selectedOutput = null;
                PopulateOutputs([]);
                Volume.IsEnabled = true;
                timer.Stop();
                playbackVersion++;
                displayedUri = null;
                hasPlayback = false;
                queue.Clear();
                List.ItemsSource = null;
                ShowTrack(null);
                SetPlaying(false);
                updating = true;
                Seek.Value = 0;
                Cur.Text = Dur.Text = "0:00";
                updating = false;
                Status.Text = "Conecta tu cuenta Premium en Ajustes.";
            }
            else
            {
                SpotifyDetail.Text = "Completa el inicio de sesión en el navegador…";
                await spotify.GetTokenAsync(interactive: true);
                Status.Text = "Elige una playlist, abre tus guardadas o busca música.";
            }
        }
        catch (Exception failure) when (!closed) { error = failure.Message; }
        catch when (closed) { }
        finally
        {
            connecting = false;
            if (!closed)
            {
                RenderAccount();
                if (error is not null) SpotifyDetail.Text = error;
            }
        }
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        RenderAccount();
        Overlay.Visibility = Visibility.Visible;
        Dim.Opacity = Sheet.Opacity = 1;
        SheetScale.ScaleX = SheetScale.ScaleY = 1;
    }

    void CloseSettings_Click(object sender, RoutedEventArgs e) => Overlay.Visibility = Visibility.Collapsed;
    void Dim_Click(object sender, MouseButtonEventArgs e) => Overlay.Visibility = Visibility.Collapsed;

    void Setting_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string key } toggle) return;
        bool value = toggle.IsChecked == true;
        switch (key)
        {
            case "Autoplay": settings.Autoplay = value; break;
            case "Launch": settings.LaunchSpotify = value; break;
            case "Volume": settings.RememberVolume = value; break;
            case "Glow": settings.AmbientGlow = value; ApplyArtworkBackground(); break;
            case "LibrarySide": settings.LibraryOnRight = value; ApplyLayout(); break;
            case "CatMotion": settings.AnimateCat = value; ApplyCat(); break;
            case "GameMode": settings.GameMode = value; ApplyGameMode(); break;
        }
        settings.Save();
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
}
