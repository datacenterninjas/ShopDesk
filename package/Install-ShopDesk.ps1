<#
=====================================================
  Kannan Stores Print Desk App - installer  (Windows 10, 64-bit)

  Run once from the vipin (administrator) account:
    1. Unzip ShopDesk to Downloads (keep the folder as it is)
    2. Right-click Start > Windows PowerShell (Admin)
    3. Run:
       powershell -ExecutionPolicy Bypass -File "$env:USERPROFILE\Downloads\ShopDesk\Install-ShopDesk.ps1"

  What it does
    - Copies the app to C:\Program Files\ShopDesk (the only place the
      shop account is allowed to run programs from after the lockdown)
    - Creates the shared data folder C:\ProgramData\ShopDesk and lets
      every account use it
    - Adds two extra Windows entries for the Epson L3250:
      "L3250 B-W" (greyscale) and "L3250 Colour"
    - Adds ShopDesk to the Start menu, the desktop and startup for
      every account
    - Checks the scanner driver and MS Office

  To update: run this again with the new version. Data is kept.
  To remove: add -Uninstall at the end. Data is kept.
=====================================================
#>
param([switch]$Uninstall)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$AppDir   = Join-Path $env:ProgramFiles 'ShopDesk'
$DataDir  = Join-Path $env:ProgramData 'ShopDesk'
$StartDir = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'
$AppName  = 'Kannan Stores Print Desk App'
$Shortcuts = @(
    (Join-Path $StartDir "$AppName.lnk"),
    (Join-Path $env:PUBLIC "Desktop\$AppName.lnk"),
    (Join-Path $StartDir "StartUp\$AppName.lnk")
)
# Shortcut names used by version 1.0 and 1.1
$OldShortcuts = @(
    (Join-Path $StartDir 'ShopDesk.lnk'),
    (Join-Path $env:PUBLIC 'Desktop\ShopDesk.lnk'),
    (Join-Path $StartDir 'StartUp\ShopDesk.lnk')
)
$BwName  = 'L3250 B-W'
$ColName = 'L3250 Colour'

function Say($text, $color = 'Gray') { Write-Host $text -ForegroundColor $color }

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Say 'Please open PowerShell with "Run as administrator" and run this again.' Red
    exit 1
}
if (-not [Environment]::Is64BitProcess) {
    Say 'Please use the normal Windows PowerShell, not "Windows PowerShell (x86)".' Red
    exit 1
}

Say '====================================================='
Say '  Kannan Stores Print Desk App - installer'
Say '====================================================='

# Close ShopDesk in every account so its files can be replaced.
Get-Process -Name ShopDesk -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 1

if ($Uninstall) {
    foreach ($s in $Shortcuts + $OldShortcuts) { Remove-Item $s -Force -ErrorAction SilentlyContinue }
    Remove-Item $AppDir -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($p in @($BwName, $ColName)) { Remove-Printer -Name $p -ErrorAction SilentlyContinue }
    Say 'ShopDesk removed. Its data is still in C:\ProgramData\ShopDesk (delete it yourself if you want).' Green
    exit 0
}

$src = Join-Path $PSScriptRoot 'app'
if (-not (Test-Path (Join-Path $src 'ShopDesk.exe'))) {
    Say "Can't find the app folder next to this script ($src). Unzip the whole ShopDesk folder first." Red
    exit 1
}

# 1. App files ---------------------------------------------------------------
Say '[1/5] Copying the app to C:\Program Files\ShopDesk...'
New-Item -ItemType Directory -Path $AppDir -Force | Out-Null
robocopy $src $AppDir /MIR /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Say "      Copy failed (robocopy code $LASTEXITCODE). Is ShopDesk still open?" Red; exit 1 }
Get-ChildItem $AppDir -Recurse | Unblock-File -ErrorAction SilentlyContinue
Say '      done' Green

# 2. Shared data folder --------------------------------------------------------
Say '[2/5] Preparing the shared data folder...'
New-Item -ItemType Directory -Path $DataDir -Force | Out-Null
# Users (S-1-5-32-545) may read, write and delete here, so both accounts share files and the day book.
icacls $DataDir /grant '*S-1-5-32-545:(OI)(CI)M' /T /C /Q | Out-Null
Say '      done' Green

# 3. Shortcuts -----------------------------------------------------------------
Say '[3/5] Adding Start menu, desktop and startup shortcuts for every account...'
foreach ($s in $OldShortcuts) { Remove-Item $s -Force -ErrorAction SilentlyContinue }
$shell = New-Object -ComObject WScript.Shell
foreach ($s in $Shortcuts) {
    New-Item -ItemType Directory -Path (Split-Path $s) -Force | Out-Null
    $lnk = $shell.CreateShortcut($s)
    $lnk.TargetPath = Join-Path $AppDir 'ShopDesk.exe'
    $lnk.WorkingDirectory = $AppDir
    $lnk.Description = "$AppName - print, xerox, scan and day book"
    $lnk.Save()
}
Say '      done' Green

# 4. Printer entries -----------------------------------------------------------
Say '[4/5] Setting up black-and-white and colour entries for the Epson L3250...'
try {
    $epson = Get-Printer | Where-Object { $_.Name -like '*L3250*' -and $_.Name -ne $BwName -and $_.Name -ne $ColName } | Select-Object -First 1
    if (-not $epson) {
        Say '      No Epson L3250 found. Install the Epson driver, plug in the printer, then run this again.' Yellow
    } else {
        Say ("      Found: {0}  (port {1})" -f $epson.Name, $epson.PortName)
        foreach ($entry in @(@{ Name = $BwName; Color = $false }, @{ Name = $ColName; Color = $true })) {
            if (-not (Get-Printer -Name $entry.Name -ErrorAction SilentlyContinue)) {
                Add-Printer -Name $entry.Name -DriverName $epson.DriverName -PortName $epson.PortName
            }
            try { Set-PrintConfiguration -PrinterName $entry.Name -Color $entry.Color -PaperSize A4 }
            catch { Say ("      Couldn't preset {0}: {1}" -f $entry.Name, $_.Exception.Message) Yellow }
        }
        Say "      done: '$BwName' and '$ColName'" Green
    }
} catch {
    Say ("      Printer setup skipped: {0}" -f $_.Exception.Message) Yellow
}

# 5. Checks --------------------------------------------------------------------
Say '[5/5] Checking scanner and MS Office...'
try {
    $wia = New-Object -ComObject WIA.DeviceManager
    $scanners = @($wia.DeviceInfos | Where-Object { $_.Type -eq 1 })
    if ($scanners.Count -gt 0) {
        $names = ($scanners | ForEach-Object { $_.Properties.Item('Name').Value }) -join ', '
        Say "      Scanner found: $names" Green
    }
    else { Say '      No scanner found. Install "Epson Scan 2" for the L3250 from epson.co.in, with the printer on and plugged in.' Yellow }
} catch { Say '      Could not check the scanner.' Yellow }

$word = Test-Path 'Registry::HKEY_CLASSES_ROOT\Word.Application'
$excel = Test-Path 'Registry::HKEY_CLASSES_ROOT\Excel.Application'
$lo = @("$env:ProgramFiles\LibreOffice\program\soffice.exe", "${env:ProgramFiles(x86)}\LibreOffice\program\soffice.exe") | Where-Object { Test-Path $_ }
if ($word -or $excel) {
    Say '      MS Office found: Word and Excel files will show and print inside the app.' Green
    Say '      Open Word and Excel once on EACH account (vipin and kannanstores) and finish any' Yellow
    Say '      licence, sign-in or "first things first" screens. Otherwise the app cannot use Office.' Yellow
} elseif ($lo) {
    Say '      LibreOffice found: Word and Excel files will show in the app.' Green
} else {
    Say '      Neither MS Office nor LibreOffice found: Word and Excel files will need "Open file".' Yellow
}

Say ''
Say '====================================================='
Say '  Installed. Open "Kannan Stores Print Desk App"'
Say '  from the desktop icon.'
Say '  It also starts by itself when anyone signs in.'
Say ''
Say '  First time:'
Say '   - Settings PIN is 1234. Change it in Settings.'
Say '   - Set your rates in Settings.'
Say '   - Print one page, scan one page, and run the'
Say '     two-sided test (Settings) once.'
Say '====================================================='
