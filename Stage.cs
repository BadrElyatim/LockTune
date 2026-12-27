using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace HeroPainter;

/// <summary>A person in a hat and long coat, drawn here so the previews need no art from the game. 100 units tall, standing on y = 100, centred on x = 0.</summary>
public static class Figure
{
    static Geometry G(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }
    static Color C(string s) => (Color)System.Windows.Media.ColorConverter.ConvertFromString(s)!;
    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    static readonly (Geometry Shape, Color Own)[] Parts =
    {
        (G("M-9.6,74 L-0.9,74 L-1.6,95.2 L-8.6,95.2 Z"), C("#3A3F49")), (G("M9.6,74 L0.9,74 L1.6,95.2 L8.6,95.2 Z"), C("#3A3F49")),
        (G("M-8.9,94.6 L-1.5,94.6 L-1.2,98.4 C-3.6,99.8 -9,100 -11.6,98.9 C-11.6,96.8 -10.4,95.4 -8.9,94.6 Z"), C("#241D1A")), (G("M8.9,94.6 L1.5,94.6 L1.2,98.4 C3.6,99.8 9,100 11.6,98.9 C11.6,96.8 10.4,95.4 8.9,94.6 Z"), C("#241D1A")),
        (G("M-17.6,52.5 C-20.3,52.4 -21.1,54.5 -20.9,57 C-20.7,59.4 -19.4,60.8 -17.9,60.6 C-16.1,60.4 -15.4,58.6 -15.5,56.4 Z"), C("#C2926F")), (G("M17.6,52.5 C20.3,52.4 21.1,54.5 20.9,57 C20.7,59.4 19.4,60.8 17.9,60.6 C16.1,60.4 15.4,58.6 15.5,56.4 Z"), C("#C2926F")),
        (G("M-15.2,25.2 C-19.4,28.2 -21.4,38 -22.1,54.6 L-15.3,55.2 C-14.6,48 -13.2,42.5 -11.4,37 Z"), C("#7E5F3D")), (G("M15.2,25.2 C19.4,28.2 21.4,38 22.1,54.6 L15.3,55.2 C14.6,48 13.2,42.5 11.4,37 Z"), C("#7E5F3D")),
        (G("M-5,18 L5,18 L6,30 L0,37 L-6,30 Z"), C("#E4DCCB")), (G("M-1.4,21.6 L1.4,21.6 L2.2,33 L0,36.4 L-2.2,33 Z"), C("#8A2F2A")),
        (G("M-5,20.6 C-9.6,22.2 -13.6,22.8 -15.9,25.8 C-15.4,33 -13.2,39.6 -11.2,46.4 C-12.4,56 -14.6,67.4 -15.4,79 C-10.4,80.8 -5,81.2 -0.9,80.8 L0.4,50 L-0.2,36.6 Z"), C("#94714A")),
        (G("M5,20.6 C9.6,22.2 13.6,22.8 15.9,25.8 C15.4,33 13.2,39.6 11.2,46.4 C12.4,56 14.6,67.4 15.4,79 C10.4,80.8 5,81.2 0.9,80.8 L-0.4,50 L-0.2,36.6 Z"), C("#94714A")),
        (G("M-11.3,45.6 L11.3,45.6 L11.5,49.8 L-11.5,49.8 Z"), C("#5B4128")), (G("M-2.4,44.9 L2.6,44.9 L2.6,50.4 L-2.4,50.4 Z"), C("#C9A24F")),
        (G("M-4.9,10.4 L4.9,10.4 C5.2,13 4.9,15.4 3.9,17.4 C2.9,19.4 1.4,20.8 0,20.8 C-1.4,20.8 -2.9,19.4 -3.9,17.4 C-4.9,15.4 -5.2,13 -4.9,10.4 Z"), C("#C99A76")),
        (G("M-4.6,15.8 L-9.4,20.9 L-7.6,28.6 L-0.4,37.4 L-2.6,25.4 Z"), C("#A98456")), (G("M4.6,15.8 L9.4,20.9 L7.6,28.6 L-0.4,37.4 L2.6,25.4 Z"), C("#A98456")),
        (G("M-14.4,10 C-9.4,7.4 9.4,7.4 14.4,10 C14.6,11.4 9.6,13 0,13 C-9.6,13 -14.6,11.4 -14.4,10 Z"), C("#3B3532")),
        (G("M-7.9,9.6 C-8.2,5.2 -7.2,1.4 -4,0.5 C-2.2,0 -1.2,1.5 0.2,1.5 C1.6,1.5 2.8,-0.1 4.6,0.6 C7.4,1.6 8.2,5.4 7.9,9.6 C3.6,10.9 -3.6,10.9 -7.9,9.6 Z"), C("#4A433F")),
        (G("M-8,6.4 C-3.6,7.8 3.6,7.8 8,6.4 L7.9,9.6 C3.6,10.9 -3.6,10.9 -7.9,9.6 Z"), C("#8A2F2A")),
    };
    static readonly Geometry All = Union();
    static Geometry Union()
    {
        Geometry g = Parts[0].Shape;
        foreach (var p in Parts.Skip(1)) g = Geometry.Combine(g, p.Shape, GeometryCombineMode.Union, null, 0.05, ToleranceType.Absolute);
        g.Freeze(); return g;
    }

    // Light comes from the lamp on the left. The lines are seams and folds.
    static readonly Geometry Folds = G("M-0.6,50 L-0.9,80.6 M-7.4,51 C-8.4,60 -9.8,70 -10.2,79.6 M7.6,51 C8.4,60 9.6,70 10.4,79.4 M-11.4,37 C-12.6,34 -13.4,31 -13.8,28.4 M11.4,37 C12.6,34 13.4,31 13.8,28.4 M-7.6,28.6 L-0.4,37.4 L7.6,28.6 M-0.4,37.4 L0,45.4");
    static readonly Geometry Face = G("M-5.1,11 L5.1,11 C5.2,13.2 4.8,14.4 4.5,15.6 C2.4,14.4 -2.4,14.4 -4.5,15.6 C-4.8,14.4 -5.2,13.2 -5.1,11 Z");
    static readonly Geometry Rim = G("M-14.4,10 C-12.2,8.7 -10,8.2 -7.9,8 C-8,4.4 -7,1.3 -4,0.5 M-15.9,25.8 C-19.8,29 -21.5,38.6 -22.1,54.6 M-11.2,46.4 C-12.4,56 -14.6,67.4 -15.4,79 M-9.4,82 L-8.6,95");
    static readonly LinearGradientBrush Light = MakeLight();
    static LinearGradientBrush MakeLight()
    {
        var b = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(-19, 22), EndPoint = new Point(19, 40) };
        foreach (var (a, white, at) in new[] { (0x52, true, 0.0), (0x1C, true, .3), (0x00, false, .5), (0x5E, false, .78), (0x86, false, 1.0) })
            b.GradientStops.Add(new GradientStop(white ? Color.FromArgb((byte)a, 255, 246, 226) : Color.FromArgb((byte)a, 8, 12, 20), at));
        b.Freeze(); return b;
    }

    /// <param name="paint">One colour for everything, or null for a hero as the game shows him.</param>
    /// <param name="flat">The KovaaK's look: no light, no shadow, no lines.</param>
    public static void Draw(DrawingContext d, double x, double feet, double unit, Color? paint, bool flat)
    {
        d.PushTransform(new TranslateTransform(x, feet - 100 * unit)); d.PushTransform(new ScaleTransform(unit, unit));
        if (paint is { } p) d.DrawGeometry(B(p), null, All); else foreach (var (g, own) in Parts) d.DrawGeometry(B(own), null, g);
        if (paint == null || !flat)
        {
            bool dark = paint is { } q && q.R * .3 + q.G * .59 + q.B * .11 < 46; // on a dark colour only light lines can be seen
            d.PushClip(All);
            d.DrawGeometry(Light, null, All);
            d.DrawGeometry(B(Color.FromArgb(0x78, 6, 9, 16)), null, Face);
            d.DrawGeometry(null, Line(dark ? Color.FromArgb(0x46, 255, 255, 255) : Color.FromArgb(0x6E, 8, 10, 16), .7), Folds);
            d.DrawGeometry(null, Line(Color.FromArgb(0x8C, 255, 232, 184), 1.5), Rim);
            d.Pop();
        }
        d.Pop(); d.Pop();
    }
    static Pen Line(Color c, double w) { var p = new Pen(B(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
}

/// <summary>A small street scene that shows what the settings do to the picture: hero colour, stretch, zoom, HUD and crosshair.</summary>
public sealed class Stage : FrameworkElement
{
    static DependencyProperty P<T>(string name, T start) => DependencyProperty.Register(name, typeof(T), typeof(Stage), new FrameworkPropertyMetadata(start, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty WideProperty = P("Wide", 1.0), HudWideProperty = P("HudWide", 1.0), ZoomProperty = P("Zoom", 16 / 9.0),
        PaintProperty = P<Color?>("Paint", null), FlatProperty = P("Flat", false), OthersProperty = P<IReadOnlyList<Color>?>("Others", null), CrossProperty = P<Reticle?>("Cross", null);
    /// <summary>How much wider the world is drawn: 1 = normal.</summary>
    public double Wide { get => (double)GetValue(WideProperty); set => SetValue(WideProperty, value); }
    public double HudWide { get => (double)GetValue(HudWideProperty); set => SetValue(HudWideProperty, value); }
    /// <summary>Deadlock's r_aspectratio: more than 1.78 shows more around you.</summary>
    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public Color? Paint { get => (Color?)GetValue(PaintProperty); set => SetValue(PaintProperty, value); }
    public bool Flat { get => (bool)GetValue(FlatProperty); set => SetValue(FlatProperty, value); }
    /// <summary>The colours of heroes that have their own: the two further away wear them.</summary>
    public IReadOnlyList<Color>? Others { get => (IReadOnlyList<Color>?)GetValue(OthersProperty); set => SetValue(OthersProperty, value); }
    public Reticle? Cross { get => (Reticle?)GetValue(CrossProperty); set => SetValue(CrossProperty, value); }

    const double W = 1920, H = 1080;
    protected override Size MeasureOverride(Size a) { double w = double.IsInfinity(a.Width) ? 384 : a.Width; return new Size(w, Math.Min(w * H / W, double.IsInfinity(a.Height) ? double.MaxValue : a.Height)); }

    static SolidColorBrush B(string c) { var b = new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(c)!); b.Freeze(); return b; }
    static Pen Pn(string c, double w) { var p = new Pen(B(c), w); p.Freeze(); return p; }
    static Brush Down(params (string C, double At)[] s)
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (c, at) in s) b.GradientStops.Add(new GradientStop((Color)System.Windows.Media.ColorConverter.ConvertFromString(c)!, at));
        b.Freeze(); return b;
    }
    static Brush Glow(string inner, string outer) { var b = new RadialGradientBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(inner)!, (Color)System.Windows.Media.ColorConverter.ConvertFromString(outer)!); b.Freeze(); return b; }

    static readonly Drawing Street = MakeStreet();
    static Drawing MakeStreet()
    {
        var g = new DrawingGroup(); using var d = g.Open();
        d.DrawRectangle(Down(("#1D2B38", 0), ("#3B5160", .42), ("#8A9A99", .82), ("#B3A98F", 1)), null, new Rect(-900, -500, 3720, 1130));
        // Far away: pale blocks with a water tower, lower in the middle so the hero stands against the light.
        var far = B("#5F737C");
        foreach (var (x, w, top) in new[] { (-860, 240, 250), (-600, 170, 330), (-410, 230, 210), (-160, 190, 300), (60, 170, 240), (250, 200, 330), (470, 140, 390), (630, 170, 455), (820, 120, 500), (960, 150, 485), (1130, 150, 430), (1300, 190, 350), (1510, 160, 270), (1690, 220, 330), (1930, 180, 230), (2130, 230, 310), (2380, 190, 250), (2590, 230, 330) })
            d.DrawRectangle(far, null, new Rect(x, top, w, 640 - top));
        d.DrawGeometry(far, null, Geometry.Parse("M690,455 L690,425 L684,425 L684,385 L712,364 L740,385 L740,425 L734,425 L734,455 Z M1376,350 L1376,318 L1370,318 L1370,276 L1400,252 L1430,276 L1430,318 L1424,318 L1424,350 Z"));
        // Near: dark fronts on both sides, some windows lit.
        var near = Down(("#16202A", 0), ("#26333D", 1)); var trim = B("#33424D"); var lit = B("#F0BE62"); var dim = B("#2F3E49"); var r = new Random(11);
        foreach (var (x, w, top) in new[] { (-900, 330, -40), (-570, 300, 90), (-270, 330, -120), (60, 250, 120), (1600, 260, 60), (1860, 320, -90), (2180, 300, 110), (2480, 340, -30) })
        {
            d.DrawRectangle(near, null, new Rect(x, top, w, 740 - top));
            d.DrawRectangle(trim, null, new Rect(x - 8, top - 10, w + 16, 20)); d.DrawRectangle(trim, null, new Rect(x, top + 34, w, 6));
            for (double y = top + 74; y < 560; y += 96) for (double c = x + 30; c < x + w - 50; c += 66) d.DrawRectangle(r.NextDouble() < .24 ? lit : dim, null, new Rect(c, y, 34, 56));
            d.DrawRectangle(dim, null, new Rect(x + 24, 620, w - 48, 96)); d.DrawRectangle(trim, null, new Rect(x + 12, 600, w - 24, 14));
        }
        // The street runs to the middle.
        d.DrawGeometry(Down(("#75858A", 0), ("#4A5A63", .3), ("#2C3942", 1)), null, Geometry.Parse("M-900,1560 L-900,700 L-60,700 L700,622 L1220,622 L1980,700 L2820,700 L2820,1560 Z"));
        d.DrawGeometry(B("#55666F"), null, Geometry.Parse("M-900,1130 L-900,735 L-60,735 L735,622 L770,622 L40,850 Z M2820,1130 L2820,735 L1980,735 L1185,622 L1150,622 L1880,850 Z"));
        d.DrawGeometry(null, Pn("#8FA0A4", 5), Geometry.Parse("M-900,1130 L40,850 L770,622 M2820,1130 L1880,850 L1150,622"));
        foreach (var (x1, x2, x3, x4) in new[] { (420, 540, 330, 180), (640, 760, 640, 490), (860, 980, 940, 790), (1080, 1200, 1250, 1100), (1300, 1420, 1560, 1410) })
            d.DrawGeometry(B("#38E8E2D4"), null, Geometry.Parse($"M{x1},945 L{x2},945 L{x3},1040 L{x4},1040 Z"));
        // The lamp and its light.
        d.DrawEllipse(Glow("#66FFC766", "#00FFC766"), null, new Point(560, 850), 560, 110);
        d.DrawRectangle(B("#10171D"), null, new Rect(505, 330, 14, 520)); d.DrawRectangle(B("#10171D"), null, new Rect(492, 800, 40, 52)); d.DrawRectangle(B("#10171D"), null, new Rect(488, 322, 48, 12));
        d.DrawEllipse(Glow("#8CFFCB70", "#00FFCB70"), null, new Point(512, 290), 330, 330);
        d.DrawEllipse(B("#FFE9B8"), null, new Point(512, 290), 30, 34);
        // A zipline over the street.
        d.DrawGeometry(null, Pn("#6EF2B84B", 5), Geometry.Parse("M-900,40 Q960,470 2820,20"));
        d.Close(); g.Freeze(); return g;
    }

    protected override void OnRender(DrawingContext d)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 1 || h < 1) return;
        double s = Math.Max(w / W, h / H), z = 16 / 9.0 / Math.Clamp(Zoom, .5, 4);
        d.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 8, 8));
        d.PushTransform(new TranslateTransform((w - W * s) / 2, (h - H * s) / 2)); d.PushTransform(new ScaleTransform(s, s));
        d.DrawRectangle(B("#2C3942"), null, new Rect(0, 0, W, H));
        d.PushTransform(new ScaleTransform(Wide * z, z, W / 2, H / 2));
        d.DrawDrawing(Street);
        foreach (var (x, feet, unit, i) in new[] { (742.0, 668.0, 1.05, 1), (1212.0, 716.0, 1.95, 0), (960.0, 930.0, 6.0, 9) })
        {
            d.DrawEllipse(Glow("#96060A10", "#00060A10"), null, new Point(x + unit * 5, feet - unit), unit * 30, unit * 5);
            Figure.Draw(d, x, feet, unit, Others?.Count > i ? Others[i] : Paint, Flat);
        }
        d.Pop();
        Hud(d);
        d.Pop(); d.Pop();
        if (Cross is { } c) { d.PushTransform(new TranslateTransform(Math.Round(w / 2), Math.Round(h / 2))); DrawCrosshair(d, c, 1); d.Pop(); }
        d.DrawRoundedRectangle(null, Pn("#40F3EDE1", 1), new Rect(.5, .5, w - 1, h - 1), 7.5, 7.5);
        d.Pop();
    }

    /// <summary>Only stand-ins for the map, the health bar, the abilities and the teams. A HUD that isn't corrected gets as wide as the world.</summary>
    void Hud(DrawingContext d)
    {
        double k = HudWide, w = W / k; d.PushTransform(new ScaleTransform(k, 1));
        Brush back = B("#C8141B21"), cream = B("#F3EDE1"), amber = B("#F2B84B"), blue = B("#6FA8F5"), soul = B("#67D4A4"); var ring = Pn("#F3EDE1", 5);
        var m = new Point(w - 190, H - 190);
        d.DrawEllipse(back, ring, m, 135, 135);
        d.DrawGeometry(null, Pn("#F2B84B", 7), Geometry.Parse(FormattableString.Invariant($"M{m.X},{m.Y - 105} C{m.X - 90},{m.Y - 40} {m.X - 90},{m.Y + 40} {m.X},{m.Y + 105} M{m.X},{m.Y - 105} L{m.X},{m.Y + 105} M{m.X},{m.Y - 105} C{m.X + 90},{m.Y - 40} {m.X + 90},{m.Y + 40} {m.X},{m.Y + 105}")));
        d.DrawEllipse(cream, null, new Point(m.X - 30, m.Y + 48), 13, 13); d.DrawEllipse(blue, null, new Point(m.X + 40, m.Y - 34), 13, 13);
        d.DrawEllipse(back, ring, new Point(128, H - 128), 68, 68); d.DrawEllipse(cream, null, new Point(128, H - 128), 34, 34);
        d.DrawRoundedRectangle(back, null, new Rect(214, H - 160, 380, 34), 6, 6); d.DrawRoundedRectangle(cream, null, new Rect(214, H - 160, 300, 34), 6, 6);
        d.DrawRoundedRectangle(soul, null, new Rect(214, H - 112, 170, 20), 6, 6);
        for (int i = 0; i < 4; i++) d.DrawEllipse(back, ring, new Point(w / 2 - 165 + i * 110, H - 96), 42, 42);
        for (int i = 0; i < 6; i++) { d.DrawRoundedRectangle(amber, null, new Rect(w / 2 - 110 - i * 66, 26, 54, 54), 6, 6); d.DrawRoundedRectangle(blue, null, new Rect(w / 2 + 56 + i * 66, 26, 54, 54), 6, 6); }
        d.Pop();
    }

    /// <summary>Draws a crosshair around 0,0 the way Deadlock does, <paramref name="z"/> times its real size.</summary>
    public static void DrawCrosshair(DrawingContext d, Reticle c, double z)
    {
        Brush fill = new SolidColorBrush(Color.FromRgb(c.Fill.R, c.Fill.G, c.Fill.B)), edge = new SolidColorBrush(Color.FromRgb(c.Border.R, c.Border.G, c.Border.B));
        if (c.Kind != "dot")
            for (int pass = c.LineBorder > 0 ? 0 : 1; pass < 2; pass++)
                for (int a = 0; a < 4; a++)
                {
                    double b = pass == 0 ? c.LineBorder : 0, along = a % 2 == 0 ? c.Gap - b : -c.Gap - c.Height - b, across = -c.Width / 2.0 - b, l = c.Height + 2 * b, t = c.Width + 2 * b;
                    d.DrawRectangle(pass == 0 ? edge : fill, null, a < 2 ? new Rect(along * z, across * z, l * z, t * z) : new Rect(across * z, along * z, t * z, l * z));
                }
        if (c.DotSize <= 0) return;
        double r = c.DotSize / 2.0;
        if (c.DotBorder > 0) d.DrawEllipse(edge, null, new Point(), (r + c.DotBorder) * z, (r + c.DotBorder) * z);
        d.DrawEllipse(fill, null, new Point(), r * z, r * z);
    }
}
