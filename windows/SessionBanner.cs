using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AiSec;

internal sealed class SessionBanner : Window
{
    private readonly TextBlock message = new() { Foreground = Brushes.White, FontSize = 13, MaxWidth = 285, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    public SessionBanner(Action disconnect)
    {
        Title = "AISEC uzak oturum";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        var button = new Button { Content = "Bağlantıyı kes", Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(16, 0, 0, 0), FontSize = 12, Style = Ui.Style("Danger") };
        button.Click += (_, _) => disconnect();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 10, 12, 10), MaxWidth = 900 };
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = Theme.Frozen(Theme.Green), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Theme.Green, BlurRadius = 12, ShadowDepth = 0 } };
        Motion.Loop(dot, Motion.Forever(Motion.Drift(dot, OpacityProperty, 0.35, 0.8, 1)));
        row.Children.Add(dot);
        row.Children.Add(message);
        row.Children.Add(button);
        Content = new Border { CornerRadius = new CornerRadius(30), Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x07, 0x0E, 0x26)),
            BorderBrush = Theme.Accent, BorderThickness = new Thickness(1.5), Child = row, Margin = new Thickness(14),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Theme.Blue, BlurRadius = 24, ShadowDepth = 0, Opacity = 0.6 } };
        var capsule = (Border)Content;
        var scale = new ScaleTransform(1, 1);
        capsule.RenderTransformOrigin = new Point(0.5, 0.5);
        capsule.RenderTransform = scale;
        void Animate(double from)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            var settle = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
        }
        MouseEnter += (_, _) => Animate(0.96);
        Loaded += (_, _) => Animate(0.85);
        Loaded += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        Closing += (_, e) => e.Cancel = !allowClose;
    }

    private bool allowClose;

    public void Show(string text)
    {
        message.Text = text;
        System.Windows.Automation.AutomationProperties.SetName(this, text);
        if (!IsVisible) Show();
    }

    public void Dismiss()
    {
        allowClose = true;
        Close();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top - 8;
    }
}
