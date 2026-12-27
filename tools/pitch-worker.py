"""Local, file-based Basic Pitch adapter. Never modifies input or uses the network."""
import json
import sys
from pathlib import Path


def main():
    from basic_pitch.inference import predict
    import basic_pitch
    source, destination = map(Path, sys.argv[1:3])
    model = Path(basic_pitch.__file__).parent / "saved_models/icassp_2022/nmp.onnx"
    _, midi, events = predict(source, model_or_model_path=model)
    # The compact editor intentionally supports one melody. Keep the strongest
    # simultaneous voice and trim overlaps; preserve the untouched machine MIDI.
    candidates = sorted(events, key=lambda n: (n[0], -n[3]))
    notes = []
    for start, end, pitch, amplitude, bends in candidates:
        if notes and start < notes[-1]["end"]:
            if start - notes[-1]["start"] < 0.03:
                continue
            notes[-1]["end"] = float(start)
        notes.append({"start": float(start), "end": float(end), "pitch": int(pitch),
                      "velocity": max(1, min(127, round(float(amplitude) * 127))),
                      "bends": [] if bends is None else [max(-2.0, min(2.0, float(b) / 3)) for b in bends]})
    midi.write(str(destination.with_suffix(".machine.mid")))
    destination.write_text(json.dumps({"revision": "basic-pitch-0.4.0-onnx", "notes": notes}), encoding="utf-8")


if __name__ == "__main__":
    main()
