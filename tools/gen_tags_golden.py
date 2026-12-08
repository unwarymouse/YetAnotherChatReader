"""Write golden data for the inline-tag parser, directive dispatcher and
preset expansion by running the Python app's own functions.

Usage (repo root):
    python tools/gen_tags_golden.py <path-to-python-original> tests/Yacr.Tests/Data/tags_golden.json
"""
import json
import sys

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

from controllers import soundbites as sb  # noqa: E402
from controllers.audio_effects import (  # noqa: E402
    BARE_EFFECT_NAMES, EFFECT_CLOSE_NAMES, EFFECTS, PARAM_EFFECT_LOOKUP,
)
from controllers.presets import PresetsController  # noqa: E402


def seg(s):
    if s[0] == "compound":
        return ["compound", [list(x) for x in s[1]]]
    return list(s)


SPLIT_CASES = [
    ("hello world", 20),
    ("", 20),
    ("hello *fart* world", 20),
    ("*fart*", 20),
    ("*voice:bob* hi */voice* bye", 20),
    ("*Voice: Deckard Cain * stay awhile", 20),
    ("*slow* careful */slow* quick *FAST* go", 20),
    ("*radio,echo* over *pitch:demon* growl */pitch* *//* done", 20),
    ("*radio,fart* boom", 20),
    ("*a,b,c,d,e,f,g,h,i,j* many", 20),
    ("*voice:bob,slow,volume:50,pan:left* hi", 20),
    ("* * blank * ok*", 20),
    ("**bold** and ***triple*** and *single*", 20),
    ("*pause:1.5* then *pause:abc* then *pause:* end", 20),
    ("*/voice:bob* *//slow* */ * */:x*", 20),
    ("*:value* *name:* *a:b:c*", 20),
    ("*one* *two* *three* *four* tail *five*", 3),
    ("*one* *two* *three* tail *x,y* more **keep** *z*", 2),
    ("*a,,b, ,c*", 20),
    ("*,*", 20),
    ("*shoots,wait:0.3,splatters* drama", 20),
    ("*gun,wait:1,voice:bob* trailing text", 20),
    ("*music:bgm,mvolume:0.3,mfadein:2* sneaking */music*", 20),
    ("*FART* *Fart* *fart *", 20),
    ("text with * lone asterisk", 20),
    ("line one *tag\nbroken* line two", 20),
    ("*megaphone* LOUD */megaphone* *effect* x */effect*", 20),
    ("*x*" * 25, 20),
    ("*x*" * 25, 0),
    ("*x*" * 5, 99),
    ("*volume:150* big */volume* *pan:right:0.4* side */pan*", 20),
    ("pre *wait:2* post", 20),
    ("*Slow,FAST,Radio* mixed case compound", 20),
]

DISPATCH_CASES = [
    ("pause", "1.5"), ("pause", "0"), ("pause", "-1"), ("pause", "abc"), ("pause", ""),
    ("pause", "0.01"), ("pause", " 2 "), ("pause", "1e1"), ("pause", "9999"), ("PAUSE", "3"),
    (" pause ", "3"), ("pause", "1_0"), ("pause", ".5"), ("pause", "5."), ("pause", "+2"),
    ("voice", "bob"), ("voice", "  Deckard Cain "), ("voice", ""), ("voice", "main"),
    ("slow", ""), ("fast", "ignored"),
    ("volume", "50"), ("volume", "150.4"), ("volume", "150.5"), ("volume", "151.5"), ("volume", "-20"),
    ("volume", "9999"), ("volume", "abc"), ("volume", ""), ("volume", "0.5"), ("volume", "2.5"),
    ("pan", "left"), ("pan", "R"), ("pan", "center"), ("pan", "mid"), ("pan", "0.4"), ("pan", "-3"),
    ("pan", "left:0.4"), ("pan", "right:-0.3"), ("pan", "r:5"), ("pan", "up:0.5"), ("pan", "left:x"),
    ("pan", ""), ("pan", "sideways"), ("pan", " Left : 0.25 "),
    ("wait", "0.3"), ("wait", "-1"), ("wait", "99"), ("wait", "x"), ("wait", ""),
    ("music", "bgm"), ("music", " Sneak Theme "), ("music", ""),
    ("mvolume", ""), ("mvolume", "0.3"), ("mvolume", "5"), ("mvolume", "0"), ("mvolume", "x"),
    ("mpan", ""), ("mpan", "left"), ("mpan", "right:0.5"), ("mpan", "0.2"), ("mpan", "zz"), ("mpan", "c"),
    ("mpause", ""), ("mpause", "2.5"), ("mpause", "0"), ("mpause", "600"), ("mpause", "x"),
    ("mspeed", "slow"), ("mspeed", "FAST"), ("mspeed", "normal"), ("mspeed", "default"), ("mspeed", "1.5"), ("mspeed", ""),
    ("mpitch", "high"), ("mpitch", "demon"), ("mpitch", "normal"), ("mpitch", "1.25"), ("mpitch", "99"),
    ("mpitch", "0"), ("mpitch", ""), ("mpitch", "x"),
    ("mdsp", ""), ("mdsp", "radio"), ("mdsp", "ECHO"), ("mdsp", "pitch_high"), ("mdsp", "nope"),
    ("mfadeout", ""), ("mfadeout", "3"), ("mfadeout", "0"), ("mfadeout", "100"), ("mfadeout", "x"),
    ("mfadein", ""), ("mfadein", "2"), ("mfadein", "-1"), ("mfadein", "100"),
    ("radio", ""), ("ECHO", "x"), ("pitch", "high"), ("pitch", "DEMON"), ("pitch", "nope"), ("pitch", ""),
    ("megaphone", ""), ("whisper", ""), ("effect", ""), ("unknown", "x"), ("", "x"), ("fart", ""),
]

PRESETS = {"hype": "voice:announcer,fast,megaphone", "scary": "voice:demon,cave,slow",
           "rim_shot": "pause:0.3,airhorn", "bad": "has*star"}
PRESET_CASES = [
    "*preset:hype* LETS GO", "*preset:HYPE* caps", "*preset:nope* unknown", "**preset:hype** bold",
    "*preset:scary* boo *preset:rim_shot*", "*preset:bad* invalid body", "no presets here",
    "*preset:hype,fast* compound not expanded", "*preset: hype* spaced", "",
]
PRESET_NAMES = ["hype", "Hype_2", "", "has space", "dash-ed", "x" * 50, "ünï"]
PRESET_BODIES = ["voice:bob", "", "   ", "a*b", "x" * 200, "x" * 201, "pause:1,fart"]


class FakeSettings:
    def __init__(self, presets):
        self._presets = dict(presets)

    def load_presets(self):
        return dict(self._presets)

    def save_presets(self, presets):
        pass


def main() -> None:
    presets = PresetsController(FakeSettings(PRESETS))
    golden = {
        "effects": [[e.name, e.param_name, e.param_value] for e in EFFECTS],
        "bare_effect_names": sorted(BARE_EFFECT_NAMES),
        "effect_close_names": sorted(EFFECT_CLOSE_NAMES),
        "param_effect_lookup": PARAM_EFFECT_LOOKUP,
        "reserved_bare_directives": sorted(sb.RESERVED_BARE_DIRECTIVES),
        "split": [[t, m, [seg(s) for s in sb.split_message(t, m)]] for t, m in SPLIT_CASES],
        "dispatch": [],
        "presets": {
            "map": PRESETS,
            "expand": [[t, presets.expand_in_text(t)] for t in PRESET_CASES],
            "valid_names": [[n, PresetsController.validate_name(n)] for n in PRESET_NAMES],
            "valid_bodies": [[b, PresetsController.validate_body(b)] for b in PRESET_BODIES],
        },
    }
    for name, value in DISPATCH_CASES:
        action = sb.dispatch_directive(name, value)
        golden["dispatch"].append([name, value, list(action) if action is not None else None])
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True, indent=1)
    print("wrote", out_path, {k: len(v) for k, v in golden.items()})


if __name__ == "__main__":
    main()
