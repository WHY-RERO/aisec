using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace AiSec;

internal static class Motion
{
    private static bool paused;
    public static event Action Changed;
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    public static bool Paused
    {
        get => paused;
        set { if (paused == value) return; paused = value; Changed?.Invoke(); }
    }

    public static Action Loop(FrameworkElement owner, Storyboard story, Func<bool> active = null)
    {
        var begun = false;
        void Update()
        {
            var run = Enabled && !Paused && owner.IsLoaded && owner.IsVisible && (active?.Invoke() ?? true);
            if (run && !begun) { story.Begin(owner, true); begun = true; }
            else if (run) story.Resume(owner);
            else if (begun) story.Pause(owner);
        }
        owner.IsVisibleChanged += (_, _) => Update();
        owner.Loaded += (_, _) =>
        {
            Changed += Update;
            Update();
        };
        owner.Unloaded += (_, _) =>
        {
            Changed -= Update;
            if (begun) story.Remove(owner);
            begun = false;
        };
        return Update;
    }

    public static Storyboard Forever(params Timeline[] parts)
    {
        var story = new Storyboard();
        foreach (var part in parts) { part.RepeatBehavior = RepeatBehavior.Forever; story.Children.Add(part); }
        return story;
    }

    public static PropertyPath Transform(DependencyProperty property) => new("(0).(1)", UIElement.RenderTransformProperty, property);

    public static DoubleAnimation Drift(UIElement target, DependencyProperty property, double to, double seconds, double from = 0) =>
        Drift(target, new PropertyPath(property), to, seconds, from);

    public static DoubleAnimation Drift(UIElement target, PropertyPath path, double to, double seconds, double from = 0)
    {
        var animation = new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds))
            { AutoReverse = true, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, path);
        return animation;
    }

    public static void Enter(UIElement element, int delayMs = 0, double lift = 14)
    {
        if (!Enabled) return;
        var shift = new TranslateTransform(0, lift);
        element.RenderTransform = shift;
        element.Opacity = 0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(420);
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(lift, 0, duration) { BeginTime = begin, EasingFunction = ease });
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { BeginTime = begin, EasingFunction = ease });
    }

    public static void Stagger(Panel panel, int stepMs = 55)
    {
        var i = 0;
        foreach (UIElement child in panel.Children) Enter(child, i++ * stepMs);
    }
}

internal sealed class Aurora : Grid
{
    public Aurora()
    {
        Background = new SolidColorBrush(Theme.Navy);
        ClipToBounds = true;
        IsHitTestVisible = false;
        var story = Motion.Forever();
        void Blob(Color color, double size, HorizontalAlignment h, VerticalAlignment v, double dx, double dy, double seconds)
        {
            var brush = new RadialGradientBrush(Color.FromArgb(110, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B));
            brush.Freeze();
            var move = new TranslateTransform();
            var blob = new Ellipse { Width = size, Height = size, Fill = brush, HorizontalAlignment = h, VerticalAlignment = v,
                Margin = new Thickness(-size / 3), RenderTransform = move, CacheMode = new BitmapCache() };
            Children.Add(blob);
            foreach (var drift in new[] { Motion.Drift(blob, Motion.Transform(TranslateTransform.XProperty), dx, seconds),
                                          Motion.Drift(blob, Motion.Transform(TranslateTransform.YProperty), dy, seconds * 1.3) })
            { drift.RepeatBehavior = RepeatBehavior.Forever; story.Children.Add(drift); }
        }
        Blob(Theme.Blue, 760, HorizontalAlignment.Left, VerticalAlignment.Top, 220, 140, 14);
        Blob(Theme.Cyan, 620, HorizontalAlignment.Right, VerticalAlignment.Bottom, -200, -120, 17);
        Blob(Color.FromRgb(0x7C, 0x3A, 0xED), 520, HorizontalAlignment.Right, VerticalAlignment.Top, -160, 180, 21);

        var dot = new GeometryDrawing(Theme.Tint(Colors.White, 0x12), null, new EllipseGeometry(new Point(1, 1), 1, 1));
        var grid = new DrawingBrush(dot) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 26, 26), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        grid.Freeze();
        Children.Add(new Rectangle { Fill = grid });
        var vignette = new RadialGradientBrush(Color.FromArgb(0, 5, 10, 31), Color.FromArgb(150, 5, 10, 31)) { RadiusX = 0.8, RadiusY = 0.8 };
        vignette.Freeze();
        Children.Add(new Rectangle { Fill = vignette });
        Motion.Loop(this, story);
    }
}

internal enum OrbState { Off, Listening, Connecting, Live }

internal sealed class StatusOrb : Grid
{
    private readonly SolidColorBrush accent = new(Theme.Cyan);
    private readonly GradientStop coreInner = new(Color.FromArgb(200, 0x22, 0xD3, 0xEE), 0);
    private readonly GradientStop coreOuter = new(Color.FromArgb(0, 0x22, 0xD3, 0xEE), 1);
    private readonly DropShadowEffect glow = new() { Color = Theme.Cyan, BlurRadius = 40, ShadowDepth = 0, Opacity = 0.8 };
    private readonly Storyboard pulse;
    private readonly Action refreshPulse;
    private readonly Grid rings = new();
    private OrbState state = OrbState.Listening;

    public StatusOrb(double size = 190)
    {
        Width = Height = size;
        Children.Add(rings);
        var timelines = new System.Collections.Generic.List<Timeline>();
        for (var i = 0; i < 3; i++)
        {
            var scale = new ScaleTransform(0.45, 0.45);
            var ring = new Ellipse { Stroke = accent, StrokeThickness = 1.6, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = scale, Opacity = 0 };
            rings.Children.Add(ring);
            var begin = TimeSpan.FromSeconds(i * 1.0);
            foreach (var axis in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            {
                var grow = new DoubleAnimation(0.45, 1, TimeSpan.FromSeconds(3)) { BeginTime = begin, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                Storyboard.SetTarget(grow, ring);
                Storyboard.SetTargetProperty(grow, Motion.Transform(axis));
                timelines.Add(grow);
            }
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = begin };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.7, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.3))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3))));
            Storyboard.SetTarget(fade, ring);
            Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
            timelines.Add(fade);
        }
        var halo = new Ellipse { Width = size * 0.62, Height = size * 0.62, Fill = new RadialGradientBrush(new GradientStopCollection { coreInner, coreOuter }) };
        Children.Add(halo);
        var breathe = new ScaleTransform(1, 1);
        var core = new Border
        {
            Width = size * 0.4, Height = size * 0.4, CornerRadius = new CornerRadius(size), Background = new SolidColorBrush(Color.FromRgb(0x08, 0x12, 0x30)),
            BorderBrush = accent, BorderThickness = new Thickness(2), Effect = glow,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = breathe,
            Child = new Image { Source = Ui.Mark, Margin = new Thickness(size * 0.07) },
        };
        Children.Add(core);
        timelines.Add(Motion.Drift(core, Motion.Transform(ScaleTransform.ScaleXProperty), 1.06, 1.5, 1));
        timelines.Add(Motion.Drift(core, Motion.Transform(ScaleTransform.ScaleYProperty), 1.06, 1.5, 1));
        pulse = Motion.Forever(timelines.ToArray());
        refreshPulse = Motion.Loop(this, pulse, () => state != OrbState.Off);
    }

    public OrbState State
    {
        get => state;
        set
        {
            if (state == value) return;
            state = value;
            var color = value switch
            {
                OrbState.Off => Theme.Slate,
                OrbState.Connecting => Theme.Amber,
                OrbState.Live => Theme.Green,
                _ => Theme.Cyan,
            };
            var fade = TimeSpan.FromMilliseconds(500);
            accent.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, fade));
            coreInner.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb(200, color.R, color.G, color.B), fade));
            coreOuter.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(Color.FromArgb(0, color.R, color.G, color.B), fade));
            glow.BeginAnimation(DropShadowEffect.ColorProperty, new ColorAnimation(color, fade));
            rings.Visibility = value == OrbState.Off ? Visibility.Hidden : Visibility.Visible;
            refreshPulse();
            if (IsLoaded && IsVisible && Motion.Enabled && value != OrbState.Off)
                pulse.SetSpeedRatio(this, value == OrbState.Connecting ? 2.2 : 1);
        }
    }
}

internal sealed class CountdownRing : Grid
{
    private readonly Ellipse arc;
    private readonly double circumference;

    public CountdownRing(double size, double thickness)
    {
        Width = Height = size;
        circumference = Math.PI * (size - thickness) / thickness;
        Children.Add(new Ellipse { Stroke = Theme.Faint, StrokeThickness = thickness });
        arc = new Ellipse
        {
            Stroke = Theme.Accent, StrokeThickness = thickness, StrokeDashCap = PenLineCap.Round,
            StrokeDashArray = new DoubleCollection { circumference, circumference },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-90),
            Effect = new DropShadowEffect { Color = Theme.Cyan, BlurRadius = 12, ShadowDepth = 0, Opacity = 0.7 },
            StrokeDashOffset = circumference, Visibility = Visibility.Hidden,
        };
        Children.Add(arc);
    }

    public void Run(TimeSpan remaining, TimeSpan total)
    {
        var start = circumference * (1 - remaining.TotalSeconds / total.TotalSeconds);
        arc.Visibility = Visibility.Visible;
        arc.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(start, circumference, remaining));
    }

    public void Reset()
    {
        arc.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
        arc.Visibility = Visibility.Hidden;
    }
}

internal static class Ui
{
    public static readonly ImageSource Mark = Load();

    private static ImageSource Load()
    {
        var image = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/brand_mark.png"));
        image.Freeze();
        return image;
    }

    public static Border Card(UIElement child, double padding = 24) => new()
    {
        Child = child, Background = Theme.Surface, BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(20), Padding = new Thickness(padding), Margin = new Thickness(0, 0, 0, 16),
    };

    public static TextBlock Icon(string glyph, double size = 16, Brush brush = null) => new()
    {
        Text = glyph, FontFamily = Theme.Icons, FontSize = size, Foreground = brush ?? Theme.Text,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Label(string text, double size = 14, Brush brush = null, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? Theme.Text, FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Overline(string text) => new()
    {
        Text = text.ToUpper(new System.Globalization.CultureInfo("tr-TR")), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Theme.Muted,
        Margin = new Thickness(0, 0, 0, 10),
    };

    public static StackPanel Header(string title, string subtitle)
    {
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        header.Children.Add(Label(title, 30, weight: FontWeights.SemiBold));
        header.Children.Add(Label(subtitle, 14, Theme.Muted));
        return header;
    }

    public static Border IconBadge(string glyph, Color color, double size = 40) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.32),
        Background = Theme.Tint(color, 0x26), BorderBrush = Theme.Tint(color, 0x55), BorderThickness = new Thickness(1),
        Child = new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = size * 0.45, Foreground = Theme.Frozen(color),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    public static Border Chip(string text, Color color, out TextBlock label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = new Ellipse { Width = 8, Height = 8, Fill = Theme.Frozen(color), Margin = new Thickness(0, 0, 8, 0),
            Effect = new DropShadowEffect { Color = color, BlurRadius = 8, ShadowDepth = 0 } };
        row.Children.Add(dot);
        label = new TextBlock { Text = text, Foreground = Theme.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(label);
        return new Border { Child = row, Background = Theme.Tint(color, 0x1F), BorderBrush = Theme.Tint(color, 0x50),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 5, 14, 5),
            HorizontalAlignment = HorizontalAlignment.Left };
    }

    public static Button Action(string glyph, string text, Style style = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = row };
        if (style != null) button.Style = style;
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        return button;
    }

    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static string Groups(string hex) =>
        string.Join(" ", System.Linq.Enumerable.Range(0, (hex.Length + 3) / 4).Select(i => hex.Substring(i * 4, Math.Min(4, hex.Length - i * 4))));
}

internal sealed class ConfirmDialog : Window
{
    private ConfirmDialog(string title, string name, string fingerprint, string body, string yes, string no)
    {
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        var panel = new StackPanel { Width = 420 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
        top.Children.Add(Ui.IconBadge("\uE8EA", Theme.Cyan, 46));
        var titles = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Label(title, 13, Theme.Muted));
        titles.Children.Add(Ui.Label(name, 20, weight: FontWeights.SemiBold));
        top.Children.Add(titles);
        panel.Children.Add(top);
        panel.Children.Add(Ui.Overline("Telefondaki kimlik"));
        panel.Children.Add(new Border
        {
            Background = Theme.Tint(Theme.Cyan, 0x14), BorderBrush = Theme.Tint(Theme.Cyan, 0x40), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 14, 16, 14),
            Child = new TextBlock { Text = Ui.Groups(fingerprint), FontFamily = Theme.Mono, FontSize = 24, Foreground = Theme.Text,
                HorizontalAlignment = HorizontalAlignment.Center },
        });
        panel.Children.Add(new TextBlock { Text = body, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 22) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var reject = Ui.Action("\uE711", no, Ui.Style("Ghost"));
        reject.IsCancel = true;
        reject.IsDefault = true;
        reject.Margin = new Thickness(0, 0, 10, 0);
        reject.Click += (_, _) => DialogResult = false;
        var accept = Ui.Action("\uE73E", yes);
        accept.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(reject);
        buttons.Children.Add(accept);
        panel.Children.Add(buttons);
        var card = new Border
        {
            Child = panel, Padding = new Thickness(28), Margin = new Thickness(24), CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x12, 0x2E)), BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 40, ShadowDepth = 0, Opacity = 0.7 },
        };
        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Content = card;
        Loaded += (_, _) => { Motion.Enter(card, 0, 18); reject.Focus(); };
    }

    public static bool Ask(Window owner, string title, string name, string fingerprint, string body, string yes, string no)
    {
        var dialog = new ConfirmDialog(title, name, fingerprint, body, yes, no);
        if (owner is { IsVisible: true }) { dialog.Owner = owner; dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else { dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen; dialog.Topmost = true; }
        return dialog.ShowDialog() == true;
    }
}
