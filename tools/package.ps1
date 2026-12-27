param([string]$Dotnet = 'dotnet', [Alias('RequirePocketStudio')][switch]$RequirePocket)
$ErrorActionPreference = 'Stop'
$taskProject = Split-Path $PSScriptRoot -Parent
$projectXml = [xml](Get-Content -LiteralPath (Join-Path $taskProject 'FirstDraft.csproj') -Raw)
$taskVersion = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
$taskArtifacts = Join-Path $taskProject 'artifacts'
$taskApk = Join-Path $taskArtifacts "FirstDraft-Pocket-$taskVersion.apk"
if ($RequirePocket -and !(Test-Path -LiteralPath $taskApk -PathType Leaf)) {
    throw "Build the signed Android release before packaging: $taskApk"
}
$taskPublish = Join-Path $taskArtifacts ('package-' + [guid]::NewGuid().ToString('N'))
$taskZip = Join-Path $taskArtifacts "FirstDraft-$taskVersion-win-x64.zip"
$taskPartial = "$taskZip.$([guid]::NewGuid().ToString('N')).partial"
& $Dotnet publish (Join-Path $taskProject 'FirstDraft.csproj') -c Release -r win-x64 --self-contained true -p:FirstDraftDistribution=true -p:DebugType=None -o $taskPublish -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Publish failed; existing package was not changed.' }
if ($RequirePocket) {
    $bundled = Join-Path $taskPublish 'mobile\FirstDraftPocket.apk'
    if ((Get-FileHash -LiteralPath $bundled).Hash -ne (Get-FileHash -LiteralPath $taskApk).Hash) {
        throw 'The Windows package must contain the matching signed Android release.'
    }
}
$readme = [IO.File]::ReadAllText((Join-Path $taskProject 'README.md'))
[IO.File]::WriteAllText((Join-Path $taskPublish 'README.md'), $readme.Replace('src/windows/ui/', 'ui/'))
Copy-Item -LiteralPath (Join-Path $taskProject 'tools\install-package.ps1') -Destination (Join-Path $taskPublish 'Install.ps1')
New-Item -ItemType Directory -Path (Join-Path $taskPublish 'docs') -Force | Out-Null
foreach ($taskDoc in @('GETTING_STARTED.md','VOCAL_PRESETS.md','STEMS.md')) { Copy-Item -LiteralPath (Join-Path $taskProject "docs\$taskDoc") -Destination (Join-Path $taskPublish 'docs') }
New-Item -ItemType Directory -Path (Join-Path $taskPublish 'mobile\android') -Force | Out-Null
foreach ($taskDoc in @('README.md','THIRD-PARTY-NOTICES.md')) { Copy-Item -LiteralPath (Join-Path $taskProject "src\android\$taskDoc") -Destination (Join-Path $taskPublish 'mobile\android') }
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    [IO.Compression.ZipFile]::CreateFromDirectory($taskPublish, $taskPartial, [IO.Compression.CompressionLevel]::Optimal, $false)
    if (Test-Path -LiteralPath $taskZip) { [IO.File]::Replace($taskPartial, $taskZip, [NullString]::Value) }
    else { [IO.File]::Move($taskPartial, $taskZip) }
} finally { if (Test-Path -LiteralPath $taskPartial) { Remove-Item -LiteralPath $taskPartial } }
$taskHash = (Get-FileHash -LiteralPath $taskZip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$taskZip.sha256", "$taskHash  $([IO.Path]::GetFileName($taskZip))`n")
[pscustomobject]@{ Directory = $taskPublish; Zip = $taskZip; SHA256 = $taskHash }
