param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$taskProject = Split-Path $PSScriptRoot -Parent
$taskPublish = Join-Path $taskProject ('artifacts\install-build-' + [guid]::NewGuid().ToString('N'))
& $Dotnet publish (Join-Path $taskProject 'FirstDraft.csproj') -c Release -r win-x64 --self-contained true -o $taskPublish -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Publish failed; installed app was not changed.' }
Copy-Item -LiteralPath (Join-Path $taskProject 'README.md') -Destination $taskPublish
& (Join-Path $PSScriptRoot 'install-package.ps1') -PackagePath $taskPublish
