using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace GlassPlayer;

public partial class MainWindow
{
    SpotifyDevice? selectedOutput;
    bool loadingDevices;

    bool CanRefreshPlayback => hasPlayback && !closed && WindowState != WindowState.Minimized;

    void UpdatePlaybackTimer()
    {
        timer.Interval = TimeSpan.FromMilliseconds(settings.GameMode ? (IsActive ? 1000 : 3000) : 500);
        if (CanRefreshPlayback) timer.Start();
        else timer.Stop();
    }

    void ApplyBackdrop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int backdrop = settings.GameMode ? 1 : 3;
        DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int));
    }

    void ApplyWindowTint()
    {
        var palette = Palettes[settings.Theme];
        var tint = Argb(palette.Window);
        if (settings.GameMode)
        {
            tint = tint.A == 0 ? Argb(palette.Panel) : tint;
            tint.A = 255;
        }
        Resources["WindowTint"] = new SolidColorBrush(tint);
    }

    void ApplyGameMode()
    {
        var glowVisibility = settings.GameMode ? Visibility.Collapsed : Visibility.Visible;
        TopGlow.Visibility = BottomGlow.Visibility = glowVisibility;
        foreach (var panel in new[] { LibraryPanel, PlayerPanel, Sheet, CoverArt })
        {
            if (settings.GameMode) panel.Effect = null;
            else panel.ClearValue(EffectProperty);
        }
        ApplyWindowTint();
        ApplyBackdrop(new WindowInteropHelper(this).Handle);
        ApplyArtworkBackground();
        ApplyCat();
        UpdatePlaybackTimer();
    }

    void PrepareLocalPlayer() => spotify.Web ??= new WebPlayer(WebHost, spotify);

    void ReleaseLocalPlayer()
    {
        spotify.Web?.Dispose();
        spotify.Web = null;
    }

    void PopulateOutputs(IReadOnlyList<SpotifyDevice> devices)
    {
        OutputChoice.Items.Clear();
        var local = new ComboBoxItem { Content = "Esta PC (integrado)" };
        OutputChoice.Items.Add(local);
        ComboBoxItem? current = selectedOutput is null ? local : null;

        foreach (var device in devices)
        {
            var item = new ComboBoxItem { Content = device.Name, Tag = device };
            OutputChoice.Items.Add(item);
            if (device.Id == selectedOutput?.Id) current = item;
        }
        if (current is null && selectedOutput is { } external)
        {
            current = new ComboBoxItem { Content = $"{external.Name} (no disponible)", Tag = external };
            OutputChoice.Items.Add(current);
        }
        OutputChoice.SelectedItem = current ?? local;
        ShowOutputNotice();
    }

    void ShowOutputNotice()
    {
        OutputNotice.Text = selectedOutput is { } external
            ? $"Salida seleccionada: {external.Name}. Sintonía enviará allí el audio mediante Spotify Connect."
            : "Salida seleccionada: esta PC. Para enviar el audio a un teléfono o altavoz, abre Spotify allí y pulsa Actualizar.";
    }

    void SetOutputControlsEnabled()
    {
        bool enabled = spotify.SignedIn && !connecting && !loadingDevices && !starting;
        RefreshDevices.IsEnabled = ApplyOutput.IsEnabled = OutputChoice.IsEnabled = enabled;
    }

    async void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        if (loadingDevices || connecting || starting) return;
        loadingDevices = true;
        SetOutputControlsEnabled();
        OutputNotice.Text = "Buscando dispositivos de Spotify Connect…";
        try
        {
            var devices = await spotify.AvailableDevicesAsync();
            if (closed) return;
            PopulateOutputs(devices);
            if (devices.Count == 0) OutputNotice.Text = "Abre Spotify en otro dispositivo y pulsa Actualizar para buscarlo.";
        }
        catch (Exception error) when (!closed) { OutputNotice.Text = error.Message; }
        catch when (closed) { }
        finally
        {
            loadingDevices = false;
            if (!closed) SetOutputControlsEnabled();
        }
    }

    async void ApplyOutput_Click(object sender, RoutedEventArgs e)
    {
        if (loadingDevices || connecting || starting || OutputChoice.SelectedItem is not ComboBoxItem item) return;
        var nextOutput = item.Tag as SpotifyDevice;
        if (nextOutput?.Id == selectedOutput?.Id && (!hasPlayback || nextOutput is not null || spotify.UsesIntegratedPlayer))
        {
            if (nextOutput is not null) selectedOutput = nextOutput;
            ShowOutputNotice();
            return;
        }

        starting = true;
        playbackVersion++;
        seekDebounce.Stop();
        volumeDebounce.Stop();
        SetOutputControlsEnabled();
        try
        {
            if (hasPlayback)
            {
                OutputNotice.Text = "Cambiando la salida de audio…";
                if (nextOutput is null) PrepareLocalPlayer();
                await spotify.TransferAsync(nextOutput, playing);
            }
            if (closed) return;

            selectedOutput = nextOutput;
            if (selectedOutput is not null) ReleaseLocalPlayer();
            Volume.IsEnabled = hasPlayback ? spotify.SupportsVolume : nextOutput?.SupportsVolume ?? true;
            if (nextOutput?.Volume is int level)
            {
                updating = true;
                Volume.Value = level / 100.0;
                updating = false;
            }
            lastPoll = DateTime.MinValue;
            ShowOutputNotice();
            if (hasPlayback) Status.Text = $"Salida de audio: {selectedOutput?.Name ?? "Sintonía"}";
        }
        catch (Exception error) when (!closed) { OutputNotice.Text = error.Message; }
        catch when (closed) { }
        finally
        {
            starting = false;
            if (!spotify.UsesIntegratedPlayer) ReleaseLocalPlayer();
            if (!closed) SetOutputControlsEnabled();
        }
    }
}
