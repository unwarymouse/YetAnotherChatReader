"""Write golden data for chat commands (!setvoice / !resetvoice / !name)
and intro-stinger templates by running the Python app's own classes.

Usage (repo root):
    python tools/gen_commands_golden.py <path-to-python-original> tests/Yacr.Tests/Data/commands_golden.json
"""
import json
import os
import sys
import tempfile
from pathlib import Path

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

from controllers import soundbites as sb  # noqa: E402
from controllers.chat_commands import ChatCommandHandler  # noqa: E402
from controllers.chat_filter import ChatFilterPipeline  # noqa: E402
from controllers.intro_stingers import IntroStingersController  # noqa: E402
from controllers.voice import VoiceController  # noqa: E402

VOICES = [
    {"kind": "onnx", "id": "en_US-lessac-medium.onnx", "label": "[ONNX] en_US-lessac-medium  (English)"},
    {"kind": "onnx", "id": "morgan freeman.onnx", "label": "[ONNX] morgan freeman"},
    {"kind": "sapi", "id": "Microsoft Zira", "label": "[SAPI] Microsoft Zira - English (United States)"},
]
SOUND_FILES = ["fart.ogg", "gun.ogg"]


class FakeSettings:
    def __init__(self, cfg):
        self.cfg = cfg

    def get_bool(self, key, default):
        return bool(self.cfg.get("bools", {}).get(key, default))

    def get_int(self, key, default):
        return int(self.cfg.get("ints", {}).get(key, default))

    def get_str(self, key, default=""):
        return default

    def load_soundbites(self): return [tuple(e) for e in self.cfg.get("soundbites", [])]
    def load_soundbite_aliases(self): return [tuple(e) for e in self.cfg.get("aliases", [])]
    def load_voice_pool(self): return [tuple(e) for e in self.cfg.get("voice_pool", [])]
    def load_custom_voices(self): return {k: dict(v) for k, v in self.cfg.get("custom_voices", {}).items()}
    def load_blocked_words(self): return []
    def load_replacements(self): return []
    def load_name_replacements(self): return []
    def load_pronunciations(self): return []
    def load_mutes(self): return {}

    def __getattr__(self, name):
        if name.startswith(("save_", "set_")):
            return lambda *a, **k: None
        raise AttributeError(name)


PARSE_CASES = [
    "", "lessac", "lessac 150", "lessac 150 80", "morgan freeman", "morgan freeman 1.5",
    "morgan freeman 1.5 0.85", "150", "1.5", "lessac 150 x", "lessac x 150", "lessac 9999 -5",
    "  spaced   name   120  ", "lessac 1.0 1.0", "v 1e2", "v 1_0", "v +5", "v .5", "v 5.", "v 1.2.3",
    "a b c 100 200 300", "100 200", "zira 0", "v 0.004", "v 2.5 0.125",
]

SCENARIOS = [
    {
        "name": "free_form",
        "cfg": {"bools": {"chat_voice_command_enabled": True, "chat_soundbites_enabled": True},
                "ints": {"chat_soundbite_cooldown": 600},
                "soundbites": [["fart", "fart.ogg", 1], ["Gun", "gun.ogg", 1], ["ghost", "missing.ogg", 1]],
                "aliases": [["toot", "fart"]]},
        "commands": [
            ["alice", "hello there"],
            ["alice", "!setvoice"],
            ["alice", "!setvoice lessac"],
            ["alice", "!SETVOICE Morgan Freeman 150"],
            ["alice", "!setvoice zira 1.5 0.5"],
            ["alice", "!setvoice lessac"],
            ["alice", "!setvoice nobody"],
            ["alice", "!setvoice lessac 9999 0"],
            ["Bob", "  !setvoice   morgan   "],
            ["bob", "!resetvoice"],
            ["bob", "!resetvoice"],
            ["bob", "!resetvoice extra words"],
            ["carol", "!fart"],
            ["carol", "!fart"],
            ["dave", "!TOOT"],
            ["erin", "!gun now"],
            ["erin", "!ghost"],
            ["erin", "!nope"],
            ["erin", "!"],
            ["erin", "! fart"],
            ["erin", "!!fart"],
            ["frank", "!Gun"],
        ],
    },
    {
        "name": "pool",
        "cfg": {"bools": {"chat_voice_command_enabled": True},
                "voice_pool": [["onnx:morgan freeman.onnx", "Morgan"], ["onnx:gone.onnx", "Ghost Voice"]],
                "custom_voices": {"zed": {"voice_name": "sapi:Microsoft Zira", "speed": 120, "volume": 70}}},
        "commands": [
            ["alice", "!setvoice morgan"],
            ["alice", "!setvoice MORG 80"],
            ["alice", "!setvoice lessac"],
            ["alice", "!setvoice ghost voice"],
            ["zed", "!setvoice morgan"],
            ["zed", "!setvoice morgan 1.0 1.0"],
            ["zed", "!fart"],
        ],
    },
    {
        "name": "disabled",
        "cfg": {"soundbites": [["fart", "fart.ogg", 1]]},
        "commands": [
            ["alice", "!setvoice lessac"],
            ["alice", "!resetvoice"],
            ["alice", "!fart"],
        ],
    },
]

TEMPLATE_CASES = [
    ["{nick} has entered the chat", "unwarymouse"],
    ["{Nick} / {NICK} / {nick}", "mIxEd_Case99"],
    ["no placeholders", "bob"],
    ["", "bob"],
    ["{nick} *fart* {Nick}", ""],
    ["{NICK}!", "\u00e9clair"],
]


def run(scenario, tmp):
    settings = FakeSettings(scenario["cfg"])
    cf = ChatFilterPipeline(settings)
    vc = VoiceController(settings)
    vc.voices = list(VOICES)
    sbc = sb.SoundbitesController(settings)
    handler = ChatCommandHandler(cf, vc, sbc)
    status, plays, refreshes = [], [], [0]
    handler.on_status = lambda m, t: status.append(m)
    handler.on_soundbite_play = lambda p: plays.append(os.path.basename(p))
    handler.on_dialog_refresh = lambda: refreshes.__setitem__(0, refreshes[0] + 1)
    results = []
    for nick, text in scenario["commands"]:
        status.clear()
        plays.clear()
        refreshes[0] = 0
        handled = handler.handle(nick, text)
        results.append({
            "nick": nick, "text": text, "handled": bool(handled), "status": list(status),
            "plays": list(plays), "refreshes": refreshes[0],
            "custom_voices": {k: dict(v) for k, v in sorted(cf.custom_voices.items())},
        })
    return results


def main() -> None:
    tmp = Path(tempfile.mkdtemp(prefix="yacr_cmd_"))
    for name in SOUND_FILES:
        (tmp / name).write_bytes(b"x")
    sb.SOUNDBITES_DIR = tmp

    golden = {
        "voices": VOICES,
        "sound_files": SOUND_FILES,
        "parse": [[a, list(ChatCommandHandler.parse_setvoice_args(a))] for a in PARSE_CASES],
        "templates": [[t, n, IntroStingersController.format_tts_template(t, n)] for t, n in TEMPLATE_CASES],
        "scenarios": [{"name": s["name"], "cfg": s["cfg"], "results": run(s, tmp)} for s in SCENARIOS],
    }
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True, indent=1)
    print("wrote", out_path)


if __name__ == "__main__":
    main()
