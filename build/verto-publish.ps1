<#
.SYNOPSIS
  Verto: publish paket mandiri Windows x64 (self-contained, folder, bukan single-file).

.DESCRIPTION
  Meniru resep publish Windows upstream tanpa installer Filee aslinya:
    dotnet publish Filee.App + Filee.Cli, Release, win-x64, self-contained, ReadyToRun.
  Lalu:
    - Apphost diganti nama jadi Verto.exe. Bila AssemblyName masih Filee,
      Filee.dll/deps.json TIDAK diganti nama (apphost mencari dll dari nama
      tertanam di dalamnya), jadi tidak ada referensi internal yang putus.
      Bila assembly sudah diganti nama jadi Verto, Verto.exe/Verto.dll hasil
      publish dipakai apa adanya. Skrip mendeteksi keduanya.
    - filee-cli.exe/verto-cli.exe jadi verto-cli.exe + shim cli\verto.cmd.
    - engines\rhwp disalin dari clone (sudah di-fetch, lengkap dengan DLL VC++ runtime).
    - DLL VC++ runtime juga disalin ke samping Verto.exe (untuk unhwp.dll), seperti
      -RuntimeTo upstream. Tanpa ini rhwp/unhwp gagal di PC tanpa VC++ Redistributable.
    - *.pdb, *.lib (import library native, mis. onnxruntime_providers_azure.lib
      sekitar 22 MB), dan XML dokumentasi (XML yang berdampingan dengan DLL
      se-nama) dibuang dari payload, ukuran folder diukur, file diverifikasi.
    - Gerbang keras native engine: onnxruntime.dll, pdfium.dll, unhwp.dll,
      Magick.Native*.dll, libSkiaSharp.dll, libHarfBuzzSharp.dll, dan
      engines\rhwp\rhwp.exe wajib ada. Satu saja hilang, publish GAGAL
      (bukan warning), supaya zip tidak terbit dengan fitur mati diam-diam.
    - Font Noto wajib sudah ter-fetch (build/fetch-fonts.ps1) sebelum publish,
      karena font tertanam di assembly saat build. Tanpa itu publish GAGAL
      dengan instruksi, bukan diam-diam jatuh ke font sistem.
      build/verto-release.ps1 menjalankan fetch-fonts sebagai langkahnya.

  Yang SENGAJA tidak dilakukan skrip ini:
    - Tidak membuat marker filee.portable (mode portable mematikan menu klik kanan
      dan startup, dan mengaktifkan self-update ke Filee upstream). Artinya
      payload ini BUKAN portable: menjalankan Verto.exe dari folder payload
      mendaftarkan startup dan menu klik kanan Verto sendiri (flag
      FileeRelease selalu hidup) dan memakai data di %APPDATA%\Verto.
    - Tidak membuat uninstall.exe (itu penanda "installed" untuk updater upstream).
    - Tidak menulis registry, shortcut, atau PATH. Itu build\verto-integrate.ps1,
      dijalankan terpisah sesudah persetujuan eksplisit.
    - Tidak membuat installer Filee asli (src/Filee.Setup): installer itu memakai
      GUID uninstall, folder, dan nama Filee asli, bisa menimpa Filee asli Juan.

.PARAMETER Zip
  Zip payload saja, namanya Verto-<versi>-win-x64-payload.zip (tanpa
  installer, dan BUKAN portable: lihat catatan marker di atas). Zip rilis
  publik yang berisi installer per-user + payload + SHA256SUMS.txt +
  PANDUAN-INSTALL.md dibuat satu perintah oleh build/verto-release.ps1
  sebagai Verto-<versi>-win-x64.zip. Nama keduanya sengaja dibedakan
  supaya tidak tertukar, dan kata portable tidak dipakai lagi karena
  payload mendaftarkan integrasi saat dijalankan.

.EXAMPLE
  pwsh build\verto-publish.ps1
  pwsh build\verto-publish.ps1 -Zip
#>
[CmdletBinding()]
param(
    [string]$Version = '1.0.0',
    [string]$OutputRoot,
    [switch]$SkipCli,
    [switch]$Zip
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $OutputRoot) { $OutputRoot = Join-Path $root 'Releases' }
$label = ($Version -split '\.')[0..1] -join '.'
$out = Join-Path $OutputRoot "Verto-$label-win-x64"
if (Test-Path -LiteralPath $out) {
    throw "Folder tujuan sudah ada: $out`nSkrip ini tidak menghapus apa pun. Pindahkan/ganti nama folder itu dulu, atau pakai -OutputRoot lain."
}
$rhwpSource = Join-Path $root 'engines\rhwp'
if (-not (Test-Path -LiteralPath (Join-Path $rhwpSource 'rhwp.exe'))) {
    throw "engines\rhwp\rhwp.exe tidak ada di clone. Jalankan dulu: pwsh build\fetch-engines.ps1 -Only rhwp"
}
# Font Noto tertanam di assembly saat build (AvaloniaResource), jadi harus
# ada SEBELUM publish. Daftar ini cermin build/fetch-fonts.ps1; gerbang ini
# yang membuat klaim font di THIRD-PARTY-NOTICES.md benar untuk bundle.
$fontDir = Join-Path $root 'src\Filee.App\Assets\Fonts'
$fontNames = @(
    'NotoSans-Regular.ttf', 'NotoSans-Medium.ttf', 'NotoSans-Bold.ttf',
    'NotoSansArabic-Regular.ttf', 'NotoSansArabic-Medium.ttf', 'NotoSansArabic-Bold.ttf',
    'NotoSansDevanagari-Regular.ttf', 'NotoSansDevanagari-Medium.ttf', 'NotoSansDevanagari-Bold.ttf',
    'NotoSansBengali-Regular.ttf', 'NotoSansBengali-Medium.ttf', 'NotoSansBengali-Bold.ttf',
    'NotoSansThai-Regular.ttf', 'NotoSansThai-Medium.ttf', 'NotoSansThai-Bold.ttf',
    'NotoSansJP-Regular.otf', 'NotoSansJP-Bold.otf',
    'NotoSansKR-Regular.otf', 'NotoSansKR-Bold.otf',
    'NotoSansSC-Regular.otf', 'NotoSansSC-Bold.otf'
)
$missingFonts = @($fontNames | Where-Object { -not (Test-Path -LiteralPath (Join-Path $fontDir $_)) })
if ($missingFonts.Count -gt 0) {
    throw ("Font Noto belum lengkap di $fontDir (hilang: $($missingFonts -join ', ')). " +
        'Jalankan dulu: pwsh build/fetch-fonts.ps1, lalu ulangi publish. ' +
        'Publish sengaja gagal di sini supaya bundle tidak diam-diam tanpa font Noto.')
}

function Invoke-Checked([string]$what, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$what gagal, exit code $LASTEXITCODE" }
}

# Identitas Verto sudah final (data %APPDATA%\Verto, registry Verto,
# single-instance Verto), jadi flag registrasi selalu hidup. Tanpa ini
# SystemIntegrationService.RegistrationEnabled false dan toggle startup
# di pengaturan tidak pernah menulis entri Run.
$releaseFlag = @('-p:FileeRelease=true')

New-Item -ItemType Directory -Force -Path $out | Out-Null

Invoke-Checked 'dotnet publish (app)' {
    dotnet publish (Join-Path $root 'src\Filee.App\Filee.App.csproj') -c Release -r win-x64 --self-contained true `
        "-p:Version=$Version" -p:PublishReadyToRun=true @releaseFlag -o $out
}
if (-not $SkipCli) {
    Invoke-Checked 'dotnet publish (cli)' {
        dotnet publish (Join-Path $root 'src\Filee.Cli\Filee.Cli.csproj') -c Release -r win-x64 --self-contained true `
            "-p:Version=$Version" -p:PublishReadyToRun=true @releaseFlag -o $out
    }
}

# Ganti nama apphost saja. Dll terkelola (Filee.dll atau Verto.dll, mengikuti
# AssemblyName saat publish) tidak diganti nama: apphost .NET mencarinya dari
# nama yang tertanam di dalamnya, bukan dari nama exe-nya sendiri.
$assemblyBase = if (Test-Path -LiteralPath (Join-Path $out 'Verto.dll')) { 'Verto' } else { 'Filee' }
if (Test-Path -LiteralPath (Join-Path $out 'Filee.exe')) {
    Move-Item -LiteralPath (Join-Path $out 'Filee.exe') -Destination (Join-Path $out 'Verto.exe')
}
elseif (-not (Test-Path -LiteralPath (Join-Path $out 'Verto.exe'))) {
    throw 'Apphost tidak ketemu di hasil publish: Filee.exe maupun Verto.exe tidak ada.'
}
if (-not $SkipCli) {
    if (Test-Path -LiteralPath (Join-Path $out 'filee-cli.exe')) {
        Move-Item -LiteralPath (Join-Path $out 'filee-cli.exe') -Destination (Join-Path $out 'verto-cli.exe')
    }
    elseif (-not (Test-Path -LiteralPath (Join-Path $out 'verto-cli.exe'))) {
        throw 'CLI tidak ketemu di hasil publish: filee-cli.exe maupun verto-cli.exe tidak ada.'
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $out 'cli') | Out-Null
    Set-Content -LiteralPath (Join-Path $out 'cli\verto.cmd') "@`"%~dp0..\verto-cli.exe`" %*" -Encoding ascii
}

# Engine eksternal satu-satunya di scope Verto: rhwp (DOCX/HWP ke PDF).
# 7-Zip upstream tidak dibawa (arsip di luar scope 10 converter).
New-Item -ItemType Directory -Force -Path (Join-Path $out 'engines') | Out-Null
Copy-Item -LiteralPath $rhwpSource -Destination (Join-Path $out 'engines\rhwp') -Recurse
# VC++ runtime ke samping Verto.exe juga (unhwp.dll mengimpor VCRUNTIME140.dll).
Copy-Item -Path (Join-Path $rhwpSource '*.dll') -Destination $out -Force

# Simbol debug, import library native, dan XML dokumentasi tidak berguna
# untuk pemakai. *.lib terbesar onnxruntime_providers_azure.lib (~22 MB).
# XML hanya dibuang bila berdampingan dengan DLL se-nama (XML dokumentasi
# hasil GenerateDocumentationFile); XML lain yang mungkin dibutuhkan
# runtime tidak disentuh.
Get-ChildItem -LiteralPath $out -Recurse -File -Include '*.pdb', '*.lib' | Remove-Item
Get-ChildItem -LiteralPath $out -Recurse -File -Filter '*.xml' | Where-Object {
    Test-Path -LiteralPath ([IO.Path]::ChangeExtension($_.FullName, '.dll'))
} | Remove-Item

# Verifikasi file wajib.
$required = @(
    'Verto.exe', "$assemblyBase.dll", "$assemblyBase.deps.json", "$assemblyBase.runtimeconfig.json",
    'vcruntime140.dll', 'engines\rhwp\rhwp.exe', 'engines\rhwp\msvcp140.dll',
    'engines\rhwp\vcruntime140.dll', 'LICENSE', 'THIRD-PARTY-NOTICES.md'
)
foreach ($name in @('LICENSE', 'THIRD-PARTY-NOTICES.md')) {
    $source = Join-Path $root $name
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $out -Force }
}
$missing = @($required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $out $_)) })
if ($missing.Count -gt 0) { throw "File wajib hilang dari paket: $($missing -join ', ')" }
# Gerbang keras native engine: tanpa satu saja dari ini, fitur terkait
# mati di PC pengguna (hapus background AI, PDF ke gambar, HWP, gambar,
# rendering teks). Gagal di sini lebih baik daripada zip rusak terbit.
$missingNative = @()
foreach ($pattern in @('onnxruntime.dll', 'pdfium.dll', 'unhwp.dll',
        'Magick.Native*.dll', 'libSkiaSharp.dll', 'libHarfBuzzSharp.dll')) {
    $found = @(Get-ChildItem -LiteralPath $out -Filter $pattern)
    if ($found.Count -eq 0) { $missingNative += $pattern }
    else { Write-Host ("native ok  {0}  ({1:N1} MB)" -f $found[0].Name, ($found[0].Length / 1MB)) }
}
if ($missingNative.Count -gt 0) {
    throw ("Native engine hilang dari payload: $($missingNative -join ', '). " +
        'Publish dibatalkan; periksa paket NuGet native-nya (Microsoft.ML.OnnxRuntime, ' +
        'PDFtoImage/pdfium, Unhwp, Magick.NET, SkiaSharp) lalu ulangi.')
}
foreach ($legacy in @('Juanvert.exe', 'juanvert-cli.exe', 'JuanvertExplorerMenu.dll', 'JuanvertExplorerMenu.msix')) {
    if (Test-Path -LiteralPath (Join-Path $out $legacy)) { throw "$legacy tidak boleh ada di paket Verto (sisa identitas Juanvert lama)." }
}
if (Test-Path -LiteralPath (Join-Path $out 'filee.portable')) { throw 'filee.portable tidak boleh ada di paket Verto.' }
if (Test-Path -LiteralPath (Join-Path $out 'uninstall.exe')) { throw 'uninstall.exe tidak boleh ada di paket Verto.' }

# Ukuran.
$files = @(Get-ChildItem -LiteralPath $out -Recurse -File)
$total = ($files | Measure-Object Length -Sum).Sum
Write-Host ("`nPaket: {0}`nFile: {1}  Ukuran folder: {2:N1} MB" -f $out, $files.Count, ($total / 1MB))
Write-Host '15 file terbesar:'
$files | Sort-Object Length -Descending | Select-Object -First 15 |
    ForEach-Object { Write-Host ("  {0,8:N1} MB  {1}" -f ($_.Length / 1MB), $_.FullName.Substring($out.Length + 1)) }

if ($Zip) {
    # Payload saja, tanpa installer: nama -payload (BUKAN -portable,
    # payload mendaftarkan startup/menu saat Verto.exe dijalankan)
    # supaya tidak tertukar zip rilis publik Verto-<versi>-win-x64.zip
    # dari build/verto-release.ps1.
    $zipPath = "$out-payload.zip"
    if (Test-Path -LiteralPath $zipPath) { throw "Zip sudah ada: $zipPath" }
    Compress-Archive -LiteralPath $out -DestinationPath $zipPath
    Write-Host ("Zip: {0}  ({1:N1} MB)" -f $zipPath, ((Get-Item $zipPath).Length / 1MB))
}

Write-Host @"

Berikutnya (uji terisolasi, tidak menyentuh data Filee asli):
  `$env:FILEE_DATA_DIR = "`$env:TEMP\VertoTestData"; `$env:VERTO_DATA_DIR = `$env:FILEE_DATA_DIR
  & "$out\verto-cli.exe" version
  & "$out\Verto.exe"
Sesudah uji lolos dan Juan setuju: pasang lewat bundle installer
(build\verto-build-installer.ps1 lalu Install-Verto.ps1), yang sekaligus
membersihkan entri Juanvert lama dan menyimpan folder Juanvert lama sebagai
backup. Jalur manual: salin folder ini ke %LocalAppData%\Programs\Verto lalu
jalankan build\verto-integrate.ps1.
"@
