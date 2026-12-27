#requires -Version 7.0
# Run after package.ps1. Point Previous at an extracted older portable package.
param([Parameter(Mandatory)][string]$Previous)
$ErrorActionPreference = 'Stop'
$Previous = (Resolve-Path -LiteralPath $Previous).Path
$root = Split-Path $PSScriptRoot
$id = [guid]::NewGuid().ToString('N')
$name = "WinSnipMark-Test-$id"
$work = (New-Item -ItemType Directory "$root\artifacts\$name").FullName
$app = "$work\Win SnipMark"
$target = "$app\ScreenshotTool.exe"
$run = "HKCU:\Software\$name"
$arp = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{0}_is1" -f $name
$menu = [Environment]::GetFolderPath('Programs') + "\$name.lnk"
$desk = [Environment]::GetFolderPath('DesktopDirectory') + "\$name.lnk"
$payload = "$root\artifacts\portable"
$uninstall = "$app\unins000.exe"
function Assert-InstallResult($ok, $reason) {
    if (!$ok) { throw "$reason (logs in $work)" }
}
function New-TestSetup($source) {
    $version = (Get-Item "$source\ScreenshotTool.exe").VersionInfo.ProductVersion.Split('+')[0]
    & "$root\.tools\inno\tools\ISCC.exe" /Q "/DTestId=$id" "/DPayload=$source" "/DReleaseVersion=$version" "/O$work" "$PSScriptRoot\WinSnipMark.iss" | Out-Host
    if ($LASTEXITCODE) { throw 'Test build failed' }
    return "$work\$name-$version-win-x64-Setup.exe"
}
function Invoke-SetupTest($file, $step, $options = '', [switch]$Reject) {
    $arguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="{0}\{1}.log" {2}' -f $work,$step,$options
    if ($file -ne $uninstall) { $arguments += ' /DIR="{0}"' -f $app }
    $proc = Start-Process -FilePath $file -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    Write-Host "$step exit $($proc.ExitCode)"
    Assert-InstallResult (($proc.ExitCode -ne 0) -eq $Reject.IsPresent) $step
}
function Assert-Installed($source) {
    Assert-InstallResult ((Get-FileHash $target).Hash -eq (Get-FileHash "$source\ScreenshotTool.exe").Hash) 'Wrong executable'
    Assert-InstallResult ((Get-FileHash "$app\README.md").Hash -eq (Get-FileHash "$source\README.md").Hash) 'Wrong README'
    $version = (Get-Item $target).VersionInfo.ProductVersion.Split('+')[0]
    Assert-InstallResult ((Get-ItemPropertyValue $arp DisplayVersion) -eq $version) 'Wrong installed version'
    Assert-InstallResult (Test-Path "$app\Licenses\*") 'No licenses'
    $shell = New-Object -ComObject WScript.Shell
    Assert-InstallResult ($shell.CreateShortcut($menu).TargetPath -eq $target) 'Start menu'
}
$old = New-TestSetup $Previous
$new = New-TestSetup $payload
Assert-InstallResult ($new -ne $old) 'Select an older release'
try {
    Invoke-SetupTest $old fresh
    Assert-Installed $Previous
    Assert-InstallResult (!(Test-Path $desk) -and !(Test-Path $run)) 'Unexpected desktop or startup entry'
    Set-Content "$app\unrelated.txt" 'keep'
    Copy-Item "$root\src\ScreenshotTool.App\ScreenshotTool.ico" "$app\user-image.ico"
    New-Item $run | Out-Null
    Set-ItemProperty $run ScreenshotTool ('"{0}"' -f $target)
    $mutex = [Threading.Mutex]::new($false, "Local\$name")
    try {
        Invoke-SetupTest $new busy -Reject
        Invoke-SetupTest $uninstall busyUninstall -Reject
        Assert-Installed $Previous
    } finally { $mutex.Dispose() }
    $lock = [IO.File]::Open($target,'Open','Read','Read')
    try { Invoke-SetupTest $new locked -Reject } finally { $lock.Dispose() }
    Assert-Installed $Previous
    Invoke-SetupTest $new upgrade '/TASKS=desktopicon'
    Assert-Installed $payload
    Assert-InstallResult ((New-Object -ComObject WScript.Shell).CreateShortcut($desk).TargetPath -eq $target) 'Desktop icon'
    Assert-InstallResult ((Get-ItemPropertyValue $run ScreenshotTool) -eq ('"{0}"' -f $target)) 'Startup lost'
    Invoke-SetupTest $new repair
    Assert-Installed $payload
    Invoke-SetupTest $old downgrade -Reject
    Assert-Installed $payload
    Invoke-SetupTest $uninstall uninstall
    foreach ($item in $target,$menu,$desk,$arp) { Assert-InstallResult (!(Test-Path $item)) "Not removed $item" }
    Assert-InstallResult ($null -eq (Get-ItemProperty $run).ScreenshotTool) 'Startup not removed'
    Assert-InstallResult ((Get-Content "$app\unrelated.txt") -eq 'keep' -and (Test-Path "$app\user-image.ico")) 'User files missing'
    Set-ItemProperty $run ScreenshotTool 'D:\Portable\ScreenshotTool.exe'
    Invoke-SetupTest $new reinstall
    Assert-Installed $payload
    Invoke-SetupTest $uninstall removeAgain
    Assert-InstallResult ((Get-ItemPropertyValue $run ScreenshotTool) -eq 'D:\Portable\ScreenshotTool.exe') 'Foreign startup changed'
    Write-Host "Install checks passed. Logs in $work"
} finally {
    if (Test-Path $uninstall) { Invoke-SetupTest $uninstall cleanup }
    if (Test-Path $run) { Remove-Item -LiteralPath $run }
}
