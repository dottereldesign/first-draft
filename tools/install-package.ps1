param(
    [string]$PackagePath = $PSScriptRoot,
    [string]$ProgramsDirectory = (Join-Path $env:LOCALAPPDATA 'Programs'),
    [string]$DesktopDirectory = [Environment]::GetFolderPath('Desktop'),
    [switch]$SkipShortcut
)
$ErrorActionPreference = 'Stop'
$taskSource = (Resolve-Path -LiteralPath $PackagePath).Path
foreach ($taskRequired in @('FirstDraft.exe', 'FirstDraft.dll', 'ui\index.html', 'assets\FirstDraft.ico')) {
    if (-not (Test-Path -LiteralPath (Join-Path $taskSource $taskRequired) -PathType Leaf)) { throw "Incomplete package: $taskRequired is missing. Extract the entire ZIP first." }
}
$taskPrograms = [IO.Path]::GetFullPath($ProgramsDirectory).TrimEnd('\', '/')
# Keep the existing install directory so upgrades replace the old app in place.
$taskInstall = Join-Path $taskPrograms 'MusicLab'
$taskStage = Join-Path $taskPrograms ('MusicLab-install-' + [guid]::NewGuid().ToString('N'))
$taskPrevious = Join-Path $taskPrograms ('MusicLab-previous-' + [guid]::NewGuid().ToString('N'))
foreach ($taskPath in @($taskInstall, $taskStage, $taskPrevious)) {
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($taskPath)) -ne $taskPrograms) { throw 'Installation paths must stay inside the chosen Programs directory.' }
}
if ($taskSource -eq $taskInstall -or $taskSource.StartsWith($taskInstall + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Run Install.ps1 from an extracted package outside the installed app folder.' }
if ($taskStage.StartsWith($taskSource.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'The installation directory cannot be inside the source package.' }
$taskOwnedExecutables = @(
    (Join-Path $taskInstall 'MusicLab.exe'),
    (Join-Path $taskInstall 'MarginAndMic.exe'),
    (Join-Path $taskInstall 'MarginNMix.exe'),
    (Join-Path $taskInstall 'FirstDraft.exe')
)
$taskRunning = Get-Process MusicLab,MarginAndMic,MarginNMix,FirstDraft -ErrorAction SilentlyContinue | Where-Object { $_.Path -in $taskOwnedExecutables }
if ($taskRunning) { throw "Close First Draft before updating. Your recordings stay in its separate library." }
New-Item -ItemType Directory -Path $taskStage -Force | Out-Null
try {
    Get-ChildItem -LiteralPath $taskSource -Force | Copy-Item -Destination $taskStage -Recurse -Force
    # Verify the entire copy before touching the installed application.
    foreach ($taskFile in Get-ChildItem -LiteralPath $taskSource -File -Recurse -Force) {
        $taskRelative = $taskFile.FullName.Substring($taskSource.TrimEnd('\').Length + 1)
        if ((Get-FileHash -LiteralPath $taskFile.FullName).Hash -ne (Get-FileHash -LiteralPath (Join-Path $taskStage $taskRelative)).Hash) { throw "Package copy failed verification: $taskRelative" }
    }
    $taskHadPrevious = Test-Path -LiteralPath $taskInstall
    if ($taskHadPrevious) { Move-Item -LiteralPath $taskInstall -Destination $taskPrevious }
    try { Move-Item -LiteralPath $taskStage -Destination $taskInstall }
    catch {
        if ($taskHadPrevious) { Move-Item -LiteralPath $taskPrevious -Destination $taskInstall }
        throw
    }
} finally {
    if (Test-Path -LiteralPath $taskStage) { Remove-Item -LiteralPath $taskStage -Recurse -Force }
}
if (-not $SkipShortcut) {
    New-Item -ItemType Directory -Path $DesktopDirectory -Force | Out-Null
    $taskShell = New-Object -ComObject WScript.Shell
    $taskShortcut = $taskShell.CreateShortcut((Join-Path $DesktopDirectory "First Draft.lnk"))
    $taskShortcut.TargetPath = Join-Path $taskInstall 'FirstDraft.exe'
    $taskShortcut.Arguments = ''
    $taskShortcut.WorkingDirectory = $taskInstall
    # A new icon filename avoids stale Windows shortcut icons without restarting Explorer.
    $taskIcon = Join-Path $taskInstall 'assets\FirstDraft.ico'
    $taskIconHash = (Get-FileHash -LiteralPath $taskIcon).Hash.Substring(0, 12).ToLowerInvariant()
    $taskShortcutIcon = Join-Path $taskInstall "assets\FirstDraft-$taskIconHash.ico"
    Copy-Item -LiteralPath $taskIcon -Destination $taskShortcutIcon -Force
    $taskShortcut.IconLocation = $taskShortcutIcon
    $taskShortcut.Description = 'Tap Space to play. Hold to record. Write to your takes.'
    $taskShortcut.Save()
    # Remove only shortcuts from our two previous names, after the replacement is saved.
    foreach ($taskOldName in @('Music Lab.lnk', 'Margin & Mic.lnk')) {
        $taskOldShortcutPath = Join-Path $DesktopDirectory $taskOldName
        if (Test-Path -LiteralPath $taskOldShortcutPath) {
            $taskOldShortcut = $taskShell.CreateShortcut($taskOldShortcutPath)
            if ($taskOldShortcut.TargetPath -in $taskOwnedExecutables) {
                Remove-Item -LiteralPath $taskOldShortcutPath
            }
        }
    }
}
[pscustomobject]@{ App = Join-Path $taskInstall 'FirstDraft.exe'; PreviousApp = $(if ($taskHadPrevious) { $taskPrevious } else { $null }); Library = Join-Path $env:LOCALAPPDATA 'MusicLab\Library' }
