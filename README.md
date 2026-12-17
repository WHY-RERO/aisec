# AISEC

Android telefondan Windows bilgisayara güvenli uzak bağlantı. Cihazlar karşılıklı imzalı bir eşleştirmeyle tanışır, görüntü ve kontrol WebRTC üzerinden uçtan uca şifreli akar; sunucu yalnızca buluşma noktasıdır.

![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Kotlin](https://img.shields.io/badge/Kotlin-Jetpack%20Compose-7F52FF?logo=kotlin&logoColor=white)
![WebRTC](https://img.shields.io/badge/WebRTC-DTLS--SRTP-333)

## Bileşenler

| Klasör | Açıklama |
|---|---|
| `windows/` | Windows ajanı — .NET 10, WPF. Durum merkezi, davet kodu, onay penceresi, CNG bilgisayar anahtarı, ekran yakalama, oturum bildirimi, imzalı güncelleme |
| `android/` | Android uygulaması — Kotlin, Jetpack Compose, Material 3 (minSdk 29). Kimlik anahtarı Android Keystore'da tutulur |
| `server/` | Buluşma servisi — ASP.NET Core minimal API ve aynı uç noktaların PHP sürümü (`server/php`) |
| `tests/` | Eşleştirme, oturum ve WebRTC taşıma testleri |
| `tools/` | Sürüm derleme, güncelleme imzalama (`tools/Release`) ve FTPS yükleme betikleri |
| `docs/MIMARI.md` | Mimari, tasarım kararları ve tehdit modeli |

## Güvenlik modeli

- Her cihazın kendi dışa aktarılamaz anahtar çifti vardır (Windows CNG / Android Keystore).
- Eşleştirme kısa ömürlü bir davet koduyla yapılır ve iki taraf da birbirini imzayla doğrular.
- Servis ekran veya giriş trafiği taşımaz, gizli anahtar tutmaz; kötü niyetli bir servis bile eşleştirmenin gizliliğini bozamaz.
- Oturum Windows'ta her zaman görünür şekilde bildirilir ve yerel olarak kesilebilir.

Ayrıntılar: [docs/MIMARI.md](docs/MIMARI.md)

## Gereksinimler

- .NET 10 SDK
- JDK 17, Gradle 8.9, Android SDK Platform 35
- Node.js (yalnızca `tests/transport` için)

## Geliştirme

Servis ve Windows ajanı (iki ayrı terminalde):

```powershell
dotnet run --project server/Service.csproj -- --urls http://127.0.0.1:5088
$env:AISEC_SERVICE = "http://127.0.0.1:5088"
dotnet run --project windows/Agent.csproj
```

Android:

```bash
cd android
gradle :app:assembleDebug
gradle :app:installDebug   # USB hata ayıklaması açık cihaza kurar
```

> Telefonun servise erişebilmesi için geçerli TLS sertifikalı bir HTTPS adresi gerekir.

İsteğe bağlı TURN sunucusu ortam değişkenleriyle verilir: `TURN_URL`, `TURN_USER`, `TURN_PASSWORD`.

## Sürüm yayınlama

```powershell
./tools/publish.ps1 -Version 0.6.0 -Build 60 -Notes "Sürüm notları"
./tools/upload-ftp.ps1 -User <ftp-kullanıcısı> -FtpHost <ftp-sunucusu>
```

Release imza anahtarı ve parolası depo dışında tutulur (`%USERPROFILE%\aisec-release`).

## Geliştirici

**RERO** · Diyarbakır, Türkiye
GitHub: [@WHY-RERO](https://github.com/WHY-RERO) · Web: [why-reronuzzz.com](https://why-reronuzzz.com)
