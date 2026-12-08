"""Write golden data for the chat text pipeline by running the Python app's
own functions, so the C# port can be checked against the original.

Usage (repo root):
    python tools/gen_chat_golden.py <path-to-python-original> tests/Yacr.Tests/Data/chat_golden.json
"""
import json
import sys

piper_dir, out_path = sys.argv[1], sys.argv[2]
sys.path.insert(0, piper_dir)

import filters  # noqa: E402
from controllers import autocorrect, pronunciation, text_normalize  # noqa: E402
from controllers.chat_filter import ChatFilterPipeline  # noqa: E402
from controllers.soundbites import strip_tags  # noqa: E402


class FakeSettings:
    """Dict-backed stand-in for SettingsManager (never touches QSettings)."""

    def __init__(self, cfg: dict) -> None:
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

    def load_blocked_words(self): return list(self.cfg.get("blocked", []))
    def load_replacements(self): return [tuple(p) for p in self.cfg.get("replacements", [])]
    def load_name_replacements(self): return [tuple(p) for p in self.cfg.get("name_replacements", [])]
    def load_pronunciations(self): return [tuple(p) for p in self.cfg.get("pronunciations", [])]
    def load_custom_voices(self): return {}
    def load_mutes(self): return {}
    def load_voice_pool(self): return []

    def save_blocked_words(self, *a): pass
    def save_replacements(self, *a): pass
    def save_name_replacements(self, *a): pass
    def save_pronunciations(self, *a): pass
    def save_custom_voices(self, *a): pass
    def save_mutes(self, *a): pass
    def save_voice_pool(self, *a): pass


EMOJI_CASES = [
    "hi \U0001F525\U0001F525 lol",
    "\U0001F480",
    "no emoji here",
    "thumbs \U0001F44D\U0001F3FD up",
    "family \U0001F468\u200D\U0001F469\u200D\U0001F467\u200D\U0001F466 time",
    "flag \U0001F1FA\U0001F1F8 usa",
    "heart \u2764\uFE0F and \u2764 plain",
    "keycap 1\uFE0F\u20E3 and digit 1",
    "weird \U0001F468\u200D\U0001F525 non rgi",
    "tm \u2122 copyright \u00A9 text",
    "zwj\u200Dalone",
    "variation\uFE0F selector",
    "  spaced   \U0001F600   out  ",
    "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F england",
    "mix\U0001F600ed\U0001F389in",
    "pirate \U0001F3F4\u200D\u2620\uFE0F flag",
    "skin \U0001F3FD alone",
    "ninja cat \U0001F431\u200D\U0001F464",
    "arrows \u2194\uFE0F \u2B06 #\uFE0F\u20E3",
    "caf\u00E9 na\u00EFve \u4F60\u597D",
]

NORMALIZE_CASES = [
    "gg wp", "GG everyone", "Assassin33 says hi", "2024 was a year", "I came 3rd",
    "21st century", "100th", "21th typo", "GTA V is great", "Final Fantasy VII remake",
    "World War II", "I am V", "rocky iv lower", "Henry VIII and Louis XIV",
    "ps5 and PS4", "tts api gui", "fail stops arms", "0", "007", "1000000",
    "1234567890123", "999999999999999", "1000000000000000", "12345678901234567890123456789012345",
    "3.14 pie", "-5 degrees", "a1b2c3", "brb afk omw", "the 2nd and 3rd", "x2 combo",
    "Mega Man X", "Chapter XXXIX", "Chapter XL", "A I", "ai", "1st 2nd 3rd 4th 11th 12th 13th 22nd 101st 112th",
    "   spaced    out   ", "", "no change here", "20 30 40 50 60 70 80 90 99 100 101 110 119 120",
    "1001 1100 10000 100000 1000001", "vs VS Vs", "etc.", "https://x", "usb-c",
    "\u0663 arabic digit",
]

AUTOCORRECT_CASES = [
    "teh cat", "TEH CAT", "Teh cat", "i dont know", "DONT", "Dont do it", "definately recieve",
    "gonna go", "Gonna go", "GONNA GO", "*teh* tag", "ill be there", "id like that", "lets go",
    "prolly not", "nothing wrong here", "", "teh  double  space", "teh,", "(teh)", "tehx",
    "alot of ppl", "wierd untill tommorow", "Ill", "ID", "u r", "thier seperate occured",
]

PRONUNCIATION_CASES = [
    {"text": "check github and youtube", "extra": [], "builtins": True},
    {"text": "GitHub NPM kubectl", "extra": [], "builtins": True},
    {"text": "check github", "extra": [], "builtins": False},
    {"text": "dagoth ur in dark souls", "extra": [["dagoth", "dah goth"], ["dark souls", "dahk soles"]], "builtins": False},
    {"text": "github rocks", "extra": [["github", "gitt hubb"]], "builtins": True},
    {"text": "Dagoth DAGOTH dagothur", "extra": [["Dagoth", "dah goth"]], "builtins": False},
    {"text": "kekw pog monkas i18n", "extra": [], "builtins": True},
    {"text": "", "extra": [], "builtins": True},
    {"text": "blank entries", "extra": [["", "x"], ["  ", "y"], ["blank", ""]], "builtins": False},
    {"text": "twitch vim kappa nginx sql", "extra": [], "builtins": True},
]

REPETITIVE_CASES = [
    "meow meow meow meow meow", "lol lol lol", "a a a a", "A a A a", "hi! hi, hi. hi?",
    "one two three four", "go go go no go go go go", "!!! !!! !!! !!!", "x x x", "",
    "spam Spam SPAM spam", "ha ha ha !!! ha ha",
]

URL_CASES = [
    "check http://example.com now", "https://x.y/z", "www.example.com", "youtube.com/watch",
    "bit.ly/abc", "no link here", "example.com", "a.b", "ftp.host.com/x", "FTP://HOST",
    "email me@site.com", "version 1.2/3", "end.", "what.the/heck", "http:/broken",
    "mailto:someone", "steam://run/123",
]

DEDUP_CASES = ["Hi!", "hi!!", "HI ", "what's up?", "  multiple   spaces  ", "", "!!!", "caf\u00E9 time", "under_score"]

NATIVE_EMOTE_CASES = [
    ["Kappa hello Kappa", "25:0-4,12-16"],
    ["hello Kappa world PogChamp", "25:6-10/88:18-25"],
    ["Kappa", "25:0-4"],
    ["no emotes", ""],
    ["bad tag here", "garbage"],
    ["partial range", "1:8-100"],
    ["bad numbers", "1:a-b,2-3"],
    ["  spaced Kappa  out ", "25:9-13"],
]

STRIP_TAGS_CASES = [
    "hello *fart* world", "*voice:bob* hi */voice*", "**bold** stays", "***triple*** stays",
    "a * b * c", "*multi word tag*", "no tags", "*unclosed", "*a**b*", "line\n*x\ny*",
    "*radio,echo* test *pause:1.5*",
]

MOOD_CASES = [
    "HEY EVERYONE LOOK AT THIS", "I AM HERE TOO", "GG WP", "hello there friends ok",
    "yeah... right...", "well...", "*voice:bob* HEY EVERYONE LOOK HERE", "A B C D",
    "THIS IS mostly CAPS OK YES", "wait... what... HOW ARE YOU DOING", "", "ONE TWO three four five",
]

PIPELINES = [
    {
        "name": "defaults",
        "messages": [
            {"nick": "alice", "text": "hi everyone"},
            {"nick": "alice", "text": "how's the stream"},
            {"nick": "bob", "text": "hello http://spam.example/x"},
            {"nick": "bob", "text": "Kappa hello Kappa", "emotes_tag": "25:0-4,12-16"},
            {"nick": "bob", "text": "hello"},
            {"nick": "carol", "text": "meow meow meow meow meow"},
            {"nick": "carol", "text": "this is fucking great shit"},
            {"nick": "carol", "text": "dances around", "is_action": True},
            {"nick": "dave", "text": "waves", "is_action": True},
            {"nick": "dave", "text": "supercalifragilisticexpialidocious is long"},
            {"nick": "dave", "text": "\U0001F525\U0001F525\U0001F525"},
            {"nick": "erin", "text": "fire \U0001F525 emoji"},
            {"nick": "erin", "text": "Hi Everyone!!"},
            {"nick": "frank", "text": " ".join(["word"] * 36)},
            {"nick": "frank", "text": " ".join(f"w{i}" for i in range(35))},
            {"nick": "gina", "text": "first after stinger", "intro": True},
            {"nick": "hank", "text": "bows", "is_action": True, "intro": True},
            {"nick": "ivy", "text": "*voice:deckard cain* stay awhile and listen *fart*"},
            {"nick": "ivy", "text": "*averyveryverylongtagnamehere* ok"},
            {"nick": "ivy", "text": "shit *shit* SHIT, (damn)!"},
        ],
    },
    {
        "name": "emotes_and_lists",
        "blocked": ["Banana", "widepeepo"],
        "replacements": [["cool", "lame"], ["gg", "good game"], ["voice", "X"], ["a.b", "dot"], ["", "empty"], ["back", r"sl\\ash"], ["bad", r"\9"], ["tab", r"a\tb"]],
        "name_replacements": [["UnwaryMouse", "Mouse"]],
        "emotes": {"ffz": ["LULW", "ZreknarF"], "bttv": ["catJAM"], "7tv": ["EZ"]},
        "messages": [
            {"nick": "unwarymouse", "text": "that was cool, I like it"},
            {"nick": "unwarymouse", "text": "COOL Cool cooler"},
            {"nick": "zed", "text": "LULW that catJAM was EZ banana BANANA! lulw"},
            {"nick": "zed", "text": "gg all, *voice:bob* voice test"},
            {"nick": "zed", "text": "a.b axb back bad tab"},
            {"nick": "zed", "text": "LULW"},
            {"nick": "zed", "text": "(catJAM) 'EZ' widepeepo."},
        ],
    },
    {
        "name": "text_transforms",
        "bools": {"chat_normalize_text": True, "chat_use_pronunciation": True, "chat_autocorrect_text": True,
                  "chat_filter_swears": False, "chat_skip_duplicates": False},
        "ints": {"chat_word_char_limit": 0, "chat_word_limit": 12},
        "replacements": [["ps5", "playstation 5"]],
        "name_replacements": [["Assassin33", "Nerd"]],
        "pronunciations": [["dagoth", "dah goth"]],
        "messages": [
            {"nick": "Assassin33", "text": "teh ps5 has 2 controllers gg"},
            {"nick": "Player42", "text": "check github at 3rd place *pause:5* dagoth"},
            {"nick": "Player42", "text": "GTA V and Rocky IV"},
            {"nick": "Player42", "text": "dont recieve *voice:dagothur2* 99 problems"},
            {"nick": "Player42", "text": "one two three four five six seven eight nine ten eleven twelve thirteen"},
            {"nick": "Player42", "text": "fuck this *radio,echo* tag heavy *a* *b* *c* line ok"},
            {"nick": "Player42", "text": "same"},
            {"nick": "Player42", "text": "same"},
        ],
    },
    {
        "name": "filters_off_and_first_time",
        "bools": {"chat_skip_urls": False, "chat_skip_emoji": False, "chat_filter_native": False,
                  "chat_filter_ffz": False, "chat_filter_bttv": False, "chat_filter_7tv": False,
                  "chat_filter_swears": False, "chat_filter_repetitive": False},
        "ints": {"chat_word_char_limit": 0, "chat_min_message_count": 2},
        "emotes": {"ffz": ["LULW"], "bttv": [], "7tv": []},
        "messages": [
            {"nick": "newbie", "text": "first message"},
            {"nick": "newbie", "text": "second http://x.y/z \U0001F525 LULW"},
            {"nick": "Newbie", "text": "meow meow meow meow"},
            {"nick": "other", "text": "Kappa hi", "emotes_tag": "25:0-4"},
            {"nick": "other", "text": "Kappa hi", "emotes_tag": "25:0-4"},
            {"nick": "other", "text": "   "},
        ],
    },
]


def run_pipeline(cfg: dict) -> list:
    pipe = ChatFilterPipeline(FakeSettings(cfg))
    emotes = cfg.get("emotes", {})
    pipe.update_emotes(set(emotes.get("ffz", [])), set(emotes.get("bttv", [])), set(emotes.get("7tv", [])))
    last_spoken = None
    out = []
    for msg in cfg["messages"]:
        result = pipe.process_incoming(
            msg["nick"], msg["text"], msg.get("is_action", False), msg.get("emotes_tag", ""),
            last_spoken, intro_just_fired=msg.get("intro", False),
        )
        if not result.skip and result.advance_last_spoken:
            last_spoken = msg["nick"]
        out.append({"skip": result.skip, "speak_text": result.speak_text})
    return out


def main() -> None:
    golden = {
        "strip_emoji": [[s, filters.strip_emoji(s)] for s in EMOJI_CASES],
        "normalize": [[s, text_normalize.normalize(s)] for s in NORMALIZE_CASES],
        "autocorrect": [[s, autocorrect.apply_autocorrect(s)] for s in AUTOCORRECT_CASES],
        "pronunciation": [
            dict(c, out=pronunciation.apply_pronunciations(
                c["text"], extra=[tuple(p) for p in c["extra"]], include_builtins=c["builtins"]))
            for c in PRONUNCIATION_CASES
        ],
        "repetitive": [[s, filters.has_repetitive_words(s)] for s in REPETITIVE_CASES],
        "url": [[s, bool(filters.URL_RE.search(s))] for s in URL_CASES],
        "dedup": [[s, filters.normalize_for_dedup(s)] for s in DEDUP_CASES],
        "native_emotes": [[m, t, filters.strip_native_emote_ranges(m, t)] for m, t in NATIVE_EMOTE_CASES],
        "strip_tags": [[s, strip_tags(s)] for s in STRIP_TAGS_CASES],
        "mood": [],
        "pipelines": [],
    }
    mood_pipe = ChatFilterPipeline(FakeSettings({"bools": {"chat_infer_voice_mood": True}}))
    golden["mood"] = [[s, mood_pipe.infer_mood_tag(s)] for s in MOOD_CASES]
    for cfg in PIPELINES:
        golden["pipelines"].append(dict(cfg, results=run_pipeline(cfg)))
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(golden, f, ensure_ascii=True, indent=1)
    print("wrote", out_path, {k: len(v) for k, v in golden.items()})


if __name__ == "__main__":
    main()
