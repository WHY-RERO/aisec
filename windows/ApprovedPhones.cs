using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace AiSec;

internal sealed class ApprovedPhones : StackPanel
{
    private static string Path => Profile.RegistryPath + @"\ApprovedPhones";

    public static event Action Changed;

    public ApprovedPhones()
    {
        Loaded += (_, _) => { Changed += OnChanged; Refresh(); };
        Unloaded += (_, _) => Changed -= OnChanged;
    }

    private void OnChanged() => Dispatcher.Invoke(Refresh);

    public static void Save(PhoneIdentity phone)
    {
        using (var store = Registry.CurrentUser.CreateSubKey(Path))
            store.SetValue(phone.Fingerprint, new[] { phone.Name, Convert.ToBase64String(phone.Key) }, RegistryValueKind.MultiString);
        Changed?.Invoke();
    }

    public static PhoneIdentity Find(string fingerprint)
    {
        if (fingerprint is not { Length: 64 }) return null;
        using var store = Registry.CurrentUser.OpenSubKey(Path);
        if (store?.GetValue(fingerprint) is not string[] { Length: 2 } fields) return null;
        try { return new PhoneIdentity(fields[0], Convert.FromBase64String(fields[1])); }
        catch (FormatException) { return null; }
    }

    public static void Remove(string fingerprint)
    {
        using (var store = Registry.CurrentUser.OpenSubKey(Path, true))
            store?.DeleteValue(fingerprint, false);
        Changed?.Invoke();
    }

    public static int Count
    {
        get
        {
            using var store = Registry.CurrentUser.OpenSubKey(Path);
            return store?.ValueCount ?? 0;
        }
    }

    private void Refresh()
    {
        Children.Clear();
        Children.Add(Ui.Overline("Onaylanan telefonlar"));
        using var store = Registry.CurrentUser.OpenSubKey(Path);
        if (store == null || store.ValueCount == 0)
            Children.Add(Ui.Label("Henüz onaylanan telefon yok. Yukarıdan bir eşleştirme kodu oluşturun.", 13, Theme.Muted));
        if (store == null) return;
        foreach (var id in store.GetValueNames())
        {
            if (store.GetValue(id) is not string[] { Length: 2 } fields || id.Length != 64) continue;
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var badge = Ui.IconBadge("\uE8EA", Theme.Blue, 42);
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            var revoke = Ui.Action("\uE74D", "Erişimi kaldır", Ui.Style("Ghost"));
            revoke.Padding = new Thickness(14, 8, 14, 8);
            System.Windows.Automation.AutomationProperties.SetName(revoke, $"{fields[0]} telefonunun erişimini kaldır");
            DockPanel.SetDock(revoke, Dock.Right);
            row.Children.Add(revoke);
            var text = new StackPanel { Margin = new Thickness(14, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Label(fields[0], 15, weight: FontWeights.SemiBold));
            text.Children.Add(new TextBlock { Text = Ui.Groups(id[..16]), FontFamily = Theme.Mono, FontSize = 12, Foreground = Theme.Muted });
            row.Children.Add(text);
            revoke.Click += (_, _) =>
            {
                try
                {
                    Remove(id);
                    History.Add("Telefon erişimi kaldırıldı", fields[0]);
                    SessionHost.Current?.EndIfPhone(id, "Telefonun erişimi kaldırıldı.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                { MessageBox.Show("Telefon kaydı güncellenemedi."); }
            };
            Children.Add(new Border { Child = row, Background = Theme.Faint, BorderBrush = Theme.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10, 10, 10), Margin = new Thickness(0, 0, 0, 10) });
        }
        Motion.Stagger(this, 40);
    }
}
