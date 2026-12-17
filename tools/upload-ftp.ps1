param(
    [Parameter(Mandatory)] [string] $User,
    [Parameter(Mandatory)] [string] $FtpHost,
    [string] $Site = "",
    [string] $Service = "https://baglanti.evacore-ai.com"
)
$ErrorActionPreference = "Stop"
if (-not $Site) { $Site = (Get-ChildItem (Join-Path $PSScriptRoot "..\dist") -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1).FullName + "\site" }
$curl = "$env:SystemRoot\System32\curl.exe"
$Site = (Resolve-Path $Site).Path

$secure = Read-Host "FTP şifresi ($User)" -AsSecureString
$plain = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
$config = Join-Path $env:TEMP ("aisec-ftp-" + [guid]::NewGuid() + ".cfg")
[IO.File]::WriteAllText($config, "user = `"$($User):$($plain.Replace('\', '\\').Replace('"', '\"'))`"",
    (New-Object System.Text.UTF8Encoding $false))
$plain = $null

try {
    Write-Host "Giriş deneniyor..."
    $listing = & $curl -K $config --ssl-reqd -s -S --connect-timeout 15 --list-only "ftp://$FtpHost/"
    if ($LASTEXITCODE) { throw "FTP girişi başarısız (kod $LASTEXITCODE). Kullanıcı adı ve şifreyi kontrol edin." }
    Write-Host "Kök klasör: $($listing -join ', ')"

    $candidates = @("", "baglanti.evacore-ai.com/", "public_html/baglanti/", "baglanti/", "public_html/baglanti.evacore-ai.com/",
                    "domains/baglanti.evacore-ai.com/public_html/", "public_html/")
    $target = $null
    foreach ($path in $candidates) {
        $health = & $curl -K $config --ssl-reqd -s --connect-timeout 15 "ftp://$FtpHost/${path}v1/health"
        if (-not $LASTEXITCODE -and "$health".Trim() -eq "aisec-ready-v1") { $target = $path; break }
    }
    if ($null -eq $target) { throw "v1/health dosyasını içeren klasör bulunamadı." }
    Write-Host "Hedef klasör: /$target"

    $files = Get-ChildItem $Site -Recurse -File -Force | Where-Object { $_.Name -ne "router.php" }
    foreach ($file in $files) {
        $relative = $file.FullName.Substring($Site.Length + 1).Replace('\', '/')
        Write-Host ("Yükleniyor: {0} ({1:N0} KB)" -f $relative, ($file.Length / 1KB))
        & $curl -K $config --ssl-reqd -s -S --connect-timeout 15 --ftp-create-dirs -T $file.FullName "ftp://$FtpHost/$target$relative"
        if ($LASTEXITCODE) { throw "$relative yüklenemedi (kod $LASTEXITCODE)." }
    }
}
finally { Remove-Item $config -Force -ErrorAction SilentlyContinue }

Write-Host "`nSunucu denetleniyor..."
$room = -join ((1..32) | ForEach-Object { '0123456789ABCDEF'[(Get-Random -Maximum 16)] })
$checks = @(
    @("Sağlık", "200", @("$Service/v1/health")),
    @("Windows güncelleme", "200", @("$Service/updates/windows.json")),
    @("Android güncelleme", "200", @("$Service/updates/android.json")),
    @("Eşleştirme (yaz)", "204", @("-X", "PUT", "--data-binary", "deneme", "$Service/v1/pair/$room/response")),
    @("Eşleştirme (oku)", "200", @("$Service/v1/pair/$room/response"))
)
foreach ($check in $checks) {
    $arguments = @("-s", "-o", "NUL", "-w", "%{http_code}") + $check[2]
    $code = & $curl @arguments
    $mark = if ($code -eq $check[1]) { "TAMAM" } else { "HATA" }
    Write-Host ("{0,-20} {1}  ({2})" -f $check[0], $mark, $code)
}
