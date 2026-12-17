using System;
using System.ComponentModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace AiSec;

public class Agent : Application
{
    internal static readonly Uri Service =
        Rendezvous.ServiceUri(Environment.GetEnvironmentVariable("AISEC_SERVICE")) ?? new Uri("https://baglanti.evacore-ai.com");

    [STAThread]
    public static void Main(string[] args)
    {
        var app = new Agent { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Theme.Apply(app);
        var host = new SessionHost(Service);
        var window = new MainWindow(host);
        app.Startup += (_, _) =>
        {
            if (args.Contains("--updated")) Updater.ReportStarted();
            _ = Updater.Cleanup();
            window.Start(showWindow: !args.Contains("--tray"));
            host.Start();
        };
        app.Run();
    }
}

internal sealed class MainWindow : Window
{
    private const int HotkeyId = 0xA15E;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };
    private readonly SessionHost host;
    private readonly CheckBox allow = new();
    private readonly Button resume = Ui.Action("\uE7E8", "Uzaktan erişimi aç");
    private readonly Button disconnect = Ui.Action("\uE711", "Bağlantıyı kes");
    private readonly TextBlock serviceText = new() { Text = "Servis denetleniyor…", Foreground = Theme.Text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Ellipse serviceDot = new() { Width = 8, Height = 8, Margin = new Thickness(0, 0, 8, 0), Fill = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock sessionStatus = Ui.Label("", 15, Theme.Muted);
    private readonly TextBlock stateTitle = Ui.Label("", 28, weight: FontWeights.SemiBold);
    private readonly TextBlock phoneCount = Ui.Label("0", 20, weight: FontWeights.SemiBold);
    private readonly TextBlock accessState = Ui.Label("", 20, weight: FontWeights.SemiBold);
    private readonly StatusOrb orb = new();
    private readonly StackPanel history = new();
    private readonly UpdatePanel updates = new(Agent.Service);
    private readonly System.Windows.Forms.NotifyIcon tray = new();
    private SessionBanner banner;
    private bool exiting;
    private string announced;

    public MainWindow(SessionHost host)
    {
        this.host = host;
        Title = $"AISEC {Updater.Current}";
        Width = 1120;
        Height = 760;
        MinWidth = 880;
        MinHeight = 600;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        Foreground = Theme.Text;
        Background = new SolidColorBrush(Theme.Navy);
        SourceInitialized += (_, _) => Theme.DarkTitleBar(new WindowInteropHelper(this).Handle);

        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
        shell.ColumnDefinitions.Add(new ColumnDefinition());
        var aurora = new Aurora();
        Grid.SetColumnSpan(aurora, 2);
        shell.Children.Add(aurora);

        var rail = new DockPanel { LastChildFill = false };
        var railGlass = new Border { Child = rail, Background = Theme.Tint(Theme.Navy, 0xB0), BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(16, 24, 16, 20) };
        shell.Children.Add(railGlass);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 30) };
        brand.Children.Add(new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(13), Background = Theme.Tint(Theme.Blue, 0x30), BorderBrush = Theme.Tint(Theme.Cyan, 0x60),
            BorderThickness = new Thickness(1), Effect = new DropShadowEffect { Color = Theme.Blue, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.8 },
            Child = new Image { Source = Ui.Mark, Margin = new Thickness(6) },
        });
        var names = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Label("AISEC", 20, weight: FontWeights.Bold));
        names.Children.Add(Ui.Label("Güvenli uzak erişim", 11.5, Theme.Muted));
        brand.Children.Add(names);
        DockPanel.SetDock(brand, Dock.Top);
        rail.Children.Add(brand);

        var navArea = new Grid();
        var pillMove = new TranslateTransform();
        navArea.Children.Add(new Border
        {
            Height = 44, Margin = new Thickness(0, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top, CornerRadius = new CornerRadius(12),
            Background = new LinearGradientBrush(Color.FromArgb(0x66, Theme.Blue.R, Theme.Blue.G, Theme.Blue.B), Color.FromArgb(0x30, Theme.Cyan.R, Theme.Cyan.G, Theme.Cyan.B), 0),
            BorderBrush = Theme.Tint(Theme.Cyan, 0x50), BorderThickness = new Thickness(1), RenderTransform = pillMove,
            Effect = new DropShadowEffect { Color = Theme.Blue, BlurRadius = 20, ShadowDepth = 0, Opacity = 0.5 },
        });
        var nav = new StackPanel();
        navArea.Children.Add(nav);
        DockPanel.SetDock(navArea, Dock.Top);
        rail.Children.Add(navArea);

        var footer = new StackPanel();
        var serviceRow = new StackPanel { Orientation = Orientation.Horizontal };
        serviceRow.Children.Add(serviceDot);
        serviceRow.Children.Add(serviceText);
        footer.Children.Add(new Border
        {
            Child = serviceRow, Background = Theme.Faint, BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 10),
        });
        footer.Children.Add(Ui.Label($"Sürüm {Updater.Current}", 11.5, Theme.Muted));
        DockPanel.SetDock(footer, Dock.Bottom);
        rail.Children.Add(footer);

        var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Focusable = false };
        Grid.SetColumn(body, 1);
        shell.Children.Add(body);

        var items = new System.Collections.Generic.List<Button>();
        void Page(string glyph, string title, Panel page)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 16, Width = 30, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = row, Style = Ui.Style("Nav") };
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            var view = Scroll(page);
            var index = items.Count;
            void Select()
            {
                foreach (var item in items) item.Foreground = Theme.Muted;
                button.Foreground = Theme.Text;
                if (body.Content == view) return;
                var to = index * 48.0;
                if (Motion.Enabled)
                    pillMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(340))
                        { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 } });
                else pillMove.Y = to;
                body.Content = view;
                view.ScrollToTop();
                Motion.Stagger(page);
            }
            button.Click += (_, _) => Select();
            items.Add(button);
            nav.Children.Add(button);
            if (items.Count == 1) Select();
        }
        Page("\uE80F", "Genel bakış", StatusTab());
        Page("\uE8EA", "Telefonlar", PhonesTab());
        Page("\uE713", "Ayarlar", SettingsTab());
        Page("\uE946", "Hakkımda", AboutTab());
        Content = shell;

        StateChanged += (_, _) => Motion.Paused = WindowState == WindowState.Minimized;
        disconnect.Style = Ui.Style("Danger");
        disconnect.Margin = new Thickness(0, 0, 10, 0);
        disconnect.Click += (_, _) => host.Disconnect("Bilgisayardan kesildi.");
        host.Changed += Refresh;
        History.Changed += () => Dispatcher.BeginInvoke(RefreshHistory);
        ApprovedPhones.Changed += () => Dispatcher.BeginInvoke(RefreshPhones);
        Closing += OnClosing;

        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Shield;
        Icon = Imaging.CreateBitmapSourceFromHIcon(tray.Icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        tray.Text = "AISEC uzak erişim";
        tray.DoubleClick += (_, _) => ShowWindow();
        tray.ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("AISEC'i aç", null, (_, _) => ShowWindow());
        tray.ContextMenuStrip.Items.Add("Uzak bağlantıyı kes", null, (_, _) => host.Disconnect("Bilgisayardan kesildi."));
        tray.ContextMenuStrip.Items.Add("Çıkış", null, (_, _) => Exit());
    }

    private static ScrollViewer Scroll(UIElement content) =>
        new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(40, 36, 40, 28), Focusable = false };

    private static StackPanel Page(string title, string subtitle)
    {
        var panel = new StackPanel { MaxWidth = 1000 };
        panel.Children.Add(Ui.Header(title, subtitle));
        return panel;
    }

    private StackPanel StatusTab()
    {
        var panel = Page("Genel bakış", "Bu bilgisayarın uzaktan erişim durumu tek bakışta.");

        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        hero.Children.Add(orb);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 0, 0) };
        Grid.SetColumn(text, 1);
        text.Children.Add(Ui.Overline("Bu bilgisayar · " + Environment.MachineName));
        text.Children.Add(stateTitle);
        sessionStatus.Margin = new Thickness(0, 6, 0, 18);
        text.Children.Add(sessionStatus);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        disconnect.Visibility = Visibility.Collapsed;
        actions.Children.Add(disconnect);
        resume.Click += (_, _) => { Settings.AllowRemote = true; host.Start(); Refresh(); };
        actions.Children.Add(resume);
        text.Children.Add(actions);
        hero.Children.Add(text);
        var heroCard = Ui.Card(hero, 28);
        heroCard.Background = new LinearGradientBrush(Color.FromArgb(0xC8, 0x0E, 0x1C, 0x48), Color.FromArgb(0xA8, 0x08, 0x2A, 0x3C), 20);
        heroCard.BorderBrush = Theme.Tint(Theme.Cyan, 0x30);
        panel.Children.Add(heroCard);

        var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -16, 0) };
        Border Stat(string glyph, Color color, string caption, TextBlock value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Ui.IconBadge(glyph, color, 44));
            var column = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            column.Children.Add(Ui.Label(caption, 12, Theme.Muted));
            column.Children.Add(value);
            row.Children.Add(column);
            var card = Ui.Card(row, 18);
            card.Margin = new Thickness(0, 0, 16, 16);
            return card;
        }
        stats.Children.Add(Stat("\uE8EA", Theme.Blue, "Onaylı telefon", phoneCount));
        stats.Children.Add(Stat("\uE72E", Theme.Green, "Uzaktan erişim", accessState));
        stats.Children.Add(Stat("\uEA18", Theme.Cyan, "Bağlantı", Ui.Label("Uçtan uca şifreli", 16, weight: FontWeights.SemiBold)));
        panel.Children.Add(stats);

        var keys = new DockPanel();
        var badge = Ui.IconBadge("\uE7BA", Theme.Amber, 40);
        DockPanel.SetDock(badge, Dock.Left);
        keys.Children.Add(badge);
        var caps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var key in new[] { "Ctrl", "Alt", "Shift", "K" })
        {
            if (caps.Children.Count > 0)
                caps.Children.Add(new TextBlock { Text = "+", Foreground = Theme.Muted, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            caps.Children.Add(new Border
            {
                Background = Theme.Faint, BorderBrush = Theme.Line, BorderThickness = new Thickness(1, 1, 1, 3), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 4, 10, 4), Child = new TextBlock { Text = key, FontFamily = Theme.Mono, FontSize = 13, Foreground = Theme.Text },
            });
        }
        DockPanel.SetDock(caps, Dock.Right);
        keys.Children.Add(caps);
        var hint = new StackPanel { Margin = new Thickness(14, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        hint.Children.Add(Ui.Label("Acil kesme kısayolu", 14, weight: FontWeights.SemiBold));
        hint.Children.Add(Ui.Label("Etkin oturumu ekranın üstündeki göstergeden de sonlandırabilirsiniz.", 12.5, Theme.Muted));
        keys.Children.Add(hint);
        panel.Children.Add(Ui.Card(keys, 18));

        var log = new StackPanel();
        log.Children.Add(Ui.Overline("Bağlantı geçmişi"));
        log.Children.Add(history);
        panel.Children.Add(Ui.Card(log, 22));
        return panel;
    }

    private static StackPanel PhonesTab()
    {
        var panel = Page("Telefonlar", "QR kodla saniyeler içinde eşleştirin, onaylı telefonları yönetin.");
        panel.Children.Add(new InvitationPanel(Agent.Service));
        panel.Children.Add(Ui.Card(new ApprovedPhones(), 22));
        return panel;
    }

    private StackPanel SettingsTab()
    {
        var panel = Page("Ayarlar", "Erişim izinleri, başlangıç ve güncellemeler.");
        allow.Content = Setting("Uzaktan erişime izin ver", "Eşleşmiş telefonlar bu bilgisayara uzaktan bağlanabilir.");
        allow.IsChecked = Settings.AllowRemote;
        allow.Margin = new Thickness(0, 0, 0, 18);
        allow.Click += (_, _) =>
        {
            Settings.AllowRemote = allow.IsChecked == true;
            History.Add(Settings.AllowRemote ? "Uzaktan erişim açıldı" : "Uzaktan erişim kapatıldı");
            if (Settings.AllowRemote) host.Start(); else host.Disconnect("Uzaktan erişim bilgisayardan kapatıldı.");
        };
        System.Windows.Automation.AutomationProperties.SetName(allow, "Uzaktan erişime izin ver");
        var startup = new CheckBox { Content = Setting("Windows açılınca başlat", "AISEC, Windows oturumu açılınca arka planda tepside çalışır."), IsChecked = Settings.RunAtSignIn };
        System.Windows.Automation.AutomationProperties.SetName(startup, "Windows açılınca başlat");
        startup.Click += (_, _) => Settings.RunAtSignIn = startup.IsChecked == true;
        var access = new StackPanel();
        access.Children.Add(Ui.Overline("Uzaktan erişim"));
        access.Children.Add(allow);
        access.Children.Add(startup);
        access.Children.Add(new Border { Height = 1, Background = Theme.Line, Margin = new Thickness(0, 18, 0, 14) });
        access.Children.Add(Ui.Label("Telefondan bağlanabilmek için bu uygulamanın çalışıyor olması gerekir. Pencereyi kapattığınızda bağlantı kesilir ve uygulamadan çıkılır. Bağlantı beklemek için pencereyi simge durumuna küçültün.", 12.5, Theme.Muted));
        panel.Children.Add(Ui.Card(access));
        panel.Children.Add(Ui.Card(updates));
        return panel;
    }

    private static StackPanel Setting(string title, string detail)
    {
        var text = new StackPanel();
        text.Children.Add(Ui.Label(title, 15, weight: FontWeights.SemiBold));
        text.Children.Add(Ui.Label(detail, 12.5, Theme.Muted));
        return text;
    }

    private static StackPanel AboutTab()
    {
        var panel = new StackPanel { MaxWidth = 1000 };
        var hero = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 28) };
        hero.Children.Add(new Border
        {
            Width = 112, Height = 112, CornerRadius = new CornerRadius(34), HorizontalAlignment = HorizontalAlignment.Center,
            Background = Theme.Tint(Theme.Blue, 0x28), BorderBrush = Theme.Tint(Theme.Cyan, 0x60), BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { Color = Theme.Blue, BlurRadius = 50, ShadowDepth = 0, Opacity = 0.9 },
            Child = new Image { Source = Ui.Mark, Margin = new Thickness(18) },
        });
        var name = Ui.Label("AISEC", 46, Theme.Accent, FontWeights.Bold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 22, 0, 0);
        hero.Children.Add(name);
        var tagline = Ui.Label("Bilgisayarınız artık cebinizde. Güvenle.", 17, Theme.Muted);
        tagline.HorizontalAlignment = HorizontalAlignment.Center;
        hero.Children.Add(tagline);
        var version = Ui.Chip($"Sürüm {Updater.Current}", Theme.Cyan, out _);
        version.HorizontalAlignment = HorizontalAlignment.Center;
        version.Margin = new Thickness(0, 16, 0, 0);
        hero.Children.Add(version);
        panel.Children.Add(hero);

        var features = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -16, 0) };
        void Feature(string glyph, Color color, string title, string detail)
        {
            var row = new DockPanel();
            var badge = Ui.IconBadge(glyph, color, 46);
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Label(title, 15, weight: FontWeights.SemiBold));
            text.Children.Add(Ui.Label(detail, 12.5, Theme.Muted));
            row.Children.Add(text);
            var card = Ui.Card(row, 20);
            card.Margin = new Thickness(0, 0, 16, 16);
            features.Children.Add(card);
        }
        Feature("\uEA18", Theme.Cyan, "Uçtan uca şifreli", "Her cihaz kendi anahtarıyla imzalar; görüntü doğrudan ve şifreli akar.");
        Feature("\uE8EA", Theme.Blue, "QR ile eşleştirme", "Kodu tarayın, iki ekrandaki kimliği karşılaştırın, hazırsınız.");
        Feature("\uE7F4", Theme.Green, "Akıcı canlı ekran", "Donanım hızlandırmalı video ile düşük gecikmeli kontrol.");
        Feature("\uE7E8", Theme.Amber, "Tek tuşla acil kesme", "Ctrl+Alt+Shift+K ile her oturumu anında bitirin.");
        Feature("\uE895", Color.FromRgb(0xA7, 0x8B, 0xFA), "İmzalı güncellemeler", "Yeni sürümler doğrulanarak kendiliğinden kurulur.");
        Feature("\uE72E", Theme.Red, "Kontrol sizde", "Erişimi tek tıkla kapatın, telefonların iznini kaldırın.");
        panel.Children.Add(features);
        var credit = Ui.Label("Bu proje RERO tarafından yapılmış ve geliştirilmiştir.", 13, Theme.Muted);
        credit.HorizontalAlignment = HorizontalAlignment.Center;
        credit.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(credit);
        return panel;
    }

    public void Start(bool showWindow)
    {
        tray.Visible = true;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(handle).AddHook(WindowMessage);
        _ = RegisterHotkey(handle);
        if (showWindow) Show();
        Refresh();
        RefreshHistory();
        RefreshPhones();
        _ = CheckService();
        _ = updates.StartupCheck();
    }

    private async Task RegisterHotkey(IntPtr handle)
    {
        for (var attempt = 0; attempt < 15; attempt++)
        {
            if (Native.RegisterHotKey(handle, HotkeyId, 0x4000 | 0x1 | 0x2 | 0x4, 'K')) return;
            await Task.Delay(2000);
        }
        History.Add("Acil kesme kısayolu kaydedilemedi (başka bir uygulama kullanıyor)");
    }

    private IntPtr WindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam.ToInt32() == HotkeyId)
        {
            host.Disconnect("Bilgisayardan acil kısayolla kesildi.");
            handled = true;
        }
        return IntPtr.Zero;
    }

    private async Task CheckService()
    {
        try
        {
            var reply = await Client.GetStringAsync(new Uri(Agent.Service, "/v1/health"));
            var ok = reply.Trim() == "aisec-ready-v1";
            ServiceState(ok ? "Servise bağlı" : "Servis beklenmeyen yanıt verdi", ok ? Theme.Green : Theme.Amber);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ServiceState("Servise ulaşılamıyor", Theme.Red);
            serviceText.ToolTip = "İnternet bağlantısını kontrol edin.";
        }
    }

    private void ServiceState(string text, Color color)
    {
        serviceText.Text = text;
        serviceDot.Fill = Theme.Frozen(color);
        serviceDot.Effect = new DropShadowEffect { Color = color, BlurRadius = 10, ShadowDepth = 0 };
    }

    private void Refresh()
    {
        var session = host.Active;
        allow.IsChecked = Settings.AllowRemote;
        resume.Visibility = Settings.AllowRemote || session != null ? Visibility.Collapsed : Visibility.Visible;
        accessState.Text = Settings.AllowRemote ? "Açık" : "Kapalı";
        orb.State = session == null ? (Settings.AllowRemote ? OrbState.Listening : OrbState.Off)
            : session.IsConnected ? OrbState.Live : OrbState.Connecting;
        stateTitle.Text = orb.State switch
        {
            OrbState.Live => "Uzak oturum canlı",
            OrbState.Connecting => "Telefon bağlanıyor",
            OrbState.Listening => "Bağlantıya hazır",
            _ => "Uzaktan erişim kapalı",
        };
        sessionStatus.Text = session == null ? host.Status
            : session.IsConnected ? $"Uzak oturum açık: {session.Phone.Name} bu bilgisayarı görüyor ve kontrol ediyor."
            : $"{session.Phone.Name} bağlanıyor…";
        disconnect.Visibility = session == null ? Visibility.Collapsed : Visibility.Visible;
        if (session == null)
        {
            banner?.Dismiss();
            banner = null;
            tray.Text = "AISEC uzak erişim";
            return;
        }
        banner ??= new SessionBanner(() => host.Disconnect("Bilgisayardan kesildi."));
        banner.Show(session.IsConnected
            ? $"Uzaktan kontrol · {session.Phone.Name}"
            : $"{session.Phone.Name} uzak oturum için bağlanıyor…");
        tray.Text = "AISEC: uzak oturum açık";
        if (announced == session.Id) return;
        announced = session.Id;
        tray.ShowBalloonTip(5000, "Uzak oturum", $"{session.Phone.Name} bu bilgisayara bağlanıyor.", System.Windows.Forms.ToolTipIcon.Warning);
    }

    private void RefreshPhones() => phoneCount.Text = ApprovedPhones.Count.ToString();

    private void RefreshHistory()
    {
        history.Children.Clear();
        var lines = History.Recent(40);
        if (lines.Count == 0) { history.Children.Add(Ui.Label("Henüz kayıt yok.", 13, Theme.Muted)); return; }
        foreach (var line in lines)
        {
            var stamped = line.Length > 20 && DateTime.TryParse(line[..19], out _);
            var when = stamped ? line[8..10] + "." + line[5..7] + " " + line[11..16] : "";
            var what = (stamped ? line[20..] : line).Trim();
            var color = what.Contains("bağlandı") || what.Contains("açıldı") || what.Contains("eşleştirildi") ? Theme.Green
                : what.Contains("kesil") || what.Contains("kaldırıldı") || what.Contains("kapatıldı") || what.Contains("redd") ? Theme.Amber
                : Theme.Blue;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new Ellipse
            {
                Width = 8, Height = 8, Fill = Theme.Frozen(color), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { Color = color, BlurRadius = 8, ShadowDepth = 0 },
            });
            var label = Ui.Label(what, 13.5);
            label.Margin = new Thickness(0, 7, 12, 7);
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var time = new TextBlock { Text = when, FontFamily = Theme.Mono, FontSize = 12, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(time, 2);
            row.Children.Add(time);
            history.Children.Add(row);
        }
    }

    private void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Motion.Paused = false;
        Activate();
    }

    private void OnClosing(object sender, CancelEventArgs e)
    {
        if (exiting) return;
        e.Cancel = true;
        Dispatcher.BeginInvoke(Exit);
    }

    private void Exit()
    {
        if (exiting) return;
        exiting = true;
        host.Stop();
        Native.UnregisterHotKey(new WindowInteropHelper(this).Handle, HotkeyId);
        tray.Visible = false;
        tray.Dispose();
        banner?.Dismiss();
        Application.Current.Shutdown();
    }
}
