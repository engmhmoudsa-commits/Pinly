param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$display = (Get-Content -LiteralPath (Join-Path $Root 'VERSION') -Raw).Trim()
if ($display -notmatch '^(\d+\.\d+\.\d+)(?:-beta\.([1-9]\d*))?$') {
    throw "Invalid Pinly version: $display"
}
$product = $Matches[1]
$revision = if ($Matches[2]) { [int]$Matches[2] } else { 0 }
$fields = $product.Split('.') | ForEach-Object { [int]$_ }
if ($fields[0] -gt 255 -or $fields[1] -gt 255 -or $fields[2] -gt 65535 -or $revision -gt 65535) {
    throw "Version fields exceed Windows Installer or PE limits: $display"
}
# The visible beta stays at 7. The file version must exceed the owner-test build.
$fileRevision = if ($display -eq '1.0.0-beta.7') { 12 } else { $revision }
[pscustomobject]@{
    Display = $display
    # Advance both MSI identity fields for the next major installer release.
    # Windows Installer compares three numeric fields independently of the app's SemVer.
    MsiProductVersion = '1.0.6'
    MsiProductCode = '{381B3F9E-7777-43C3-A36F-1D12426A1D30}'
    AssemblyVersion = "$product.0"
    FileVersion = "$product.$fileRevision"
    Portable = "Pinly-$display-Portable-x64.zip"
    Installer = "Pinly-$display-Setup-x64.msi"
}
