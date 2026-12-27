#requires -Version 7.0
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    function Get-PinnedDependency($Url, $Path, $Hash) {
        if (!(Test-Path -LiteralPath $Path)) { Invoke-WebRequest $Url -OutFile $Path }
        if ((Get-FileHash -LiteralPath $Path).Hash -ne $Hash) { throw "Unexpected SHA-256 for $Path" }
    }
    New-Item -ItemType Directory .tools/inno -Force | Out-Null
    Get-PinnedDependency 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/6.7.3/tools.innosetup.6.7.3.nupkg' '.tools/inno.nupkg' 'F780898E402FF80612CC8D9FCB8C6E02932BD1CB4C900FFDAA31F9341CFB49F4'
    Get-PinnedDependency 'https://raw.githubusercontent.com/jrsoftware/issrc/is-6_7_3/Files/Languages/Unofficial/ChineseSimplified.isl' '.tools/zh.isl' '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278'
    [IO.Compression.ZipFile]::ExtractToDirectory("$PWD\.tools\inno.nupkg", "$PWD\.tools\inno", $true)
    & .\build.ps1 -Publish
    $payload = "$PWD\artifacts\portable"
    $version = (Get-Item "$payload\ScreenshotTool.exe").VersionInfo.ProductVersion.Split('+')[0]
    $dest = (New-Item -ItemType Directory "artifacts/release/$version" -Force).FullName
    $base = "WinSnipMark-$version-win-x64"
    & .\.tools\inno\tools\ISCC.exe /Q "/DPayload=$payload" "/DReleaseVersion=$version" "/O$dest" packaging\WinSnipMark.iss
    if ($LASTEXITCODE) { throw 'Setup compilation failed' }
    $setup = "$dest\$base-Setup.exe"
    $zip = "$dest\$base-Portable.zip"
    tar.exe -a -cf $zip -C $payload ScreenshotTool.exe README.md Licenses
    if ($LASTEXITCODE) { throw 'Portable archive failed' }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $stream = $archive.GetEntry('ScreenshotTool.exe').Open()
        try { $exeHash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($exeHash -ne (Get-FileHash "$payload\ScreenshotTool.exe").Hash) { throw 'Archive mismatch' }
    } finally { $archive.Dispose() }
    Get-FileHash $setup,$zip | ForEach-Object {
        '{0}  {1}' -f $_.Hash, (Split-Path $_.Path -Leaf)
    } | Set-Content "$dest\SHA256SUMS.txt" -Encoding ascii
    Get-Content "$dest\SHA256SUMS.txt"
} finally { Pop-Location }
