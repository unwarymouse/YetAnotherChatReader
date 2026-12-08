"""Write golden data for the DSP effects by running the Python app's own
numpy implementations on a fixed test signal.

Effects that add random noise (old, whisper, walkie) cannot be compared
sample-for-sample and are left out; the C# tests check their shape only.

Usage (repo root):
    python tools/gen_fx_golden.py <path-to-python-original> tests/Yacr.Tests/Data/fx_golden.json
"""
import base64
import json
import sys

import numpy as np

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

from controllers import audio_effects as fx  # noqa: E402
from workers import _resample_buffer  # noqa: E402

SR = 8000
N = 20000          # 2.5 s: long enough for hall's 1.9 s tap
STEP = 97          # compare every 97th frame
RANDOM_EFFECTS = {"old", "whisper", "walkie"}


def test_signal() -> np.ndarray:
    rng = np.random.default_rng(1234)
    t = np.arange(N, dtype=np.float64) / SR
    sig = (
        0.30 * np.sin(2 * np.pi * 180 * t)
        + 0.20 * np.sin(2 * np.pi * 950 * t + 0.4)
        + 0.12 * np.sin(2 * np.pi * 2600 * t + 1.1)
        + 0.06 * np.sin(2 * np.pi * 3700 * t)
    )
    env = 0.55 + 0.45 * np.sin(2 * np.pi * 1.3 * t)
    sig = sig * env + 0.03 * rng.standard_normal(N)
    return sig.astype(np.float32)


def summarize(audio: np.ndarray, sr: int) -> dict:
    a = np.asarray(audio, dtype=np.float32)
    frames = a.shape[0]
    channels = 1 if a.ndim == 1 else a.shape[1]
    picked = a[::STEP]
    return {
        "sr": int(sr),
        "frames": int(frames),
        "channels": int(channels),
        "samples": [float(x) for x in picked.reshape(-1)],
        "peak": float(np.max(np.abs(a))) if frames else 0.0,
        "rms": float(np.sqrt(np.mean(np.square(a.astype(np.float64))))) if frames else 0.0,
    }


def main() -> None:
    mono = test_signal()
    stereo = fx.apply_pan(mono, 0.5)
    golden = {
        "sr": SR,
        "step": STEP,
        "input_b64": base64.b64encode(mono.tobytes()).decode("ascii"),
        "random_effects": sorted(RANDOM_EFFECTS),
        "mono": {},
        "stereo": {},
        "chains": [],
        "pan": [],
        "resample": [],
    }
    for name in fx.AVAILABLE_EFFECTS:
        if name in RANDOM_EFFECTS:
            continue
        out, sr = fx.apply_effect(name, mono.copy(), SR)
        golden["mono"][name] = summarize(out, sr)
        out, sr = fx.apply_effect(name, stereo.copy(), SR)
        golden["stereo"][name] = summarize(out, sr)

    for chain in (["radio", "echo"], ["pitch_demon", "cave"], ["megaphone", "stutter", "reverse"], ["nope", "bass"]):
        out, sr = fx.apply_effects(chain, mono.copy(), SR)
        golden["chains"].append({"names": chain, "result": summarize(out, sr)})

    for pan in (-1.0, -0.4, 0.0, 0.3, 1.0, 5.0):
        golden["pan"].append({
            "pan": pan,
            "mono": summarize(fx.apply_pan(mono.copy(), pan), SR),
            "stereo": summarize(fx.apply_pan(stereo.copy(), pan), SR),
        })

    short = mono[:50].copy()
    short_stereo = stereo[:50].copy()
    for new_len in (73, 31, 50, 1, 0):
        golden["resample"].append({
            "new_len": new_len,
            "mono": [float(x) for x in _resample_buffer(short, new_len)],
            "stereo": [float(x) for x in _resample_buffer(short_stereo, new_len).reshape(-1)],
        })

    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True)
    print("wrote", out_path, "effects:", len(golden["mono"]))


if __name__ == "__main__":
    main()
