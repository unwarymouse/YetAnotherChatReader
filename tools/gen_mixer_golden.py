"""Write golden data for the background-music mixer by driving the Python
app's MusicMixer render callback directly (no audio device is opened).

Usage (repo root):
    python tools/gen_mixer_golden.py <path-to-python-original> tests/Yacr.Tests/Data/mixer_golden.json
"""
import base64
import json
import sys

import numpy as np

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

from controllers.music_mixer import BLOCK_SIZE, TARGET_SR, MusicMixer  # noqa: E402
from controllers.music import _resample_linear  # noqa: E402


def music_signal(n: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    t = np.arange(n, dtype=np.float64) / TARGET_SR
    sig = 0.5 * np.sin(2 * np.pi * 220 * t) + 0.25 * np.sin(2 * np.pi * 1400 * t + 0.3)
    sig = sig * (0.6 + 0.4 * np.sin(2 * np.pi * 3 * t)) + 0.02 * rng.standard_normal(n)
    return sig.astype(np.float32)


def b64(a: np.ndarray) -> str:
    return base64.b64encode(np.asarray(a, dtype=np.float32).tobytes()).decode("ascii")


# Each step is ["render", frames] or [op, args...]; rendered blocks are
# recorded in order.
SCRIPT = [
    ["render", 512],
    ["set_music", "a", 0.3],
    ["render", 512], ["render", 512], ["render", 300],
    ["update", {"pan": -0.5}],
    ["render", 512],
    ["update", {"volume_override": 0.9}],
    ["render", 512],
    ["update", {"speed_mult": 1.3}],
    ["render", 512], ["render", 512],
    ["update", {"pitch_mult": 0.7, "speed_mult": 1.0}],
    ["render", 512],
    ["update", {"effects": ["radio"], "pitch_mult": 1.0}],
    ["render", 512], ["render", 512],
    ["update", {"effects": []}],
    ["update", {"start_pause": 0.03}],
    ["render", 512], ["render", 512], ["render", 512],
    ["update", {"start_fadeout": 0.05}],
    ["render", 512], ["render", 512],
    ["clear", False],
    ["render", 512], ["render", 512],
    ["render", 512],
    ["update", {"pending_fadein": 0.04}],
    ["set_music", "b", 0.5],
    ["render", 512], ["render", 512], ["render", 512],
    ["update", {"start_fadeout": 0.2}],
    ["render", 512],
    ["update", {"start_fadeout": 0.03}],
    ["render", 512], ["render", 512], ["render", 512],
    ["set_music", "a", 0.0],
    ["render", 512],
    ["set_music", "short", 0.4],
    ["render", 512], ["render", 512],
    ["update", {"speed_mult": 99, "pan": 5, "volume_override": 9}],
    ["render", 512],
    ["clear", True],
    ["render", 512],
]


def main() -> None:
    clips = {
        "a": music_signal(7000, 11),
        "b": music_signal(5000, 22),
        "short": music_signal(700, 33),
    }
    mixer = MusicMixer()
    mixer.start = lambda device=None: True      # never open a real stream
    blocks = []
    for step in SCRIPT:
        op = step[0]
        if op == "render":
            frames = step[1]
            out = np.zeros((frames, 2), dtype=np.float32)
            mixer._audio_callback(out, frames, None, None)
            blocks.append(b64(out))
        elif op == "set_music":
            mixer.set_music(clips[step[1]], TARGET_SR, step[2])
        elif op == "update":
            mixer.update_state(**step[1])
        elif op == "clear":
            mixer.clear_music(force=step[1])

    src = music_signal(1000, 44)
    golden = {
        "sr": TARGET_SR,
        "block_size": BLOCK_SIZE,
        "clips": {k: b64(v) for k, v in clips.items()},
        "script": SCRIPT,
        "blocks": blocks,
        "resample": {
            "input": b64(src),
            "cases": [
                {"src_sr": s, "dst_sr": d, "output": b64(_resample_linear(src, s, d))}
                for s, d in ((44100, 24000), (22050, 24000), (24000, 24000), (8000, 24000))
            ],
        },
    }
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True)
    print("wrote", out_path, "blocks:", len(blocks))


if __name__ == "__main__":
    main()
