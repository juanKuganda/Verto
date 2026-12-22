<#
.SYNOPSIS
  Verto: installer per-user tanpa admin dan tanpa signing berbayar.

.DESCRIPTION
  Memasang paket Verto (folder hasil verto-publish.ps1, biasanya folder
  app\ di samping skrip ini di dalam bundle installer) ke
  %LocalAppData%\Programs\Verto, lalu mendaftarkan integrasi per-user:
    - shortcut Start Menu + Send To (Desktop hanya dengan -DesktopIcon)
    - verb klik kanan klasik HKCU\Software\Classes\*\shell\Verto
      ("Konversi dengan Verto") dan ...\shell\VertoClean
      ("Bersihkan dengan Verto", hanya untuk gambar dan PDF lewat
      AppliesTo); keduanya muncul di "Show more options" Windows 11
    - entri uninstall HKCU\...\Uninstall\Verto (nama polos, BUKAN GUID
      Filee asli, jadi tidak pernah menimpa entri Filee), dengan
      DisplayVersion versi bundle (disuntikkan build/verto-build-
      installer.ps1 ke salinan installer di bundle), Publisher
      Juan Pablo Putra Kuganda, InstallDate, dan URLInfoAbout.
      UninstallString memakai pwsh (PowerShell 7) bila ada di PATH,
      kalau tidak Windows PowerShell 5.1; jalur -Remove dijaga
      kompatibel 5.1 (tanpa -Encoding utf8NoBOM dan sintaks PS7 lain)
      supaya uninstall dari Settings tetap jalan di PC tanpa pwsh.
    - CLI tidak ditambahkan ke PATH. Path penuhnya
      %LocalAppData%\Programs\Verto\cli\verto.cmd (shim ke
      verto-cli.exe); yang mau perintah verto saja menambahkan folder
      cli ke PATH user sendiri. Di akhir install, ukuran folder backup
      dan perintah menghapusnya dicetak.
    - Run\Verto hanya dengan -Startup
    - menu tingkat atas Windows 11 hanya dengan -Win11Menu: mendaftarkan
      paket sparse unsigned Verto.ExplorerMenu (identitas baru, CLSID
      baru) dengan external location = folder install. Windows memasang
      paket unsigned berisi executable untuk SEMUA user, jadi langkah ini
      saja yang meminta satu prompt UAC. Tanpa -Win11Menu tidak ada UAC,
      tidak ada admin, tidak ada yang ditulis di luar profil user ini.

  Migrasi dari Juanvert (nama lama Verto), dijalankan otomatis sesudah
  Verto terpasang dan integrasinya tertulis:
    - entri Juanvert lama dihapus, masing-masing hanya bila terbukti
      menunjuk Juanvert.exe: verb klik kanan klasik, Run\Juanvert,
      shortcut Send To/Start Menu/Desktop, entri uninstall Juanvert
      (hanya bila DisplayName/InstallLocation-nya Juanvert), dan file
      judul menu %APPDATA%\Juanvert\explorer-menu.txt (hanya bila isinya
      persis judul lama; itu file integrasi, bukan data pengguna).
    - paket menu Juanvert.ExplorerMenu dilepas: dalam prompt UAC yang sama
      bila -Win11Menu dipakai, kalau tidak dicoba per-user dan perintah
      adminnya dicetak bila gagal.
    - folder %LocalAppData%\Programs\Juanvert diganti nama jadi
      Juanvert.backup-<timestamp> (rollback migrasi), TIDAK dihapus, dan
      -DeleteBackupAfterSuccess tidak menghapus backup migrasi ini.
    - data %APPDATA%\Juanvert dan %APPDATA%\Verto tidak pernah disentuh,
      dipindah, atau dihapus installer ini, termasuk saat -Remove, selain
      file judul menu %APPDATA%\Verto\explorer-menu.txt yang ditulis
      installer sendiri saat -Win11Menu (file integrasi, bukan data). Bila
      aplikasi kini membaca %APPDATA%\Verto, pengaturan lama tetap di
      folder Juanvert sampai aplikasi memigrasikannya sendiri atau Juan
      menyalinnya manual; installer sengaja tidak menebak.
  Bila registrasi menu Verto (-Win11Menu) gagal, pembersihan Juanvert
  tidak dijalankan: menu dan folder lama tetap utuh sebagai jalan pulang.

  Keamanan terhadap instalasi portable yang sedang jalan:
    - Menolak jalan bila Verto.exe dari folder tujuan atau Juanvert.exe
      dari folder lama sedang berjalan (termasuk di tray). Skrip tidak
      pernah membunuh proses.
    - Payload diverifikasi dulu (file wajib ada, identitas Filee asli tidak
      ada, SHA256SUMS.txt dicek bila disertakan: baris berformat tak
      dikenal, file hilang, hash beda, dan file ekstra di payload yang
      tidak terdaftar semuanya menggagalkan pemasangan).
    - Payload disalin ke folder staging saudara, baru ditukar: folder lama
      diganti nama jadi Verto.backup-<timestamp> (tidak dihapus kecuali
      -DeleteBackupAfterSuccess), staging diganti nama jadi folder install.
      Bila tukar gagal di tengah, folder lama dikembalikan (rollback).
    - Data %APPDATA%\Verto tidak pernah disentuh, termasuk saat -Remove.
    - Folder tujuan yang berisi Filee.exe/FileeExplorerMenu.msix ditolak
      (folder Filee asli), begitu juga yang berisi Juanvert.exe: Verto
      tidak dipasang menimpa folder Juanvert lama, folder lama disimpan
      sebagai backup migrasi.

  Tanpa signing berbayar berarti: file ini dan Verto.exe tidak
  bertanda tangan Authenticode. Bila bundle diunduh dari internet, Windows
  SmartScreen dapat menampilkan "Windows protected your PC / Unknown
  publisher" dan Smart App Control dapat memblokir. Itu batas jujur jalur
  gratis ini, bukan sesuatu yang bisa diakali skrip. Sertifikat self-signed
  TIDAK mengubah perilaku SmartScreen. Lihat docs/VERTO-INSTALLER.md.

.EXAMPLE
  pwsh -ExecutionPolicy Bypass -File .\Install-Verto.ps1 -DryRun
  pwsh -ExecutionPolicy Bypass -File .\Install-Verto.ps1
  pwsh -ExecutionPolicy Bypass -File .\Install-Verto.ps1 -Win11Menu -DesktopIcon
  pwsh -ExecutionPolicy Bypass -File .\Install-Verto.ps1 -Remove
#>
[CmdletBinding()]
param(
    [string]$PayloadDir,
    [string]$InstallDir = (Join-Path $env:LocalAppData 'Programs\Verto'),
    [string]$Version = '1.0.0',
    [switch]$DesktopIcon,
    [switch]$Startup,
    [switch]$Win11Menu,
    [switch]$Remove,
    [switch]$DryRun,
    [switch]$DeleteBackupAfterSuccess
)

$ErrorActionPreference = 'Stop'
$label = 'Konversi dengan Verto'
$cleanLabel = 'Bersihkan dengan Verto'
$packageName = 'Verto.ExplorerMenu'
$verbKey = 'HKCU:\Software\Classes\*\shell\Verto'
$cleanVerbKey = 'HKCU:\Software\Classes\*\shell\VertoClean'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Verto'
$sendTo = Join-Path ([Environment]::GetFolderPath('SendTo')) 'Verto.lnk'
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Verto.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Verto.lnk'
$titleFile = Join-Path $env:APPDATA 'Verto\explorer-menu.txt'
$legacyInstallDir = Join-Path $env:LocalAppData 'Programs\Juanvert'
$legacyPackageName = 'Juanvert.ExplorerMenu'
$legacyVerbKey = 'HKCU:\Software\Classes\*\shell\Juanvert'
$legacyUninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Juanvert'
$legacyTitleFile = Join-Path $env:APPDATA 'Juanvert\explorer-menu.txt'
$legacyLabel = 'Konversi dengan Juanvert'
$legacyLinks = @(
    (Join-Path ([Environment]::GetFolderPath('SendTo')) 'Juanvert.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'Juanvert.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Juanvert.lnk')
)
$script:legacyPackageHandled = $false
$script:legacyBackupPath = $null
$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$exe = Join-Path $InstallDir 'Verto.exe'

function Quote-Single([string]$value) { "'" + $value.Replace("'", "''") + "'" }

function Assert-InstallDirSafe {
    $root = [IO.Path]::GetPathRoot($InstallDir)
    if ($InstallDir.TrimEnd('\') -eq $root.TrimEnd('\')) { throw "Folder install tidak boleh root drive: $InstallDir" }
    if ($InstallDir -like "$env:ProgramFiles*" -or $InstallDir -like "${env:ProgramFiles(x86)}*") {
        throw "Installer ini per-user dan menolak Program Files: $InstallDir. Pakai folder di profil user, misalnya %LocalAppData%\Programs\Verto."
    }
    if ($InstallDir.TrimEnd('\') -eq $legacyInstallDir.TrimEnd('\') -or
        (Test-Path -LiteralPath (Join-Path $InstallDir 'Juanvert.exe'))) {
        throw "Folder tujuan adalah instalasi Juanvert lama: $InstallDir. Verto dipasang di foldernya sendiri (default %LocalAppData%\Programs\Verto); folder Juanvert lama akan disimpan installer sebagai backup migrasi, bukan ditimpa."
    }
    if (Test-Path -LiteralPath (Join-Path $InstallDir 'Filee.exe')) {
        throw "Folder tujuan berisi Filee.exe: $InstallDir. Itu instalasi Filee asli, installer Verto menolak menyentuhnya."
    }
    if (Test-Path -LiteralPath (Join-Path $InstallDir 'FileeExplorerMenu.msix')) {
        throw "Folder tujuan berisi FileeExplorerMenu.msix: $InstallDir. Itu identitas Filee asli, installer Verto menolak menyentuhnya."
    }
}

function Assert-NotRunning {
    # Verto dari folder tujuan dan Juanvert lama dari folder migrasinya
    # sama-sama mengunci file yang akan ditukar/diganti nama.
    foreach ($candidate in @(@('Verto', $InstallDir), @('Juanvert', $legacyInstallDir))) {
        foreach ($process in @(Get-Process -Name $candidate[0] -ErrorAction SilentlyContinue)) {
            $path = $null
            try { $path = $process.Path } catch { $path = $null }
            if (-not $path -or $path.StartsWith($candidate[1], [StringComparison]::OrdinalIgnoreCase)) {
                throw "$($candidate[0]) sedang berjalan (PID $($process.Id)). Tutup dulu dari jendela/tray, lalu jalankan lagi. Installer tidak membunuh proses dan tidak menimpa file yang sedang dipakai."
            }
        }
    }
}

function New-Shortcut([string]$path, [string]$arguments) {
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $exe
    $shortcut.Arguments = $arguments
    $shortcut.WorkingDirectory = $InstallDir
    $shortcut.IconLocation = "$exe,0"
    $shortcut.Description = $label
    $shortcut.Save()
}

function Remove-Win11Package {
    $packages = @(Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue)
    if ($packages.Count -eq 0) { Write-Host "Paket menu Windows 11 $packageName tidak terdaftar untuk user ini."; return }
    try {
        $packages | Remove-AppxPackage -ErrorAction Stop
        Write-Host "Paket menu Windows 11 dilepas: $packageName"
    }
    catch {
        Write-Warning "Paket $packageName belum bisa dilepas tanpa admin (paket unsigned terpasang untuk semua user). Jalankan di PowerShell sebagai administrator: Get-AppxPackage -Name $packageName -AllUsers | Remove-AppxPackage -AllUsers"
    }
}

function Remove-LegacyJuanvert {
    # Pembersihan migrasi. Verto sudah terpasang saat ini dipanggil, jadi
    # kegagalan di sini diperingatkan, bukan menggagalkan instalasi: sisa
    # entri lama bisa dibersihkan manual, instalasi Verto tetap sah.
    # Setiap entri hanya dihapus bila terbukti milik Juanvert lama.
    $command = (Get-ItemProperty -LiteralPath "$legacyVerbKey\command" -ErrorAction SilentlyContinue).'(default)'
    if ($command -match 'Juanvert\.exe') {
        try { Remove-Item -LiteralPath $legacyVerbKey -Recurse -Force; Write-Host "Migrasi, dihapus: $legacyVerbKey" }
        catch { Write-Warning "Verb Juanvert lama gagal dihapus: $legacyVerbKey ($($_.Exception.Message))" }
    }
    $runValue = (Get-ItemProperty -LiteralPath $runKey -Name 'Juanvert' -ErrorAction SilentlyContinue).Juanvert
    if ($runValue -match 'Juanvert\.exe') {
        try { Remove-ItemProperty -LiteralPath $runKey -Name 'Juanvert'; Write-Host 'Migrasi, dihapus: Run\Juanvert' }
        catch { Write-Warning "Run\Juanvert gagal dihapus ($($_.Exception.Message))" }
    }
    $shell = New-Object -ComObject WScript.Shell
    foreach ($link in $legacyLinks) {
        if (-not (Test-Path -LiteralPath $link)) { continue }
        $target = $null
        try { $target = $shell.CreateShortcut($link).TargetPath } catch { $target = $null }
        if ($target -match 'Juanvert\.exe$') {
            try { Remove-Item -LiteralPath $link; Write-Host "Migrasi, dihapus: $link" }
            catch { Write-Warning "Shortcut Juanvert lama gagal dihapus: $link ($($_.Exception.Message))" }
        }
        else { Write-Warning "Shortcut lama dibiarkan (target bukan Juanvert.exe): $link -> $target" }
    }
    $legacyUninstall = Get-ItemProperty -LiteralPath $legacyUninstallKey -ErrorAction SilentlyContinue
    if ($legacyUninstall -and ($legacyUninstall.DisplayName -eq 'Juanvert' -or $legacyUninstall.InstallLocation -match 'Juanvert')) {
        try { Remove-Item -LiteralPath $legacyUninstallKey -Recurse -Force; Write-Host "Migrasi, dihapus: $legacyUninstallKey" }
        catch { Write-Warning "Entri uninstall Juanvert lama gagal dihapus ($($_.Exception.Message))" }
    }
    elseif ($legacyUninstall) {
        Write-Warning "Entri uninstall Juanvert dibiarkan (DisplayName/InstallLocation bukan Juanvert): $legacyUninstallKey"
    }
    if ((Test-Path -LiteralPath $legacyTitleFile) -and
        ((Get-Content -LiteralPath $legacyTitleFile -TotalCount 1 -ErrorAction SilentlyContinue) -eq $legacyLabel)) {
        try { Remove-Item -LiteralPath $legacyTitleFile; Write-Host "Migrasi, dihapus file judul menu lama: $legacyTitleFile" }
        catch { Write-Warning "File judul menu Juanvert lama gagal dihapus ($($_.Exception.Message))" }
    }
    if (-not $script:legacyPackageHandled) {
        $legacyPackages = @(Get-AppxPackage -Name $legacyPackageName -ErrorAction SilentlyContinue)
        if ($legacyPackages.Count -gt 0) {
            try {
                $legacyPackages | Remove-AppxPackage -ErrorAction Stop
                Write-Host "Migrasi, paket menu lama dilepas: $legacyPackageName"
            }
            catch {
                Write-Warning "Paket $legacyPackageName belum bisa dilepas tanpa admin (paket unsigned terpasang untuk semua user). Jalankan di PowerShell sebagai administrator: Get-AppxPackage -Name $legacyPackageName -AllUsers | Remove-AppxPackage -AllUsers"
            }
        }
    }
    if (Test-Path -LiteralPath $legacyInstallDir) {
        $knownLegacy = (Test-Path -LiteralPath (Join-Path $legacyInstallDir 'Juanvert.exe')) -and
            -not (Test-Path -LiteralPath (Join-Path $legacyInstallDir 'Filee.exe'))
        if (-not $knownLegacy) {
            Write-Warning "Folder lama dibiarkan (tidak terbukti instalasi Juanvert): $legacyInstallDir"
        }
        elseif ($legacyInstallDir.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase) -or
                $InstallDir.StartsWith($legacyInstallDir, [StringComparison]::OrdinalIgnoreCase)) {
            Write-Warning "Folder lama dibiarkan (bertumpuk dengan folder install Verto): $legacyInstallDir"
        }
        else {
            $legacyBackup = "$legacyInstallDir.backup-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
            if (Test-Path -LiteralPath $legacyBackup) {
                Write-Warning "Folder lama dibiarkan, backup migrasi sudah ada: $legacyBackup"
            }
            else {
                try {
                    Rename-Item -LiteralPath $legacyInstallDir -NewName (Split-Path $legacyBackup -Leaf) -ErrorAction Stop
                    $script:legacyBackupPath = $legacyBackup
                    Write-Host "Migrasi, folder Juanvert lama disimpan sebagai backup (tidak dihapus): $legacyBackup"
                    Write-Host 'Rollback migrasi: tutup Verto, lepas integrasi Verto, ganti nama folder backup itu kembali jadi Juanvert, lalu jalankan verto-integrate lama/Juanvert dari sana. Data tidak ikut berpindah.'
                }
                catch {
                    Write-Warning "Folder Juanvert lama gagal diganti nama jadi backup: $legacyInstallDir ($($_.Exception.Message)). Penyebab umum: DLL menu lama masih termuat di explorer.exe. Restart Explorer/sign out, lalu ganti nama manual jadi Juanvert.backup-<timestamp> atau hapus manual bila sudah yakin."
                }
            }
        }
    }
}

function Register-Win11Package {
    $build = [Environment]::OSVersion.Version.Build
    if ($build -lt 22000) { throw "Menu tingkat atas butuh Windows 11 (build 22000+); build sekarang $build. Menu klasik tetap terpasang." }
    foreach ($name in @('VertoExplorerMenu.dll', 'VertoExplorerMenu.msix')) {
        if (-not (Test-Path -LiteralPath (Join-Path $InstallDir $name))) {
            throw "$name tidak ada di $InstallDir. Bangun dulu dengan build/verto-build-explorer-menu.ps1 dan sertakan hasilnya di bundle, atau pasang tanpa -Win11Menu."
        }
    }
    $fileePackage = @(Get-AppxPackage -Name 'Filee.ExplorerMenu' -ErrorAction SilentlyContinue)
    if ($fileePackage.Count -gt 0) {
        Write-Warning 'Paket Filee.ExplorerMenu masih terdaftar. Installer Verto tidak menyentuhnya; menu Filee dan Verto bisa muncul berdampingan sampai paket Filee dilepas manual.'
    }
    # Judul menu: DLL menyembunyikan entri bila file ini tidak ada.
    New-Item -ItemType Directory -Force -Path (Split-Path $titleFile) | Out-Null
    [IO.File]::WriteAllText($titleFile, $label + "`r`n", [Text.UTF8Encoding]::new($false))
    $msix = Join-Path $InstallDir 'VertoExplorerMenu.msix'
    $script = Join-Path $env:TEMP ("verto-register-{0}.ps1" -f [guid]::NewGuid().ToString('N'))
    # Satu UAC untuk dua hal: daftar paket Verto, lalu lepas paket Juanvert
    # lama untuk semua user. Kegagalan melepas paket lama tidak menggagalkan
    # registrasi Verto; sisanya diperingatkan sesudahnya.
    $bodyLines = @(
        "`$ErrorActionPreference = 'Stop'",
        "Add-AppxPackage -Path $(Quote-Single $msix) -ExternalLocation $(Quote-Single $InstallDir) -AllowUnsigned -ForceUpdateFromAnyVersion",
        "try { Get-AppxPackage -Name 'Juanvert.ExplorerMenu' -AllUsers | Remove-AppxPackage -AllUsers -ErrorAction Stop } catch { Write-Warning 'Paket Juanvert.ExplorerMenu lama belum terlepas.' }"
    )
    $body = ($bodyLines -join "`r`n") + "`r`n"
    [IO.File]::WriteAllText($script, $body, [Text.UTF8Encoding]::new($false))
    try {
        Write-Host 'Mendaftarkan menu Windows 11 (satu prompt UAC; paket unsigned dipasang Windows untuk semua user)...'
        $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $process = Start-Process -FilePath $powershell -Verb RunAs -Wait -PassThru -ArgumentList @(
            '-NoLogo', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$script`"")
        if ($process.ExitCode -ne 0) { throw "Registrasi paket menu gagal, exit code $($process.ExitCode). Aplikasi dan menu klasik tetap terpasang." }
    }
    finally { Remove-Item -LiteralPath $script -ErrorAction SilentlyContinue }
    $registered = @(Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue)
    if ($registered.Count -eq 0) {
        throw "Windows menerima paket, tapi $packageName tidak terdaftar untuk user ini (mungkin UAC memakai akun admin lain). Menu tingkat atas belum aktif; aplikasi dan menu klasik tetap terpasang."
    }
    $legacyRemaining = @(Get-AppxPackage -Name $legacyPackageName -ErrorAction SilentlyContinue)
    if ($legacyRemaining.Count -eq 0) {
        $script:legacyPackageHandled = $true
        Write-Host "Paket menu Juanvert lama sudah tidak terdaftar: $legacyPackageName"
    }
    Write-Host "Menu Windows 11 terdaftar: $($registered[0].PackageFullName) -> $InstallDir"
    Write-Host 'Bila entri belum muncul, restart File Explorer atau sign out/in sekali (DLL lama bisa masih termuat di explorer.exe).'
}

Assert-InstallDirSafe

if ($Remove) {
    Assert-NotRunning
    if ($DryRun) {
        Write-Host "[DryRun] Akan melepas integrasi Verto dan mengganti nama $InstallDir jadi folder .removed-<timestamp> (tidak dihapus permanen). Data %APPDATA%\Verto dan %APPDATA%\Juanvert, folder backup Verto, dan backup migrasi Juanvert tidak disentuh."
        return
    }
    Remove-Win11Package
    $command = (Get-ItemProperty -LiteralPath "$verbKey\command" -ErrorAction SilentlyContinue).'(default)'
    if ($command -match 'Verto\.exe') { Remove-Item -LiteralPath $verbKey -Recurse -Force; Write-Host "Dihapus: $verbKey" }
    $cleanCommand = (Get-ItemProperty -LiteralPath "$cleanVerbKey\command" -ErrorAction SilentlyContinue).'(default)'
    if ($cleanCommand -match 'Verto\.exe') { Remove-Item -LiteralPath $cleanVerbKey -Recurse -Force; Write-Host "Dihapus: $cleanVerbKey" }
    $runValue = (Get-ItemProperty -LiteralPath $runKey -Name 'Verto' -ErrorAction SilentlyContinue).Verto
    if ($runValue -match 'Verto\.exe') { Remove-ItemProperty -LiteralPath $runKey -Name 'Verto'; Write-Host 'Dihapus: Run\Verto' }
    foreach ($link in @($sendTo, $startMenu, $desktop)) {
        if (Test-Path -LiteralPath $link) { Remove-Item -LiteralPath $link; Write-Host "Dihapus: $link" }
    }
    if (Test-Path -LiteralPath $uninstallKey) { Remove-Item -LiteralPath $uninstallKey -Recurse -Force; Write-Host "Dihapus: $uninstallKey" }
    if ((Test-Path -LiteralPath $titleFile) -and ((Get-Content -LiteralPath $titleFile -TotalCount 1) -eq $label)) {
        Remove-Item -LiteralPath $titleFile; Write-Host "Dihapus: $titleFile"
    }
    if (Test-Path -LiteralPath $InstallDir) {
        $removed = "$InstallDir.removed-" + (Get-Date -Format 'yyyyMMdd-HHmmss')
        Rename-Item -LiteralPath $InstallDir -NewName (Split-Path $removed -Leaf)
        Write-Host "Folder aplikasi dipindah (bukan dihapus): $removed"
        Write-Host 'Hapus folder itu manual bila sudah yakin. Folder backup .backup-* juga tidak disentuh.'
    }
    Write-Host 'Verto dilepas. Data %APPDATA%\Verto dan %APPDATA%\Juanvert tidak disentuh; backup migrasi Juanvert.backup-* juga dibiarkan.'
    return
}

# --- Validasi payload (read-only, juga jalan saat -DryRun) ---
if (-not $PayloadDir) { $PayloadDir = Join-Path $PSScriptRoot 'app' }
$PayloadDir = [IO.Path]::GetFullPath($PayloadDir)
if (-not (Test-Path -LiteralPath (Join-Path $PayloadDir 'Verto.exe'))) {
    throw "Payload tidak valid, Verto.exe tidak ada di $PayloadDir. Jalankan skrip ini dari bundle installer (folder app\ di sampingnya) atau pakai -PayloadDir <folder hasil verto-publish.ps1>."
}
foreach ($forbidden in @('Filee.exe', 'FileeExplorerMenu.dll', 'FileeExplorerMenu.msix', 'Juanvert.exe', 'juanvert-cli.exe', 'JuanvertExplorerMenu.dll', 'JuanvertExplorerMenu.msix', 'filee.portable', 'uninstall.exe')) {
    if (Test-Path -LiteralPath (Join-Path $PayloadDir $forbidden)) {
        throw "Payload mengandung $forbidden. Itu penanda Filee asli/portable upstream atau identitas Juanvert lama; bundle Verto harus bersih dari file itu. Berhenti."
    }
}
$assemblyOk = @('Filee', 'Verto') | Where-Object {
    (Test-Path -LiteralPath (Join-Path $PayloadDir "$_.dll")) -and
    (Test-Path -LiteralPath (Join-Path $PayloadDir "$_.deps.json")) -and
    (Test-Path -LiteralPath (Join-Path $PayloadDir "$_.runtimeconfig.json"))
}
if (-not $assemblyOk) { throw 'Payload tidak lengkap: trio dll/deps.json/runtimeconfig.json (Filee.* atau Verto.*) tidak utuh.' }
if (-not (Test-Path -LiteralPath (Join-Path $PayloadDir 'engines\rhwp\rhwp.exe'))) { throw 'Payload tidak lengkap, hilang: engines\rhwp\rhwp.exe' }
if ($Win11Menu) {
    foreach ($required in @('VertoExplorerMenu.dll', 'VertoExplorerMenu.msix')) {
        if (-not (Test-Path -LiteralPath (Join-Path $PayloadDir $required))) {
            throw "-Win11Menu butuh $required di payload. Bangun dengan build/verto-build-explorer-menu.ps1, atau pasang tanpa -Win11Menu."
        }
    }
}
$sumsPath = @((Join-Path $PayloadDir 'SHA256SUMS.txt'), (Join-Path (Split-Path $PayloadDir) 'SHA256SUMS.txt')) |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($sumsPath) {
    # Baris app/... diverifikasi terhadap folder payload, baris lain
    # (Install-Verto.ps1, PANDUAN-INSTALL.md, VERTO-INSTALLER.md)
    # terhadap folder bundle tempat SHA256SUMS.txt berada. Jalur yang
    # keluar bundle (..) ditolak.
    $sumsRoot = Split-Path $sumsPath
    $checked = 0
    $listed = @{}
    foreach ($line in Get-Content -LiteralPath $sumsPath) {
        if ($line -match '^\s*$') { continue }
        if ($line -notmatch '^([0-9a-fA-F]{64})\s+\*?(.+)$') {
            throw "SHA256SUMS berisi baris yang tidak dikenal formatnya: '$line'. Berhenti; bundle ini tidak bisa diverifikasi."
        }
        $expected = $Matches[1].ToLowerInvariant()
        $relative = $Matches[2].Trim().Replace('/', '\')
        if ($relative -match '(^|\\)\.\.(\\|$)' -or [IO.Path]::IsPathRooted($relative)) { throw "SHA256SUMS menyebut jalur di luar bundle: $relative. Berhenti." }
        $listedKey = $relative.ToLowerInvariant()
        if ($listed.ContainsKey($listedKey)) { throw "SHA256SUMS menyebut file yang sama dua kali: $relative. Berhenti." }
        $listed[$listedKey] = $true
        if ($relative.StartsWith('app\')) { $file = Join-Path $PayloadDir $relative.Substring(4) }
        elseif (Test-Path -LiteralPath (Join-Path $sumsRoot $relative)) { $file = Join-Path $sumsRoot $relative }
        else { $file = Join-Path $PayloadDir $relative }
        if (-not (Test-Path -LiteralPath $file)) { throw "SHA256SUMS menyebut file yang hilang: $relative" }
        $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne $expected) { throw "SHA-256 tidak cocok untuk $relative. Payload rusak/berubah; jangan pasang." }
        $checked++
    }
    # File ekstra di payload yang tidak terdaftar = bundle diubah atau
    # disisipi; tolak. Awalan jalur mengikuti letak SHA256SUMS.txt:
    # di folder bundle, file payload terdaftar sebagai app/...; di
    # dalam payload sendiri, tanpa awalan.
    $payloadPrefix = ''
    if (@($listed.Keys | Where-Object { $_.StartsWith('app\') }).Count -gt 0) { $payloadPrefix = 'app\' }
    $extra = @()
    foreach ($payloadFile in @(Get-ChildItem -LiteralPath $PayloadDir -Recurse -File)) {
        if ($payloadFile.FullName -eq $sumsPath) { continue }
        $payloadRelative = $payloadPrefix + $payloadFile.FullName.Substring($PayloadDir.Length + 1)
        if (-not $listed.ContainsKey($payloadRelative.ToLowerInvariant())) { $extra += $payloadRelative }
    }
    if ($extra.Count -gt 0) {
        throw ("Payload berisi $($extra.Count) file yang tidak terdaftar di SHA256SUMS.txt " +
            "(mis. $($extra[0])). Bundle diubah atau disisipi; jangan pasang.")
    }
    Write-Host "SHA-256 terverifikasi: $checked file ($sumsPath), tidak ada file ekstra di payload"
}
else {
    Write-Warning 'SHA256SUMS.txt tidak disertakan; integritas payload tidak terverifikasi kriptografis.'
}

Assert-NotRunning
if ($DryRun) {
    Write-Host "[DryRun] Payload : $PayloadDir"
    Write-Host "[DryRun] Tujuan  : $InstallDir (folder lama jadi .backup-<timestamp>, tidak dihapus)"
    Write-Host "[DryRun] Integrasi: Start Menu, Send To, verb klasik Verto + VertoClean, entri uninstall HKCU$(if ($DesktopIcon) { ', Desktop' })$(if ($Startup) { ', Run\Verto' })"
    Write-Host "[DryRun] Menu Windows 11: $(if ($Win11Menu) { 'daftar paket Verto.ExplorerMenu dan lepas paket Juanvert.ExplorerMenu lama (satu UAC)' } else { 'tidak didaftarkan; paket Juanvert lama dicoba dilepas per-user' })"
    $legacyFound = @()
    if (Test-Path -LiteralPath $legacyInstallDir) { $legacyFound += "folder $legacyInstallDir (jadi Juanvert.backup-<timestamp>, tidak dihapus)" }
    if (Test-Path -LiteralPath $legacyVerbKey) { $legacyFound += 'verb klik kanan Juanvert' }
    if (Test-Path -LiteralPath $legacyUninstallKey) { $legacyFound += 'entri uninstall Juanvert' }
    if (@(Get-AppxPackage -Name $legacyPackageName -ErrorAction SilentlyContinue).Count -gt 0) { $legacyFound += "paket $legacyPackageName" }
    foreach ($link in $legacyLinks) { if (Test-Path -LiteralPath $link) { $legacyFound += "shortcut $link" } }
    if ($legacyFound.Count -gt 0) { Write-Host "[DryRun] Migrasi Juanvert lama yang akan dibersihkan: $($legacyFound -join '; ')" }
    else { Write-Host '[DryRun] Tidak ada sisa Juanvert lama yang terdeteksi.' }
    Write-Host '[DryRun] Data %APPDATA%\Verto dan %APPDATA%\Juanvert tidak disentuh. Tidak ada yang ditulis.'
    return
}

# --- Staging lalu tukar folder (rollback bila tukar gagal) ---
$parent = Split-Path $InstallDir
New-Item -ItemType Directory -Force -Path $parent | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$staging = "$InstallDir.staging-$stamp"
$backup = "$InstallDir.backup-$stamp"
if ((Test-Path -LiteralPath $staging) -or (Test-Path -LiteralPath $backup)) { throw "Folder staging/backup sudah ada ($staging / $backup). Periksa manual, installer tidak menimpa." }
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    Copy-Item -Path (Join-Path $PayloadDir '*') -Destination $staging -Recurse -Force
    if (-not $PSCommandPath) { throw 'Installer harus dijalankan sebagai file .ps1 (untuk menyalin dirinya jadi uninstaller).' }
    Copy-Item -LiteralPath $PSCommandPath -Destination (Join-Path $staging 'verto-uninstall.ps1') -Force
    if (-not (Test-Path -LiteralPath (Join-Path $staging 'Verto.exe'))) { throw 'Staging tidak lengkap: Verto.exe hilang sesudah salin.' }
}
catch {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    throw
}
$hadPrevious = Test-Path -LiteralPath $InstallDir
try {
    if ($hadPrevious) { Rename-Item -LiteralPath $InstallDir -NewName (Split-Path $backup -Leaf) }
    Rename-Item -LiteralPath $staging -NewName (Split-Path $InstallDir -Leaf)
}
catch {
    if ($hadPrevious -and -not (Test-Path -LiteralPath $InstallDir) -and (Test-Path -LiteralPath $backup)) {
        Rename-Item -LiteralPath $backup -NewName (Split-Path $InstallDir -Leaf)
        Write-Warning "Tukar folder gagal, instalasi lama dikembalikan dari $backup. Penyebab umum: DLL menu masih termuat di explorer.exe; restart Explorer/sign out lalu coba lagi."
    }
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    throw
}
Write-Host "Terpasang: $InstallDir"
if ($hadPrevious) { Write-Host "Instalasi sebelumnya disimpan di: $backup (rollback: tutup Verto, ganti nama folder sekarang, kembalikan nama folder backup)" }

# --- Integrasi per-user (hanya entri bernama Verto) ---
New-Item -Path "$verbKey\command" -Force | Out-Null
Set-ItemProperty -LiteralPath $verbKey -Name 'MUIVerb' -Value $label
Set-ItemProperty -LiteralPath $verbKey -Name 'Icon' -Value "`"$exe`",0"
Set-ItemProperty -LiteralPath $verbKey -Name 'MultiSelectModel' -Value 'Player'
Set-ItemProperty -LiteralPath "$verbKey\command" -Name '(default)' -Value "`"$exe`" --convert `"%1`""
# Verb Clean di samping verb Convert, sama persis dengan yang ditulis
# aplikasi sendiri (WindowsPlatformServices.SetCleanContextMenu):
# AppliesTo hanya ekstensi gambar FormatRegistry (termasuk exe/dll,
# yang dibaca sebagai ikonnya) dan PDF. Daftar ini salinan statis
# CleanAppliesTo(); bila FormatRegistry berubah, ubah juga di sini
# (aplikasi menulis ulang verb ini tiap integrasi diterapkan).
$cleanExtensions = @(
    'png', 'png_large', 'jpg', 'jpeg', 'jpe', 'jfif', 'jif', 'insp', 'jpg_large', 'webp',
    'tiff', 'tif', 'bmp', 'dib', 'gif', 'ico', 'avif', 'heic', 'heif', 'hif',
    'jxl', 'jp2', 'j2k', 'jpf', 'jpx', 'psd', 'psb', 'tga', 'icb', 'vda',
    'vst', 'ppm', 'pgm', 'pbm', 'pnm', 'icns', 'apng', 'mng', 'qoi', 'dds',
    'pcx', 'cur', 'ani', 'xpm', 'xbm', 'wbmp', 'pam', 'pfm', 'sgi', 'rgb',
    'rgba', 'bw', 'ras', 'sun', 'miff', 'dcm', 'dicom', 'pcd', 'exr', 'hdr',
    'fits', 'fts', 'hgt', 'cal', 'cals', 'jxr', 'wdp', 'hdp', 'xcf', 'kra',
    'pdn', 'vtf', 'blp', 'lbm', 'ilbm', 'iff', 'livp', 'exe', 'dll', 'dng',
    'cr2', 'cr3', 'crw', 'nef', 'nrw', 'arw', 'srf', 'sr2', 'orf', 'rw2',
    'raf', 'pef', 'dcr', 'kdc', 'erf', 'mos', 'mrw', 'x3f', '3fr', 'fff',
    'iiq', 'mef', 'rwl', 'srw', 'raw', 'pdf'
)
$cleanAppliesTo = ($cleanExtensions | ForEach-Object { "System.FileExtension:=.$_" }) -join ' OR '
New-Item -Path "$cleanVerbKey\command" -Force | Out-Null
Set-ItemProperty -LiteralPath $cleanVerbKey -Name 'MUIVerb' -Value $cleanLabel
Set-ItemProperty -LiteralPath $cleanVerbKey -Name 'Icon' -Value "`"$exe`",0"
Set-ItemProperty -LiteralPath $cleanVerbKey -Name 'MultiSelectModel' -Value 'Player'
Set-ItemProperty -LiteralPath $cleanVerbKey -Name 'AppliesTo' -Value $cleanAppliesTo
Set-ItemProperty -LiteralPath "$cleanVerbKey\command" -Name '(default)' -Value "`"$exe`" --clean `"%1`""
New-Shortcut $sendTo '--convert'
New-Shortcut $startMenu ''
if ($DesktopIcon) { New-Shortcut $desktop '' }
if ($Startup) { Set-ItemProperty -LiteralPath $runKey -Name 'Verto' -Value "`"$exe`" --background" }

$sizeKb = [int](((Get-ChildItem -LiteralPath $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum) / 1KB)
# UninstallString: pwsh (PowerShell 7) bila ada, kalau tidak Windows
# PowerShell 5.1 bawaan. Jalur -Remove dijaga kompatibel 5.1.
$pwshCommand = Get-Command pwsh -ErrorAction SilentlyContinue
$powershell = if ($pwshCommand) { $pwshCommand.Source }
    else { Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe' }
New-Item -Path $uninstallKey -Force | Out-Null
Set-ItemProperty -LiteralPath $uninstallKey -Name 'DisplayName' -Value 'Verto'
Set-ItemProperty -LiteralPath $uninstallKey -Name 'DisplayVersion' -Value $Version
Set-ItemProperty -LiteralPath $uninstallKey -Name 'Publisher' -Value 'Juan Pablo Putra Kuganda'
Set-ItemProperty -LiteralPath $uninstallKey -Name 'InstallDate' -Value (Get-Date -Format 'yyyyMMdd')
Set-ItemProperty -LiteralPath $uninstallKey -Name 'URLInfoAbout' -Value 'https://github.com/juanKuganda/Verto'
Set-ItemProperty -LiteralPath $uninstallKey -Name 'InstallLocation' -Value $InstallDir
Set-ItemProperty -LiteralPath $uninstallKey -Name 'DisplayIcon' -Value "`"$exe`",0"
Set-ItemProperty -LiteralPath $uninstallKey -Name 'UninstallString' -Value "`"$powershell`" -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\verto-uninstall.ps1`" -Remove -InstallDir `"$InstallDir`""
Set-ItemProperty -LiteralPath $uninstallKey -Name 'NoModify' -Value 1 -Type DWord
Set-ItemProperty -LiteralPath $uninstallKey -Name 'NoRepair' -Value 1 -Type DWord
Set-ItemProperty -LiteralPath $uninstallKey -Name 'EstimatedSize' -Value $sizeKb -Type DWord
Write-Host 'Integrasi per-user selesai: Start Menu, Send To, menu klasik Convert + Clean, entri uninstall.'

if ($Win11Menu) { Register-Win11Package }

# Migrasi Juanvert lama dibersihkan paling akhir: bila langkah di atas
# gagal, entri dan folder lama masih utuh sebagai jalan pulang.
Remove-LegacyJuanvert

if ($DeleteBackupAfterSuccess -and $hadPrevious -and (Test-Path -LiteralPath (Join-Path $backup 'Verto.exe'))) {
    Remove-Item -LiteralPath $backup -Recurse -Force
    Write-Host "Backup Verto sebelumnya dihapus atas permintaan eksplisit: $backup (backup migrasi Juanvert.backup-* tidak ikut dihapus)"
}
# Ukuran backup + cara menghapusnya, supaya folder ratusan MB itu tidak
# terlupakan. Installer sendiri tidak menghapusnya (selain opsi eksplisit
# -DeleteBackupAfterSuccess untuk backup Verto sebelumnya).
foreach ($backupFolder in @(
        $(if ($hadPrevious) { $backup }),
        $script:legacyBackupPath)) {
    if ($backupFolder -and (Test-Path -LiteralPath $backupFolder)) {
        $backupMb = ((Get-ChildItem -LiteralPath $backupFolder -Recurse -File |
            Measure-Object Length -Sum).Sum) / 1MB
        Write-Host ("Backup disimpan: {0} ({1:N1} MB). Hapus manual bila sudah yakin Verto jalan baik: " +
            'Remove-Item -LiteralPath "{0}" -Recurse -Force' -f $backupFolder, $backupMb)
    }
}
Write-Host "CLI (PATH tidak diubah installer): & \"$InstallDir\cli\verto.cmd\" help"
Write-Host "Selesai. Jalankan dari Start Menu: Verto. Registrasi Filee asli tidak disentuh, data %APPDATA% tidak dipindah."
