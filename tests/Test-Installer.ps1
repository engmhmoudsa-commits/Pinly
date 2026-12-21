[CmdletBinding()]
param([Parameter(Mandatory)][string]$BaselineMsi, [string]$RollbackMsi, [switch]$PortableUpgrade, [switch]$OwnerBaseline, [switch]$SilentUpgrade, [switch]$ShellLaunch)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = & (Join-Path $root 'scripts\Read-Version.ps1') -Root $root
$build = Join-Path $root '.build'
$candidate = Join-Path (Join-Path $root 'Release') $version.Installer
$expected = Join-Path $root 'Release\Pinly.exe'
$beta6Product = '{3E37016D-0A7D-4042-AFBF-9A811ED289A3}'
$ownerProduct = '{E420DBCB-328D-446F-8B3F-5C5EE1F34ECA}'
$oldProduct = if ($OwnerBaseline) { $ownerProduct } else { $beta6Product }
$baselinePackageHash = if ($OwnerBaseline) {
    'FB49F40048F5E56995E304D7E11E55F5D96CFD5B1CA53976B682B5D068F58F1F'
} else {
    'D507BE92C11D854EE3626A296B976CC61979C15B1809334BE51CD6DA0817ABE1'
}
$baselineExeHash = if ($OwnerBaseline) {
    'AF26C5F73A689A27619153DA1D44100019B8D7B02C77F3312EE6FD7B2078ACB7'
} else {
    '9BCF3E468E9E9D6FF6F717B4B2661F1A0BA212CE61C3757379DC7003EB655D23'
}
$product = $version.MsiProductCode
$profile = Join-Path $env:LOCALAPPDATA 'Pinly'
$state = Join-Path $profile 'State'
$settings = Join-Path $state 'settings.json'
$installedExe = Join-Path $profile 'Application\Pinly.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Pinly.lnk'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$portableDir = Join-Path $build ('Installer-Portable-' + [guid]::NewGuid().ToString('N'))
$portableExe = Join-Path $portableDir 'Pinly.exe'
Add-Type 'using System.Runtime.InteropServices; public static class PinlyInstallerProbe { [DllImport("msi.dll", CharSet=CharSet.Unicode)] public static extern int MsiQueryProductState(string product); }'

function Get-Startup { (Get-ItemProperty -LiteralPath $runKey -Name Pinly -ErrorAction SilentlyContinue).Pinly }
function Set-Startup([string]$Path) {
    if (!(Test-Path -LiteralPath $runKey)) { New-Item -Path $runKey -Force | Out-Null }
    Set-ItemProperty -LiteralPath $runKey -Name Pinly -Value ('"' + $Path + '"') -Type String
}
function Assert-Check([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw "FAIL $Message" }
    "PASS $Message"
}
function Get-Digest([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
function Test-Installed([string]$ProductCode) { [PinlyInstallerProbe]::MsiQueryProductState($ProductCode) -eq 5 }
function Invoke-Msi([string]$Action, [string]$Package, [string]$Log, [switch]$Interactive) {
    $arguments = @($Action, ('"' + $Package + '"'), '/l*v', ('"' + (Join-Path $build $Log) + '"'))
    if (!$Interactive) { $arguments += '/qn','/norestart' }
    $style = if ($Interactive) { 'Normal' } else { 'Hidden' }
    (Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList $arguments -WindowStyle $style -PassThru -Wait).ExitCode
}
function Start-Pinly([string]$Path) {
    $instance = Start-Process -FilePath $Path -WindowStyle Hidden -PassThru
    Start-Sleep -Milliseconds 800
    if ($instance.HasExited) { throw "Test Pinly did not stay running: $($instance.ExitCode)" }
    $instance
}

if ((Test-Path -LiteralPath $profile) -or (Test-Path -LiteralPath $shortcut) -or
    (Test-Path -LiteralPath 'HKCU:\Software\Pinly') -or (Test-Installed $product) -or (Test-Installed $beta6Product) -or (Test-Installed $ownerProduct) -or
    (Get-Startup) -or (Get-Process -Name Pinly -ErrorAction SilentlyContinue)) {
    throw 'Existing Pinly profile or runtime detected. This test must run in a clean Windows lab.'
}
$baseline = (Get-Item -LiteralPath $BaselineMsi).FullName
if ((Get-Digest $baseline) -ne $baselinePackageHash) {
    throw 'Baseline must be the selected, previously verified MSI.'
}
$candidateHash = Get-Digest $expected
if (!$PortableUpgrade) {
    if (!$RollbackMsi) {
        & (Join-Path $root 'scripts\Build-Installer.ps1') -Root $root -Executable $expected -TestRollback
        $RollbackMsi = Join-Path $build 'msi\Pinly-Rollback-Test.msi'
    }
    $rollback = (Get-Item -LiteralPath $RollbackMsi).FullName
}
New-Item -ItemType Directory -Path $portableDir | Out-Null
Copy-Item -LiteralPath $expected -Destination $portableExe
$portable = $null
try {
    $code = Invoke-Msi '/i' $baseline 'msi-lab-baseline.log'
    Assert-Check ($code -eq 0 -and (Test-Path -LiteralPath $shortcut)) 'baseline installed in a clean profile'
    $oldHash = Get-Digest $installedExe
    Assert-Check ($oldHash -eq $baselineExeHash) 'baseline payload matches the verified file'
    New-Item -ItemType Directory -Path $state -Force | Out-Null
    '{"Language":"ar","Theme":"dark","Exclusions":["test.exe"],"Hotkey":true,"ButtonSize":44,"Offset":7,"Paused":true}' |
        Set-Content -LiteralPath $settings -Encoding utf8
    $settingsHash = Get-Digest $settings
    if ($PortableUpgrade) {
        Copy-Item -LiteralPath $installedExe -Destination $portableExe -Force
        $portable = Start-Pinly $portableExe
        Set-Startup $portableExe
    } else {
        Set-Startup $installedExe
        $installed = Start-Pinly $installedExe
        $code = Invoke-Msi '/i' $rollback 'msi-lab-rollback.log'
        $rollbackLog = Get-Content -LiteralPath (Join-Path $build 'msi-lab-rollback.log') -Raw
        $copied = $rollbackLog.IndexOf('FileCopy(SourceName=Pinly.exe')
        $removed = [regex]::Match($rollbackLog, 'Action ended .*: RemoveExistingProducts\. Return value 1\.')
        $failed = [regex]::Match($rollbackLog, 'Action start .*: TestRollback\.')
        Assert-Check ($copied -ge 0 -and $removed.Success -and $failed.Success -and
            $copied -lt $removed.Index -and $removed.Index -lt $failed.Index) 'rollback injected after copying new EXE and removing the old MSI registration'
        Assert-Check ($rollbackLog -notmatch 'is being held in use') 'rollback restores the executable without a files-in-use warning'
        Assert-Check ($code -eq 1603 -and (Test-Installed $oldProduct) -and !(Test-Installed $product) -and
            (Get-Digest $installedExe) -eq $oldHash -and (Test-Path -LiteralPath $shortcut)) 'rollback restores the previous MSI registration, executable and shortcut'
        Assert-Check ((Get-Digest $settings) -eq $settingsHash -and (Get-Startup) -eq ('"' + $installedExe + '"') -and
            $installed.WaitForExit(4000)) 'rollback preserves settings and MSI startup after orderly shutdown'
        $installed = Start-Pinly $installedExe
    }

    # With full UI the operator confirms Install and closes Finish.
    # SilentUpgrade verifies the transaction separately without a dialog.
    if ($SilentUpgrade) {
        $code = Invoke-Msi '/i' $candidate 'msi-lab-silent-setup.log'
    } elseif ($ShellLaunch -or $PortableUpgrade) {
        # Use the default Windows shell action for .msi, the same action as a double-click.
        $launch = New-Object Diagnostics.ProcessStartInfo
        $launch.FileName = $candidate
        $launch.UseShellExecute = $true
        $setup = [Diagnostics.Process]::Start($launch)
        if (!$setup) { throw 'Windows did not return a process for the MSI shell action.' }
        $setup.WaitForExit()
        $code = $setup.ExitCode
        $setup.Dispose()
    } else {
        $code = Invoke-Msi '/i' $candidate 'msi-lab-ordinary-setup.log' -Interactive
    }
    Assert-Check ($code -eq 0 -and !(Test-Installed $oldProduct) -and (Test-Installed $product) -and
        (Get-Digest $installedExe) -eq $candidateHash -and (Test-Path -LiteralPath $shortcut)) 'setup replaces the old MSI registration, executable and shortcut'
    Assert-Check ((Get-Digest $settings) -eq $settingsHash) 'language, appearance, exclusions, shortcut and layout survive upgrade'
    if (!$PortableUpgrade) {
        Assert-Check ($installed.WaitForExit(4000) -and (Get-Startup) -eq ('"' + $installedExe + '"')) 'upgrade closes the previous installed process and preserves MSI startup'
        $portable = Start-Pinly $portableExe
        Set-Startup $portableExe
    } else {
        Assert-Check (!$portable.HasExited -and (Get-Startup) -eq ('"' + $portableExe + '"')) 'the MSI double-click shell action leaves running Portable and its startup entry alone'
    }

    $code = Invoke-Msi '/x' $product 'msi-lab-uninstall-portable.log'
    Assert-Check ($code -eq 0 -and !(Test-Installed $product) -and !$portable.HasExited -and
        !(Test-Path -LiteralPath $installedExe) -and !(Test-Path -LiteralPath $shortcut)) 'explicit uninstall removes MSI and leaves Portable running'
    Assert-Check ((Get-Digest $settings) -eq $settingsHash -and (Get-Startup) -eq ('"' + $portableExe + '"')) 'explicit uninstall preserves shared settings and Portable startup'
    $exit = Start-Process -FilePath $portableExe -ArgumentList '--exit' -WindowStyle Hidden -PassThru -Wait
    Assert-Check ($exit.ExitCode -eq 0 -and $portable.WaitForExit(4000)) 'Portable test instance exits'
    $code = Invoke-Msi '/i' $candidate 'msi-lab-clean-candidate.log'
    Assert-Check ($code -eq 0 -and (Get-Digest $installedExe) -eq $candidateHash) 'fresh candidate MSI installs its expected binary'
    Set-Startup $installedExe
    $installed = Start-Pinly $installedExe
    $code = Invoke-Msi '/x' $product 'msi-lab-uninstall.log'
    Assert-Check ($code -eq 0 -and $installed.WaitForExit(4000) -and !(Get-Startup) -and (Get-Digest $settings) -eq $settingsHash) 'uninstall closes MSI, removes its startup entry and leaves shared settings'
}
finally {
    if ($portable -and !$portable.HasExited) {
        Start-Process -FilePath $portableExe -ArgumentList '--exit' -WindowStyle Hidden -Wait
    }
    foreach ($code in @($product, $oldProduct) | Where-Object { Test-Installed $_ }) {
        $cleanup = Invoke-Msi '/x' $code 'msi-lab-cleanup.log'
        if ($cleanup -ne 0) { Write-Warning "Lab package cleanup failed ($cleanup)." }
    }
    if ((Get-Startup) -eq ('"' + $portableExe + '"')) {
        Remove-ItemProperty -LiteralPath $runKey -Name Pinly
    }
}
