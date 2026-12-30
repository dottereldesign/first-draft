# Your first recording

[Download First Draft for Windows or Android](https://github.com/dottereldesign/first-draft/releases/latest)

## Windows

1. Choose the Windows **Setup-x64.exe** download. Run the wizard, choose whether to add a desktop shortcut and open **First Draft** from Start. The app includes .NET. If you prefer the portable ZIP, extract the whole folder and run `FirstDraft.exe` inside it.
2. Use **Add** to bring in a local instrumental. A WAV or MP3 that you have permission to use is a good place to start. Connect headphones so the beat stays out of your microphone.
3. Pick your microphone and headphones under **Audio devices**. Click the waveform to choose a start point. Tap Space to listen, then hold Space to record. Release to save.
4. Open **Lyrics** and write alongside the waveform. When the text editor has focus, use Ctrl+Space to record. Save lines for later with **Stash**.
5. Click a take to loop it. Switch between takes to compare them. Choose **Export** for an MP3 demo or individual WAV files.

## Keep recording over the same bars

On Windows, select a loop in Studio and click **Loop takes**. Click **Save passes** when you finish. With no section selected, the whole instrumental repeats. You can still hold Space for a single take.

On your phone, tap **Loop beat** to play just the instrumental on repeat. Use the arrow beside it to choose the whole song or, when the tempo is known, 4, 8 or 16 bars from the playhead. Tap **Loop takes** once and keep going. You can also start from a take you’re already looping. **Stop & save** gives you each pass at its place on the beat. Choose which passes you want to hear together.

## Start on your phone

Tap **Import instrumental** on the first screen or under **Session**. Pick an audio file you have permission to use. Pocket keeps its own copy, so the beat is ready offline. You can record before pairing. Pair with your PC when you’re ready to bring the instrumental and vocals across.

### Longer sessions and Bluetooth

Connect your speaker before you start. Play the beat, turn on **Loop beat**, then tap **Loop takes** while Pocket is open. After recording starts you can lock the screen. In a car, set everything up while parked, secure the phone and wait until you’re parked again to stop or change anything.

Pocket keeps the beat on your media output and requests the phone mic when using Bluetooth. Try a short take first. Some devices change the audio route or add a delay. Check the timing in Pocket and use headphones if the mic picks up too much of the beat.

Leave room for the full vocal and separate takes. For half an hour, allow at least 600 MB free in addition to your instrumental. Under **Session → Full loop recordings**, choose a session and tap **Save WAV** to keep one uninterrupted vocal. The full recording stays on your phone. The individual takes sync to Windows. Pocket divides unusually long passes into roughly eight-minute parts so they can sync.

## Save a delivery

On Windows, right-click a line, a selection or an alternate line and choose **Stash with voice**. You can also start from a take’s menu. On the phone, select lines under **Lyrics** and tap **+ Voice**, or hold a take and choose **Save to Voice Stash**.

Choose a take, preview up to 20 seconds and save the clip with your words. Keep several deliveries of the same line. Open **Stash** in another song to hear them again.

## Pair with Windows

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
