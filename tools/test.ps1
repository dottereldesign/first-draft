param([string]$Dotnet = 'dotnet', [switch]$Audio, [switch]$RecordingOnly)
$ErrorActionPreference = 'Stop'
$taskProject = Split-Path $PSScriptRoot -Parent
$testRoot = Join-Path $taskProject 'tests'
$uiTests = Join-Path $testRoot 'ui'
$taskReport = Join-Path $taskProject 'artifacts\self-test.txt'
& $Dotnet build (Join-Path $taskProject 'FirstDraft.csproj') -c Release -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$taskArguments = @((Join-Path $taskProject 'bin\Release\net10.0-windows\FirstDraft.dll'), '--self-test', '--report', $taskReport)
if ($RecordingOnly) { $taskArguments += '--recording-only' }
elseif ($Audio) { $taskArguments += '--punch-check' }
& $Dotnet @taskArguments
$taskNativeCode = $LASTEXITCODE
Get-Content -LiteralPath $taskReport
if ($taskNativeCode -ne 0) { throw 'Native regression tests failed.' }
if ($RecordingOnly) {
    & node --test (Join-Path $uiTests 'space-gesture.test.cjs') (Join-Path $uiTests 'writing-trim.test.cjs')
    if ($LASTEXITCODE -ne 0) { throw 'Recording controls failed.' }
    return
}
$taskTests = @(Get-ChildItem -LiteralPath $uiTests -Filter '*.test.cjs' | ForEach-Object { $_.FullName })
if (!$taskTests.Count) { throw 'Missing interface tests.' }
& node --test @taskTests
if ($LASTEXITCODE -ne 0) { throw 'UI regression tests failed.' }
& (Join-Path $testRoot 'installer.test.ps1')
