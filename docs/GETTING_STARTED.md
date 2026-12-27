# Your first recording

[Download First Draft for Windows or Android](https://github.com/dottereldesign/first-draft/releases/latest)

## Windows

1. Choose the Windows **Setup-x64.exe** download. Run the wizard, choose whether to add a desktop shortcut and open **First Draft** from Start. The app includes .NET. If you prefer the portable ZIP, extract the whole folder and run `FirstDraft.exe` inside it.
2. Use **Add** to bring in a local instrumental. A WAV or MP3 that you have permission to use is a good place to start. Connect headphones so the beat stays out of your microphone.
3. Pick your microphone and headphones under **Audio devices**. Click the waveform to choose a start point. Tap Space to listen, then hold Space to record. Release to save.
4. Open **Lyrics** and write alongside the waveform. When the text editor has focus, use Ctrl+Space to record. Save lines for later with **Stash**.
5. Click a take to loop it. Switch between takes to compare them. Choose **Export** for an MP3 demo or individual WAV files.

## Add an Android phone

1. Open the **First Draft Pocket APK** from the release on Android 9 or later. This is a direct download. If Android requests permission to install from this source, grant it only to the app opening the APK and turn that permission off afterwards.
2. Open a song in Windows Studio. On the same trusted Wi-Fi network, choose **QR codes → First Draft Pocket** on Windows. Open **First Draft Pocket** on your phone and choose **Scan desktop QR**. Allow camera access for the scan.
3. Wait for the beat to download. Use headphones and tap **Record** to start and stop. Allow microphone access for recording. Check that your new take appears on Windows.
4. Before heading offline, choose **Session → Keep offline** and confirm the song is saved. Reconnect to the paired PC to sync pending takes. Keep your pairing code private.

## Installation and update help

- **Windows** — The installer is unsigned. Download only from the GitHub release and compare the SHA-256 of your file with `SHA256SUMS.txt`. In PowerShell, use `Get-FileHash -Algorithm SHA256` followed by the path to your download. If Windows blocks installation, use the portable ZIP where permitted. Keep security protections enabled.
- **Empty window** — Check that [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) is installed. The wizard can download it if needed. Windows N editions may also need the Media Feature Pack.
- **Android says the app conflicts with an existing package** — Earlier test APKs use a different key. Verify that every pending take and edit reached Windows before removing the test app. Uninstalling erases the app’s phone storage. Then install the signed APK and pair again.
- **Connection problems** — Keep the Windows app open with an instrumental selected. Use the same local network on both devices and avoid guest networks that isolate devices. Generate a fresh QR code.
- **Reporting problems** — On Windows, press F8 when the problem happens, then open **Settings → Command Centre**. Review any report before sharing it. Leave personal recordings, lyrics, logs and pairing codes out of public issues.
