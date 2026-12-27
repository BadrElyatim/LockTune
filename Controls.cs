using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace HeroPainter;

/// <summary>Small extras the styles use: an icon for a button, a hint for a text box, a second line, and the lamp that shows whether something is in the game.</summary>
public static class Ui
{
    static DependencyProperty P<T>(string name, T start) => DependencyProperty.RegisterAttached(name, typeof(T), typeof(Ui), new FrameworkPropertyMetadata(start));
    public static readonly DependencyProperty IconProperty = P("Icon", ""), HintProperty = P("Hint", ""), MoreProperty = P("More", ""), LampProperty = P("Lamp", Lamp.Off);
    public static string GetIcon(DependencyObject o) => (string)o.GetValue(IconProperty); public static void SetIcon(DependencyObject o, string v) => o.SetValue(IconProperty, v);
    public static string GetHint(DependencyObject o) => (string)o.GetValue(HintProperty); public static void SetHint(DependencyObject o, string v) => o.SetValue(HintProperty, v);
    public static string GetMore(DependencyObject o) => (string)o.GetValue(MoreProperty); public static void SetMore(DependencyObject o, string v) => o.SetValue(MoreProperty, v);
    public static Lamp GetLamp(DependencyObject o) => (Lamp)o.GetValue(LampProperty); public static void SetLamp(DependencyObject o, Lamp v) => o.SetValue(LampProperty, v);

    /// <summary>Small movements, or none for people who turned animations off in Windows.</summary>
    public static Duration Fast => new(TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 130 : 0));
}

public enum Lamp { Off, On, Changed }

/// <summary>The sliding part of a switch.</summary>
public sealed class Pill : FrameworkElement
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.Register("On", typeof(bool?), typeof(Pill), new FrameworkPropertyMetadata(false, (o, e) => ((Pill)o).Move())),
        AtProperty = DependencyProperty.Register("At", typeof(double), typeof(Pill), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool? On { get => (bool?)GetValue(OnProperty); set => SetValue(OnProperty, value); }
    public double At { get => (double)GetValue(AtProperty); set => SetValue(AtProperty, value); }
    public Pill() { Width = 40; Height = 22; }

    void Move()
    {
        double to = On == true ? 1 : 0;
        BeginAnimation(AtProperty, IsLoaded && Ui.Fast.TimeSpan > TimeSpan.Zero ? new DoubleAnimation(to, Ui.Fast) { EasingFunction = new QuadraticEase() } : null);
        At = to;
    }

    protected override void OnRender(DrawingContext d)
    {
        Color off = Color.FromRgb(0x3A, 0x42, 0x4D), on = ((SolidColorBrush)FindResource("Accent")).Color, dot = Color.FromRgb(0xF1, 0xEC, 0xE2), dark = Color.FromRgb(0x17, 0x13, 0x0A);
        Color Mix(Color a, Color b) => Color.FromRgb((byte)(a.R + (b.R - a.R) * At), (byte)(a.G + (b.G - a.G) * At), (byte)(a.B + (b.B - a.B) * At));
        d.DrawRoundedRectangle(new SolidColorBrush(Mix(off, on)), null, new Rect(0, 0, 40, 22), 11, 11);
        d.DrawEllipse(new SolidColorBrush(Mix(dot, dark)), null, new Point(11 + 18 * At, 11), 7.5, 7.5);
    }
}

/// <summary>Hue, saturation and brightness, the way people think about colours.</summary>
public static class Hsv
{
    public static Rgb To(double h, double s, double v)
    {
        double F(int n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return new((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }
    public static (double H, double S, double V) From(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        double h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max);
    }
}

/// <summary>A ring with every hue. Drag it, or use the arrow keys.</summary>
public sealed class HueRing : RangeBase
{
    const double Thick = 20;
    static readonly BitmapSource Wheel = MakeWheel(512);
    public HueRing() { Maximum = 360; SmallChange = 2; LargeChange = 15; Focusable = true; Cursor = System.Windows.Input.Cursors.Hand; }
    protected override AutomationPeer OnCreateAutomationPeer() => new RangeBaseAutomationPeer(this);
    protected override void OnValueChanged(double a, double b) { base.OnValueChanged(a, b); InvalidateVisual(); }

    static BitmapSource MakeWheel(int n)
    {
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var c = Hsv.To((Math.Atan2(y + .5 - n / 2.0, x + .5 - n / 2.0) * 180 / Math.PI + 450) % 360, 1, 1); int i = (y * n + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (c.B, c.G, c.R, 255);
            }
        var b = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4); b.Freeze(); return b;
    }

    protected override void OnRender(DrawingContext d)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2; if (r < Thick) return;
        var mid = new Point(ActualWidth / 2, ActualHeight / 2); double m = r - Thick / 2 - 2;
        d.DrawEllipse(Brushes.Transparent, null, mid, r, r); // the whole circle can be clicked near its edge
        d.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(mid, m + Thick / 2, m + Thick / 2), new EllipseGeometry(mid, m - Thick / 2, m - Thick / 2)));
        d.DrawImage(Wheel, new Rect(mid.X - r, mid.Y - r, 2 * r, 2 * r)); d.Pop();
        double a = (Value - 90) * Math.PI / 180; var c = Hsv.To(Value % 360, 1, 1); var at = new Point(mid.X + m * Math.Cos(a), mid.Y + m * Math.Sin(a));
        d.DrawEllipse(new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)), new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 6), at, 10, 10);
        d.DrawEllipse(null, new Pen(Brushes.White, 3), at, 10, 10);
    }

    void Follow(MouseEventArgs e) { var p = e.GetPosition(this); Value = (Math.Atan2(p.Y - ActualHeight / 2, p.X - ActualWidth / 2) * 180 / Math.PI + 450) % 360; }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this) - new Point(ActualWidth / 2, ActualHeight / 2);
        if (p.Length < Math.Min(ActualWidth, ActualHeight) / 2 - Thick - 14) return; // the middle shows the hero
        Focus(); CaptureMouse(); Follow(e); e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Follow(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = e.Key switch { Key.Right or Key.Up => SmallChange, Key.Left or Key.Down => -SmallChange, Key.PageUp => LargeChange, Key.PageDown => -LargeChange, _ => 0 };
        if (step == 0) return;
        Value = (Value + step + 360) % 360; e.Handled = true;
    }
}

/// <summary>One hero standing in a round window, painted with the chosen colour.</summary>
public sealed class Dressing : FrameworkElement
{
    static DependencyProperty P<T>(string name, T start) => DependencyProperty.Register(name, typeof(T), typeof(Dressing), new FrameworkPropertyMetadata(start, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PaintProperty = P<Color?>("Paint", null), FlatProperty = P("Flat", false);
    public Color? Paint { get => (Color?)GetValue(PaintProperty); set => SetValue(PaintProperty, value); }
    public bool Flat { get => (bool)GetValue(FlatProperty); set => SetValue(FlatProperty, value); }
    static readonly Brush Wall = new LinearGradientBrush(Color.FromRgb(0x3E, 0x51, 0x5D), Color.FromRgb(0x83, 0x93, 0x95), 90), Floor = new SolidColorBrush(Color.FromRgb(0x56, 0x66, 0x6E)), Shade = new RadialGradientBrush(Color.FromArgb(0xA0, 6, 10, 16), Color.FromArgb(0, 6, 10, 16));
    static Dressing() { Wall.Freeze(); Floor.Freeze(); Shade.Freeze(); }

    protected override void OnRender(DrawingContext d)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2, feet = 1.74 * r; if (r < 4) return;
        d.PushClip(new EllipseGeometry(new Point(r, r), r, r));
        d.DrawRectangle(Wall, null, new Rect(0, 0, 2 * r, 2 * r)); d.DrawRectangle(Floor, null, new Rect(0, feet - .16 * r, 2 * r, r));
        d.DrawEllipse(Shade, null, new Point(1.06 * r, feet - .01 * r), .5 * r, .09 * r);
        Figure.Draw(d, r, feet, .0152 * r, Paint, Flat);
        d.Pop();
    }
}

/// <summary>A crosshair the way Deadlock draws it, four times as big.</summary>
public sealed class CrossView : FrameworkElement
{
    public static readonly DependencyProperty CrossProperty = DependencyProperty.Register("Cross", typeof(Reticle), typeof(CrossView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Reticle? Cross { get => (Reticle?)GetValue(CrossProperty); set => SetValue(CrossProperty, value); }
    static readonly Brush Wall = new LinearGradientBrush(Color.FromRgb(0x3E, 0x51, 0x5D), Color.FromRgb(0x83, 0x93, 0x95), 90);
    static CrossView() => Wall.Freeze();

    protected override void OnRender(DrawingContext d)
    {
        var r = new Rect(0, 0, ActualWidth, ActualHeight); d.DrawRoundedRectangle(Wall, null, r, 6, 6);
        if (Cross == null) return;
        d.PushClip(new RectangleGeometry(r, 6, 6)); d.PushTransform(new TranslateTransform(Math.Round(r.Width / 2), Math.Round(r.Height / 2)));
        Stage.DrawCrosshair(d, Cross, 4);
        d.Pop(); d.Pop();
    }
}
