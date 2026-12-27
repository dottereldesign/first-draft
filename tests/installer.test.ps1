$ErrorActionPreference = 'Stop'
$taskRoot = Join-Path ([IO.Path]::GetTempPath()) ('MusicLab-installer-check-' + [guid]::NewGuid().ToString('N'))
$taskPackage = Join-Path $taskRoot 'package'
$taskPrograms = Join-Path $taskRoot 'Programs'
$taskDesktop = Join-Path $taskRoot 'Desktop'
$taskInstaller = Join-Path (Split-Path $PSScriptRoot -Parent) 'tools\install-package.ps1'
New-Item -ItemType Directory -Path (Join-Path $taskPackage 'ui'), (Join-Path $taskPackage 'assets') -Force | Out-Null
foreach ($taskFile in @('FirstDraft.exe', 'FirstDraft.dll', 'ui\index.html', 'assets\FirstDraft.ico')) { [IO.File]::WriteAllText((Join-Path $taskPackage $taskFile), 'synthetic package v1') }
function Assert-Install($Condition, $Description) { if (-not $Condition) { throw $Description }; Write-Output "PASS $Description" }
try {
    $taskResult = & $taskInstaller -PackagePath $taskPackage -ProgramsDirectory $taskPrograms -DesktopDirectory $taskDesktop
    $taskLink = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $taskDesktop "First Draft.lnk"))
    Assert-Install ((Test-Path -LiteralPath $taskResult.App) -and $taskLink.TargetPath -eq $taskResult.App -and $taskLink.Arguments -eq '') 'Fresh package install creates the application and a clean desktop shortcut'
    [IO.File]::WriteAllText((Join-Path $taskPackage 'FirstDraft.dll'), 'synthetic package v2')
    $taskResult = & $taskInstaller -PackagePath $taskPackage -ProgramsDirectory $taskPrograms -SkipShortcut
    Assert-Install (([IO.File]::ReadAllText((Join-Path $taskResult.PreviousApp 'FirstDraft.dll'))) -eq 'synthetic package v1' -and ([IO.File]::ReadAllText((Join-Path $taskPrograms 'MusicLab\FirstDraft.dll'))) -eq 'synthetic package v2') 'Updating preserves the previous app and installs the complete new package'
    $taskLocked = [IO.File]::Open((Join-Path $taskPackage 'FirstDraft.dll'), [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    $taskRejected = $false
    try { & $taskInstaller -PackagePath $taskPackage -ProgramsDirectory $taskPrograms -SkipShortcut | Out-Null } catch { $taskRejected = $true } finally { $taskLocked.Dispose() }
    Assert-Install ($taskRejected -and ([IO.File]::ReadAllText((Join-Path $taskPrograms 'MusicLab\FirstDraft.dll'))) -eq 'synthetic package v2' -and @(Get-ChildItem -LiteralPath $taskPrograms -Filter 'MusicLab-install-*').Count -eq 0) 'Failed copy leaves the installed app untouched and cleans staging'
    $taskUpgradePrograms = Join-Path $taskRoot 'UpgradePrograms'
    $taskUpgradeDesktop = Join-Path $taskRoot 'UpgradeDesktop'
    $taskLegacyInstall = Join-Path $taskUpgradePrograms 'MusicLab'
    New-Item -ItemType Directory -Path $taskLegacyInstall,$taskUpgradeDesktop -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $taskLegacyInstall 'MusicLab.exe'), 'legacy application')
    [IO.File]::WriteAllText((Join-Path $taskLegacyInstall 'MarginAndMic.exe'), 'previous application')
    $taskLegacyLinkPath = Join-Path $taskUpgradeDesktop 'Music Lab.lnk'
    $taskLegacyLink = (New-Object -ComObject WScript.Shell).CreateShortcut($taskLegacyLinkPath)
    $taskLegacyLink.TargetPath = Join-Path $taskLegacyInstall 'MusicLab.exe'
    $taskLegacyLink.Save()
    $taskPreviousLinkPath = Join-Path $taskUpgradeDesktop 'Margin & Mic.lnk'
    $taskPreviousLink = (New-Object -ComObject WScript.Shell).CreateShortcut($taskPreviousLinkPath)
    $taskPreviousLink.TargetPath = Join-Path $taskLegacyInstall 'MarginAndMic.exe'
    $taskPreviousLink.Save()
    $taskUpgrade = & $taskInstaller -PackagePath $taskPackage -ProgramsDirectory $taskUpgradePrograms -DesktopDirectory $taskUpgradeDesktop
    $taskRenamedLink = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $taskUpgradeDesktop "First Draft.lnk"))
    Assert-Install ((Test-Path -LiteralPath $taskUpgrade.App) -and $taskRenamedLink.TargetPath -eq $taskUpgrade.App -and -not (Test-Path -LiteralPath $taskLegacyLinkPath) -and -not (Test-Path -LiteralPath $taskPreviousLinkPath) -and -not (Test-Path -LiteralPath (Join-Path $taskLegacyInstall 'MusicLab.exe')) -and -not (Test-Path -LiteralPath (Join-Path $taskLegacyInstall 'MarginAndMic.exe'))) 'Both previous app names upgrade in place with one renamed shortcut and no stale executable'
    Assert-Install (([IO.File]::ReadAllText((Join-Path $taskUpgrade.PreviousApp 'MusicLab.exe'))) -eq 'legacy application' -and ([IO.File]::ReadAllText((Join-Path $taskUpgrade.PreviousApp 'MarginAndMic.exe'))) -eq 'previous application' -and $taskUpgrade.Library -eq (Join-Path $env:LOCALAPPDATA 'MusicLab\Library')) 'Rename retains both previous applications for rollback and keeps the existing library location'
    $taskLegacyLink.TargetPath = Join-Path $taskRoot 'Unrelated.exe'
    $taskLegacyLink.Save()
    & $taskInstaller -PackagePath $taskPackage -ProgramsDirectory $taskUpgradePrograms -DesktopDirectory $taskUpgradeDesktop | Out-Null
    Assert-Install (Test-Path -LiteralPath $taskLegacyLinkPath) 'A similarly named shortcut pointing elsewhere is left untouched'
    Remove-Item -LiteralPath (Join-Path $taskPackage 'ui\index.html')
    $taskRejected = $false
    try { & $taskInstaller -PackagePath $taskPackage -ProgramsDirectory $taskPrograms -SkipShortcut | Out-Null } catch { $taskRejected = $true }
    Assert-Install ($taskRejected -and (Test-Path -LiteralPath (Join-Path $taskPrograms 'MusicLab\ui\index.html'))) 'Incomplete packages are rejected before changing the installed app'
} finally {
    $taskResolvedRoot = [IO.Path]::GetFullPath($taskRoot)
    if ([IO.Path]::GetDirectoryName($taskResolvedRoot).TrimEnd('\') -ne [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or -not [IO.Path]::GetFileName($taskResolvedRoot).StartsWith('MusicLab-installer-check-')) { throw 'Unexpected installer test cleanup path.' }
    Remove-Item -LiteralPath $taskResolvedRoot -Recurse -Force
}
