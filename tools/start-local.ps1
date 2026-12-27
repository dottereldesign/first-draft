param([string]$Library)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot -Parent)
$Host.UI.RawUI.WindowTitle = 'First Draft - Hot Reload'
if (!$Library -and (Get-Process -Name FirstDraft,MarginNMix -ErrorAction SilentlyContinue)) {
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show('Close the running studio before starting First Draft with hot reload.', 'First Draft')
    exit
}
$dotnet = Join-Path $env:USERPROFILE '.codex\runtimes\dotnet\dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet).Source }
$env:DOTNET_ROOT = Split-Path $dotnet
$env:Path = "$env:DOTNET_ROOT;$env:Path"
$env:FIRST_DRAFT_UI = (Resolve-Path -LiteralPath 'src\windows\ui').Path
$watchArgs = @('watch', '--project', 'FirstDraft.csproj', 'run')
if ($Library) { $watchArgs += @('--', '--library', ('"' + $Library + '"')) }

# Stop the watcher when this window closes so later edits cannot reopen it.
$env:FIRST_DRAFT_CLOSE_EVENT = 'FirstDraft-' + [guid]::NewGuid().ToString('N')
$closed = [Threading.EventWaitHandle]::new($false, [Threading.EventResetMode]::ManualReset, $env:FIRST_DRAFT_CLOSE_EVENT)
try {
    $watch = Start-Process -FilePath $dotnet -ArgumentList $watchArgs -NoNewWindow -PassThru
    while (!$watch.HasExited) {
        if ($closed.WaitOne(500)) {
            if (!$watch.WaitForExit(1500)) { $watch.Kill() }
            break
        }
    }
} finally {
    $closed.Dispose()
}
