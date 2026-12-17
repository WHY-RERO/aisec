<div align="center">

<img src="assets/icon-1024.png" alt="AISEC" width="120">

# AISEC

### Secure Remote Access from Android to Windows

Devices are introduced through mutually signed pairing; screen and input flow over WebRTC with **end-to-end encryption**.
The server is only a rendezvous point and never sees screen traffic.

![.NET](https://img.shields.io/badge/.NET_10-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![Kotlin](https://img.shields.io/badge/Kotlin-7F52FF?style=for-the-badge&logo=kotlin&logoColor=white)
![Jetpack Compose](https://img.shields.io/badge/Jetpack_Compose-4285F4?style=for-the-badge&logo=jetpackcompose&logoColor=white)
![WebRTC](https://img.shields.io/badge/WebRTC-333333?style=for-the-badge&logo=webrtc&logoColor=white)

</div>

---

## 🧩 Components

| Folder | Description |
|---|---|
| 🖥️ `windows/` | Windows agent (.NET 10, WPF). Status center, invitation code, approval dialog, CNG machine key, screen capture, session notice, signed updates |
| 📱 `android/` | Android app (Kotlin, Jetpack Compose, Material 3, minSdk 29). Identity key stored in Android Keystore |
| 🌐 `server/` | Rendezvous service: ASP.NET Core minimal API plus a PHP implementation of the same endpoints (`server/php`) |
| 🧪 `tests/` | Pairing, session and WebRTC transport tests |
| 🛠️ `tools/` | Release build, update signing (`tools/Release`) and FTPS upload scripts |
| 📐 `docs/MIMARI.md` | Architecture, design decisions and threat model (Turkish) |

## 🔐 Security Model

- **Hardware-bound identity:** Every device has its own non-exportable key pair (Windows CNG / Android Keystore).
- **Signed pairing:** Done with a short-lived invitation code; both sides verify each other by signature.
- **Blind server:** The service never carries screen or input traffic and holds no secret keys. Even a malicious service cannot break pairing confidentiality.
- **Visible sessions:** Every connection is always announced on Windows and can be terminated locally.

See [docs/MIMARI.md](docs/MIMARI.md) for details.

## 📋 Requirements

- .NET 10 SDK
- JDK 17, Gradle 8.9, Android SDK Platform 35
- Node.js (only for `tests/transport`)

## 🚀 Development

**Service** (first terminal):

```powershell
dotnet run --project server/Service.csproj -- --urls http://127.0.0.1:5088
```

**Windows agent** (second terminal):

```powershell
$env:AISEC_SERVICE = "http://127.0.0.1:5088"
dotnet run --project windows/Agent.csproj
```

**Android** (installs to a device with USB debugging enabled):

```bash
cd android
gradle :app:assembleDebug
gradle :app:installDebug
```

> [!IMPORTANT]
> The phone needs an HTTPS address with a valid TLS certificate to reach the service.

An optional TURN server is configured through environment variables: `TURN_URL`, `TURN_USER`, `TURN_PASSWORD`.

## 📦 Releasing

```powershell
./tools/publish.ps1 -Version 0.6.0 -Build 60 -Notes "Release notes"
./tools/upload-ftp.ps1 -User <ftp-user> -FtpHost <ftp-host>
```

The release signing key and its password are kept outside the repository (`%USERPROFILE%\aisec-release`).

## 📄 License

All rights reserved. This repository is published for viewing and portfolio purposes only. See [LICENSE](LICENSE) for details.

---

<div align="center">

**RERO** · Diyarbakır, Türkiye

[![GitHub](https://img.shields.io/badge/GitHub-WHY--RERO-181717?style=flat-square&logo=github)](https://github.com/WHY-RERO)
[![Web](https://img.shields.io/badge/Web-why--reronuzzz.com-0A66C2?style=flat-square&logo=googlechrome&logoColor=white)](https://why-reronuzzz.com)

</div>
