"""Write golden data for the Microsoft Edge voice engine by running the
edge-tts package the Python app uses (no network access is made).

Usage (repo root):
    python tools/gen_edge_golden.py <path-to-python-original> tests/Yacr.Tests/Data/edge_golden.json
"""
import json
import random
import sys
from xml.sax.saxutils import escape

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

import edge_tts  # noqa: E402
from edge_tts import communicate as comm  # noqa: E402
from edge_tts import constants, drm  # noqa: E402
from edge_tts.data_classes import TTSConfig  # noqa: E402

from engines.edge import EdgeEngine  # noqa: E402

rng = random.Random(20261126)

TIMESTAMPS = [0, 1, 299, 300, 301, 1700000000, 1700000299.999, 1764100000.5, 1764115200,
              1800000000, 2000000000.25, 4102444800] + [rng.uniform(1.6e9, 2.2e9) for _ in range(40)]

HASH_INPUTS = [b"1234567", b"12345678", b"abcdefghijklmnop"] + [
    bytes(rng.randrange(256) for _ in range(n))
    for n in (7, 8, 9, 10, 11, 12, 20, 49, 50, 51, 54, 55, 56, 57, 58, 62, 63, 64, 65, 70, 71, 72, 119, 120, 121,
              127, 128, 129, 200, 500)
]

VOICE_NAMES = [
    "en-US-AvaNeural", "en-US-AvaMultilingualNeural", "zh-CN-liaoning-XiaobeiNeural",
    "zh-CN-shaanxi-XiaoniNeural", "fil-PH-AngeloNeural", "iu-Cans-CA-SiqiniqNeural", "sr-RS-NicholasNeural",
    "en-US-Ava", "not a voice", "", "Microsoft Server Speech Text to Speech Voice (en-US, AvaNeural)",
    "EN-US-AvaNeural", "en-us-AvaNeural",
]

TEXTS = [
    "", "hello world", "  padded  ", "a < b && c > d", "tabs\tand\nnewlines\r\nstay", "bell\x07 esc\x1b vt\x0b ff\x0c nul\x00",
    "caf\u00e9 \u00fcber \U0001F600 emoji", "quote ' and \" stay", "x" * 30, "word " * 12, "\u4f60\u597d\u4e16\u754c" * 6,
    "one two three four five six seven eight nine ten", "line one\nline two\nline three",
    "amp & amp & amp & amp & amp & amp", "\U0001F600" * 9, "a\u00e9" * 20, "  \n  ",
    "trailing space at the limit      next",
]
LIMITS = [5, 8, 13, 16, 24, 40, 4096]

FRAMES = [
    b"X-RequestId:abc\r\nContent-Type:application/json; charset=utf-8\r\nPath:turn.start\r\n\r\n{\"context\": {}}",
    b"X-RequestId:abc\r\nPath:turn.end\r\n\r\n{}",
    b"Path:audio.metadata\r\nContent-Type:application/json\r\n\r\n{\"Metadata\": []}",
]


def try_voice(name):
    try:
        return TTSConfig(name, "+0%", "+0%", "+0Hz", "SentenceBoundary").voice
    except (ValueError, TypeError) as exc:
        return None


def split(text, limit):
    try:
        return [c.decode("utf-8") for c in comm.split_text_by_byte_length(
            escape(comm.remove_incompatible_characters(text)), limit)]
    except ValueError:
        return None


def binary_frame(headers: bytes, data: bytes) -> bytes:
    """A server audio frame: 2-byte big-endian header length, the header
    lines (each ending CRLF), then the audio bytes."""
    block = headers + b"\r\n"
    return len(block).to_bytes(2, "big") + block + data


def main() -> None:
    tc = TTSConfig("en-US-AvaNeural", "+25%", "+0%", "+0Hz", "SentenceBoundary")
    binaries = [
        binary_frame(b"X-RequestId:abc\r\nContent-Type:audio/mpeg\r\nPath:audio", bytes(range(40))),
        binary_frame(b"X-RequestId:abc\r\nPath:audio", b""),
        binary_frame(b"X-RequestId:abc\r\nPath:audio\r\nContent-Type:audio/mpeg\r\nX-StreamId:9", b"\xff\xf3\x64\xc4" * 5),
    ]
    golden = {
        "edge_tts_version": edge_tts.__version__,
        "constants": {
            "wss_url": constants.WSS_URL,
            "voice_list": constants.VOICE_LIST,
            "sec_ms_gec_version": constants.SEC_MS_GEC_VERSION,
            "wss_headers": constants.WSS_HEADERS,
            "voice_headers": constants.VOICE_HEADERS,
        },
        "tokens": [[repr(float(t)), drm.generate_sec_ms_gec_v2(t)] for t in TIMESTAMPS],
        "hashes": [[d.hex(), list(drm._token_hash(d))] for d in HASH_INPUTS],
        "voice_names": [[v, try_voice(v)] for v in VOICE_NAMES],
        "clean": [[t, escape(comm.remove_incompatible_characters(t))] for t in TEXTS],
        "split": [[t, n, split(t, n)] for t in TEXTS for n in LIMITS],
        "rates": [[v, EdgeEngine._slider_to_rate(v)] for v in (50, 51, 75, 99, 100, 101, 137, 150, 200)],
        "ssml": comm.mkssml(tc, "hello &amp; goodbye"),
        "ssml_message": comm.ssml_headers_plus_data("0123abcd", "Thu Nov 26 2026 02:03:04 GMT+0000 (Coordinated Universal Time)",
                                                    comm.mkssml(tc, "hi")),
        "text_frames": [[f.decode("utf-8"),
                         {k.decode(): v.decode() for k, v in comm.get_headers_and_data(f, f.find(b"\r\n\r\n"))[0].items()}]
                        for f in FRAMES],
        "binary_frames": [[b.hex(),
                           {k.decode(): v.decode() for k, v in
                            comm.get_headers_and_data(b, int.from_bytes(b[:2], "big"))[0].items()},
                           comm.get_headers_and_data(b, int.from_bytes(b[:2], "big"))[1].hex()]
                          for b in binaries],
    }
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True, indent=1)
    print("wrote", out_path, "tokens:", len(golden["tokens"]), "hashes:", len(golden["hashes"]),
          "split:", len(golden["split"]))


if __name__ == "__main__":
    main()
