# Voice presets and song workflow

Available in **0.4.0**. No paid plug-ins needed.

## Voice presets

Click **FX** on a recording, or right-click → Voice preset. The trimmed take loops with its aligned beat.

| Preset | Sound | Processing |
| --- | --- | --- |
| Original / Dry | Unchanged recording | None |
| Clean Rap | Clearer, more even lead | Rumble filter, gentle EQ, compression, de-essing |
| Punchy | Firmer and more forward | Stronger parallel compression, presence EQ, light saturation |
| Spacey Adlib | Echo and atmosphere | Vocal cleanup, filtered tempo delay, short room echoes |

- **Amount** blends original and processed sound. Zero is dry.
- **Original / Processed** switches without changing the listening position. Processed level is matched where peak headroom allows.
- **With instrumental** turns the beat on/off. It remains aligned to the take.
- **Use for new takes** copies the settings to future recordings on this instrumental. Existing takes stay unchanged.

Settings save per take. Playback, writing loops and demo exports use the same rendered audio. Trims feed only the kept audio into effects; Spacey tails continue after the trim, up to the instrumental's end. Correct BPM for tempo-aligned echoes; unknown tempo uses 90 BPM.

Original WAVs are never rewritten. Mic monitoring stays dry, so effects add no recording latency. Presets cannot repair a clipped recording or replace a producer's mix. Plug-in hosting and live wet microphone monitoring are not implemented.

## Sections and comparison

**Section** uses the playhead while playing, or the selected starting point while stopped. Name it Verse, Hook, Bridge, etc. Click its chip to jump; right-click to edit the name/time or delete. Jumping leaves any rehearsal loop.

**A/B** (also in a take's right-click menu) compares two recordings. Switch A/B while the shared timeline keeps moving. The loop spans both trimmed takes and their effect tails. **Match volume** lowers the louder take for comparison only; it never changes faders, song ticks or files.

## Producer export

**Export → Producer ZIP** includes each ticked, non-trashed take as a separate **48 kHz, 32-bit float WAV**. Every WAV starts at **0:00** and lasts the full song, with silence outside its trimmed section. Import all files at zero in the producer's DAW.

WAVs have **no effects, fader gain or normalization**. `timing.json` records tempo, sections and take timing. Optional `Reference.mp3` contains the beat and processed song, reduced in overall level if needed to prevent clipping. The original instrumental file is not bundled separately.

## Research

These are starting points; voice and microphone change what works. The design draws on [iZotope's vocal-chain guide](https://www.izotope.com/en/learn/crafting-a-basic-vocal-chain), [its rap-mixing tips](https://www.izotope.com/community/blog/8-tips-for-mixing-rap-and-hip-hop) and [FabFilter's compression guide](https://www.fabfilter.com/learn/compression/introduction-to-compression).
