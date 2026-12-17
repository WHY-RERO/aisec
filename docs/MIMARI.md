# Mimari, kararlar ve tehdit modeli

AISEC'in bileşenleri, tasarım kararları ve tehdit modeli.

## Bileşenler

```
 Android (Kotlin, Compose)              Servis (ASP.NET Core)               Windows ajanı (.NET 10, WPF)
 ┌──────────────────────────┐   HTTPS   ┌──────────────────────────┐  HTTPS  ┌──────────────────────────┐
 │ Bilgisayar listesi       │──────────▶│ /v1/health               │◀────────│ Durum merkezi            │
 │ Eşleştirme akışı         │           │ /v1/pair/{oda}/{alan}    │         │ Davet kodu, onay penceresi│
 │ Android Keystore anahtarı│           │  (3 dk, tek yazım)       │         │ CNG bilgisayar anahtarı  │
 └──────────┬───────────────┘           │ [sonra] oturum sinyali,  │         │ Onaylı telefonlar (HKCU) │
            │                           │  çevrimiçi durumu, TURN  │         └──────────┬───────────────┘
            │                           └──────────────────────────┘                    │
            └──────────── [sonra] WebRTC (DTLS-SRTP / SCTP veri kanalı), uçtan uca ──────┘
```

- **Windows ajanı:** WPF, .NET 10. Görünür pencere, (sonra) tepsi simgesi, ekran yakalama (Windows.Graphics.Capture), giriş enjeksiyonu (SendInput), kilitleme (LockWorkStation).
- **Android:** Kotlin + Jetpack Compose + Material 3, minSdk 29. Kimlik anahtarı Android Keystore'da, dışa aktarılamaz.
- **Servis:** ASP.NET Core minimal API. Yalnızca buluşma noktasıdır; ekran/giriş trafiği taşımaz ve gizli anahtar tutmaz.
- **Medya/kontrol kanalı (sonraki aşama):** WebRTC. Doğrudan yol yoksa TURN aktarımı. TURN hizmeti üründe yoktur; işletimi ayrı karardır.

### Teknoloji seçimi gerekçesi

| Seçim | Artı | Eksi |
|---|---|---|
| .NET 10 + WPF (Windows) | Win32/WinRT API'lerine doğrudan erişim, CNG, tek dil sunucu ile ortak | Yalnızca Windows; WPF arayüzü eski stil |
| Kotlin + Compose (Android) | Platformun önerilen yığını, Keystore, TalkBack desteği | Ayrı dil/kod tabanı |
| ASP.NET Core servis | Windows koduyla ortak sınıflar (testler aynı dosyaları kullanıyor) | Barındırma ve TLS ayrı iş |
| WebRTC | NAT geçişi, zorunlu şifreleme (DTLS), tarayıcıda denenebilir | Yerel uygulamalarda kütüphane gerekir (Windows'ta libwebrtc/SIPSorcery, Android'de libwebrtc); boyut ve bakım yükü |

## Eşleştirme protokolü (uygulanan)

1. Windows 128 bitlik rastgele davet kodu `C` üretir (2 dk, tek kullanımlık). Kod ekranda gösterilir; telefona kullanıcı aktarır.
2. Oda adı `R = HEX(SHA-256("AISEC-RID-1." + C))[0..32]`. Servis yalnızca `R`'yi görür.
3. Telefon, Keystore'daki P-256 anahtarıyla `"AISEC-PAIR-1." + C + "." + B64(ad) + "." + B64(SPKI)` imzalar ve `PUT /v1/pair/R/response` ile bırakır.
4. Windows odayı yoklar, imzayı `C` ile doğrular, telefon adını ve kimliğinin ilk 16 hanesini gösterip **kullanıcı onayı** ister.
5. Onaylanırsa davet tüketilir. Windows, CNG'deki bilgisayar anahtarıyla `"AISEC-ACCEPT-1." + C + "." + HEX(SHA-256(telefon SPKI)) + "." + B64(bilgisayar adı) + "." + B64(bilgisayar SPKI)` imzalar ve `PUT /v1/pair/R/accept` ile bırakır, ardından telefonu kaydeder.
6. Telefon kabulü okur (oda kapanır), imzayı kendi `C`'si ve kendi anahtar özetiyle doğrular, bilgisayarı açık anahtarıyla kaydeder.

Her iki imza da servisin bilmediği `C`'ye bağlıdır. Servis veya ağdaki saldırgan kendi anahtarını araya sokamaz; yapabileceği en fazla mesajı bozmak ya da düşürmektir (eşleştirme başarısız olur). Farklı bağlam önekleri yanıtın kabul yerine (veya tersi) kullanılmasını engeller.

## Tehdit modeli

**Korunan varlıklar:** bilgisayarın ekranı ve girişi, dosyalar, eşleştirme anahtarları, bağlantı geçmişi.

| Tehdit | Önlem | Durum |
|---|---|---|
| Servis veya ağ saldırganının sahte telefon/bilgisayar eşleştirmesi | İmzalar servisin görmediği 128 bit koda bağlı; Windows'ta açık kullanıcı onayı | Uygulandı |
| Kodun ekrandan okunup başkasınca kullanılması | 2 dk süre, tek kullanım, Windows'ta ad ve kimlik gösterilerek onay | Uygulandı |
| Yanıtın tekrar oynatılması | Kod tüketilir; oda tek yazımlık ve 3 dk ömürlü | Uygulandı |
| Özel anahtarın çalınması | Android Keystore ve Windows CNG, dışa aktarılamaz anahtar; anahtar loglanmaz | Uygulandı (donanım destekli Keystore cihaza bağlı) |
| Posta kutusunu doldurma/DoS | IP başına 120 istek/dk, en çok 10.000 oda, 1 KB mesaj | Uygulandı; ters vekil arkasında IP ayarı gerekir |
| Fark edilmeden uzaktan oturum | Windows'ta görünür bildirim, yerel kesme, acil kısayol | **Sonraki aşama** |
| İptal edilmiş telefonun bağlanması | Her oturum açılışında onaylı telefon listesinin denetlenmesi | **Sonraki aşama** (oturum yok) |
| Aynı Windows hesabında çalışan kötü yazılım | Kapsam dışı: o hesabın yazılımları güvenilir kabul edilir (kayıt defteri ve CNG kullanıcı kapsamlı) | Varsayım |
| Telefonun fiziksel olarak ele geçirilmesi | (Sonra) bağlantıdan önce biyometrik/ekran kilidi doğrulaması | Planlı |

**Varsayımlar:** kullanıcı her iki cihazın da sahibidir; Windows hesabı ve Android cihazı ele geçirilmemiştir; servis TLS sertifikası geçerlidir (sertifika sabitleme yok); servis kötü niyetli olsa bile eşleştirmenin gizliliği bozulmaz, yalnızca kullanılabilirliği etkilenir.

**Bilinçli olarak yapılmayanlar:** güç düğmesi gibi fiziksel kontrolleri engelleme, oturum bildirimini gizleme, Windows oturum açma ekranını/UAC'yi atlatma, Android'de sessiz kurulum.

## MVP ve aşamalar

| Aşama | İçerik | Durum |
|---|---|---|
| 0 | İskeletler, sağlık uç noktası, tarayıcıda WebRTC denemesi | Tamam |
| 1 | Davet kodu, telefon kimliği, karşılıklı imzalı eşleştirme, posta kutusu | **Tamam (gerçek telefonda doğrulanmadı)** |
| 2 | Kimliği doğrulanmış oturum isteği, Windows'ta görünür oturum bildirimi + yerel kesme + acil kısayol, kilitleme, bağlantı geçmişi, çevrimiçi durumu | Sırada |
| 3 | Ekran görüntüleme (WebRTC video), fare/dokunmatik/klavye, çoklu monitör | Planlı |
| 4 | Dosya aktarımı, pano, ses, sistem durumu, gizlilik modu, uyku engelleme | Planlı |
| 5 | İmzalı güncelleme sistemi (Windows yerinde kurulum + geri dönüş, Android normal kurulum akışı), tepsi simgesi, başlangıçta çalışma | Planlı |

## Açık noktalar ve verilen kararlar

- **QR kod:** Kod şimdilik elle giriliyor (32 onaltılık karakter). QR için Windows'ta kodlayıcı ve Android'de kamera izni/kütüphane gerekecek; aşama 2 ile birlikte ele alınacak. QR yalnızca aynı `C`'yi taşıyacağı için protokol değişmez.
- **Telefon tarafında iptal:** Telefonda “Kaldır” yalnızca yerel kaydı siler. Bilgisayara bildirim, oturum kanalı gelince eklenecek; o zamana kadar Windows'ta da kaldırılması gerekir (arayüz bunu söylüyor).
- **Servis adresi:** Varsayılan `https://baglanti.evacore-ai.com`. Bu sürüm sunucuya dağıtılmadı; yeni uç noktaların orada çalışması için güncel servisin yayımlanması gerekir.
- **Token yaşam süresi:** Eşleştirme kalıcı açık anahtar kaydıdır (kullanıcı iptal edene kadar). Oturum için kısa ömürlü, imzayla alınan oturum yetkisi aşama 2'de tanımlanacak.
