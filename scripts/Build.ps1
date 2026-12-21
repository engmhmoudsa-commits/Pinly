[CmdletBinding()]
param([switch]$SkipInstaller, [switch]$Tests)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root '.build'
$release = Join-Path $root 'Release'
$portable = Join-Path $release 'Portable'
$version = & (Join-Path $PSScriptRoot 'Read-Version.ps1') -Root $root
New-Item -ItemType Directory -Path $build,$release,$portable -Force | Out-Null

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$compiler = $env:PINLY_CSC
if (!$compiler -and (Test-Path -LiteralPath $vswhere)) {
    $compiler = & $vswhere -latest -products '*' -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    if (!$compiler) {
        $compiler = & $vswhere -all -products '*' -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
    }
}
if (!$compiler -or !(Test-Path -LiteralPath $compiler)) {
    throw 'Install Visual Studio Build Tools (Roslyn) or set PINLY_CSC to the full path of its csc.exe.'
}

$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (!(Test-Path -LiteralPath $framework)) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
}
$references = @('mscorlib','System','System.Core','System.Drawing','System.Windows.Forms','System.Runtime.Serialization','System.Xml') |
    ForEach-Object { '/reference:' + (Join-Path $framework "$_.dll") }
$versionSource = Join-Path $build 'Version.cs'
@"
[assembly: System.Reflection.AssemblyVersion("$($version.AssemblyVersion)")]
[assembly: System.Reflection.AssemblyFileVersion("$($version.FileVersion)")]
[assembly: System.Reflection.AssemblyInformationalVersion("$($version.Display)")]
"@ | Set-Content -LiteralPath $versionSource -Encoding ascii
$src = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName) + $versionSource
$manifest = '/win32manifest:' + (Join-Path $root 'src\app.manifest')
$icon = '/win32icon:' + (Join-Path $root 'assets\Pinly.ico')
$common = @('/nologo','/noconfig','/nostdlib+','/langversion:8','/codepage:65001','/platform:x64','/deterministic+','/optimize+','/warnaserror+') + $references + @($manifest,$icon)
$exe = Join-Path $release 'Pinly.exe'
& $compiler @common '/target:winexe' "/out:$exe" @src
if ($LASTEXITCODE) { throw "Pinly compilation failed ($LASTEXITCODE)." }

Copy-Item -LiteralPath $exe -Destination $portable -Force
Copy-Item -LiteralPath (Join-Path $root 'assets\Pinly.ico') -Destination $release -Force
$policyFiles = @('LICENSE', 'LICENSE_AR.md', 'THIRD_PARTY_NOTICES.md')
$documentation = Join-Path $release 'Documentation'
New-Item -ItemType Directory -Path $documentation -Force | Out-Null
$docs = @(Get-ChildItem -LiteralPath (Join-Path $root 'docs') -File -Filter '*.md' |
    Where-Object Name -ne 'QUICK_START.md' | Sort-Object Name)
foreach ($destination in @($documentation, $portable)) {
    Copy-Item -LiteralPath (Join-Path $root 'docs\QUICK_START.md') -Destination (Join-Path $destination 'README.md') -Force
    Copy-Item -LiteralPath (Join-Path $root 'CHANGELOG.md') -Destination $destination -Force
    foreach ($policyFile in $policyFiles) {
        Copy-Item -LiteralPath (Join-Path $root $policyFile) -Destination $destination -Force
    }
    $docsDestination = Join-Path $destination 'docs'
    New-Item -ItemType Directory -Path $docsDestination -Force | Out-Null
    $docs | Copy-Item -Destination $docsDestination -Force
}
$portableFiles = @('Pinly.exe','README.md','CHANGELOG.md') + $policyFiles +
    @($docs | ForEach-Object { "docs/$($_.Name)" })
$archivePath = Join-Path $release $version.Portable
$stream = [IO.File]::Create($archivePath)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $portableFiles) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $portable $entry),$entry) | Out-Null
        }
    }
    finally { $archive.Dispose() }
}
finally { $stream.Dispose() }
if (!$SkipInstaller) { & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -Root $root -Executable $exe }
$artifactNames = @('Pinly.exe','Pinly.ico',$version.Portable)
if (!$SkipInstaller) { $artifactNames += $version.Installer }
$artifactNames | ForEach-Object {
    (Get-FileHash -LiteralPath (Join-Path $release $_) -Algorithm SHA256).Hash.ToLowerInvariant() + "  $_"
} | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii
if ($Tests) {
    $test = Join-Path $build 'Pinly.Tests.exe'
    $wpfFramework = if (Test-Path -LiteralPath (Join-Path $framework 'PresentationFramework.dll')) { $framework } else { Join-Path $framework 'WPF' }
    $wpf = @('WindowsBase','PresentationCore','PresentationFramework') | ForEach-Object { '/reference:' + (Join-Path $wpfFramework "$_.dll") }
    $testSources = Get-ChildItem -LiteralPath (Join-Path $root 'tests') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName
    & $compiler @common @wpf '/target:exe' '/main:Pinly.Tests' "/out:$test" @src @testSources
    if ($LASTEXITCODE) { throw "Test compilation failed ($LASTEXITCODE)." }
    $preview = Join-Path $build 'Pinly.UiPreview.exe'
    & $compiler @common '/target:winexe' '/main:Pinly.PreviewUi' "/out:$preview" @src (Join-Path $root 'tests\PreviewUi.cs')
    if ($LASTEXITCODE) { throw "UI preview compilation failed ($LASTEXITCODE)." }
}
