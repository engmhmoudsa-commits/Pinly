param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string]$Executable, [switch]$TestRollback)
$ErrorActionPreference = 'Stop'
$stage = Join-Path $Root '.build\msi'
$release = Join-Path $Root 'Release'
New-Item -ItemType Directory -Path $stage -Force | Out-Null
$version = & (Join-Path $PSScriptRoot 'Read-Version.ps1') -Root $Root
$databasePath = if ($TestRollback) { Join-Path $stage 'Pinly-Rollback-Test.msi' } else { Join-Path $release $version.Installer }
$cabinet = Join-Path $stage 'Pinly.cab'
foreach ($file in @($cabinet, $databasePath)) {
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
}
$ddf = @'
.OPTION EXPLICIT
.Set CabinetNameTemplate=Pinly.cab
.Set DiskDirectoryTemplate=.
.Set Cabinet=on
.Set Compress=on
.Set CompressionType=MSZIP
.Set RptFileName=Pinly.rpt
.Set InfFileName=Pinly.inf
Pinly.exe PinlyExe
'@
Copy-Item -LiteralPath $Executable -Destination (Join-Path $stage 'Pinly.exe') -Force
Set-Content -LiteralPath (Join-Path $stage 'Pinly.ddf') -Encoding ascii -Value $ddf
Push-Location -LiteralPath $stage
try {
    & "$env:WINDIR\System32\makecab.exe" /F Pinly.ddf | Out-Null
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $cabinet)) { throw 'Cabinet generation failed.' }
}
finally { Pop-Location }

function Add-Row([string]$Table, [string]$Columns, [object[]]$Values) {
    $fields = (($Columns -split ',') | ForEach-Object { [char]96 + $_ + [char]96 }) -join ','
    $placeholders = (('?' * $Values.Count).ToCharArray()) -join ','
    $db.Execute(('INSERT INTO ' + [char]96 + $Table + [char]96 + " ($fields) VALUES ($placeholders)"), $Values)
}

if (!('MsiDatabase' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'MsiDatabase.cs') }
$db = [MsiDatabase]::new($databasePath)
try {
    $schema = @'
CREATE TABLE {Property} ({Property} CHAR(72) NOT NULL, {Value} LONGCHAR LOCALIZABLE NOT NULL PRIMARY KEY {Property})
CREATE TABLE {Directory} ({Directory} CHAR(72) NOT NULL, {Directory_Parent} CHAR(72), {DefaultDir} CHAR(255) LOCALIZABLE NOT NULL PRIMARY KEY {Directory})
CREATE TABLE {Component} ({Component} CHAR(72) NOT NULL, {ComponentId} CHAR(38), {Directory_} CHAR(72) NOT NULL, {Attributes} SHORT NOT NULL, {Condition} CHAR(255), {KeyPath} CHAR(72) PRIMARY KEY {Component})
CREATE TABLE {Feature} ({Feature} CHAR(38) NOT NULL, {Feature_Parent} CHAR(38), {Title} CHAR(64) LOCALIZABLE, {Description} CHAR(255) LOCALIZABLE, {Display} SHORT, {Level} SHORT NOT NULL, {Directory_} CHAR(72), {Attributes} SHORT NOT NULL PRIMARY KEY {Feature})
CREATE TABLE {FeatureComponents} ({Feature_} CHAR(38) NOT NULL, {Component_} CHAR(72) NOT NULL PRIMARY KEY {Feature_}, {Component_})
CREATE TABLE {File} ({File} CHAR(72) NOT NULL, {Component_} CHAR(72) NOT NULL, {FileName} CHAR(255) LOCALIZABLE NOT NULL, {FileSize} LONG NOT NULL, {Version} CHAR(72), {Language} CHAR(20), {Attributes} SHORT, {Sequence} SHORT NOT NULL PRIMARY KEY {File})
CREATE TABLE {Media} ({DiskId} SHORT NOT NULL, {LastSequence} SHORT NOT NULL, {DiskPrompt} CHAR(64) LOCALIZABLE, {Cabinet} CHAR(255), {VolumeLabel} CHAR(32), {Source} CHAR(72) PRIMARY KEY {DiskId})
CREATE TABLE {Registry} ({Registry} CHAR(72) NOT NULL, {Root} SHORT NOT NULL, {Key} CHAR(255) LOCALIZABLE NOT NULL, {Name} CHAR(255) LOCALIZABLE, {Value} LONGCHAR LOCALIZABLE, {Component_} CHAR(72) NOT NULL PRIMARY KEY {Registry})
CREATE TABLE {RemoveFile} ({FileKey} CHAR(72) NOT NULL, {Component_} CHAR(72) NOT NULL, {FileName} CHAR(255) LOCALIZABLE, {DirProperty} CHAR(72) NOT NULL, {InstallMode} SHORT NOT NULL PRIMARY KEY {FileKey})
CREATE TABLE {Shortcut} ({Shortcut} CHAR(72) NOT NULL, {Directory_} CHAR(72) NOT NULL, {Name} CHAR(128) LOCALIZABLE NOT NULL, {Component_} CHAR(72) NOT NULL, {Target} CHAR(72) NOT NULL, {Arguments} CHAR(255), {Description} CHAR(255) LOCALIZABLE, {Hotkey} SHORT, {Icon_} CHAR(72), {IconIndex} SHORT, {ShowCmd} SHORT, {WkDir} CHAR(72) PRIMARY KEY {Shortcut})
CREATE TABLE {Binary} ({Name} CHAR(72) NOT NULL, {Data} OBJECT NOT NULL PRIMARY KEY {Name})
CREATE TABLE {CustomAction} ({Action} CHAR(72) NOT NULL, {Type} SHORT NOT NULL, {Source} CHAR(72), {Target} CHAR(255) PRIMARY KEY {Action})
CREATE TABLE {Upgrade} ({UpgradeCode} CHAR(38) NOT NULL, {VersionMin} CHAR(20), {VersionMax} CHAR(20), {Language} CHAR(255), {Attributes} SHORT NOT NULL, {Remove} CHAR(255), {ActionProperty} CHAR(72) NOT NULL PRIMARY KEY {UpgradeCode}, {VersionMin}, {VersionMax}, {Language}, {Attributes})
CREATE TABLE {LaunchCondition} ({Condition} CHAR(255) NOT NULL, {Description} CHAR(255) LOCALIZABLE NOT NULL PRIMARY KEY {Condition})
CREATE TABLE {AppSearch} ({Property} CHAR(72) NOT NULL, {Signature_} CHAR(72) NOT NULL PRIMARY KEY {Property}, {Signature_})
CREATE TABLE {RegLocator} ({Signature_} CHAR(72) NOT NULL, {Root} SHORT NOT NULL, {Key} CHAR(255) NOT NULL, {Name} CHAR(255), {Type} SHORT PRIMARY KEY {Signature_})
CREATE TABLE {Signature} ({Signature} CHAR(72) NOT NULL, {FileName} CHAR(255) NOT NULL, {MinVersion} CHAR(20), {MaxVersion} CHAR(20), {MinSize} LONG, {MaxSize} LONG, {MinDate} LONG, {MaxDate} LONG, {Languages} CHAR(255) PRIMARY KEY {Signature})
CREATE TABLE {InstallExecuteSequence} ({Action} CHAR(72) NOT NULL, {Condition} CHAR(255), {Sequence} SHORT PRIMARY KEY {Action})
CREATE TABLE {InstallUISequence} ({Action} CHAR(72) NOT NULL, {Condition} CHAR(255), {Sequence} SHORT PRIMARY KEY {Action})
CREATE TABLE {Dialog} ({Dialog} CHAR(72) NOT NULL, {HCentering} SHORT NOT NULL, {VCentering} SHORT NOT NULL, {Width} SHORT NOT NULL, {Height} SHORT NOT NULL, {Attributes} LONG, {Title} CHAR(128) LOCALIZABLE, {Control_First} CHAR(50), {Control_Default} CHAR(50), {Control_Cancel} CHAR(50) PRIMARY KEY {Dialog})
CREATE TABLE {Control} ({Dialog_} CHAR(72) NOT NULL, {Control} CHAR(50) NOT NULL, {Type} CHAR(20) NOT NULL, {X} SHORT NOT NULL, {Y} SHORT NOT NULL, {Width} SHORT NOT NULL, {Height} SHORT NOT NULL, {Attributes} LONG, {Property} CHAR(50), {Text} LONGCHAR LOCALIZABLE, {Control_Next} CHAR(50), {Help} CHAR(50) LOCALIZABLE PRIMARY KEY {Dialog_}, {Control})
CREATE TABLE {CheckBox} ({Property} CHAR(72) NOT NULL, {Value} CHAR(64) LOCALIZABLE PRIMARY KEY {Property})
CREATE TABLE {ControlCondition} ({Dialog_} CHAR(72) NOT NULL, {Control_} CHAR(50) NOT NULL, {Action} CHAR(50) NOT NULL, {Condition} CHAR(255) NOT NULL PRIMARY KEY {Dialog_},{Control_},{Action},{Condition})
CREATE TABLE {ControlEvent} ({Dialog_} CHAR(72) NOT NULL, {Control_} CHAR(50) NOT NULL, {Event} CHAR(50) NOT NULL, {Argument} CHAR(255) NOT NULL, {Condition} CHAR(255), {Ordering} SHORT PRIMARY KEY {Dialog_}, {Control_}, {Event}, {Argument}, {Condition})
CREATE TABLE {TextStyle} ({TextStyle} CHAR(72) NOT NULL, {FaceName} CHAR(32) NOT NULL LOCALIZABLE, {Size} SHORT NOT NULL, {Color} LONG, {StyleBits} SHORT PRIMARY KEY {TextStyle})
CREATE TABLE {EventMapping} ({Dialog_} CHAR(72) NOT NULL, {Control_} CHAR(50) NOT NULL, {Event} CHAR(50) NOT NULL, {Attribute} CHAR(50) NOT NULL PRIMARY KEY {Dialog_}, {Control_}, {Event})
CREATE TABLE {AdminExecuteSequence} ({Action} CHAR(72) NOT NULL, {Condition} CHAR(255), {Sequence} SHORT PRIMARY KEY {Action})
'@
    foreach ($sql in ($schema -split '\r?\n')) {
        $db.Execute($sql.Replace('LOCALIZABLE NOT NULL','NOT NULL LOCALIZABLE').Replace([char]123,[char]96).Replace([char]125,[char]96), $null)
    }
    $properties = [ordered]@{
        ProductCode = $version.MsiProductCode
        UpgradeCode = '{0CFDFFED-727F-4D2C-9F2A-87943A0F06D7}'
        ProductName = "Pinly $($version.Display)"
        ProductVersion = $version.MsiProductVersion
        ProductLanguage = '1033'
        SecureCustomProperties = 'PINLYOLDER;PINLYNEWER;PINLYWINDOWSBUILD;PINLYREMOVAL'
        Manufacturer = 'Pinly'
        # Pinly closes its installed instance before validation; do not let
        # Restart Manager close or relaunch it during an upgrade or rollback.
        MSIRESTARTMANAGERCONTROL = 'DisableShutdown'
        DefaultUIFont = 'Body'
        PINLYLAUNCH = '1'
        MsiLogging = 'voicewarmup'
        ARPNOMODIFY = '1'
        ARPNOREPAIR = '1'
    }
    foreach ($name in $properties.Keys) { Add-Row Property 'Property,Value' @($name,$properties[$name]) }
    Add-Row Upgrade 'UpgradeCode,VersionMax,Attributes,ActionProperty' @($properties.UpgradeCode,$version.MsiProductVersion,0,'PINLYOLDER')
    # OnlyDetect (2) and VersionMinInclusive (256) protect newer or duplicate product identities.
    Add-Row Upgrade 'UpgradeCode,VersionMin,Attributes,ActionProperty' @($properties.UpgradeCode,$version.MsiProductVersion,258,'PINLYNEWER')
    Add-Row LaunchCondition 'Condition,Description' @('Installed OR NOT PINLYNEWER','An equal or newer version of Pinly is already installed.')
    Add-Row AppSearch 'Property,Signature_' @('PINLYWINDOWSBUILD','WindowsBuildNumber')
    Add-Row RegLocator 'Signature_,Root,Key,Name,Type' @('WindowsBuildNumber',2,'SOFTWARE\Microsoft\Windows NT\CurrentVersion','CurrentBuildNumber',18)
    Add-Row LaunchCondition 'Condition,Description' @('Installed OR (VersionNT64 AND PINLYWINDOWSBUILD >= 17763 AND NOT ALLUSERS)', 'Pinly requires 64-bit Windows 10 version 1809 or later and installs for the current user.')
    foreach ($row in @(
        ,@('TARGETDIR',$null,'SourceDir')
        ,@('LocalAppDataFolder','TARGETDIR','.')
        ,@('PINLYDIR','LocalAppDataFolder','Pinly')
        ,@('APPDIR','PINLYDIR','Application')
        ,@('STATEDIR','PINLYDIR','State')
        ,@('ProgramMenuFolder','TARGETDIR','.')
    )) { Add-Row Directory 'Directory,Directory_Parent,DefaultDir' $row }
    Add-Row Component 'Component,ComponentId,Directory_,Attributes,KeyPath' @('App','{DC6D2966-97F9-4FC4-8A8B-8A1F1F918F7F}','APPDIR',256,'PinlyExe')
    Add-Row Component 'Component,ComponentId,Directory_,Attributes,KeyPath' @('UserData','{FFE2FFBF-54B9-4F78-A000-239D4634760C}','PINLYDIR',260,'PinlyInstall')
    Add-Row Feature 'Feature,Title,Description,Display,Level,Directory_,Attributes' @('Main','Pinly','Pinly desktop application',1,1,'APPDIR',0)
    Add-Row FeatureComponents 'Feature_,Component_' @('Main','App')
    Add-Row FeatureComponents 'Feature_,Component_' @('Main','UserData')
    Add-Row File 'File,Component_,FileName,FileSize,Version,Attributes,Sequence' @('PinlyExe','App','Pinly.exe',[int](Get-Item -LiteralPath $Executable).Length,$version.FileVersion,16896,1)
    Add-Row Media 'DiskId,LastSequence,Cabinet' @(1,1,'#Pinly.cab')
    Add-Row Registry 'Registry,Root,Key,Name,Value,Component_' @('PinlyInstall',1,'Software\Pinly','Installed','1','UserData')
    Add-Row Shortcut 'Shortcut,Directory_,Name,Component_,Target,Arguments,Description,WkDir' @('StartPinly','ProgramMenuFolder','Pinly','UserData','[#PinlyExe]','--open','Pinly window pinning utility','APPDIR')
    # Portable and MSI share state. Removing the MSI leaves that state available to Portable.
    Add-Row RemoveFile 'FileKey,Component_,DirProperty,InstallMode' @('AppFolder','UserData','APPDIR',2)
    Add-Row CustomAction 'Action,Type,Source,Target' @('ExitInstalledPinly',18,'PinlyExe','--remove-pinly-setup')
    Add-Row CustomAction 'Action,Type,Source,Target' @('PreparePinlyUpdate',2,'PinlyMaintenance','--prepare-upgrade')
    # Recheck the installed process just before file replacement and on rollback.
    # Explorer can launch the saved Run entry after the initial validation check.
    Add-Row CustomAction 'Action,Type,Source,Target' @('PreparePinlyFiles',1026,'PinlyMaintenance','--prepare-upgrade')
    Add-Row CustomAction 'Action,Type,Source,Target' @('PreparePinlyRollback',1282,'PinlyMaintenance','--prepare-upgrade')
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('PreparePinlyFiles','PINLYOLDER',3950)
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('PreparePinlyRollback','PINLYOLDER',6410)
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('ExitInstalledPinly','Installed AND REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE',1350)
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('PreparePinlyUpdate','PINLYOLDER OR (Installed AND REINSTALL AND NOT (REMOVE="ALL"))',1360)
    # Install the shared components first. Their registered clients protect them when
    # the old MSI removes its registration. Keep both operations in the rollback transaction.
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('InstallExecute','PINLYOLDER',6450)
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('RemoveExistingProducts','PINLYOLDER',6500)
    if ($TestRollback) {
        Add-Row CustomAction 'Action,Type,Target' @('TestRollback',19,'Intentional Pinly installer rollback test')
        Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('TestRollback','PINLYOLDER',6550)
    }
    $sequence = [ordered]@{
        FindRelatedProducts=25; AppSearch=50; LaunchConditions=100; CostInitialize=800; FileCost=900; CostFinalize=1000; InstallValidate=1400
        InstallInitialize=1500; ProcessComponents=1600; UnpublishFeatures=1800; RemoveRegistryValues=2600
        RemoveShortcuts=3200; RemoveFiles=3500; InstallFiles=4000; CreateShortcuts=4500; WriteRegistryValues=5000
        RegisterUser=6000; RegisterProduct=6100; PublishFeatures=6300; PublishProduct=6400; InstallFinalize=6600
    }
    foreach ($action in $sequence.Keys) { Add-Row InstallExecuteSequence 'Action,Sequence' @($action,$sequence[$action]) }
    foreach ($action in @('CostInitialize','FileCost','CostFinalize','InstallValidate','InstallInitialize','InstallFiles','InstallFinalize')) {
        Add-Row AdminExecuteSequence 'Action,Sequence' @($action,$sequence[$action])
    }
    Add-Row AdminExecuteSequence 'Action,Sequence' @('InstallAdminPackage',3900)
    . (Join-Path $PSScriptRoot 'Write-InstallerUi.ps1')
    $db.AddBinary('PinlyMaintenance', $Executable)
    $db.AddStream('Pinly.cab', $cabinet)
    $packageCode = '{' + [guid]::NewGuid().ToString().ToUpperInvariant() + '}'
    $db.SetSummary([ordered]@{2='Pinly'; 3='Pinly Setup'; 4='Pinly'; 7='x64;1033'; 9=$packageCode; 14=300; 15=10; 19=2})
    $db.Commit()
}
finally { $db.Dispose() }
