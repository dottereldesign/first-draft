param([string]$ConfigurationPath=(Join-Path $env:LOCALAPPDATA 'MusicLab\google-signin.json'))
$ErrorActionPreference='Stop'
if(-not (Test-Path -LiteralPath $ConfigurationPath -PathType Leaf)) {
    Write-Output 'Optional Google sign-in is not configured on this PC.'
    exit 2
}
try { $configuration=Get-Content -LiteralPath $ConfigurationPath -Raw | ConvertFrom-Json } catch { Write-Output 'Configuration is not valid JSON. No values were printed.'; exit 2 }
$invalid=@()
foreach($field in @('desktopClientId','webClientId')) {
    if($configuration.$field -notmatch '^[0-9]+-[A-Za-z0-9_-]+\.apps\.googleusercontent\.com$') { $invalid+=$field }
}
if([string]::IsNullOrWhiteSpace($configuration.desktopClientSecret)) { $invalid+='desktopClientSecret' }
if($invalid.Count) { Write-Output ('Missing or malformed fields: '+($invalid -join ', ')+'. No credential values were printed.'); exit 2 }
Write-Output 'Local field checks passed. This does not verify Google project ownership, signing fingerprints, consent configuration, provider sign-in or billing settings.'
