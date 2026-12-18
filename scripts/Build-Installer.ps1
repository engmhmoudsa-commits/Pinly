param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference = 'Stop'
$stage = Join-Path $Root '.build\msi'
$release = Join-Path $Root 'Release'
New-Item -ItemType Directory -Path $stage -Force | Out-Null
$databasePath = Join-Path $release 'Pinly-1.0.0-beta.6-Setup-x64.msi'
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
CREATE TABLE {CustomAction} ({Action} CHAR(72) NOT NULL, {Type} SHORT NOT NULL, {Source} CHAR(72), {Target} CHAR(255) PRIMARY KEY {Action})
CREATE TABLE {LaunchCondition} ({Condition} CHAR(255) NOT NULL, {Description} CHAR(255) LOCALIZABLE NOT NULL PRIMARY KEY {Condition})
CREATE TABLE {AppSearch} ({Property} CHAR(72) NOT NULL, {Signature_} CHAR(72) NOT NULL PRIMARY KEY {Property}, {Signature_})
CREATE TABLE {RegLocator} ({Signature_} CHAR(72) NOT NULL, {Root} SHORT NOT NULL, {Key} CHAR(255) NOT NULL, {Name} CHAR(255), {Type} SHORT PRIMARY KEY {Signature_})
CREATE TABLE {Signature} ({Signature} CHAR(72) NOT NULL, {FileName} CHAR(255) NOT NULL, {MinVersion} CHAR(20), {MaxVersion} CHAR(20), {MinSize} LONG, {MaxSize} LONG, {MinDate} LONG, {MaxDate} LONG, {Languages} CHAR(255) PRIMARY KEY {Signature})
CREATE TABLE {InstallExecuteSequence} ({Action} CHAR(72) NOT NULL, {Condition} CHAR(255), {Sequence} SHORT PRIMARY KEY {Action})
CREATE TABLE {AdminExecuteSequence} ({Action} CHAR(72) NOT NULL, {Condition} CHAR(255), {Sequence} SHORT PRIMARY KEY {Action})
'@
    foreach ($sql in ($schema -split '\r?\n')) {
        $db.Execute($sql.Replace('LOCALIZABLE NOT NULL','NOT NULL LOCALIZABLE').Replace([char]123,[char]96).Replace([char]125,[char]96), $null)
    }
    $properties = [ordered]@{
        ProductCode = '{3E37016D-0A7D-4042-AFBF-9A811ED289A3}'
        UpgradeCode = '{0CFDFFED-727F-4D2C-9F2A-87943A0F06D7}'
        ProductName = 'Pinly 1.0.0-beta.6'
        ProductVersion = '1.0.0'
        ProductLanguage = '1033'
        Manufacturer = 'Pinly'
        ARPNOMODIFY = '1'
        ARPNOREPAIR = '1'
    }
    foreach ($name in $properties.Keys) { Add-Row Property 'Property,Value' @($name,$properties[$name]) }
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
    Add-Row File 'File,Component_,FileName,FileSize,Version,Attributes,Sequence' @('PinlyExe','App','Pinly.exe',[int](Get-Item -LiteralPath $Executable).Length,'1.0.0.6',16384,1)
    Add-Row Media 'DiskId,LastSequence,Cabinet' @(1,1,'#Pinly.cab')
    Add-Row Registry 'Registry,Root,Key,Name,Value,Component_' @('PinlyInstall',1,'Software\Pinly','Installed','1','UserData')
    Add-Row Shortcut 'Shortcut,Directory_,Name,Component_,Target,Description,WkDir' @('StartPinly','ProgramMenuFolder','Pinly','UserData','[#PinlyExe]','Pinly window pinning utility','APPDIR')
    foreach ($file in @('settings.json','settings.json.tmp','pins.json','pins.json.tmp')) {
        Add-Row RemoveFile 'FileKey,Component_,FileName,DirProperty,InstallMode' @($file,'UserData',$file,'STATEDIR',2)
    }
    Add-Row RemoveFile 'FileKey,Component_,DirProperty,InstallMode' @('z1StateFolder','UserData','STATEDIR',2)
    Add-Row RemoveFile 'FileKey,Component_,DirProperty,InstallMode' @('z2AppFolder','UserData','APPDIR',2)
    Add-Row RemoveFile 'FileKey,Component_,DirProperty,InstallMode' @('z3PinlyFolder','UserData','PINLYDIR',2)
    Add-Row CustomAction 'Action,Type,Source,Target' @('ExitPinly',18,'PinlyExe','--uninstall')
    Add-Row InstallExecuteSequence 'Action,Condition,Sequence' @('ExitPinly','Installed AND REMOVE="ALL"',1350)
    $sequence = [ordered]@{
        AppSearch=50; LaunchConditions=100; CostInitialize=800; FileCost=900; CostFinalize=1000; InstallValidate=1400
        InstallInitialize=1500; ProcessComponents=1600; UnpublishFeatures=1800; RemoveRegistryValues=2600
        RemoveShortcuts=3200; RemoveFiles=3500; InstallFiles=4000; CreateShortcuts=4500; WriteRegistryValues=5000
        RegisterUser=6000; RegisterProduct=6100; PublishFeatures=6300; PublishProduct=6400; InstallFinalize=6600
    }
    foreach ($action in $sequence.Keys) { Add-Row InstallExecuteSequence 'Action,Sequence' @($action,$sequence[$action]) }
    foreach ($action in @('CostInitialize','FileCost','CostFinalize','InstallValidate','InstallInitialize','InstallFiles','InstallFinalize')) {
        Add-Row AdminExecuteSequence 'Action,Sequence' @($action,$sequence[$action])
    }
    Add-Row AdminExecuteSequence 'Action,Sequence' @('InstallAdminPackage',3900)
    $db.AddStream('Pinly.cab', $cabinet)
    $db.SetSummary([ordered]@{2='Pinly'; 3='Pinly Setup'; 4='Pinly'; 7='x64;1033'; 9='{7DE06713-1F38-4D90-B535-C999B759B0DF}'; 14=300; 15=10; 19=2})
    $db.Commit()
}
finally { $db.Dispose() }
