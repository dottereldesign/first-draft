$ErrorActionPreference = 'Stop'
$mobileRoot = $PSScriptRoot
$repositoryRoot = Split-Path (Split-Path $mobileRoot -Parent) -Parent

if (-not $env:JAVA_HOME) { throw 'Set JAVA_HOME to a JDK 17 installation.' }
if (-not $env:ANDROID_HOME) { $env:ANDROID_HOME = Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
if (-not (Test-Path -LiteralPath (Join-Path $env:ANDROID_HOME 'platforms\android-35'))) { throw 'Install Android SDK Platform 35 first.' }

Push-Location $mobileRoot
try {
    & (Join-Path $mobileRoot 'gradlew.bat') assembleDebug
    if ($LASTEXITCODE -ne 0) { throw 'Android build failed.' }
} finally { Pop-Location }

$source = Join-Path $mobileRoot 'app\build\outputs\apk\debug\app-debug.apk'
$artifactFolder = Join-Path $repositoryRoot 'artifacts'
New-Item -ItemType Directory -Path $artifactFolder -Force | Out-Null
$destination = Join-Path $artifactFolder 'first-draft-pocket-debug.apk'
Copy-Item -LiteralPath $source -Destination $destination -Force
$hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$destination.sha256", "$hash  $([IO.Path]::GetFileName($destination))`n")
Write-Host "APK: $destination"
