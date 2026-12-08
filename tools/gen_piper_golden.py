"""Write golden phoneme data from the installed Python piper-tts so the
C# phonemizer can be checked against it.

Usage (repo root):
    python tools/gen_piper_golden.py voices/<voice>.onnx.json tests/Yacr.Tests/Data/piper_golden.json
"""
import json
import sys

from piper.phoneme_ids import phonemes_to_ids
from piper.phonemize_espeak import EspeakPhonemizer

SENTENCES = [
    "Hello world.",
    "alice says hi everyone, how's the stream going today?",
    "Wait... what? No way! That costs $12.50, or 3 for 30.",
    "unwarymouse says gg wp; that was a 1v3 clutch: insane",
    "The quick brown fox jumps over the lazy dog",
    "Dr. Smith's GitHub repo has 1,234 stars (really).",
    "I can't believe it's not butter - said nobody, ever.",
    "POGGERS LETS GOOOO",
    "naïve café déjà vu",
    "kekw lol lmao xd",
    "Four more doors on the store floor.",
    "Testing, one two three. Is this thing on? Yes!",
]


def main() -> None:
    config_path, out_path = sys.argv[1], sys.argv[2]
    with open(config_path, encoding="utf-8") as f:
        cfg = json.load(f)
    voice = cfg["espeak"]["voice"]
    id_map = cfg["phoneme_id_map"]
    phonemizer = EspeakPhonemizer()
    cases = []
    for text in SENTENCES:
        sentences = phonemizer.phonemize(voice, text)
        cases.append({
            "text": text,
            "sentences": [
                {"phonemes": "".join(s), "ids": phonemes_to_ids(s, id_map)}
                for s in sentences
            ],
        })
    out = {"espeak_voice": voice, "phoneme_id_map": id_map, "cases": cases}
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=True, indent=1)
    print(f"wrote {len(cases)} cases to {out_path}")


if __name__ == "__main__":
    main()
