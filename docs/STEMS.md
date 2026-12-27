# Inspo stems

**Separate stems** downloads a CPU-only Python engine to `%LOCALAPPDATA%\MusicLab\StemEngine`. It stays outside the app package and your library backup. Audio and stems never leave the PC.

- **Clean:** Demucs `htdemucs` → vocals, drums, bass and other.
- **Detailed:** experimental `htdemucs_6s` → those four plus guitar and piano.
- Every output is checked against the source duration before it becomes the song's cache.
- Replacing/removing the source removes stale stems. Removing one cache leaves the source and other cache intact.
- Presets only change mixer mute/solo state. They never rewrite a stem.

Demucs documents guitar/piano separation as experimental and warns that piano can contain audible bleed. The optional engine uses [Demucs 4](https://github.com/facebookresearch/demucs), [PyTorch](https://pytorch.org/) and their transitive Python packages under their respective licenses. Model weights download from the official Demucs host on first use.
