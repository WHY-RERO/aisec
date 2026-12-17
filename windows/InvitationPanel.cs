using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using QRCoder;
using System.Windows.Threading;

namespace AiSec;

internal sealed class InvitationPanel : Border
{
    private const double QrSize = 196;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private readonly Uri service;
    private readonly Image qr = new() { Width = QrSize, Height = QrSize };
    private readonly Grid qrTile = new() { Visibility = Visibility.Collapsed };
    private readonly UIElement placeholder;
    private readonly CountdownRing ring = new(272, 5);
    private readonly TextBlock seconds = new() { FontSize = 12, Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
    private readonly PairingInvitation invitation = new(TimeProvider.System);
    private readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly TextBox code = new() { IsReadOnly = true, FontSize = 17, FontFamily = Theme.Mono, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 14) };
    private readonly TextBlock state = Ui.Label("Açık davet yok.", 15, weight: FontWeights.SemiBold);
    private readonly TextBlock network = Ui.Label("", 13, Theme.Muted);
    private readonly TextBlock identity = new() { FontFamily = Theme.Mono, FontSize = 13, Foreground = Theme.Text };
    private readonly Button issue = Ui.Action("\uE710", "Eşleştirme kodu oluştur");
    private readonly Button cancel = Ui.Action("\uE711", "Daveti iptal et");
    private CancellationTokenSource waiting;

    public InvitationPanel(Uri service)
    {
        this.service = service;
        Background = Theme.Surface;
        BorderBrush = Theme.Line;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(20);
        Padding = new Thickness(28);
        Margin = new Thickness(0, 0, 0, 16);
        AutomationProperties.SetName(qr, "Eşleştirme QR kodu. Telefondaki AISEC uygulamasıyla tarayın.");
        AutomationProperties.SetName(code, "Eşleştirme kodu (QR taranamazsa telefona elle girin)");

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition());

        var stage = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var frame = new Grid { Width = 272, Height = 272 };
        frame.Children.Add(ring);
        var sweep = new TranslateTransform();
        var line = new Rectangle
        {
            Height = 36, VerticalAlignment = VerticalAlignment.Top, RenderTransform = sweep, IsHitTestVisible = false,
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, 0x22, 0xD3, 0xEE), 0), new(Color.FromArgb(0x70, 0x22, 0xD3, 0xEE), 0.85), new(Color.FromArgb(0xC0, 0x2F, 0x7B, 0xFF), 1),
            }, 90),
        };
        qrTile.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(18), Padding = new Thickness(10), Child = qr,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Theme.Cyan, BlurRadius = 30, ShadowDepth = 0, Opacity = 0.45 } });
        qrTile.Children.Add(new Border { CornerRadius = new CornerRadius(18), ClipToBounds = true, Child = line });
        qrTile.HorizontalAlignment = HorizontalAlignment.Center;
        qrTile.VerticalAlignment = VerticalAlignment.Center;
        Motion.Loop(qrTile, Motion.Forever(Motion.Drift(line, Motion.Transform(TranslateTransform.YProperty), QrSize - 16, 1.8, -20)));
        frame.Children.Add(qrTile);
        placeholder = new Border
        {
            Width = QrSize + 20, Height = QrSize + 20, CornerRadius = new CornerRadius(18), Background = Theme.Faint,
            BorderBrush = Theme.Tint(Theme.Cyan, 0x40), BorderThickness = new Thickness(1.5),
            Child = new Image { Source = Ui.Mark, Width = 72, Opacity = 0.35 },
        };
        frame.Children.Add(placeholder);
        stage.Children.Add(frame);
        stage.Children.Add(seconds);
        layout.Children.Add(stage);

        var side = new StackPanel { Margin = new Thickness(36, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(side, 1);
        side.Children.Add(Ui.Overline("Yeni telefon ekle"));
        side.Children.Add(Ui.Label("Telefonunuzu eşleştirin", 22, weight: FontWeights.SemiBold));
        var steps = new StackPanel { Margin = new Thickness(0, 14, 0, 18) };
        var n = 1;
        foreach (var step in new[] { "Eşleştirme kodu oluşturun.", "Telefonda AISEC › Bilgisayar ekle › QR kodu tara.", "İki ekrandaki kimlik aynıysa onaylayın." })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Theme.Accent, Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock { Text = (n++).ToString(), FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            row.Children.Add(new TextBlock { Text = step, Foreground = Theme.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            steps.Children.Add(row);
        }
        side.Children.Add(steps);
        side.Children.Add(code);
        side.Children.Add(state);
        network.Margin = new Thickness(0, 4, 0, 16);
        side.Children.Add(network);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        cancel.Style = Ui.Style("Ghost");
        cancel.IsEnabled = false;
        cancel.Visibility = Visibility.Collapsed;
        issue.Margin = new Thickness(0, 0, 10, 0);
        buttons.Children.Add(issue);
        buttons.Children.Add(cancel);
        side.Children.Add(buttons);
        var id = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        id.Children.Add(Ui.Icon("\uEA18", 14, Theme.Muted));
        id.Children.Add(new TextBlock { Text = "Bu bilgisayarın kimliği", Foreground = Theme.Muted, FontSize = 12.5, Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        identity.VerticalAlignment = VerticalAlignment.Center;
        id.Children.Add(identity);
        side.Children.Add(id);
        layout.Children.Add(side);
        Child = layout;

        issue.Click += (_, _) => Issue();
        cancel.Click += (_, _) => End("Davet iptal edildi.");
        ticker.Tick += (_, _) => Refresh();
        Loaded += (_, _) => ShowIdentity();
        Unloaded += (_, _) => End("Açık davet yok.");
    }

    private void ShowIdentity()
    {
        try
        {
            using var key = ComputerIdentity.Open();
            var fingerprint = Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
            identity.Text = Ui.Groups(fingerprint[..16]);
        }
        catch (CryptographicException) { identity.Text = "Bilgisayar anahtarı açılamadı. Eşleştirme yapılamaz."; }
    }

    private void Issue()
    {
        var challenge = invitation.Issue();
        code.Text = Ui.Groups(challenge);
        qr.Source = QrImage(PairingLink.Prefix + challenge);
        issue.IsEnabled = false;
        cancel.IsEnabled = true;
        cancel.Visibility = Visibility.Visible;
        code.Visibility = Visibility.Visible;
        placeholder.Visibility = Visibility.Collapsed;
        qrTile.Visibility = Visibility.Visible;
        if (Motion.Enabled)
        {
            var pop = new ScaleTransform(0.85, 0.85);
            qrTile.RenderTransformOrigin = new Point(0.5, 0.5);
            qrTile.RenderTransform = pop;
            var grow = new DoubleAnimation(0.85, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
            pop.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            pop.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            qrTile.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }
        ring.Run(invitation.Remaining, PairingInvitation.Lifetime);
        network.Text = "Telefonun yanıtı bekleniyor…";
        Refresh();
        ticker.Start();
        waiting = new CancellationTokenSource();
        _ = WaitForPhone(service, challenge, waiting.Token);
    }

    private async Task WaitForPhone(Uri service, string challenge, CancellationToken stop)
    {
        string reply = null;
        while (reply == null)
        {
            try
            {
                reply = await Rendezvous.Read(service, challenge, "response", stop);
                if (reply == null) network.Text = "Telefonun yanıtı bekleniyor…";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                if (stop.IsCancellationRequested) return;
                network.Text = "Servise ulaşılamıyor. Yeniden deneniyor…";
            }
            if (reply != null) break;
            try { await Task.Delay(PollInterval, stop); }
            catch (TaskCanceledException) { return; }
        }

        var phone = PhoneIdentity.Verify(challenge, reply);
        if (phone == null) { End("Geçersiz telefon yanıtı alındı. Yeni davet oluşturun."); return; }
        network.Text = "Telefon yanıtı doğrulandı. Onayınız bekleniyor.";
        if (!ConfirmDialog.Ask(Window.GetWindow(this), "Telefonu onayla", phone.Name, phone.Fingerprint[..16],
                "İki ekrandaki kimlik aynıysa telefonu onaylayın. Farklıysa reddedin.", "Onayla", "Reddet"))
        { End("Telefon reddedildi."); return; }
        if (!invitation.TryConsume(challenge)) { End("Davet artık geçerli değil."); return; }

        ticker.Stop();
        ring.Reset();
        state.Text = "Onay telefona gönderiliyor…";
        try
        {
            string acceptance;
            using (var key = ComputerIdentity.Open())
                acceptance = PairingAcceptance.Create(key, challenge, phone, PairingAcceptance.ComputerName());
            await Rendezvous.Write(service, challenge, "accept", acceptance, stop);
            ApprovedPhones.Save(phone);
            History.Add("Telefon eşleştirildi", phone.Name);
            End($"{phone.Name} eşleştirildi.");
        }
        catch (CryptographicException) { End("Bilgisayar anahtarı kullanılamadı."); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            if (!stop.IsCancellationRequested) End("Onay telefona iletilemedi. Yeni davet oluşturun.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { End("Kayıt başarısız. Yeni davet oluşturun."); }
    }

    private static BitmapImage QrImage(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(new PngByteQRCode(data).GetGraphic(10));
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void Refresh()
    {
        var left = (int)Math.Ceiling(invitation.Remaining.TotalSeconds);
        if (left == 0) End("Davetin süresi doldu.");
        else
        {
            state.Text = $"Davet {left} saniye geçerli.";
            seconds.Text = $"{left / 60}:{left % 60:00}";
        }
    }

    private void End(string message)
    {
        ticker.Stop();
        waiting?.Cancel();
        waiting = null;
        invitation.Cancel();
        ring.Reset();
        code.Clear();
        code.Visibility = Visibility.Collapsed;
        qr.Source = null;
        qrTile.Visibility = Visibility.Collapsed;
        placeholder.Visibility = Visibility.Visible;
        seconds.Text = "";
        state.Text = message;
        network.Text = "";
        issue.IsEnabled = true;
        cancel.IsEnabled = false;
        cancel.Visibility = Visibility.Collapsed;
    }
}
