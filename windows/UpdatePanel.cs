using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AiSec;

internal sealed class UpdatePanel : StackPanel
{
    private const int AutoInstallDelay = 10;
    private readonly Uri service;
    private readonly Button install = Ui.Action("\uE896", "Şimdi kur");
    private readonly Button later = Ui.Action("\uE916", "Şimdi değil");
    private readonly TextBlock status = Ui.Label("", 13.5);
    private readonly TextBlock notes = Ui.Label("", 12.5, Theme.Muted);
    private readonly ProgressBar progress = new() { Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 12) };
    private readonly DispatcherTimer countdown = new() { Interval = TimeSpan.FromSeconds(1) };
    private UpdateInfo pending;
    private int secondsLeft;
    private bool busy;

    public UpdatePanel(Uri service)
    {
        this.service = service;
        Children.Add(Ui.Overline("Güncellemeler"));
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(Ui.IconBadge("\uE895", Theme.Blue, 40));
        var version = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        version.Children.Add(Ui.Label($"Yüklü sürüm {Updater.Current}", 15, weight: FontWeights.SemiBold));
        version.Children.Add(Ui.Label("Yeni sürümler imzası doğrulanarak kurulur.", 12.5, Theme.Muted));
        head.Children.Add(version);
        Children.Add(head);
        status.Margin = new Thickness(0, 0, 0, 4);
        Children.Add(status);
        notes.Margin = new Thickness(0, 0, 0, 8);
        Children.Add(notes);
        Children.Add(progress);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        install.Visibility = Visibility.Collapsed;
        later.Visibility = Visibility.Collapsed;
        later.Style = Ui.Style("Ghost");
        buttons.Children.Add(install);
        buttons.Children.Add(later);
        install.Margin = new Thickness(0, 0, 10, 0);
        Children.Add(buttons);

        install.Click += async (_, _) => await Install();
        later.Click += (_, _) => { countdown.Stop(); status.Text = "Güncelleme ertelendi. İstediğinizde “Şimdi kur”a basın."; later.Visibility = Visibility.Collapsed; };
        countdown.Tick += async (_, _) =>
        {
            if (SessionHost.Current?.Active != null) { status.Text = "Yeni sürüm uzak oturum bitince kurulacak."; return; }
            if (--secondsLeft > 0) { status.Text = Warning($"{secondsLeft} saniye içinde kurulacak."); return; }
            countdown.Stop();
            await Install();
        };

    }

    public async Task StartupCheck()
    {
        await Check();
    }

    private static string Warning(string lead) =>
        lead + " Uygulama yeniden başlar; açık bir uzak oturum varsa kesilir. Eşleştirmeler ve ayarlar korunur.";

    private async Task Check()
    {
        if (busy) return;
        busy = true;
        status.Text = "Güncellemeler denetleniyor…";
        try
        {
            pending = await Updater.Check(service, CancellationToken.None);
            if (pending == null) { status.Text = "Uygulama güncel."; return; }
            notes.Text = string.IsNullOrWhiteSpace(pending.Notes) ? "" : "Sürüm notları: " + pending.Notes;
            install.Visibility = Visibility.Visible;
            {
                secondsLeft = AutoInstallDelay;
                later.Visibility = Visibility.Visible;
                status.Text = Warning($"Yeni sürüm {pending.Version} bulundu. {secondsLeft} saniye içinde kurulacak.");
                countdown.Start();
            }

        }
        catch (CryptographicException e) { status.Text = "Güncelleme bilgisi doğrulanamadı, kurulmadı. " + e.Message; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or FormatException or ArgumentException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
        { status.Text = "Güncelleme sunucusuna ulaşılamadı veya yanıt geçersiz."; }
        finally { busy = false; }
    }

    private async Task Install()
    {
        if (busy || pending == null) return;
        busy = true;
        countdown.Stop();
        install.IsEnabled = false;
        later.Visibility = Visibility.Collapsed;
        progress.Visibility = Visibility.Visible;
        progress.Value = 0;
        status.Text = $"Sürüm {pending.Version} indiriliyor…";
        try
        {
            var file = await Updater.Download(pending, new Progress<double>(p =>
            {
                progress.Value = p;
                status.Text = $"Sürüm {pending.Version} indiriliyor… %{(int)(p * 100)}";
            }), CancellationToken.None);
            status.Text = "Dosya doğrulandı. Yeni sürüm başlatılıyor…";
            if (await Updater.Install(file)) { Application.Current.Shutdown(); return; }
            status.Text = "Yeni sürüm başlatılamadı. Önceki sürüm korunuyor.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException)
        { status.Text = "İndirme başarısız veya dosya doğrulanamadı. Çalışan sürüm korunuyor."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { status.Text = "Uygulama dosyası değiştirilemedi. Klasöre yazma izni olduğundan emin olun. Çalışan sürüm korunuyor."; }
        finally
        {
            busy = false;
            progress.Visibility = Visibility.Collapsed;
            install.IsEnabled = true;
        }
    }

}
