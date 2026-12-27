# Windows release builds use a separate, per-user key. Keep a secure backup.
# Keep the PKCS12 file and its password outside the checkout. Provision the
# password with Read-Host -AsSecureString | ConvertFrom-SecureString |
# Set-Content <PasswordFile> under the same Windows account used to sign.
param(
    [string]$Keystore = (Join-Path $HOME '.android\FirstDraft\release.p12'),
    [string]$PasswordFile = (Join-Path $HOME '.android\FirstDraft\release-password.dpapi'),
    [string]$KeyAlias = 'firstdraft',
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
if (!$env:JAVA_HOME) { throw 'Set JAVA_HOME to JDK 17.' }
if (!$env:ANDROID_HOME) { $env:ANDROID_HOME = Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
$tools = Join-Path $env:ANDROID_HOME 'build-tools\35.0.0'
$signer = Join-Path $tools 'lib\apksigner.jar'
$java = Join-Path $env:JAVA_HOME 'bin\java.exe'
foreach ($file in @($Keystore, $PasswordFile, $java, $signer)) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Required file missing: $file" }
}

$options = @(':app:assembleRelease', ':app:testReleaseUnitTest')
if ($Offline) { $options += '--offline' }
Push-Location $PSScriptRoot
try {
    & .\gradlew.bat @options
    if ($LASTEXITCODE -ne 0) { throw 'Android build or tests failed.' }
} finally { Pop-Location }

$release = Join-Path $PSScriptRoot 'app\build\outputs\apk\release'
$metadata = Get-Content -Raw -LiteralPath (Join-Path $release 'output-metadata.json') | ConvertFrom-Json
$apk = $metadata.elements[0]
$unsigned = Join-Path $release $apk.outputFile
$artifacts = Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'artifacts'
New-Item -ItemType Directory -Path $artifacts -Force | Out-Null
$destination = Join-Path $artifacts "FirstDraft-Pocket-$($apk.versionName).apk"
$candidate = Join-Path $release 'signed.apk'

# Sign only after Gradle exits, so build logic never receives the password.
$password = Get-Content -LiteralPath $PasswordFile | ConvertTo-SecureString
try {
    $env:FIRST_DRAFT_APK_PASSWORD = [System.Net.NetworkCredential]::new('', $password).Password
    & $java -jar $signer sign --ks $Keystore --ks-key-alias $KeyAlias --ks-pass env:FIRST_DRAFT_APK_PASSWORD --v4-signing-enabled false --out $candidate $unsigned
    if ($LASTEXITCODE -ne 0) { throw 'APK signing failed.' }
} finally {
    $env:FIRST_DRAFT_APK_PASSWORD = $null
    $password.Dispose()
}
& $java -jar $signer verify --verbose --print-certs $candidate
if ($LASTEXITCODE -ne 0) { throw 'APK signature verification failed.' }
& (Join-Path $tools 'zipalign.exe') -c -P 16 4 $candidate
if ($LASTEXITCODE -ne 0) { throw 'APK alignment check failed.' }
$info = & (Join-Path $tools 'aapt.exe') dump badging $candidate
if ($LASTEXITCODE -ne 0 -or $info -match '^application-debuggable') { throw 'APK is invalid or debuggable.' }
$info | Where-Object { $_ -match '^(package:|sdkVersion:|native-code:)' }
Copy-Item -LiteralPath $candidate -Destination $destination -Force
$hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$destination.sha256", "$hash  $([IO.Path]::GetFileName($destination))`n")
Write-Output "APK: $destination"
