"""Write golden traces of the Python app's inline-tag orchestrator.

The orchestrator methods are taken from ``main.PiperGui`` and bound to a
fake window whose speech worker records every call, so each chat message
yields the exact sequence of queue operations and status messages the
real app would produce. No window, audio device or settings are touched,
and the dependency bootstrap in ``main`` is stubbed out.

Usage (repo root):
    python tools/gen_orchestrator_golden.py <path-to-python-original> tests/Yacr.Tests/Data/orchestrator_golden.json
"""
import json
import os
import sys
import tempfile
import types
from pathlib import Path

import numpy as np

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

# main.py runs a pip-install bootstrap at import time; never let it.
_stub = types.ModuleType("bootstrap")
_stub.check_and_install = lambda: None
sys.modules["bootstrap"] = _stub

import main  # noqa: E402
from controllers import soundbites as sb  # noqa: E402
from controllers.chat_filter import ChatFilterPipeline  # noqa: E402
from controllers.presets import PresetsController  # noqa: E402
from controllers.voice import VoiceController  # noqa: E402

VOICES = [
    {"kind": "onnx", "id": "main.onnx", "label": "[ONNX] main  (English)"},
    {"kind": "onnx", "id": "bob.onnx", "label": "[ONNX] bob  (English)"},
    {"kind": "onnx", "id": "deckard cain.onnx", "label": "[ONNX] deckard cain"},
    {"kind": "sapi", "id": "Microsoft Zira", "label": "[SAPI] Microsoft Zira - English"},
]
SOUND_FILES = ["fart.ogg", "gun.ogg", "boom.ogg", "airhorn.ogg", "splatters.ogg"]
MUSIC = {"bgm": 48000, "sneak theme": 12000}


class FakeSettings:
    def __init__(self, cfg):
        self.cfg = cfg

    def get_bool(self, key, default):
        return bool(self.cfg.get("bools", {}).get(key, default))

    def get_int(self, key, default):
        return int(self.cfg.get("ints", {}).get(key, default))

    def get_str(self, key, default=""):
        return default

    def set_bool(self, *a): pass
    def set_int(self, *a): pass
    def set_str(self, *a): pass

    def load_soundbites(self): return [tuple(e) for e in self.cfg.get("soundbites", [])]
    def load_soundbite_aliases(self): return [tuple(e) for e in self.cfg.get("aliases", [])]
    def load_presets(self): return dict(self.cfg.get("presets", {}))
    def load_voice_pool(self): return [tuple(e) for e in self.cfg.get("voice_pool", [])]
    def load_blocked_words(self): return []
    def load_replacements(self): return []
    def load_name_replacements(self): return []
    def load_pronunciations(self): return []
    def load_custom_voices(self): return {}
    def load_mutes(self): return {}

    def __getattr__(self, name):
        if name.startswith("save_"):
            return lambda *a, **k: None
        raise AttributeError(name)


class FakeMusic:
    gain = 0.3

    def get_audio(self, name):
        n = MUSIC.get((name or "").strip().lower())
        return None if n is None else (np.zeros(n, dtype=np.float32), 24000)


def clean(v):
    """JSON-friendly copy: voices become ids, paths become file names."""
    if isinstance(v, dict) and "kind" in v and "id" in v:
        return f"{v['kind']}:{v['id']}"
    if isinstance(v, dict):
        return {k: clean(x) for k, x in v.items()}
    if isinstance(v, (list, tuple)):
        return [clean(x) for x in v]
    if isinstance(v, (np.floating,)):
        return float(v)
    return v


class RecordingWorker:
    def __init__(self):
        self.calls = []
        self._next_seq = 0

    def _add(self, *call):
        self.calls.append(clean(list(call)))
        self._next_seq += 1
        return self._next_seq - 1

    def enqueue(self, text, voice, slider_speed, volume, effects=None, pan=0.0):
        return self._add("tts", text, voice, slider_speed, volume, effects, pan)

    def enqueue_audio(self, path, volume, speed=100, effects=None, pan=0.0):
        return self._add("audio", os.path.basename(path), volume, speed, effects, pan)

    def enqueue_delay(self, seconds):
        return self._add("delay", seconds)

    def enqueue_audio_mix(self, paths, offsets, volume, speed=100, effects=None, pan=0.0, trailing_tts=None):
        return self._add("mix", [os.path.basename(p) for p in paths], list(offsets), volume, speed,
                         effects, pan, trailing_tts)

    def enqueue_music_set(self, buffer, sr, gain):
        return self._add("music_set", len(buffer), sr, gain)

    def enqueue_music_clear(self):
        return self._add("music_clear")

    def enqueue_music_state(self, **changes):
        return self._add("music_state", changes)


class FakeGui:
    _enqueue_chat_speech = main.PiperGui._enqueue_chat_speech
    _handle_directive_segment = main.PiperGui._handle_directive_segment
    _resolve_inline_voice = main.PiperGui._resolve_inline_voice
    _fire_inline_music = main.PiperGui._fire_inline_music
    _fire_inline_sound = main.PiperGui._fire_inline_sound
    _process_compound_tag = main.PiperGui._process_compound_tag
    _categorize_compound_sub_tags = main.PiperGui._categorize_compound_sub_tags

    def __init__(self, cfg):
        settings = FakeSettings(cfg)
        self.soundbites_ctl = sb.SoundbitesController(settings)
        self.chat_filter = ChatFilterPipeline(settings)
        self.presets_ctl = PresetsController(settings)
        self.music_ctl = FakeMusic()
        self.voices_ctl = VoiceController(settings)
        self.voices_ctl.voices = list(VOICES)
        self.worker = RecordingWorker()
        self.status = []
        self.defaults = (VOICES[0], cfg.get("default_speed", 100), cfg.get("default_volume", 1.0))

    def statusBar(self):
        return self

    def showMessage(self, message, timeout=0):
        self.status.append(message)

    def _ensure_chat_speak_worker(self):
        return self.worker

    def _resolve_voice_for_nick(self, nick):
        return self.defaults


BASE = {
    "bools": {"chat_soundbites_enabled": True},
    "soundbites": [["fart", "fart.ogg", 1], ["Gun", "gun.ogg", 1], ["boom", "boom.ogg", 1],
                   ["airhorn", "airhorn.ogg", 1], ["splatters", "splatters.ogg", 1],
                   ["ghost", "missing.ogg", 1]],
    "aliases": [["toot", "fart"], ["pew", "gun"]],
    "presets": {"hype": "voice:bob,fast,megaphone", "rim_shot": "pause:0.3,airhorn"},
}

SCENARIOS = [
    {
        "name": "basics",
        "cfg": BASE,
        "messages": [
            ["alice", "alice says hello world"],
            ["alice", "before *fart* after"],
            ["alice", "*fart*"],
            ["alice", "unknown *nope* sound and *ghost* file"],
            ["alice", "alias *TOOT* and *pew*"],
            ["alice", "*voice:bob* hi there */voice* back to main"],
            ["alice", "*voice:Deckard Cain* stay awhile *voice:main* done"],
            ["alice", "*voice:nobody* who"],
            ["alice", "*voice:zira* sapi voice"],
            ["alice", "*slow* careful */slow* normal *fast* quick */fast* end"],
            ["alice", "*volume:50* quiet */volume* loud *volume:999* capped"],
            ["alice", "*pan:left* left *pan:right:0.4* right */pan* centre"],
            ["alice", "*radio* over *echo* echo only */echo* dry"],
            ["alice", "*radio,echo* both */radio* echo left */effect* none"],
            ["alice", "*pitch:demon* growl */pitch* normal"],
            ["alice", "*pause:1.5* after pause *pause:999* capped *pause:x* bad"],
            ["alice", "   "],
            ["alice", "*fart* *gun* *boom*"],
            ["alice", "text **bold** stays *fart*"],
            ["alice", "*wait:2* lone wait"],
            ["alice", "*FART* case *Fart*"],
            ["alice", "*//* *unknown:thing* odd tags"],
        ],
    },
    {
        "name": "compounds",
        "cfg": BASE,
        "messages": [
            ["bob", "*voice:bob,slow,volume:50,pan:left,radio* tied */voice* reverted"],
            ["bob", "*voice:bob,fast* tied fast *slow* standalone slow */voice* still slow"],
            ["bob", "*slow,radio* modifiers alone stick *fart* then */slow,/radio* off"],
            ["bob", "*slow,fart* one-shot speed then normal"],
            ["bob", "*radio,echo,gun,volume:30,pan:right:0.5* modified gun then plain"],
            ["bob", "*fart,gun* two sounds"],
            ["bob", "*gun,wait:0.3,splatters* drama"],
            ["bob", "*gun,wait:1,voice:bob* trailing speech"],
            ["bob", "*gun,wait:0.5* trailing in current voice"],
            ["bob", "*wait:0.5* delayed text only"],
            ["bob", "*gun,wait:99,boom* wait cap"],
            ["bob", "*gun,wait:0.2,boom,wait:0.2* sounds then trailing"],
            ["bob", "*nope,wait:1,alsonope* nothing resolves"],
            ["bob", "*nope,wait:1* only trailing text"],
            ["bob", "*gun,wait:1*"],
            ["bob", "*pause:0.5,fart,pause:2* compound pauses"],
            ["bob", "*voice:nobody,slow* missing voice compound"],
            ["bob", "*voice:bob,fart* voice plus sound"],
            ["bob", "*/voice,/slow,/volume,/pan,/effect* all closes"],
            ["bob", "*Voice:bob,fart* case quirk"],
            ["bob", "*slow,fast* first speed wins *fart*"],
            ["bob", "*volume:20,volume:90,gun* first volume wins"],
            ["bob", "*pitch:high,pitch:demon* stacked pitch"],
            ["bob", "*gun,wait:1,radio,voice:main,volume:40* fx on trailing"],
            ["bob", "*fart,gun,wait:0.5* mix then text *boom*"],
        ],
    },
    {
        "name": "music",
        "cfg": BASE,
        "messages": [
            ["carol", "*music:bgm* sneaking */music* done"],
            ["carol", "*music:nope* missing music"],
            ["carol", "*music: Sneak Theme * spaced name"],
            ["carol", "*mvolume:0.3* quiet bed *mvolume:5* capped *mvolume* default"],
            ["carol", "*mpan:left* *mspeed:fast* *mpitch:demon* *mdsp:radio* *mdsp* state changes"],
            ["carol", "*mpause:2* *mfadeout:3* *mfadein:1.5* timing"],
            ["carol", "*music:bgm,mvolume:0.4,mfadein:2,mpan:right* compound bed"],
            ["carol", "*mpause:1,mpause:2,mfadeout:1,mdsp:echo,mdsp:radio* compound state"],
            ["carol", "*music:bgm,fart* music plus sound"],
            ["carol", "*/music,fart* close in compound"],
            ["carol", "*mspeed:warp* *mpitch:x* *mdsp:nope* invalid values"],
        ],
    },
    {
        "name": "limits_and_presets",
        "cfg": dict(BASE, ints={"chat_soundbite_max_tags": 3, "chat_soundbite_pause_max": 4,
                                "chat_soundbite_wait_max": 2, "chat_soundbite_volume_max_pct": 120,
                                "chat_soundbite_mvolume_max_pct": 50},
                    default_speed=115, default_volume=0.8),
        "messages": [
            ["dave", "*fart* *gun* *boom* *airhorn* tail *fart* text"],
            ["dave", "*preset:hype* LETS GO *preset:rim_shot*"],
            ["dave", "*preset:nope* unknown preset"],
            ["dave", "*pause:10* capped pause *volume:200* capped volume"],
            ["dave", "*gun,wait:5,boom* capped wait"],
            ["dave", "*mvolume:1.5* capped music volume"],
            ["dave", "*slow* default speed is custom */slow* back"],
            ["dave", "*fart* default volume applies"],
            ["dave", "*volume:60,fart* compound volume cap"],
            ["dave", "*mvolume:0.9,music:bgm* compound music volume cap"],
        ],
    },
    {
        "name": "cooldown",
        "cfg": dict(BASE, ints={"chat_soundbite_cooldown": 600}),
        "messages": [
            ["erin", "first *fart* fires"],
            ["erin", "second *fart* is suppressed *voice:bob* too"],
            ["erin", "*fart*"],
            ["frank", "other chatter *gun* still fires"],
            ["erin", "plain text is unaffected"],
            ["gina", "*voice:bob* cursor only does not start a cooldown"],
            ["gina", "*voice:bob* so this still works *fart*"],
            ["gina", "*slow* now blocked"],
        ],
    },
    {
        "name": "disabled",
        "cfg": dict(BASE, bools={"chat_soundbites_enabled": False}),
        "messages": [
            ["hank", "tags *fart* are stripped *voice:bob* when off"],
            ["hank", "*fart*"],
            ["hank", "*preset:hype* not expanded"],
        ],
    },
    {
        "name": "mood_and_pool",
        "cfg": dict(BASE, bools={"chat_soundbites_enabled": True, "chat_infer_voice_mood": True},
                    voice_pool=[["onnx:bob.onnx", "bobby"], ["onnx:missing.onnx", "ghostvoice"]]),
        "messages": [
            ["ivy", "HEY EVERYONE LOOK AT THIS"],
            ["ivy", "well... maybe... not"],
            ["ivy", "*fart* SHOUTING WITH A TAG HERE"],
            ["ivy", "*voice:bobby* pool shorthand"],
            ["ivy", "*voice:bob* substring of shorthand"],
            ["ivy", "*voice:deckard cain* not in pool"],
            ["ivy", "*voice:ghostvoice* pool entry without a voice"],
            ["ivy", "*voice:main* keyword bypasses the pool"],
        ],
    },
]


def main_() -> None:
    tmp = Path(tempfile.mkdtemp(prefix="yacr_sb_"))
    for name in SOUND_FILES:
        (tmp / name).write_bytes(b"x")
    sb.SOUNDBITES_DIR = tmp          # find_path looks here

    golden = {"voices": VOICES, "sound_files": SOUND_FILES, "music": MUSIC, "music_gain": FakeMusic.gain,
              "scenarios": []}
    for scenario in SCENARIOS:
        gui = FakeGui(scenario["cfg"])
        results = []
        for nick, text in scenario["messages"]:
            gui.worker.calls = []
            gui.status = []
            returned = gui._enqueue_chat_speech(text, nick)
            results.append({"nick": nick, "text": text, "returned": bool(returned),
                            "calls": gui.worker.calls, "status": list(gui.status)})
        golden["scenarios"].append({"name": scenario["name"], "cfg": scenario["cfg"], "results": results})

    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True, indent=1)
    print("wrote", out_path, sum(len(s["results"]) for s in golden["scenarios"]), "messages")


if __name__ == "__main__":
    main_()
