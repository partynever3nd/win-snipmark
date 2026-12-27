param([switch]$Publish)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
$oldPath=$env:Path
$oldRoot=$env:DOTNET_ROOT
try {
    if (Test-Path .tools\dotnet\dotnet.exe) {
        $env:DOTNET_ROOT="$PSScriptRoot\.tools\dotnet"
        $env:Path="$env:DOTNET_ROOT;$oldPath"
    }
    dotnet build ScreenshotTool.sln -c Release
    if ($LASTEXITCODE) { throw "Build failed" }
    dotnet test ScreenshotTool.sln -c Release --no-build
    if ($LASTEXITCODE) { throw "Tests failed" }
    if ($Publish) {
        $dest=Join-Path $PSScriptRoot 'artifacts\portable'
        dotnet publish src/ScreenshotTool.App -c Release -r win-x64 --self-contained true -o $dest `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=false -p:DebugType=None -p:SatelliteResourceLanguages=zh-Hans
        if ($LASTEXITCODE) { throw "Publish failed" }
        $licenses=New-Item -Type Directory -Force "$dest\Licenses"
        $assets = Get-Content -Raw src/ScreenshotTool.App/obj/project.assets.json | ConvertFrom-Json
        foreach ($p in $assets.libraries.PSObject.Properties) {
            if ($p.Name -notmatch '^(SkiaSharp|SkiaSharp.NativeAssets.Win32|Microsoft.NETCore.App.Runtime.win-x64|Microsoft.WindowsDesktop.App.Runtime.win-x64|Microsoft.Windows.SDK.NET.Ref)/') {continue}
            foreach ($base in $assets.packageFolders.PSObject.Properties.Name) {
                $folder = Join-Path $base $p.Value.path
                if (Test-Path $folder) {
                    foreach ($f in Get-ChildItem $folder -File | Where-Object Name -Match 'LICENSE|NOTICES') {
                        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $licenses.FullName ($p.Name.Replace('/','-')+'-'+$f.Name))
                    }
                }
            }
        }
        $net = (& dotnet --list-runtimes | Where-Object { $_ -match '^Microsoft.NETCore.App 10\.' } | Select-Object -Last 1).Split(' ')[1]
        foreach($pack in 'microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64'){
            foreach ($base in $assets.packageFolders.PSObject.Properties.Name) {
                $runtime=Join-Path $base "$pack\$net"
                if (Test-Path $runtime) {
                    foreach($f in Get-ChildItem $runtime -File | Where-Object Name -Match 'LICENSE|NOTICES') {
                        Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $licenses.FullName ($pack+'-'+$net+'-'+$f.Name))
                    }
                }
            }
        }
        Copy-Item README.md $dest
        Get-Item "$dest\ScreenshotTool.exe"
    }
}
finally {
    $env:Path=$oldPath
    $env:DOTNET_ROOT=$oldRoot
    Pop-Location
}
