# Yet Another Chat Reader

A Windows desktop app that reads Twitch and YouTube chat aloud with **Piper**,
**SAPI5** and **Microsoft Edge** voices, with per-chatter custom voices,
an extensive filter
pipeline, soundbites, background music and an expressive inline tag
system. It was originally a port of the author's own Python chat reader
and keeps that app's tab layout and behaviour.

> **Disclaimer.** This is an independent project. It is not affiliated
> with, endorsed by or sponsored by Microsoft, Google, YouTube or
> Twitch. **Edge voices** use an unofficial Microsoft endpoint (the one
> the Edge browser's *Read aloud* uses), and **YouTube chat** is read by
> scraping YouTube's public live-chat web page; neither is a supported
> API. Either can change or stop working at any time without notice,
> and your use of them is subject to those services' own terms. Twitch
> chat is read through Twitch's public IRC interface.

> **Just want to get going?** Open the **Quick Start** instead
> (`Help → Quick Start` in the app, or [`QUICKSTART.md`](QUICKSTART.md)
> in this folder). This Readme is the long reference.
>
> **Want to learn the inline tag system?** See
> [`InlineTags.md`](InlineTags.md) for the full tutorial + reference
> (soundbites, voice/speed/volume/pan/effect cursors, music, presets,
> compound tags, mood inference, the cookbook of examples).

## Contents

- [Features at a glance](#features-at-a-glance)
- [Installing](#installing)
- [Building from source](#building-from-source)
- [Usage tour](#usage-tour)
- [TTS engines](#tts-engines)
- [Twitch chat reader](#twitch-chat-reader)
- [YouTube chat reader](#youtube-chat-reader)
- [Chat filters](#chat-filters)
- [Custom voices, names, mutes](#custom-voices-names-mutes)
- [Moderator deletions and the reading delay](#moderator-deletions-and-the-reading-delay)
- [Soundbites + inline tags](#soundbites--inline-tags)
- [Background music](#background-music)
- [Intro stingers](#intro-stingers)
- [Text clean-up: normalization, pronunciation, autocorrect, mood](#text-clean-up-normalization-pronunciation-autocorrect-mood)
- [Skip hotkey](#skip-hotkey)
- [Hot reload of voices, soundbites and music](#hot-reload-of-voices-soundbites-and-music)
- [Import / Export settings](#import--export-settings)
- [Troubleshooting](#troubleshooting)
- [Project structure (for developers)](#project-structure-for-developers)
- [License](#license)

## Features at a glance

- **Three TTS engines** — Piper ONNX voices (local, run in-process
  with ONNX Runtime), Windows SAPI5 voices (local), and Microsoft Edge
  neural voices (online, ~300 of them, with a language dropdown so the
  list only shows the language you want)
- **Twitch chat reader** — anonymous IRC, no OAuth; optional **auto
  reconnect**; sticky-speaker
  collapse, per-chatter custom voices/speed/volume, custom spoken
  names, optional `!setvoice` / `!resetvoice` chat commands plus a
  curated **setVoice Pool** to restrict what voices chatters can pick
- **YouTube chat reader** — type a channel handle and click Connect;
  no Google login or API key. Runs alongside Twitch, so both chats
  are read when you stream to both
- **Only the connections you use** — the **Connections** button adds
  or removes the Twitch and YouTube rows, so an unused platform stays
  off the screen
- **Inline emotive tags** in chat messages — soundbites
  (`*fart*`), pauses (`*pause:1.5*`), per-line voice changes
  (`*voice:bob*`), DSP effects (30 of them: `*radio*`, `*echo*`,
  `*megaphone*`, `*flanger*`, `*hall*`, `*walkie*`, `*pitch:demon*`…),
  volume (`*volume:50*`), stereo pan (`*pan:left*`,
  `*pan:right:0.4*`), background music (`*music:name*`), effect
  stacking (`*radio,echo*`), inline preset macros (`*preset:hype*`),
  and compound tags (`*slow,voice:wizard*`, `*radio,fart*`). See
  [`InlineTags.md`](InlineTags.md) for the full reference.
- **Soundbites** with random pools, **weighted-random
  pools** (rare-shiny pattern), aliases, per-user cooldown, inline
  (`*name*`) and command (`!name`) triggers
- **Background music** — chatters start a track under the speech with
  `*music:name*`, with its own volume, fades and effects
- **Volume up to 200%** — for every engine, on the TTS tab, the Chat
  tab and per chatter; a soft limiter keeps boosted speech from
  clipping
- **Intro stingers** — per-chatter "first message of the session"
  announcements (soundbite OR templated TTS like *"{nick} has
  entered the chat"*). Templates support inline tags so a stinger
  can be `"{nick} has arrived. *farts*"` and the fart actually plays.
- **Filter pipeline** — URL skip, word count, per-word char limit,
  profanity, repetitive words, recent duplicates, emoji, native + 3rd
  party emote stripping, blocked words, word/name replacements,
  per-user mutes, first-time-chatter gate, **text normalization**,
  **pronunciation dictionary**, **basic autocorrect**, **voice mood
  inference**. Word + char limits exempt inline tags.
- **Moderation aware** — messages a moderator deletes (or whose author
  is timed out or banned) are not read; an optional reading delay gives
  moderators time to act. Each platform can be muted on its own.
- **Right-click quick actions** on chat log — mute, set custom voice,
  set spoken name, block a word, add a replacement
- **Hot reload** — drop a new audio file in `soundbites/` or `music/`,
  or a new voice in `voices/`, and the lists update without a restart
- **Audio device picker** — route output anywhere (virtual cable,
  specific speaker, headset)
- **Multi-line Test mode** — when *Use chat filters* is
  checked, the Test button splits the text by newlines and processes
  each as a chat-style message including inline tags (great for
  prototyping multi-voice scenes)
- **Global skip hotkey** — skip whatever is being read, from any app
- **Import/Export settings** to JSON
- **Dark theme**, and a Log tab capturing errors and every status
  message

## Installing

Requirements: Windows 10 or 11 (64-bit). If the release zip does not
include `vcruntime140.dll`, `vcruntime140_1.dll`, `msvcp140.dll` and
`msvcp140_1.dll` beside the exe, the
[Microsoft Visual C++ 2015-2022 Redistributable (x64)](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)
must be installed (most Windows installs already have it); Piper
voices need it, SAPI5 and Edge voices do not.

1. Unzip `YetAnotherChatReader-win-x64.zip` into a folder you can
   write to (not `Program Files`).
2. Run `YetAnotherChatReader.exe`.

Nothing else needs installing: the zip carries the .NET runtime, the
espeak-ng phonemizer Piper needs, and the Help documents. No Piper
voice, sound bite or music ships with it: the app starts with a
Windows (SAPI5) voice, and `voices/`, `soundbites/` and `music/` are
empty folders (each with a `README.txt`) for your own files.

**Adding Piper voices.** Download a voice from
[rhasspy/piper-voices](https://huggingface.co/rhasspy/piper-voices)
on Hugging Face: you need both `<name>.onnx` and `<name>.onnx.json`
(for example `en/en_US/lessac/medium/en_US-lessac-medium.onnx` and
`en_US-lessac-medium.onnx.json`). Put the pair in `voices/`; the voice
appears in the Main Voice dropdown by itself. Check each voice's
`MODEL_CARD` for its license.

The first start uses the release's starting settings
(`settings.default.json`, copied to `settings.json`):

- The main voice is the SAPI5 voice *Microsoft Zira Desktop*; when
  that voice is not installed, the first voice in the list is used
  instead.
- Piper and SAPI5 voices are listed; tick Edge in **Settings → TTS**
  to add those.
- Sound bites are on, with a 30-second per-chatter cooldown, but none
  are set up: add your own files (see [Soundbites](#soundbites)) and
  [music](#background-music).
- Text normalization, the pronunciation dictionary, autocorrect and
  mood inference are on; chat is read after a 5-second delay; each
  chatter's first message is skipped (a common spam-bot guard); the
  TTS tab's *Use chat filters* is ticked.

Change any of it as you like. Defaults described elsewhere in this
Readme are the app's own, used when a setting is missing.

The app is not signed, so the first time Windows may say it protected
your PC. Click **More info → Run anyway**.

The app keeps everything beside the `voices/` folder:

| Path | What it is |
|---|---|
| `voices/` | Piper voices: `<name>.onnx` plus `<name>.onnx.json` |
| `soundbites/` | Audio files for `*name*` / `!name` |
| `music/` | Audio files for `*music:name*` |
| `settings.json` | Every setting (written as you change things) |
| `settings.default.json` | Starting settings, copied to `settings.json` on the first start |
| `edge_voices.json` | The last Edge voice list fetched (safe to delete) |

To move the app or back it up, copy the whole folder. To update, unzip
a new release over it: your `settings.json` is kept.

## Building from source

Requirements: Windows 10 or 11 and the **.NET 10 SDK**.

```
powershell -File tools/build-espeak.ps1     # once: builds the phonemizer DLL Piper needs
dotnet build
dotnet run --project src/Yacr.App
```

After a build the app is
`src/Yacr.App/bin/Debug/net10.0-windows/YetAnotherChatReader.exe`.

`tools/build-espeak.ps1` needs Git and Visual Studio (or the Build
Tools) with the C++ workload. It builds espeak-ng at the exact commit Piper's voices
were trained against (a different espeak-ng build pronounces some
words differently) and puts it in `third_party/espeak-ng/`. Without
it, SAPI5 voices still work but Piper voices cannot speak.

No Piper voice is in the repository. To use or test Piper, download
one from [rhasspy/piper-voices](https://huggingface.co/rhasspy/piper-voices)
(`.onnx` + `.onnx.json`) into `voices/`; the Piper voice tests use
`en_US-lessac-medium` if present, otherwise any voice there, and are
skipped when there is none.

Run the tests with `dotnet test`.

To build the release zip, run
`powershell -File tools/make-zip.ps1`. It publishes a self-contained
build to `dist/YetAnotherChatReader/` and zips it as
`dist/YetAnotherChatReader-win-x64.zip`, with the license files
(including ONNX Runtime's third-party notices, taken from its NuGet
package), empty `voices/`, `soundbites/` and `music/` folders with a
`README.txt` each, and `settings.default.json` (the starting settings;
edit it to change what a fresh install starts with). No voices, sound
bites or music go in the zip; add `-WithVoices` to include the Piper
voices from `voices/` (check their licenses first). The Visual C++
runtime DLLs are copied from Visual Studio's redistributable folder
(`VC\Redist\MSVC\<version>\x64\Microsoft.VC14x.CRT`, found with
`vswhere`); without Visual Studio they are left out with a warning,
and users then need the VC++ 2015-2022 x64 Redistributable. The app
icon is drawn by `tools/make_icon.py` (needs Pillow).

## Usage tour

The main window has three tabs: **TTS**, **Chat**, and **Log**.

### TTS tab

- **Main Voice** dropdown — every voice from every enabled engine
  (Edge voices: only the language picked in **Settings → TTS**).
  Type in the filter box to narrow the list.
- **Test** button — synthesizes whatever's in the text area. The
  button changes to *Stop* while playing.
- **Speed / Volume sliders** — apply only to the Test button. Chat-side
  speed/volume live on the Chat tab. Volume goes up to 200%. These two
  are saved when the app closes and on **File → Save**.
- **Audio Devices** dropdown — routes all audio (test, chat,
  soundbites, music) to a specific output. Persists across launches.
- **Use chat filters** — enables two things: (1) runs your
  test text through the chat filters so you can verify how messages
  will sound after filtering, and (2) splits the text by newlines and
  processes each line as a separate chat-style message including
  inline tags. Great for prototyping multi-voice scenes; see
  [`InlineTags.md → Testing`](InlineTags.md#testing-your-inline-tag-setup).
- **Refresh** (re-scans `voices/` and re-fetches the Edge voice list),
  **Settings** (which engines are shown, and the **Edge language**
  dropdown under the Edge checkbox: which language of Edge voices is
  listed, or *All languages*) and
  **Status Log** (every status-bar message, in case one scrolled past).

### Chat tab

- **Connections** button — opens a small window to add or remove the
  Twitch and YouTube rows, so a platform you don't use stays off the
  tab. A fresh install shows Twitch only. Removing a connected row
  disconnects it; its channel is remembered if you add it back.
- **Twitch** row: channel name + **Connect**. Anonymous join — no
  Twitch login, no OAuth. Uses a `justinfan*****` random nick.
- **YouTube** row: channel handle (`@name`) + **Connect**. No Google
  login or API key; see [YouTube chat reader](#youtube-chat-reader).
  Both rows can be connected at once, each with its own status line.
- **Read aloud** checkbox on each row — untick to keep one platform
  quiet (say, Twitch during a busy raid) while the other is still read.
  Its messages are still logged and its chat commands still work; intro
  stingers for its chatters are skipped. Unticking also stops what that
  platform already queued.
- **Auto reconnect** checkbox — stay connected, on both; see
  [Auto reconnect](#auto-reconnect).
- **Enable TTS for chat** checkbox to start reading.
- **Chat Settings** button (or the same entry in the menu bar) opens
  the filter/voice/mute editor.
- Chat speed / volume sliders here drive the chat reader, and are
  saved as you move them. Volume goes up to 200% (on the TTS tab and
  for custom voices too) for quiet voices; above 100% a soft limiter
  rounds off peaks instead of clipping.
- **Skip** drops whatever is being read right now.
- Chat log auto-scrolls; right-click a chatter or a word for quick
  actions.

### Log tab

- Captures errors, unhandled exceptions and every status-bar message.
- Useful when something looks wrong — the actual error usually lands
  here.

## TTS engines

Tick or untick each engine in **Settings → TTS**. The starting
settings show Piper and SAPI5 and hide Edge; an engine with no saved
choice is shown.

### Piper ONNX (local)

Neural voices that run on your CPU, offline. Each voice is two files
in `voices/`: `<name>.onnx` and `<name>.onnx.json`. Sub-folders are
scanned too. No voice ships with the app; download voices from
[rhasspy/piper-voices](https://huggingface.co/rhasspy/piper-voices)
(hear them first on the
[Piper voice samples page](https://rhasspy.github.io/piper-samples/)).
Voices show up as `[Piper] <name>  (<language>)`.

Multi-speaker voice files use their first speaker.

### Windows SAPI5

Every voice installed in Windows, labelled `[SAPI] <name>`. No setup.
Quality depends on what is installed; the classic desktop voices are
robotic but instant.

### Microsoft Edge (online)

The neural voices the Edge browser uses for *Read aloud* — about 300
across 140 languages, labelled `[Edge] <name>  (<locale>, <gender>)`.
High quality, nothing to download, but they need an internet
connection and add roughly half a second to a second before each
message. **The text being spoken is sent to Microsoft.**

So the Main Voice dropdown is not flooded, only one language is
listed: the one picked in the **Edge language** dropdown in
**Settings → TTS**, under the Edge checkbox. Each entry shows how many voices that language has; open the
list and type a letter to jump to a language, or pick *All
languages* to see everything. Until you choose, it shows your
Windows display language (or English (United States)). The same
choice limits what `!setvoice` and `*voice:name*` can reach.

The voice list is fetched in the background the first time and kept
in `edge_voices.json`, so later starts list the voices immediately,
even offline. *Refresh* on the TTS tab fetches it again.

This uses the same unofficial service the `edge-tts` project talks
to; it is not a supported Microsoft API, and this project is not
affiliated with or endorsed by Microsoft. Microsoft can change it
without notice; if Edge voices stop working while the others still
do, that is the likely reason. Use it subject to Microsoft's terms.

## Twitch chat reader

Anonymous IRC connection (no OAuth, no API key). Channel name lives in
the Chat tab. Connect/disconnect is fast.

### Auto reconnect

Tick **Auto reconnect** on the Chat tab to stay connected to
the channel. Off by default. It covers Twitch and YouTube.

- **Dropped connection** — the app rejoins by itself, waiting 2, 5,
  10, 20 and then 30 seconds between tries until it gets back in.
  The status line shows the countdown and the chat log notes
  `--- connection lost; reconnecting ---` and `--- reconnected ---`.
- **Restarting the app** — if the app was closed while connected, it
  rejoins the same channel when it starts.
- **Disconnect** always leaves for good, including while it is waiting
  to retry, and the app will not rejoin on the next start.

With or without the switch, a connection that has gone silent is
checked with a ping after a minute and treated as lost after two, so
a connection that died quietly (sleep, a pulled cable, a router
restart) does not sit there looking connected.

### Sticky speaker

When the same chatter speaks consecutively, the second message drops
the `"<nick> says"` prefix. So:

```
alice: hi everyone
alice: how's the stream
```

is read as `"alice says hi everyone"` then just `"how's the stream"`.
Resets when a different chatter speaks, or when that platform's
connection drops (a Twitch drop does not reset a YouTube chatter).

**Stinger interaction** — when an intro stinger fires for a chatter
(see [Intro stingers](#intro-stingers)), the stinger has effectively
introduced them, so their first chat message collapses to
`"says <body>"` — the nick is dropped from the prefix but the
"says" verb stays so the listener knows a real message follows.

### Custom spoken names

Useful for unpronounceable nicks. Open **Chat Settings → Replace name**
and add an entry like `unwarymouse → Mouse`. The chat log still shows
`unwarymouse`; only the TTS prefix changes.

### Native + 3rd-party emote stripping

Twitch's IRC tags include emote ranges; we use those to strip native
emotes (Kappa, PogChamp, …). For 3rd-party services (FrankerFaceZ,
BetterTTV, 7TV) we fetch the global emote sets at connect time and on
demand via *Refresh emotes*. Each service has its own toggle in
**Chat Settings → Emotes**.

## YouTube chat reader

Reads a YouTube live chat with no Google login and no API key. It
runs alongside the Twitch connection: connect both and both chats are
read through the same queue, filters and voices.

1. On the Chat tab, click **Connections** and add **YouTube** if its
   row isn't shown yet. Type the channel's handle in the **YouTube** box:
   `@name`, or just `name`. A channel link, a channel id (`UC...`) or
   a video link also works.
2. Click **Connect**.

- **A channel** can be connected before the stream starts. The status
  line says it is waiting, the app checks every 30 seconds, and
  reading starts when the stream (or its waiting room) opens. When a
  stream ends the app stays connected and waits for the next one.
- **A video link** reads that one stream and disconnects when it
  ends. Use it when a channel runs more than one stream at once.
- Messages already in chat when you connect are not read.
- Everything in chat is read (YouTube's "Live chat" view, not the
  filtered "Top chat"), including the text of Super Chats and member
  messages. Stickers and join notices are skipped.
- YouTube lines are marked `[YT]` in the chat log. The right-click
  actions work on them as on Twitch lines.
- A YouTube chatter is known by their handle, `@alice`, kept apart
  from the Twitch chatter `alice`: custom voices, mutes, name
  replacements, `!setvoice` and intro stingers treat them as two
  people. To set one up for a YouTube chatter, enter the name with the
  `@` (right-clicking their line does this for you). The name is said
  without the `@`.
- **Treat a YouTube handle that matches a Twitch name as the same
  chatter** (checkbox in **Chat Settings → Other**) joins them instead:
  `@alice` on YouTube then uses the Twitch `alice`'s voice, mute and
  stinger, and appears as `alice` in the log. Leave it off unless you
  know the same people use both, since anyone can pick a YouTube handle
  that matches a Twitch name and change that chatter's voice with chat
  commands.
- Channel emoji (the picture ones, shown as `:name:` in the log) are
  dropped from speech when *Filter native emotes* is on.
- [Auto reconnect](#auto-reconnect) covers YouTube too.

**Limits.** New messages arrive every 2 seconds, in small batches,
not instantly. Streams that need a login to watch (private,
age-restricted) cannot be read. The app reads chat by scraping the
public live-chat page, through the same unofficial interface the
YouTube web page uses; it is not the YouTube Data API, and this
project is not affiliated with or endorsed by Google or YouTube.
YouTube can change it without notice, and if YouTube chat stops
working while Twitch still does, that is the likely reason. Use it
subject to YouTube's terms.

## Chat filters

All filters live in the **Chat Settings** dialog (sidebar layout —
sections on the left, content on the right). Each filter is independent
and toggleable.

| Filter | What it does |
|---|---|
| URL skip | Drops messages containing a link (http/https/www/`domain.tld/path`) |
| Word count limit | Drops messages with more than N words. **Inline tags don't count.** |
| Word char limit | Drops individual words longer than N chars. **Inline tags exempt** so `*voice:bosmer*` (15 chars) isn't stripped. |
| Swear filter | Strips a built-in common-English swear list |
| Repetitive word filter | Drops messages where one word is repeated 4+ times in a row |
| Duplicate filter | Drops messages matching one of the last 20 spoken (case-insensitive) |
| Emoji strip | Removes emoji from spoken text; drops emoji-only messages |
| Native Twitch emote strip | Uses IRC `@emotes=` tag |
| FFZ / BTTV / 7TV emote strip | Uses fetched global emote sets |
| Blocked words | User-defined list, case-insensitive whole-word match; an entry with spaces blocks that phrase |
| Word replacements | Whole-word, case-insensitive find/replace |
| Name replacements | TTS-only nick spoken-name remapping |
| Per-user mute | 1m / 5m / 15m / 1h / 6h / forever |
| First-time chatter gate | Skip new users until they've sent N messages |
| Text normalization | `tts → T T S`, `gg → G G`, `Assassin33 → Assassin thirty-three` |
| Pronunciation dictionary | Phonetic spelling for proper nouns / tech terms (`github → "git hub"`, `npm → "N P M"`) |
| Basic autocorrect | Fix common typos before TTS (`teh → the`, `definately → definitely`, `dont → don't`) |
| Voice mood inference | ALL CAPS → `*megaphone,fast*` prefix; `...` → `*whisper,slow*` prefix |

The chat log keeps the **original** message text in every case —
filters only affect what TTS says.

## Custom voices, names, mutes

Open via **Chat Settings** in the menu bar or the button on the
Chat tab.

### Custom voices

Each chatter can have their own voice + speed + volume (volume up to
200%). Add via **Chat Settings → Custom voices**, or right-click a
name in the chat log → *Name options for <nick> → Custom Voice...*.
The voice picker has its own search filter and a *Preview voice*
button. Adding a voice for a chatter who already has one asks before
replacing it.

If a custom-voice file later gets deleted, the engine falls back to
your default voice with a status-bar notice.

### Chat-driven voice setting (`!setvoice` / `!resetvoice`)

Off by default; opt in via **Chat Settings → Custom voices → Allow
chatters to set their voice with !setvoice / !resetvoice**.

When on, chatters can self-manage their TTS voice with two commands:

```
!setvoice <name>
!setvoice <name> <speed>
!setvoice <name> <speed> <volume>
!resetvoice
```

**`!setvoice <name>`** — pick a voice. Matching is forgiving:
case-insensitive, tries exact id first, then exact label-without-prefix,
then substring. `!setvoice lessac`, `!setvoice jenny`, `!setvoice morgan
freeman` all land on the right voice.

**`!setvoice <name> <speed>`** and **`!setvoice <name> <speed> <volume>`**
— optional trailing numeric tokens get pulled off as **speed** and
**volume**. Two equivalent forms accepted:

- *Bare integer* — `100` = normal, range 50–200 / 1–100. Use when
  typing the slider value directly. Chatters can't go over 100%
  volume; only you can, in Custom voices.
- *Decimal multiplier* — `1.0` = normal, e.g. `1.5` = 150%, `0.85` = 85%.
  Reads naturally as "1.5x speed".

Out-of-range values are clamped, not rejected. Multi-word voice names
parse cleanly because the parser strips numbers from the right.

**`!resetvoice`** — drops the chatter from the custom voices map; they
fall back to the default Main Voice.

If `!setvoice` is invoked without a speed/volume arg, any
previously-saved value for that chatter is preserved (omitting volume
doesn't reset it to 100).

Commands are not spoken; chatters get audible feedback on their next
message. Streamer-side feedback shows in the status bar:

- Set: `!setvoice: alice -> [Piper] morgan freeman` (plus `(speed=N, vol=M)`
  when non-default)
- No match: `!setvoice from alice: no voice matching 'xyz'.`
- Empty arg: `!setvoice from alice: no voice specified.`
- Reset: `!resetvoice: alice reset to default voice.`
- Reset (no entry): `!resetvoice from alice: no custom voice to remove.`

Commands work whether or not *Enable TTS for chat* is currently on — so
chatters can register their voices in advance.

Pair this with a Nightbot `!listvoices` command (or similar) so chatters
know what names are available. The app itself doesn't reply in chat —
this is intentional, since the IRC connection is anonymous read-only.

**Moderation note:** turning this on means any chatter can pick any
voice you've discovered, unless you populate the **setVoice Pool**
(below). To restrict the pool: hide engine categories in
**Settings → TTS**, remove voice files from `voices/`, or use
setVoice Pool entries.

#### setVoice Pool — curated voice list for chatters

Open **Chat Settings → setVoice Pool**. Each entry maps a
chatter-typed shorthand to one of the discovered voices:

```
[Piper] dagoth_ur   ->  Dagoth Ur
[Piper] lessac      ->  Lessac
[SAPI] Microsoft Zira  ->  Zira
```

When the pool is **non-empty**, `!setvoice <name>` and `*voice:<name>*`
are restricted to the pool's shorthands — free-form lookup over every
discovered voice is bypassed. When **empty**, behaves exactly like
before (free-form). Add / Edit / Remove entries from the dialog, or
**Export CSV** to build a Nightbot `!availableVoices` listing. A
shorthand can't end in a number (`Agent 47`), since `!setvoice` would
read that number as a speed.

### Mutes

Per-user mutes with countdown: 1 minute, 5 minutes, 15 minutes,
1 hour, 6 hours or indefinitely. Pick a duration in
**Chat Settings → Mute** or right-click a chatter → *Mute*. Muting
also drops anything of theirs still waiting to be read. Expired mutes
auto-remove.

## Moderator deletions and the reading delay

Both are in **Chat Settings → Other**.

- **Don't read messages deleted by moderators** (on by default). When a
  moderator deletes a message, or times out or bans a chatter, on
  Twitch or YouTube, the app drops those messages from its reading
  queue, and cuts off one that is being read. The chat log notes each
  removal, for example `--- bob's messages were removed by a moderator
  (2 messages not read) ---`, whether the switch is on or off.
- **Wait before reading chat messages (seconds)** (0 by default, up to
  60). Messages show in the chat log at once but are read, and their
  chat commands run, only after this wait. Chat is normally read within
  a second or two, faster than a moderator can react, so a few seconds
  here is what lets the switch above catch most messages before they
  are spoken.

## Soundbites + inline tags

Short audio clips chatters trigger from chat, plus a rich inline
markup system for in-message control of voices, speed, volume, pan,
DSP effects, soundbites, pauses, and configurable preset macros.

This section is the **summary**. The full reference + tutorial is in
[`InlineTags.md`](InlineTags.md).

### Soundbites

Audio files (`.wav`, `.flac`, `.ogg`, `.mp3`) chatters trigger two
ways:

- **`!name`** — whole-message command. Plays the soundbite, no TTS.
- **`*name*`** — inline tag, can sit anywhere inside a regular
  message. The TTS reader speaks the surrounding text and the
  soundbite plays at the tag's position.

On in the starting settings (off when the setting is missing). Toggle
it in **Chat Settings → Soundbites → Allow chat soundbites**. No sound
bites ship with the app; add your own as below.

**Setup:**

1. Drop audio files into `soundbites/` next to `voices/`. (Hot
   reload picks them up immediately — no restart.)
2. **Chat Settings → Soundbites → Add**. Map a chatter-typed name
   to a file. Multiple entries can share a name → a **pool**: one
   is picked at random each time.
3. Optional: set a **weight** on each entry (default 1, range
   1–100) for biased random picks within a pool.
4. Optional: add **aliases** so synonym names resolve to the same
   pool — `farts → fart`, `kek → laugh`. If a sound bite and an alias
   share a name, the sound bite wins.

Names can't contain `*`, `:` or `,` or start with `/`, and a sound
bite or alias can't be named after a built-in effect, speed or music
word (`radio`, `echo`, `slow`, `mfadeout`, …), since those could never
trigger from chat. If an entry's file is missing, its editor keeps it and shows it
as `(missing)` rather than swapping in another file.

**Per-user cooldown** in **Chat Settings → Soundbite Control**
throttles individual chatters (default 0 = off). Voice/speed/volume/
pan/effect cursor changes are exempt — those are free.

### Inline tags

A single asterisk on each side: `*name*`. Single asterisks fire
tags; `**bold**` and `***triple***` chat emphasis is left untouched
on purpose.

Quick overview of what's available — see [`InlineTags.md`](InlineTags.md)
for full syntax, semantics, and the cookbook of examples:

- `*soundname*` — play a soundbite
- `*pause:N*` — N seconds of silence
- `*voice:bob*` — switch voice cursor; `*/voice*` to revert
- `*slow*` / `*fast*` — speed cursor; `*/slow*` to revert
- `*volume:50*` — volume cursor; `*/volume*` to revert
- `*pan:left*` / `*pan:right:0.4*` / `*pan:0.4*` — stereo placement
- 30 DSP effects across filter / EQ-shelf / distortion / modulation /
  spatial / pitch families — `*radio*`, `*echo*`, `*megaphone*`,
  `*whisper*`, `*flanger*`, `*hall*`, `*bass*`, `*walkie*`,
  `*pitch:demon*`, etc. Stack them with `*radio,echo*`; per-effect
  close (`*/echo*`) removes just that one from the chain.
- `*preset:hype*` — streamer-configured macro that expands to a
  configured compound tag string
- Compound tags `*a,b,c*` with smart tied/one-shot semantics
- Closing tags `*/X*` to revert any cursor

**Limits:** 10 tags per message by default (1–20, in
**Chat Settings → Other**), 8 sub-directives per compound tag. Excess
tag content strips silently (no asterisk noise). Per-user cooldown is
started by soundbites, pauses and music, not cursor changes; while a
chatter is on cooldown their tags are dropped and the text is still
read.

### Inline preset macros

Configure named presets in **Chat Settings → Inline Presets**. Each
maps a short name to a compound-tag body string. Chatters type
`*preset:hype*` and the orchestrator expands it before parsing.

Useful patterns:

| Preset | Body |
|---|---|
| `scary` | `voice:demon,cave,slow` |
| `hype` | `voice:announcer,fast,megaphone` |
| `whispery` | `voice:bob,whisper,volume:40` |
| `rim_shot` | `pause:0.3,airhorn` |

Presets are single-pass (no recursive expansion), unknown names
pass through as literal text, and bodies can use any directive
including soundbites and pauses.

## Background music

Music clips play quietly under the speech, for moods and running
jokes.

1. Drop audio files into `music/` (none ship with the app).
2. **Chat Settings → Music → Add**: give a file a name, like `sneak`.
3. Set how loud music plays under speech with the **Gain** slider
   (30% by default).

Chatters start a track with `*music:sneak*` and stop it with
`*/music*`. The `m`-prefixed tags shape it: `*mvolume:N*`,
`*mfadein:N*`, `*mfadeout:N*`, `*mspeed:fast*`, `*mpitch:low*`,
`*mpan:left*`, `*mdsp:radio*` and more. Music counts towards the
chatter's cooldown. See
[`InlineTags.md → Music`](InlineTags.md#8-music--musicname) for the
full list.

Decoded music is kept in memory so it starts instantly: tracks load in
the background when the app starts, up to about 100 MB (roughly
17 minutes of music). Past that, the least recently played tracks are
dropped and loaded again when next played.

## Intro stingers

Per-chatter "first message of the session" announcements. Two kinds:

- **Soundbite** — plays a configured soundbite when this chatter is
  first seen.
- **TTS** — synthesizes a templated phrase like
  `"{nick} has entered the chat and says hello"`. Templates support
  `{nick}` (lowercase as typed), `{Nick}` (title-case), and
  `{NICK}` (uppercase) substitution.

**TTS templates support inline tags.** So a template like
`"{nick} has arrived. Beware! *farts*"` produces the announcement
followed by the actual fart soundbite, not the literal word "farts".
All inline-tag forms work in templates: voice changes, presets,
DSP effects, pauses.

Off by default. Enable in **Chat Settings → Intro Stingers → Allow
intro stingers**, then *Add* per-chatter entries. The session "seen"
set is in-memory only — restarting the app fires stingers fresh on
the next first-speak.

The stinger plays as a prelude to the chatter's actual message; both
are queued to the chat-speak worker so they play in sequence (no
overlap). When a TTS-kind stinger fires, the chatter's first chat
message collapses its prefix from `"{nick} says <body>"` to just
`"says <body>"` — the stinger already said the name.

Muted chatters don't trigger their stinger.

## Text clean-up: normalization, pronunciation, autocorrect, mood

Four text transforms in **Chat Settings → Other**. The starting
settings turn all four on; untick any you don't want. (A setting
missing from `settings.json` counts as off.)

### Text normalization

*Expand abbreviations, slang, and numbers before speaking.* Chat
shorthand is spelled out and numbers are read whole:

| Input | Spoken as |
|---|---|
| `tts`, `gg`, `thx` | `T T S`, `G G`, `T H X` |
| `World War II` | `World War two` |
| `1,000 viewers` | `one thousand viewers` |
| `3.05` | `three point zero five` |
| `Assassin33` | `Assassin thirty-three` |

### Pronunciation dictionary

Built-in dict of phonetic spellings for proper nouns and tech terms
TTS engines routinely mispronounce. Examples:

| Input | Spoken as |
|---|---|
| `github` | `git hub` |
| `npm` | `N P M` |
| `kubectl` | `cube control` |
| `youtube` | `you tube` |
| `kekw` | `kek W` |
| `i18n` | `internationalization` |

~50 entries covering brands, dev tools, gaming/streaming community
terms. Inline tags are exempt from substitution. To add your own,
use **Chat Settings → Pronunciation** — entries there are applied
alongside the built-in list.

### Basic autocorrect

Built-in dict of common English typo corrections. Examples:

| Input | Corrected |
|---|---|
| `teh` | `the` |
| `recieve` | `receive` |
| `definately` | `definitely` |
| `dont` | `don't` |
| `gonna` | `going to` |
| `prolly` | `probably` |

Casing is preserved — ALL CAPS in gives ALL CAPS out. Inline tags
exempt. Applied EARLY in the word loop so subsequent passes
(replacements, normalization, pronunciation) operate on the
corrected form.

### Voice mood inference

Detects message-level emotional cues and prepends an implicit
inline tag to color the TTS:

| Pattern | Auto-prepended |
|---|---|
| ≥ 4 words AND ≥ 80% of multi-char words are ALL CAPS | `*megaphone,fast*` (shouty) |
| ≥ 2 ellipses (`...`) | `*whisper,slow*` (whispery) |

A chatter who typed any explicit tag bypasses inference — their
intent always wins. So `*voice:bob* HEY EVERYONE` keeps bob's voice
without the megaphone effect.


## Skip hotkey

Set a global **Skip-current-speech hotkey** in
**Chat Settings → Other**: click the box and press the keys. It skips
whatever is being read, from any app, same as the **Skip** button.

It must use Ctrl, Alt or Win (Shift alone is not enough), unless it is
F1–F24, Pause, Scroll Lock or a media key: a plain letter, Shift+A,
Home or Page Down would stop working in every other program. **Clear**
removes it.

## Hot reload of voices, soundbites and music

Three folders are watched: `voices/`, `soundbites/` and `music/`. Drop
a file in (or remove one), and the relevant list refreshes within
about half a second — no restart needed. A status-bar message confirms
each refresh.

- **Voices** — the Main Voice list is rebuilt and your selection kept.
- **Soundbites / music** — the lists in Chat Settings refresh if the
  dialog is open, and Add/Edit dialogs see the new file.

A 500 ms debounce coalesces bursts (drag-dropping multiple files at
once) into a single refresh.

## Import / Export settings

**File → Export settings** writes every persisted setting (filters,
mutes, custom voices, blocked-word lists, soundbite list (with
weights), alias map, intro stinger map, voice pool, inline preset
map, music list, cooldown / pause-max, …) to a JSON file you choose.
**File → Import settings** reads one back, applies it on top of the
current settings, and refreshes the window. `window_geometry` and
`audio_device` are intentionally not portable across machines and are
never exported or imported.

> **Heads up:** the export contains every setting verbatim. Treat
> exports as sensitive — soundbite filenames, custom-voice names, and
> chatter nicks all round-trip.

The settings themselves live in `settings.json` beside the `voices/`
folder and are written as you change things.

## Troubleshooting

- **Piper voices are listed but make no sound, and the Log tab
  mentions espeak** — the phonemizer DLL is missing. For the release,
  unzip it again and keep `espeak-ng.dll` and `espeak-ng-data` beside
  the exe. For a source build, run
  `powershell -File tools/build-espeak.ps1` once, then rebuild.
- **No voices in the dropdown** — put a `.onnx` + `.onnx.json` pair in
  `voices/` and click *Refresh*, or tick *SAPI5 Voices* or
  *Microsoft Edge Voices* in **Settings → TTS**.
- **No Edge voices listed** — check that *Microsoft Edge Voices* is
  ticked in **Settings → TTS**, and that you were online when the list
  was first fetched (click *Refresh* to try again).
- **Chat stopped and the status line says the connection was lost** —
  tick **Auto reconnect** on the Chat tab so the app rejoins by
  itself.
- **The YouTube (or Twitch) row is missing** — click **Connections**
  on the Chat tab and add it.
- **YouTube says the channel is not live** — the app keeps waiting
  and starts reading when the stream opens. If the channel is live
  and it still waits, paste the stream's video link instead.
- **YouTube chat connects but nothing is read** — only messages sent
  after you connect are read; check **Enable TTS for chat**.
- **An Edge voice says nothing and the status bar mentions an internet
  connection** — Edge voices are synthesized by Microsoft's servers;
  the message is skipped when they cannot be reached.
- **No sound** — check the **Audio Devices** dropdown on the TTS tab.
  All audio routes through whichever output is selected there. A
  saved-but-now-missing device falls back to the system default.
- **Something else looks wrong** — check the **Log** tab for an error
  trace.
- **Custom voice for a chatter not used** — open *Chat Settings →
  Custom voices* and confirm the entry. Nicks are case-insensitive.
  Deleted voice files fall back to the default with a status-bar notice.
- **Inline tag fired but no sound played** — confirm
  *Allow chat soundbites* is on (Chat Settings → Soundbites). Also
  check the chatter isn't on cooldown — when on cooldown, all inline
  tags from that message are stripped and just the text speaks.
  See [`InlineTags.md → FAQ`](InlineTags.md#faq).
- **Soundbite shows `(missing)`** — its file was deleted or renamed.
  Put the file back in `soundbites/` or edit the entry.
- **An `.opus` file won't play** — Opus is not supported. Convert it
  to `.ogg` or `.wav`.
- **Pronunciation/autocorrect causing weird readings** — toggle off in
  **Chat Settings → Other**. The starting settings turn both on (along
  with text normalization).
- **Chat queue full / dropped messages** — the chat-speak queue is
  bounded at 50; if synthesis can't keep up, the oldest messages get
  dropped to keep the reader live. A status-bar notice appears each
  time.
- **Global skip hotkey failed to register** — another program owns
  that key combination. Pick a different one in
  **Chat Settings → Other**.
- **The hotkey box won't take a key** — most keys need Ctrl, Alt or
  Win with them (Shift alone does not count); see
  [Skip hotkey](#skip-hotkey).
- **Speech over 100% volume sounds harsh** — the limiter rounds off
  peaks, which can colour very loud voices. Lower the volume a little.
- **Chat Settings says a name can't be used** — sound bite, alias and
  music names can't contain `*`, `:` or `,` or start with `/`; sound
  bites and aliases also can't be an effect or speed word like
  `radio` or `slow`.

## Project structure (for developers)

```
src/Yacr.Core     settings, text filters, chat pipeline, inline-tag parser,
                  Twitch IRC and YouTube chat clients, soundbite / preset / stinger registries
src/Yacr.Audio    Piper (ONNX Runtime + espeak-ng), SAPI5 and Edge engines, 30 DSP
                  effects, WASAPI playback, speak queue, music mixer, the
                  inline-tag orchestrator
src/Yacr.App      the WPF window, tabs and dialogs
tests/Yacr.Tests  xUnit tests
tools/            build-espeak.ps1, make-zip.ps1, make_icon.py and the
                  golden-data generators
licenses/         license texts of bundled third-party components
voices/ soundbites/ music/
                  empty folders (README.txt only) for your own files
```

The port is checked against the original Python app with **golden
data**: the `tools/gen_*_golden.py` scripts run the Python app's own
functions over a set of inputs and record what they return; the tests
in `tests/Yacr.Tests` require the C# code to return the same thing.
The recorded data is in `tests/Yacr.Tests/Data`, so the tests run
without Python. Regenerating it (and `tools/gen_text_tables.py`)
needs that original Python app, which is not public. This
covers Piper phonemes, every text filter, the full chat pipeline, the
tag parser and dispatcher, the DSP effects, the music mixer, the
inline-tag orchestrator and the chat commands. The Edge engine is
checked the same way against the `edge-tts` package.

## License

Copyright (C) 2026 Unwary.

Yet Another Chat Reader is free software: you can redistribute it and/or
modify it under the terms of the GNU General Public License as published
by the Free Software Foundation, either version 3 of the License, or (at
your option) any later version. See [`LICENSE`](LICENSE).

The release package bundles third-party libraries, among them eSpeak NG
(GPL-3.0-or-later); their licenses and sources are listed in
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md), which also credits
code ported from edge-tts and Piper. No voices, sound bites or music
ship with the app; any you add are not covered by this license and
remain under their own terms.
