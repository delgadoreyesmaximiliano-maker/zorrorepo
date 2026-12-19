using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassPlayer;

public partial class CatCompanion : UserControl
{
    readonly DispatcherTimer blinkTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(6) };
    Window? host;
    bool animate = true;

    public CatCompanion()
    {
        InitializeComponent();
        blinkTimer.Tick += (_, _) => Blink();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    public void SetOptions(bool darkCat, bool motion)
    {
        CatName.Text = darkCat ? "Nori" : "Miga";
        var label = $"Acariciar a {CatName.Text}";
        CatButton.ToolTip = label;
        AutomationProperties.SetName(CatButton, label);

        Resources["Coat"] = darkCat ? Brush(0x7D748E) : Brush(0xFFDEAE);
        Resources["Chest"] = darkCat ? Brush(0xEDE1F8) : Brush(0xFFF3D9);
        Resources["Markings"] = darkCat ? Brush(0x9D92B2) : Brush(0xE8A481);
        Resources["Ink"] = darkCat ? Brush(0x31283C) : Brush(0x432C3B);
        Resources["Cheek"] = darkCat ? Brush(0xE9A1BE) : Brush(0xEF9CA9);
        Resources["Iris"] = darkCat ? Brush(0x452C46) : Brush(0x72503B);
        animate = motion;
        UpdateMotion();
    }

    static SolidColorBrush Brush(uint rgb) => new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    bool CanAnimate => animate && SystemParameters.ClientAreaAnimation && IsVisible && host?.IsActive == true;

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        host = Window.GetWindow(this);
        if (host is not null)
        {
            host.Activated += HostActivityChanged;
            host.Deactivated += HostActivityChanged;
        }
        UpdateMotion();
    }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (host is not null)
        {
            host.Activated -= HostActivityChanged;
            host.Deactivated -= HostActivityChanged;
        }
        host = null;
        UpdateMotion();
    }

    void HostActivityChanged(object? sender, EventArgs e) => UpdateMotion();

    void UpdateMotion()
    {
        if (CanAnimate)
        {
            blinkTimer.Start();
            return;
        }

        blinkTimer.Stop();
        Eyes.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Hop.BeginAnimation(TranslateTransform.YProperty, null);
        HeartLift.BeginAnimation(TranslateTransform.YProperty, null);
        Heart.BeginAnimation(OpacityProperty, null);
    }

    void Blink()
    {
        if (!CanAnimate)
        {
            UpdateMotion();
            return;
        }
        Eyes.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, .16, TimeSpan.FromMilliseconds(110))
        {
            AutoReverse = true,
            FillBehavior = FillBehavior.Stop,
        });
    }

    void Pet_Click(object sender, RoutedEventArgs e)
    {
        var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, At(0)));
        if (CanAnimate)
        {
            Blink();
            Hop.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -6, TimeSpan.FromMilliseconds(140))
            {
                AutoReverse = true,
                FillBehavior = FillBehavior.Stop,
            });
            HeartLift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -10, TimeSpan.FromMilliseconds(840))
            {
                FillBehavior = FillBehavior.Stop,
            });
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, At(480)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, At(840)));
        }
        else
        {
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, At(740)));
        }
        Heart.BeginAnimation(OpacityProperty, fade);
    }

    static KeyTime At(int milliseconds) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds));
}
