#requires -Version 5.1
# Check a copied release on a Windows PC without the .NET SDK. Do not launch or install it.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path -LiteralPath $Directory).Path
$setup = @(Get-ChildItem -LiteralPath $dir -Filter 'WinSnipMark-*-win-x64-Setup.exe' -File)
if ($setup.Count -ne 1) { throw 'Expected a single installer' }
$setup = $setup[0]
$version = $setup.VersionInfo.ProductVersion.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+(-(preview|rc)\.\d+)?$') { throw 'Invalid setup version' }
$base = "WinSnipMark-$version-win-x64"
if ($setup.Name -ne "$base-Setup.exe") { throw 'Installer name mismatch' }
$zip = Get-Item -LiteralPath (Join-Path $dir "$base-Portable.zip")
$manifest = Get-Content -LiteralPath (Join-Path $dir 'SHA256SUMS.txt')
foreach ($file in $setup,$zip) {
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    if ($manifest -notcontains "$hash  $($file.Name)") { throw "Hash mismatch: $($file.Name)" }
    Write-Output "Verified $($file.Name)"
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    if (!$archive.GetEntry('README.md') -or !($archive.Entries.FullName -like 'Licenses/*LICENSE*')) {
        throw 'README or third-party licenses missing'
    }
    $exe = $archive.GetEntry('ScreenshotTool.exe')
    if (!$exe -or $exe.Length -gt 512MB) { throw 'Unexpected portable executable' }
    $temp = [IO.Path]::GetTempFileName()
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($exe, $temp, $true)
        $info = (Get-Item -LiteralPath $temp).VersionInfo
        if ($info.ProductVersion.Split('+')[0] -ne $version -or
            $info.FileVersion.Trim() -ne $setup.VersionInfo.FileVersion.Trim()) {
            throw 'Version mismatch between installer and portable app'
        }
        Write-Output "Matched product $version, file version $($info.FileVersion.Trim())"
        Write-Output "Portable EXE SHA-256 $((Get-FileHash -LiteralPath $temp).Hash)"
    } finally { Remove-Item -LiteralPath $temp }
} finally { $archive.Dispose() }
