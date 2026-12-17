param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [int] $Build,
    [Parameter(Mandatory)] [string] $Notes,
    [string] $Service = "https://baglanti.evacore-ai.com",
    [string] $Out = "",
    [string] $Tools = "$env:USERPROFILE\android-tools"
)
$ErrorActionPreference = "Stop"
if (-not $Out) { $Out = Join-Path $PSScriptRoot "..\dist\$Version" }
$root = Resolve-Path "$PSScriptRoot\.."
New-Item -ItemType Directory -Force "$Out\site\updates" | Out-Null
$Out = Resolve-Path $Out

dotnet publish "$root\windows\Agent.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:Version=$Version -o "$Out\windows-build" | Out-Null
if ($LASTEXITCODE) { throw "Windows derlemesi başarısız." }
Copy-Item "$Out\windows-build\AISEC.exe" "$Out\AISEC-Windows.exe" -Force

$env:JAVA_HOME = (Get-ChildItem "$Tools" -Directory -Filter "jdk-17*" | Select-Object -First 1).FullName
$env:ANDROID_HOME = "$Tools\sdk"
Push-Location "$root\android"
& "$Tools\gradle-8.9\bin\gradle.bat" :app:assembleRelease --no-daemon --console=plain -q "-PaisecBuild=$Build" "-PaisecVersion=$Version"
$gradle = $LASTEXITCODE
Pop-Location
if ($gradle) { throw "Android derlemesi başarısız." }
Copy-Item "$root\android\app\build\outputs\apk\release\app-release.apk" "$Out\AISEC.apk" -Force

$exe = "AISEC-Windows-$Version.exe"; $apk = "AISEC-$Version.apk"
Copy-Item "$Out\AISEC-Windows.exe" "$Out\site\updates\$exe" -Force
Copy-Item "$Out\AISEC.apk" "$Out\site\updates\$apk" -Force
$release = "$root\tools\Release\Release.csproj"
dotnet run --project $release -- sign windows $Version $Build "$Out\site\updates\$exe" "$Service/updates/$exe" $Notes "$Out\site\updates" | Out-Null
dotnet run --project $release -- sign android $Version $Build "$Out\site\updates\$apk" "$Service/updates/$apk" $Notes "$Out\site\updates" | Out-Null
if ($LASTEXITCODE) { throw "İmzalama başarısız." }
Copy-Item "$root\server\php\*" "$Out\site" -Recurse -Force -Exclude router.php
Copy-Item "$root\server\php\.htaccess" "$Out\site" -Force
Get-ChildItem -Recurse "$Out\site" -File | Select-Object @{n='Dosya';e={$_.FullName.Substring("$Out\site".Length)}}, Length
