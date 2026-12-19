using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassPlayer;

public partial class MainWindow
{
    const string OriginalTheme = "original";

    sealed record Palette(uint Window, uint Panel, uint TopGlow, uint BottomGlow, uint Accent);

    static readonly Dictionary<string, Palette> Palettes = new(StringComparer.Ordinal)
    {
        [OriginalTheme] = new(0x00000000, 0xF01E1E28, 0xA05E5CE6, 0x99FF375F, 0xFFB4A5FF),
        ["grafito"] = new(0xEB181B20, 0xF022252C, 0x785E6675, 0x755C6A7D, 0xFFC5CBD8),
        ["oceano"] = new(0xE40D202B, 0xF0142936, 0xAA2377A4, 0x90149082, 0xFF70DAFD),
        ["ciruela"] = new(0xE4231729, 0xF02B1B35, 0xA385469A, 0x905E354F, 0xFFF4A7D2),
        ["sakura"] = new(0xE428182C, 0xF0312236, 0xAAB461A0, 0x896D64AC, 0xFFFFBBD5),
        ["matcha"] = new(0xE4192222, 0xF0202C2C, 0xA66A9979, 0x89567985, 0xFFCBEBAD),
    };

    void InitializeAppearance()
    {
        if (settings.Theme is null || !Palettes.ContainsKey(settings.Theme)) settings.Theme = OriginalTheme;
        if (!TryAccentColor(settings.AccentColor, out _)) settings.AccentColor = null;
        if (settings.Cat is not ("miga" or "nori" or "off")) settings.Cat = "miga";

        SyncAppearanceControls();
        ApplyTheme();
        ApplyLayout();
        ApplyCat();
    }

    void SyncAppearanceControls()
    {
        ThemeChoice.SelectedItem = ThemeChoice.Items.OfType<ComboBoxItem>().First(item => Equals(item.Tag, settings.Theme));
        LibrarySideToggle.IsChecked = settings.LibraryOnRight;
        GlowToggle.IsChecked = settings.AmbientGlow;
        CatChoice.SelectedItem = CatChoice.Items.OfType<ComboBoxItem>().First(item => Equals(item.Tag, settings.Cat));
        CatMotionToggle.IsChecked = settings.AnimateCat;
    }

    void ApplyTheme()
    {
        var palette = Palettes[settings.Theme];
        ApplyWindowTint();
        Resources["SettingsSurface"] = new SolidColorBrush(Argb(palette.Panel));
        TopGlow.Fill = RadialGlow(Argb(palette.TopGlow));
        BottomGlow.Fill = RadialGlow(Argb(palette.BottomGlow));
        ApplyAccent();
    }

    void ApplyAccent()
    {
        if (!TryAccentColor(settings.AccentColor, out var accent)) accent = Argb(Palettes[settings.Theme].Accent);

        Resources["AccentBrush"] = new SolidColorBrush(accent);
        Resources["AccentSelection"] = new SolidColorBrush(Color.FromArgb(76, accent.R, accent.G, accent.B));
        Resources["AccentForeground"] = RelativeLuminance(accent) > .179 ? Brushes.Black : Brushes.White;
        AccentInput.Text = Hex(accent);
        AccentError.Visibility = Visibility.Collapsed;
    }

    void ApplyLayout()
    {
        var dockWidth = new GridLength(350);
        var playerWidth = new GridLength(1, GridUnitType.Star);
        LeftColumn.Width = settings.LibraryOnRight ? playerWidth : dockWidth;
        RightColumn.Width = settings.LibraryOnRight ? dockWidth : playerWidth;
        Grid.SetColumn(LibraryPanel, settings.LibraryOnRight ? 2 : 0);
        Grid.SetColumn(PlayerPanel, settings.LibraryOnRight ? 0 : 2);
    }

    void ApplyArtworkBackground()
    {
        bool showArtwork = settings.AmbientGlow && !settings.GameMode;
        Glow.Source = showArtwork ? ArtBrush.ImageSource : null;
        Glow.Opacity = showArtwork ? .6 : 0;
        Glow.Visibility = showArtwork ? Visibility.Visible : Visibility.Collapsed;
    }

    void ApplyCat()
    {
        bool showCat = settings.Cat != "off";
        PlayerCat.Visibility = showCat ? Visibility.Visible : Visibility.Collapsed;
        CatMotionToggle.IsEnabled = showCat && !settings.GameMode;
        PlayerCat.SetOptions(settings.Cat == "nori", settings.AnimateCat && !settings.GameMode);
    }

    void ThemeChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: string theme } } || theme == settings.Theme) return;
        settings.Theme = theme;
        ApplyTheme();
        settings.Save();
    }

    void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex }) SetAccent(hex);
    }

    void CatChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: string cat } } || cat == settings.Cat) return;
        settings.Cat = cat;
        ApplyCat();
        settings.Save();
    }

    void ThemeAccent_Click(object sender, RoutedEventArgs e) => SetAccent(null);

    void ApplyAccent_Click(object sender, RoutedEventArgs e) => SetAccent(AccentInput.Text);

    void AccentInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SetAccent(AccentInput.Text);
    }

    void SetAccent(string? hex)
    {
        if (hex is not null && !TryAccentColor(hex, out _))
        {
            AccentError.Visibility = Visibility.Visible;
            return;
        }

        settings.AccentColor = hex?.Trim().TrimStart('#').ToUpperInvariant();
        ApplyAccent();
        settings.Save();
    }

    void ResetAppearance_Click(object sender, RoutedEventArgs e)
    {
        settings.Theme = OriginalTheme;
        settings.AccentColor = null;
        settings.LibraryOnRight = false;
        settings.AmbientGlow = false;
        settings.Cat = "miga";
        settings.AnimateCat = true;
        SyncAppearanceControls();
        ApplyTheme();
        ApplyLayout();
        ApplyArtworkBackground();
        ApplyCat();
        settings.Save();
    }

    static bool TryAccentColor(string? hex, out Color color)
    {
        color = default;
        if (hex is null) return false;

        var rgb = hex.AsSpan().Trim();
        if (rgb.Length == 7 && rgb[0] == '#') rgb = rgb[1..];
        if (rgb.Length != 6 || !uint.TryParse(rgb, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
            return false;

        color = Argb(0xFF000000 | value);
        return true;
    }

    static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    static Color Argb(uint value) => Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    static RadialGradientBrush RadialGlow(Color color) => new(color, Color.FromArgb(0, color.R, color.G, color.B));

    static double RelativeLuminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }

        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }
}
