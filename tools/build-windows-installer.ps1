param(
    [Parameter(Mandatory)][string]$PublishDir,
    [string]$Compiler
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = (Resolve-Path -LiteralPath $PublishDir).Path
$projectXml = [xml](Get-Content -LiteralPath (Join-Path $root 'FirstDraft.csproj') -Raw)
$version = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
$artifacts = Join-Path $root 'artifacts'
$cache = New-Item -ItemType Directory -Force -Path (Join-Path $artifacts 'installer-tools')
$setup = Join-Path $artifacts "FirstDraft-$version-Setup-x64.exe"

foreach ($file in 'FirstDraft.exe','FirstDraft.dll','coreclr.dll','ui\index.html','assets\FirstDraft.ico','mobile\FirstDraftPocket.apk') {
    if (-not (Test-Path -LiteralPath (Join-Path $publish $file) -PathType Leaf)) {
        throw "Missing $file. Supply the self-contained win-x64 publish folder with First Draft Pocket."
    }
}
if ((Get-Item -LiteralPath (Join-Path $publish 'FirstDraft.exe')).VersionInfo.FileVersion -ne "$version.0") {
    throw 'The published version does not match FirstDraft.csproj.'
}
$releaseApk = Join-Path $artifacts "FirstDraft-Pocket-$version.apk"
if ((Get-FileHash -LiteralPath $releaseApk).Hash -ne (Get-FileHash -LiteralPath (Join-Path $publish 'mobile\FirstDraftPocket.apk')).Hash) {
    throw 'The bundled First Draft Pocket APK does not match the Android release.'
}
if (-not $Compiler) {
    $Compiler = @(
        (Join-Path $cache 'inno\ISCC.exe')
        "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
        "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
        "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe"
        (Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue).Source
    ) | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
}
if (-not $Compiler) { throw 'Install Inno Setup 7 or specify -Compiler with the path to ISCC.exe.' }

# Bundle the signed Evergreen bootstrapper. Only PCs without WebView2 need to run it.
$bootstrapper = Join-Path $cache 'MicrosoftEdgeWebview2Setup.exe'
if (-not (Test-Path -LiteralPath $bootstrapper)) {
    Invoke-WebRequest -UseBasicParsing -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
}
$signature = Get-AuthenticodeSignature -LiteralPath $bootstrapper
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
    throw "Unverified WebView2 bootstrapper. Check $bootstrapper before rebuilding."
}
& $Compiler /Q "/DAppVersion=$version" "/DPublishDir=$publish" "/DWebViewSetup=$bootstrapper" (Join-Path $PSScriptRoot 'FirstDraft.iss')
if ($LASTEXITCODE -ne 0) { throw 'Windows installer compilation failed.' }
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$setup.sha256", "$hash  $([IO.Path]::GetFileName($setup))`n")
[pscustomobject]@{ Setup = $setup; SHA256 = $hash }
