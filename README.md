<div align="center">

<img src="assets/icon-1024.png" alt="AISEC" width="120">

# AISEC

### Android'den Windows'a Güvenli Uzak Bağlantı

Cihazlar karşılıklı imzalı bir eşleştirmeyle tanışır, görüntü ve kontrol WebRTC üzerinden **uçtan uca şifreli** akar.
Sunucu yalnızca buluşma noktasıdır; ekran trafiğini hiçbir zaman görmez.

![.NET](https://img.shields.io/badge/.NET_10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![Kotlin](https://img.shields.io/badge/Kotlin-7F52FF?style=for-the-badge&logo=kotlin&logoColor=white)
![Jetpack Compose](https://img.shields.io/badge/Jetpack_Compose-4285F4?style=for-the-badge&logo=jetpackcompose&logoColor=white)
![WebRTC](https://img.shields.io/badge/WebRTC-333333?style=for-the-badge&logo=webrtc&logoColor=white)

</div>

---

## 🧩 Bileşenler

| Klasör | Açıklama |
|---|---|
| 🖥️ `windows/` | Windows ajanı (.NET 10, WPF). Durum merkezi, davet kodu, onay penceresi, CNG bilgisayar anahtarı, ekran yakalama, oturum bildirimi, imzalı güncelleme |
| 📱 `android/` | Android uygulaması (Kotlin, Jetpack Compose, Material 3, minSdk 29). Kimlik anahtarı Android Keystore'da tutulur |
| 🌐 `server/` | Buluşma servisi: ASP.NET Core minimal API ve aynı uç noktaların PHP sürümü (`server/php`) |
| 🧪 `tests/` | Eşleştirme, oturum ve WebRTC taşıma testleri |
| 🛠️ `tools/` | Sürüm derleme, güncelleme imzalama (`tools/Release`) ve FTPS yükleme betikleri |
| 📐 `docs/MIMARI.md` | Mimari, tasarım kararları ve tehdit modeli |

## 🔐 Güvenlik Modeli

- **Donanıma bağlı kimlik:** Her cihazın dışa aktarılamaz kendi anahtar çifti vardır (Windows CNG / Android Keystore).
- **İmzalı eşleştirme:** Kısa ömürlü davet koduyla yapılır, iki taraf da birbirini imzayla doğrular.
- **Kör sunucu:** Servis ekran veya giriş trafiği taşımaz, gizli anahtar tutmaz. Kötü niyetli bir servis bile eşleştirmenin gizliliğini bozamaz.
- **Görünür oturum:** Bağlantı Windows'ta her zaman bildirilir ve yerel olarak kesilebilir.

Ayrıntılar için [docs/MIMARI.md](docs/MIMARI.md) dosyasına bakın.

## 📋 Gereksinimler

- .NET 10 SDK
- JDK 17, Gradle 8.9, Android SDK Platform 35
- Node.js (yalnızca `tests/transport` için)

## 🚀 Geliştirme

**Servis** (birinci terminal):

```powershell
dotnet run --project server/Service.csproj -- --urls http://127.0.0.1:5088
```

**Windows ajanı** (ikinci terminal):

```powershell
$env:AISEC_SERVICE = "http://127.0.0.1:5088"
dotnet run --project windows/Agent.csproj
```

**Android** (USB hata ayıklaması açık cihaza kurar):

```bash
cd android
gradle :app:assembleDebug
gradle :app:installDebug
```

> [!IMPORTANT]
> Telefonun servise erişebilmesi için geçerli TLS sertifikalı bir HTTPS adresi gerekir.

İsteğe bağlı TURN sunucusu ortam değişkenleriyle verilir: `TURN_URL`, `TURN_USER`, `TURN_PASSWORD`.

## 📦 Sürüm Yayınlama

```powershell
./tools/publish.ps1 -Version 0.6.0 -Build 60 -Notes "Sürüm notları"
./tools/upload-ftp.ps1 -User <ftp-kullanıcısı> -FtpHost <ftp-sunucusu>
```

Release imza anahtarı ve parolası depo dışında tutulur (`%USERPROFILE%\aisec-release`).

## 📄 Lisans

Tüm hakları saklıdır. Bu depo yalnızca inceleme ve portfolyo amacıyla yayınlanmıştır. Ayrıntılar için [LICENSE](LICENSE) dosyasına bakın.

---

<div align="center">

**RERO** · Diyarbakır, Türkiye

[![GitHub](https://img.shields.io/badge/GitHub-WHY--RERO-181717?style=flat-square&logo=github)](https://github.com/WHY-RERO)
[![Web](https://img.shields.io/badge/Web-why--reronuzzz.com-0A66C2?style=flat-square&logo=googlechrome&logoColor=white)](https://why-reronuzzz.com)

</div>
