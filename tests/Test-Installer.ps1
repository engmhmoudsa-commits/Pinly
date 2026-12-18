[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$msi = Join-Path $root 'Release\Pinly-1.0.0-beta.6-Setup-x64.msi'
$expected = Join-Path $root 'Release\Pinly.exe'
$installPath = Join-Path $env:LOCALAPPDATA 'Pinly'
$state = Join-Path $installPath 'State'
$exe = Join-Path $installPath 'Application\Pinly.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Pinly.lnk'
$installKey = 'HKCU:\Software\Pinly'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$productCode = '{3E37016D-0A7D-4042-AFBF-9A811ED289A3}'
Add-Type @'
using System.Runtime.InteropServices;
public static class PinlyMsiTest {
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    public static extern int MsiQueryProductState(string product);
    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    public static extern uint MsiGetProductInfoEx(string product, string sid, uint context, string property,
        System.Text.StringBuilder value, ref uint length);
}
'@

function Has-UserRegistration {
    [uint32]$length = 128
    $value = [System.Text.StringBuilder]::new(128)
    $code = [PinlyMsiTest]::MsiGetProductInfoEx($productCode, [NullString]::Value, 2, 'InstalledProductName', $value, [ref]$length)
    $code -eq 0 -and $value.ToString() -eq 'Pinly 1.0.0-beta.6'
}

if ((Test-Path $installPath) -or (Test-Path $shortcut) -or (Test-Path $installKey) -or
    ([PinlyMsiTest]::MsiQueryProductState($productCode) -eq 5) -or (Get-ItemProperty -LiteralPath $runKey).Pinly -or
    (Get-Process Pinly -ErrorAction SilentlyContinue)) {
    throw 'An existing Pinly installation, running instance, or user state was found. Installer test skipped to preserve it.'
}

function Invoke-Installer([string]$Operation, [string]$Log) {
    $process = Start-Process "$env:WINDIR\System32\msiexec.exe" -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        $Operation, ('"' + $msi + '"'), '/qn', '/norestart', '/l*v', ('"' + (Join-Path $root ".build\$Log") + '"'))
    $process.ExitCode
}

$installed = $false
try {
    $installCode = Invoke-Installer '/i' 'msi-install.log'
    if ($installCode -ne 0) { throw "Install returned $installCode." }
    $installed = $true
    $payload = (Test-Path $exe) -and (Get-FileHash $exe).Hash -eq (Get-FileHash $expected).Hash
    $link = Test-Path $shortcut
    $registration = Has-UserRegistration
    if (!$payload -or !$link -or !$registration) {
        throw "Installation verification failed (payload=$payload, shortcut=$link, per-user registration=$registration)."
    }
    'PASS per-user install, byte-identical payload, Windows uninstall registration and Start menu shortcut'
    New-Item -ItemType Directory -Path $state -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $state 'settings.json') -Value '{"Language":"en","Theme":"system","ButtonSize":38,"Offset":2}'
    New-ItemProperty -Path $runKey -Name Pinly -Value ('"' + $exe + '"') -PropertyType String | Out-Null
    $runtime = Start-Process -FilePath $exe -PassThru
    Start-Sleep -Milliseconds 1250
    if ($runtime.HasExited) { throw "Installed executable exited early ($($runtime.ExitCode))." }
    $removeCode = Invoke-Installer '/x' 'msi-uninstall.log'
    if ($removeCode -ne 0) { throw "Uninstall returned $removeCode." }
    $installed = $false
    if (!$runtime.WaitForExit(5000) -or (Test-Path $exe) -or (Test-Path $shortcut) -or
        (Test-Path $state) -or (Has-UserRegistration) -or
        (Get-ItemProperty -LiteralPath $runKey).Pinly) {
        throw 'Uninstall left a process, registration, startup setting, shortcut, or state behind.'
    }
    'PASS uninstall gracefully closes the running process and removes payload, settings, startup and shortcuts'
}
finally {
    if ($installed) {
        $cleanup = Invoke-Installer '/x' 'msi-cleanup.log'
        if ($cleanup -ne 0) { Write-Warning "Test cleanup returned $cleanup. See .build\msi-cleanup.log." }
    }
}
