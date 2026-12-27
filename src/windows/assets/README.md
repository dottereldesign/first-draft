# Icon assets

`FirstDraft-dark.svg` and `FirstDraft-light.svg` are the vector logo sources. Their matching PNGs and the build-compatible `FirstDraft.png` master are generated entirely in code by `tools/generate-logo.py`.

Both versions use blue notebook rules and the red page margin. The dark logo has a near-black tile and white waveform; the light logo has a warm-white tile and charcoal waveform.

Run `tools/generate-logo.py`, then `tools/package-icon.ps1`. The dark master generates `ui/icon.png` and the multi-resolution `FirstDraft.ico`; the installer uses a content-hashed icon filename so Windows displays updated artwork without clearing its global icon cache.

`NAudio-LICENSE.txt` contains the audio library's license. The release also includes the runtime's license and third-party notices.
