[CmdletBinding()]
param([string]$BaselineMsi)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = & (Join-Path $root 'scripts\Read-Version.ps1') -Root $root
$release = Join-Path $root 'Release'
$installer = Join-Path $release $version.Installer
$zip = Join-Path $release $version.Portable
$exe = Join-Path $release 'Pinly.exe'
$work = Join-Path $root ('.build\PackageCheck-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null

Add-Type @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;

public static class PinlyPackageCheck {
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern uint MsiOpenDatabase(string path, IntPtr mode, out uint database);
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern uint MsiDatabaseOpenView(uint database, string query, out uint view);
    [DllImport("msi.dll")] static extern uint MsiViewExecute(uint view, uint record);
    [DllImport("msi.dll")] static extern uint MsiViewFetch(uint view, out uint record);
    [DllImport("msi.dll")] static extern uint MsiRecordReadStream(uint record, uint field, [Out] byte[] buffer, ref uint size);
    [DllImport("msi.dll", CharSet=CharSet.Unicode)] static extern uint MsiRecordGetString(uint record, uint field, StringBuilder value, ref uint size);
    [DllImport("msi.dll")] static extern uint MsiCloseHandle(uint handle);

    private static void Check(uint result) {
        if (result != 0) throw new IOException("Windows Installer returned " + result);
    }

    private static void Read(string package, string query, Action<uint> consume) {
        uint database = 0, view = 0, record = 0;
        try {
            Check(MsiOpenDatabase(package, IntPtr.Zero, out database));
            Check(MsiDatabaseOpenView(database, query, out view));
            Check(MsiViewExecute(view, 0));
            Check(MsiViewFetch(view, out record));
            consume(record);
        } finally {
            if (record != 0) MsiCloseHandle(record);
            if (view != 0) MsiCloseHandle(view);
            if (database != 0) MsiCloseHandle(database);
        }
    }

    public static string StringValue(string package, string query) {
        var value = new StringBuilder(1024);
        Read(package, query, record => {
            uint size = (uint)value.Capacity;
            Check(MsiRecordGetString(record, 1, value, ref size));
        });
        return value.ToString();
    }

    public static void Extract(string package, string query, string destination) {
        Read(package, query, record => {
            byte[] buffer = new byte[32768];
            using (var output = File.Create(destination)) {
                uint size;
                do {
                    size = (uint)buffer.Length;
                    Check(MsiRecordReadStream(record, 1, buffer, ref size));
                    output.Write(buffer, 0, (int)size);
                } while (size != 0);
            }
        });
    }
}
'@

function Check-Equals($Expected, $Actual, [string]$Label) {
    if ($Expected -ne $Actual) { throw "FAIL $Label (expected $Expected, actual $Actual)" }
    "PASS $Label"
}
function Hash-File([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash }
$published = @('Pinly.exe','Pinly.ico',$version.Portable,$version.Installer)
$checks = @(Get-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt'))
if ($checks.Count -ne $published.Count) { throw 'Wrong SHA-256 file count' }
foreach ($line in $checks) {
    if ($line -notmatch '^([a-f0-9]{64})  ([A-Za-z0-9.-]+)$' -or $Matches[2] -notin $published) {
        throw 'Invalid file name or digest in SHA256SUMS.'
    }
    Check-Equals $Matches[1] (Hash-File (Join-Path $release $Matches[2])) "checksum $($Matches[2])"
    $published = @($published | Where-Object { $_ -ne $Matches[2] })
}
$expanded = Join-Path $work 'ZIP'
Expand-Archive -LiteralPath $zip -DestinationPath $expanded
Check-Equals (Hash-File $exe) (Hash-File (Join-Path $expanded 'Pinly.exe')) 'ZIP matches build'
$cab = Join-Path $work 'Pinly.cab'
$msiExe = Join-Path $work 'MSI-Pinly.exe'
$helper = Join-Path $work 'Maintenance.exe'
[PinlyPackageCheck]::Extract($installer, 'SELECT `Data` FROM `_Streams` WHERE `Name` = ''Pinly.cab''', $cab)
[PinlyPackageCheck]::Extract($installer, 'SELECT `Data` FROM `Binary` WHERE `Name` = ''PinlyMaintenance''', $helper)
$expand = Start-Process -FilePath "$env:WINDIR\System32\expand.exe" -ArgumentList @(
    '-F:PinlyExe', ('"' + $cab + '"'), ('"' + $msiExe + '"')) -WindowStyle Hidden -Wait -PassThru
if ($expand.ExitCode -ne 0) { throw 'MSI cabinet extraction failed' }
Check-Equals (Hash-File $exe) (Hash-File $msiExe) 'MSI payload matches build'
Check-Equals (Hash-File $exe) (Hash-File $helper) 'MSI maintenance helper matches build'
Check-Equals $version.Display (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion 'EXE product version'
Check-Equals $version.FileVersion (Get-Item -LiteralPath $exe).VersionInfo.FileVersion 'EXE file version'
Check-Equals $version.FileVersion ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Version` FROM `File` WHERE `File` = ''PinlyExe''')) 'MSI file version'
$productQuery = 'SELECT `Value` FROM `Property` WHERE `Property` = ''ProductVersion'''
$codeQuery = 'SELECT `Value` FROM `Property` WHERE `Property` = ''ProductCode'''
Check-Equals $version.MsiProductVersion ([PinlyPackageCheck]::StringValue($installer, $productQuery)) 'MSI product version'
Check-Equals '--prepare-upgrade' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Target` FROM `CustomAction` WHERE `Action` = ''PreparePinlyUpdate''')) 'MSI maintenance action'
Check-Equals '--remove-pinly-setup' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Target` FROM `CustomAction` WHERE `Action` = ''ExitInstalledPinly''')) 'MSI uninstall action'
Check-Equals '1230' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Sequence` FROM `InstallUISequence` WHERE `Action` = ''PinlyWelcome''')) 'MSI shell launch has a welcome dialog'
Check-Equals '1300' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Sequence` FROM `InstallUISequence` WHERE `Action` = ''ExecuteAction''')) 'MSI shell launch executes the install after confirmation'
Check-Equals '-1' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Sequence` FROM `InstallUISequence` WHERE `Action` = ''PinlyFinish''')) 'MSI shell launch has a completion dialog'
Check-Equals '1' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Value` FROM `Property` WHERE `Property` = ''PINLYLAUNCH''')) 'MSI launch is selected by default'
Check-Equals '[#PinlyExe] --setup-launch' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Argument` FROM `ControlEvent` WHERE `Event` = ''MsiLaunchApp''')) 'MSI finish uses the interactive shell launch mode'
Check-Equals '--open' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Arguments` FROM `Shortcut` WHERE `Shortcut` = ''StartPinly''')) 'Start menu shortcut explicitly activates Pinly'
$upgradeQuery = 'SELECT `Value` FROM `Property` WHERE `Property` = ''UpgradeCode'''
Check-Equals $version.MsiProductCode ([PinlyPackageCheck]::StringValue($installer, $codeQuery)) 'MSI product identity'
Check-Equals $version.MsiProductVersion ([PinlyPackageCheck]::StringValue($installer, 'SELECT `VersionMax` FROM `Upgrade` WHERE `ActionProperty` = ''PINLYOLDER''')) 'major upgrade range ends at the candidate version'
Check-Equals '6500' ([PinlyPackageCheck]::StringValue($installer, 'SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = ''RemoveExistingProducts''')) 'old product removal stays inside the install transaction'
if ($BaselineMsi) {
    $baseline = (Get-Item -LiteralPath $BaselineMsi).FullName
    Check-Equals ([PinlyPackageCheck]::StringValue($baseline, $upgradeQuery)) ([PinlyPackageCheck]::StringValue($installer, $upgradeQuery)) 'major upgrade retains the published upgrade family'
    $legacyCode = [PinlyPackageCheck]::StringValue($baseline, $codeQuery)
    if ($legacyCode -eq $version.MsiProductCode) { throw 'Major upgrade must have a new ProductCode.' }
    'PASS major upgrade has a new ProductCode'
    $legacyVersion = [version][PinlyPackageCheck]::StringValue($baseline, $productQuery)
    if ($legacyVersion -ge [version]$version.MsiProductVersion) { throw 'MSI product version did not advance.' }
    'PASS MSI product version advances from beta.6'
    foreach ($component in 'App','UserData') {
        $query = 'SELECT `ComponentId` FROM `Component` WHERE `Component` = ''' + $component + ''''
        Check-Equals ([PinlyPackageCheck]::StringValue($baseline, $query)) ([PinlyPackageCheck]::StringValue($installer, $query)) "shared component identity $component"
    }
}
