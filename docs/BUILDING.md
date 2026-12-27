# Build and test First Draft

Use the .NET 10 SDK, Node.js and PowerShell for Windows. Android builds need JDK 17 and Android SDK 35.

```powershell
npm ci
npm run build:editor
dotnet build FirstDraft.csproj -c Release
powershell -File tools/test.ps1
powershell -File tools/package.ps1
```

## Project layout

| Folder | Contents |
| --- | --- |
| [src/windows](../src/windows) | Windows studio, audio engine, lyric tools, sync and desktop interface |
| [src/android](../src/android) | First Draft Pocket, including native audio and Android tests |
| [src/remote](../src/remote) | Phone pairing page and browser remote |
| [tests](../tests) | Windows, interface and installer checks |
| [tools](../tools) | Development, testing and release scripts |

## Packaging a release

For a development build, run `./src/android/build-debug.ps1`. Public APKs use a separate release key. Keep the keystore and password outside the repository.

1. On Windows, build and sign the APK with `./src/android/build-release.ps1`. The script checks the signature. See its parameters for your own signing key and Windows-protected password file.
2. Use `$package = ./tools/package.ps1 -RequirePocket` and check the final output for the publish directory. The package includes the same APK served from Windows pairing.
3. With Inno Setup 7 installed, run `./tools/build-windows-installer.ps1 -PublishDir $package[-1].Directory`. Find the installer, APK and ZIP under `artifacts`.

For a quick check, run `./tools/test.ps1 -RecordingOnly`. It uses synthetic test input and does not open a microphone or speakers.
